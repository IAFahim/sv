namespace Sv.Laws.Tests;

public sealed unsafe class ExpiryLaws
{
    const uint FutureDeath = 3;
    const int DefaultStat = 17;

    public static IEnumerable<object[]> Shapes() =>
        from policy in new[] { StoragePolicy.Shared, StoragePolicy.Dense }
        from ring in new[] { 2, 4 }
        from spare in new[] { false, true }
        select new object[] { policy, ring, spare };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void FutureImportFindsTheFirstAvailableRow(StoragePolicy policy, int ring, bool spare) =>
        ImportedExpiry(policy, ring, spare, false);

    [Theory]
    [MemberData(nameof(Shapes))]
    public void ReplayedReleaseFindsTheFirstAvailableRow(StoragePolicy policy, int ring, bool spare) =>
        LocalReplay(policy, ring, spare);

    [Theory]
    [InlineData(StoragePolicy.Shared, 2, false)]
    [InlineData(StoragePolicy.Dense, 4, true)]
    public void SynchronizedImportFindsTheFirstAvailableRow(StoragePolicy policy, int ring, bool spare) =>
        ImportedExpiry(policy, ring, spare, true);

    static World New(StoragePolicy policy, int ring, int chunks = 2)
    {
        var world = World.Create(new[] { LaneClass.Stat }, 4, chunks * Slot.Rows, policy, ring, 1);
        Need(world.AddTemplate(new[] { (uint)DefaultStat }) == 0, "template zero");
        Need(world.Epoch == 1 && world.ChunkCapacity == chunks && Slot.Rows == 64, "fixture shape");
        return world;
    }

    static void ImportedExpiry(StoragePolicy policy, int ring, bool spare, bool synchronized)
    {
        var image = FutureImage(policy, ring, FutureDeath, false);
        using var world = New(policy, ring);
        if (synchronized)
            AdvanceTo(world, FutureDeath);
        else
            Need(world.Epoch < FutureDeath, "genuine future import");
        Import(world, image, FutureDeath, false);
        Fill(world, Slot.Rows, spare ? 2 : Slot.Rows);
        var due = FutureDeath + (uint)ring;
        HoldUntil(world, due, 0);
        Need(world.Available(0) == 1, "imported row becomes available at its deadline");
        TakeExpired(world, 0);
    }

    static void LocalReplay(StoragePolicy policy, int ring, bool spare)
    {
        using var world = New(policy, ring);
        Fill(world, 0, Slot.Rows);
        Need(world.Write(0, 0, 777) && world.Read(0, 0) == 777, "ordinary write before release");
        Need(world.Release(0) && world.DeathEpochOf(0) == world.Epoch, "ordinary release");
        var death = world.Epoch;
        var due = death + (uint)ring;
        var replayFrom = due - 1;
        AdvanceTo(world, replayFrom);
        Need(world.Available(0) == 0, "local row held just before expiry");
        Fill(world, Slot.Rows, spare ? 2 : Slot.Rows);
        var originalDigest = world.Digest();
        var originalImage = Save(world);
        world.EndFrame();
        Need(world.Epoch == due && world.Available(0) == 1, "first local expiry publishes availability");
        Need(world.Acquire(0) == 0 && world.Read(0, 0) == DefaultStat, "first local expiry reuses slot zero");
        Need(world.Rewind(replayFrom) && world.Epoch == replayFrom, "rewind to pre-expiry epoch");
        Need(world.StateOf(0) == SlotState.Dying && world.DeathEpochOf(0) == death && world.Available(0) == 0,
            "rewind restores the original dying row");
        Fill(world, Slot.Rows, spare ? 2 : Slot.Rows);
        Need(world.Digest() == originalDigest, "same ordinary allocations replay to the same digest");
        Need(Save(world).AsSpan().SequenceEqual(originalImage), "same pre-expiry canonical bytes after replay");
        world.EndFrame();
        Need(world.Epoch == due && world.Available(0) == 1, "replayed local expiry publishes availability");
        TakeExpired(world, 0);
    }

    [Fact]
    public static void DistinctImports()
    {
        const int ring = 2;
        const uint later = FutureDeath + 1;
        var original = FutureImage(StoragePolicy.Shared, ring, FutureDeath, true);
        var replacement = FutureImage(StoragePolicy.Shared, ring, later, true);
        using var world = New(StoragePolicy.Shared, ring);
        Import(world, original, FutureDeath, true);
        Import(world, replacement, later, true);
        Import(world, replacement, later, true);
        Fill(world, Slot.Rows, 2);
        AdvanceTo(world, FutureDeath + ring);
        Need(world.Available(0) == 0, "overwritten death does not free a row early");
        Fill(world, 66, 1);
        AdvanceTo(world, later + ring);
        Need(world.Available(0) == 1 && world.DeathEpochOf(1) == later + 1, "first deadline is distinct from the second");
        TakeExpired(world, 0);
        Fill(world, 67, 1);
        world.EndFrame();
        Need(world.Available(0) == 2, "second deadline frees exactly row one");
        TakeExpired(world, 1);
    }

    [Fact]
    public static void ImportedRewind()
    {
        const int ring = 4;
        const uint far = 1 + 3 * ring;
        var image = FutureImage(StoragePolicy.Dense, ring, far, false);
        using var world = New(StoragePolicy.Dense, ring);
        Import(world, image, far, false);
        var due = far + ring;
        HoldUntil(world, due, 0);
        Need(world.Available(0) == 1 && world.Acquire(0) == 0,
            "reference path with the initial allocator cursor");
        Need(world.Rewind(due - 1) && world.Epoch == due - 1, "rewind inside the destination ring");
        Need(world.DeathEpochOf(0) == far && Save(world).AsSpan().SequenceEqual(image),
            "future-imported death and canonical bytes survive rewind");
        Fill(world, Slot.Rows, 2);
        world.EndFrame();
        Need(world.Available(0) == 1, "imported row available again after rewind");
        TakeExpired(world, 0);
    }

    [Theory]
    [InlineData(StoragePolicy.Shared, 2)]
    [InlineData(StoragePolicy.Dense, 4)]
    public void OldestRewindRestoresOverlappingLocalAndImportedDeadlines(StoragePolicy policy, int ring)
    {
        using var world = New(policy, ring, 3);
        using var source = New(policy, ring);
        Fill(source, 0, Slot.Rows);
        var full = Save(source);
        var image = FutureImage(policy, ring, FutureDeath, false);
        Import(world, image, FutureDeath, false);
        Fill(world, Slot.Rows, Slot.Rows);
        AdvanceTo(world, FutureDeath);
        Assert.True(world.Release(Slot.Rows));
        var rewind = FutureDeath + 1;
        var due = FutureDeath + (uint)ring;
        AdvanceTo(world, rewind);

        foreach (var overwrite in new[] { false, true, false })
        {
            Assert.Equal(SlotState.Dying, world.StateOf(0));
            Assert.Equal(SlotState.Dying, world.StateOf(Slot.Rows));
            Assert.Equal(image, Save(world));
            if (overwrite)
            {
                LoadImage(world, 0, full);
            }

            Fill(world, 2 * Slot.Rows, 2);
            AdvanceTo(world, due);
            TakeExpired(world, overwrite ? Slot.Rows : 0);
            TakeExpired(world, overwrite ? 2 * Slot.Rows + 2 : Slot.Rows);
            Assert.Equal(rewind, world.OldestEpoch);
            Assert.True(world.Rewind(rewind));
        }
    }

    [Theory]
    [InlineData(StoragePolicy.Shared)]
    [InlineData(StoragePolicy.Dense)]
    public void RepeatedEmptyImportsCanBeUndoneWithoutLosingAFutureDeadline(StoragePolicy policy)
    {
        const int ring = 4;
        using var world = New(policy, ring);
        using var empty = New(policy, ring);
        var emptyImage = Save(empty);
        var image = FutureImage(policy, ring, FutureDeath, false);
        Import(world, image, FutureDeath, false);
        world.EndFrame();
        var rewind = world.Epoch;

        for (var repeat = 0; repeat < 4; repeat++)
        {
            LoadImage(world, 0, emptyImage);
            Assert.Equal(emptyImage, Save(world));
            Assert.Equal(-1, world.TemplateOf(0));
        }

        Assert.True(world.Rewind(rewind));
        Assert.Equal(image, Save(world));
        Fill(world, Slot.Rows, 2);
        AdvanceTo(world, FutureDeath + ring);
        TakeExpired(world, 0);
    }

    [Theory]
    [InlineData(StoragePolicy.Shared)]
    [InlineData(StoragePolicy.Dense)]
    public void CompactedLocalExpiriesReplayAfterAnImportCancelsOneChunk(StoragePolicy policy)
    {
        const int ring = 4;
        const int releasedRowsPerChunk = 33;
        using var world = World.Create(new[] { LaneClass.Stat }, 4, 3 * Slot.Rows, policy, ring, 2);
        Assert.Equal(0, world.AddTemplate(new[] { (uint)DefaultStat }));
        Fill(world, 0, 2 * Slot.Rows);
        var fullImage = Save(world);
        using var slots = world.TrackSlots();
        var previousLifetime = slots.LifetimeOf(0);
        Assert.NotEqual(0ul, previousLifetime);

        for (var row = 0; row < releasedRowsPerChunk; row++)
        {
            Assert.True(world.Write(row, 0, 500 + row));
            Assert.True(world.Release(row));
            Assert.True(world.Release(Slot.Of(1, row)));
        }

        var dyingImage = Save(world);
        var due = world.Epoch + ring;
        var replayFrom = due - 1;
        AdvanceTo(world, replayFrom);
        Assert.Equal(2 * releasedRowsPerChunk, world.Journal.Expiring(out _));
        ulong? originalDigest = null;
        foreach (var cancelFirstChunk in new[] { false, true, false })
        {
            Assert.Equal(dyingImage, Save(world));
            Assert.Equal(0ul, slots.LifetimeOf(0));
            fixed (byte* bytes = fullImage)
            {
                Assert.Equal(ChunkImageFault.TooShort, world.LoadChunk(0, bytes, ChunkImage.HeaderBytes - 1));
            }
            Assert.Equal(dyingImage, Save(world));
            if (cancelFirstChunk)
            {
                LoadImage(world, 0, fullImage);
            }

            Fill(world, 2 * Slot.Rows, Slot.Rows);
            world.EndFrame();
            Assert.Equal(replayFrom, world.Epoch);
            var heldDigest = world.Digest();
            Assert.Throws<InvalidOperationException>(() => world.Acquire(0));
            Assert.Equal(heldDigest, world.Digest());
            world.EndFrame();
            Assert.Equal(due, world.Epoch);

            for (var chunk = cancelFirstChunk ? 1 : 0; chunk < 2; chunk++)
            {
                for (var row = 0; row < releasedRowsPerChunk; row++)
                {
                    TakeExpired(world, Slot.Of(chunk, row));
                }
            }

            if (!cancelFirstChunk)
            {
                var lifetime = slots.LifetimeOf(0);
                Assert.True(lifetime > previousLifetime);
                previousLifetime = lifetime;
                var digest = world.Digest();
                originalDigest ??= digest;
                Assert.Equal(originalDigest.Value, digest);
            }
            Assert.True(world.Rewind(replayFrom));
        }
    }

    [Theory]
    [InlineData(StoragePolicy.Shared, 2, 37)]
    [InlineData(StoragePolicy.Dense, 4, 41)]
    [InlineData(StoragePolicy.Shared, 7, 43)]
    public void AllocationMatchesTheFirstReusableSlotAcrossMixedSchedules(StoragePolicy policy, int ring, int seed)
    {
        using var world = New(policy, ring, 5);
        using var empty = New(policy, ring);
        var images = new[]
        {
            Save(empty),
            FutureImage(policy, ring, 1, false),
            FutureImage(policy, ring, 5, true),
            FutureImage(policy, ring, 17, false),
            FutureImage(policy, ring, 58, true),
        };
        var random = new Random(seed);
        for (var step = 0; step < 2200; step++)
        {
            var operation = random.Next(12);
            if (operation < 4)
            {
                var expected = FirstSlot(world);
                if (expected >= 0)
                {
                    Assert.Equal(expected, world.Acquire(0));
                }
                else
                {
                    Assert.Throws<InvalidOperationException>(() => world.Acquire(0));
                }
            }
            else if (operation < 7)
            {
                var chunk = random.Next(world.ChunkCapacity);
                LoadImage(world, chunk, images[random.Next(images.Length)]);
            }
            else if (operation < 9)
            {
                var slot = random.Next(world.ChunkCount * Slot.Rows);
                Assert.Equal(world.StateOf(slot) == SlotState.Live, world.Release(slot));
            }
            else if (operation < 11)
            {
                world.EndFrame();
            }
            else
            {
                var target = (uint)random.Next((int)world.OldestEpoch, (int)world.Epoch + 1);
                if (world.Journal.Holds(target))
                {
                    Assert.True(world.Rewind(target));
                }
            }
        }
    }

    [Theory]
    [InlineData(StoragePolicy.Shared, false)]
    [InlineData(StoragePolicy.Shared, true)]
    [InlineData(StoragePolicy.Dense, false)]
    [InlineData(StoragePolicy.Dense, true)]
    public void RewindingAnImportRetiresOnlyItsDiscardedLifetime(StoragePolicy policy, bool early)
    {
        using var world = IdentityWorld(policy);
        using var source = IdentityWorld(policy);
        var slot = world.Acquire(0);
        var neighbor = world.Acquire(1);
        Assert.NotEqual(Slot.Chunk(slot), Slot.Chunk(neighbor));
        Assert.Equal(slot, source.Acquire(0));
        Assert.True(world.Write(slot, 0, 13));
        Assert.True(source.Write(slot, 0, 947));
        world.EndFrame();
        var before = world.Epoch;
        var digest = world.Digest();
        using var initial = early ? world.TrackSlots() : null;
        var original = initial?.LifetimeOf(slot) ?? 0;

        LoadIdentityImage(world, source, slot);
        Assert.Equal(947, world.Read(slot, 0));
        using var slots = world.TrackSlots();
        var imported = slots.LifetimeOf(slot);
        var outside = slots.LifetimeOf(neighbor);
        Assert.NotEqual(0ul, imported);
        if (early)
            Assert.NotEqual(original, imported);

        world.EndFrame();
        Assert.True(world.Rewind(world.Epoch));
        Assert.Equal(imported, slots.LifetimeOf(slot));
        Assert.True(world.Rewind(before));
        Assert.Equal(13, world.Read(slot, 0));
        Assert.Equal(digest, world.Digest());
        Assert.Equal(outside, slots.LifetimeOf(neighbor));
        var restored = slots.LifetimeOf(slot);
        Assert.NotEqual(0ul, restored);
        Assert.NotEqual(imported, restored);
        Assert.True(world.Rewind(before));
        Assert.Equal(restored, slots.LifetimeOf(slot));
    }

    [Theory]
    [InlineData(StoragePolicy.Shared)]
    [InlineData(StoragePolicy.Dense)]
    public void ImportIdentityEpochsRespectRewindBranchesAndExpiredRingEntries(StoragePolicy policy)
    {
        using var world = IdentityWorld(policy);
        using var source = IdentityWorld(policy);
        var a = world.Acquire(0);
        var b = world.Acquire(1);
        Assert.Equal(a, source.Acquire(0));
        Assert.Equal(b, source.Acquire(1));
        Assert.True(world.Write(a, 0, 101));
        Assert.True(world.Write(b, 0, 202));
        Assert.True(source.Write(a, 0, 301));
        Assert.True(source.Write(b, 0, 402));
        world.EndFrame();

        using var slots = world.TrackSlots();
        var first = world.Epoch;
        var originalA = slots.LifetimeOf(a);
        var originalB = slots.LifetimeOf(b);
        LoadIdentityImage(world, source, a);
        var a1 = slots.LifetimeOf(a);
        Assert.NotEqual(originalA, a1);
        Assert.Equal(originalB, slots.LifetimeOf(b));
        LoadIdentityImage(world, source, a);
        var a2 = slots.LifetimeOf(a);
        Assert.NotEqual(a1, a2);

        world.EndFrame();
        var second = world.Epoch;
        LoadIdentityImage(world, source, b);
        var b2 = slots.LifetimeOf(b);
        Assert.True(world.Rewind(second));
        Assert.Equal(301, world.Read(a, 0));
        Assert.Equal(202, world.Read(b, 0));
        Assert.Equal(a2, slots.LifetimeOf(a));
        Assert.NotEqual(b2, slots.LifetimeOf(b));
        var b3 = slots.LifetimeOf(b);
        Assert.True(world.Rewind(first));
        Assert.Equal(101, world.Read(a, 0));
        Assert.NotEqual(a2, slots.LifetimeOf(a));
        Assert.Equal(b3, slots.LifetimeOf(b));

        LoadIdentityImage(world, source, a);
        var a4 = slots.LifetimeOf(a);
        Assert.True(world.Rewind(first));
        Assert.NotEqual(a4, slots.LifetimeOf(a));
        var unchanged = slots.LifetimeOf(a);
        byte bad = 0;
        Assert.NotEqual(ChunkImageFault.None, world.LoadChunk(Slot.Chunk(a), &bad, 1));
        Assert.True(world.Rewind(first));
        Assert.Equal(unchanged, slots.LifetimeOf(a));

        LoadIdentityImage(world, source, a);
        var expired = slots.LifetimeOf(a);
        for (var step = 0; step < 6; step++)
            world.EndFrame();
        Assert.False(world.Rewind(first));
        Assert.Equal(expired, slots.LifetimeOf(a));
        var latest = world.Epoch;
        Assert.True(world.Rewind(latest));
        Assert.Equal(expired, slots.LifetimeOf(a));

        LoadIdentityImage(world, source, b);
        var b4 = slots.LifetimeOf(b);
        Assert.True(world.Rewind(latest));
        Assert.NotEqual(b4, slots.LifetimeOf(b));
        Assert.Equal(expired, slots.LifetimeOf(a));
    }

    [Theory]
    [InlineData(StoragePolicy.Shared)]
    [InlineData(StoragePolicy.Dense)]
    public void ImportIdentitySurvivesAnObserverTurnoverUntilRewind(StoragePolicy policy)
    {
        using var world = IdentityWorld(policy);
        using var source = IdentityWorld(policy);
        var slot = world.Acquire(0);
        Assert.Equal(slot, source.Acquire(0));
        world.EndFrame();
        using (world.TrackSlots())
            LoadIdentityImage(world, source, slot);

        using var slots = world.TrackSlots();
        var imported = slots.LifetimeOf(slot);
        Assert.True(world.Rewind(world.Epoch));
        Assert.NotEqual(imported, slots.LifetimeOf(slot));
        world.EndFrame();
        var epoch = world.Epoch;
        var surviving = slots.LifetimeOf(slot);
        Assert.True(world.Release(slot));
        Assert.True(world.Rewind(epoch));
        Assert.Equal(surviving, slots.LifetimeOf(slot));
    }

    static World IdentityWorld(StoragePolicy policy)
    {
        var world = World.Create(new[] { LaneClass.Intrinsic }, 0, 128, policy, 4, 1);
        Assert.Equal(0, world.AddTemplate(new uint[] { 0 }));
        Assert.Equal(1, world.AddTemplate(new uint[] { 0 }));
        return world;
    }

    static void LoadIdentityImage(World world, World source, int slot)
    {
        var bytes = new byte[ChunkImage.MaxBytes(world.Layout)];
        fixed (byte* ptr = bytes)
        {
            var chunk = Slot.Chunk(slot);
            var length = source.SaveChunk(chunk, ptr, bytes.Length);
            Assert.True(length > 0);
            Assert.Equal(ChunkImageFault.None, world.LoadChunk(chunk, ptr, length));
        }
    }

    static int FirstSlot(World world)
    {
        var unassigned = -1;
        for (var chunk = 0; chunk < world.ChunkCapacity; chunk++)
        {
            if (chunk >= world.ChunkCount || world.TemplateOf(chunk) < 0)
            {
                if (unassigned < 0)
                {
                    unassigned = Slot.Of(chunk, 0);
                }
                continue;
            }

            for (var row = 0; row < Slot.Rows; row++)
            {
                var slot = Slot.Of(chunk, row);
                var state = world.StateOf(slot);
                if (state != SlotState.Live &&
                    (state != SlotState.Dying || world.DeathEpochOf(slot) + (uint)world.RingEpochs <= world.Epoch))
                {
                    return slot;
                }
            }
        }
        return unassigned;
    }

    static byte[] FutureImage(StoragePolicy policy, int ring, uint death, bool distinct)
    {
        using var source = New(policy, ring);
        Fill(source, 0, Slot.Rows);
        AdvanceTo(source, death);
        Need(source.Write(0, 0, 532) && source.Release(0), "first source row is authored and released");
        if (distinct)
        {
            source.EndFrame();
            Need(source.Write(1, 0, 947) && source.Release(1), "second source row dies at a distinct epoch");
        }
        return Save(source);
    }

    static void Import(World world, byte[] image, uint death, bool distinct)
    {
        LoadImage(world, 0, image);
        Need(world.StateOf(0) == SlotState.Dying && world.DeathEpochOf(0) == death, "exact imported death epoch");
        if (distinct)
            Need(world.StateOf(1) == SlotState.Dying && world.DeathEpochOf(1) == death + 1, "second imported death epoch");
        Need(Save(world).AsSpan().SequenceEqual(image), "canonical imported bytes round-trip exactly");
        Need(world.Available(0) == 0, "imported row cannot be reused while held");
    }

    static void LoadImage(World world, int chunk, byte[] image)
    {
        fixed (byte* bytes = image)
            Need(world.LoadChunk(chunk, bytes, image.Length) == ChunkImageFault.None, "canonical image is accepted");
    }

    static byte[] Save(World world)
    {
        var image = new byte[ChunkImage.MaxBytes(world.Layout)];
        int length;
        fixed (byte* bytes = image)
            length = world.SaveChunk(0, bytes, image.Length);
        Need(length > ChunkImage.HeaderBytes, "source produced a canonical chunk image");
        return image.AsSpan(0, length).ToArray();
    }

    static void Fill(World world, int start, int count)
    {
        for (int offset = 0; offset < count; offset++)
            Need(world.Acquire(0) == start + offset, $"fill expected slot {start + offset}");
    }

    static void HoldUntil(World world, uint due, int chunk)
    {
        while (world.Epoch < due)
        {
            Need(world.Available(chunk) == 0, $"row remains held at epoch {world.Epoch}");
            world.EndFrame();
        }
        Need(world.Epoch == due, "exact expiry epoch reached");
    }

    static void AdvanceTo(World world, uint epoch)
    {
        while (world.Epoch < epoch)
            world.EndFrame();
        Need(world.Epoch == epoch, "fixture reaches the exact epoch");
    }

    static void TakeExpired(World world, int expected)
    {
        var actual = world.Acquire(0);
        Assert.Equal(expected, actual);
        Need(world.StateOf(actual) == SlotState.Live && world.Read(actual, 0) == DefaultStat, "expired row reused and reinitialized");
    }

    static void Need(bool success, string assertion)
    {
        Assert.True(success, assertion);
    }
}
