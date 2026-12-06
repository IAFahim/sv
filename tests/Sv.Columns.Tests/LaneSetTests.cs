namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed class LaneSetTests
{
    static CompiledPack CompilePack() => PackJson.Read("""
        {
          "lanes": [{ "name": "Health", "default": 100 }, { "name": "ImmuneMask" }],
          "channels": ["Hit"],
          "templates": [{ "name": "unit" }],
          "rules": [
            { "denyByMask": { "lane": "ImmuneMask", "byKind": false } },
            { "flow": { "lane": "Health", "subtract": ["Hit"] } }
          ]
        }
        """).Compile();

    [Fact]
    public void SortedLaneSetsJournalEveryAcceptedEditAndCountEveryRefusal()
    {
        using var pack = CompilePack();
        using var world = new ColumnWorld(pack, 64, history: 2);
        var first = world.Spawn(0);
        var second = world.Spawn(0);
        var dead = world.Spawn(0);
        world.Despawn(dead);
        world.Step();

        var health = pack.Lane("Health");
        var immune = pack.Lane("ImmuneMask");
        var reserved = world.View.Lanes - 2;
        var sets = new ColumnLaneSet[]
        {
            new(second, health, -8),
            new(first, immune, 1),
            new(first, health, int.MaxValue),
            new(dead, health, 9),
            new(first, health, 0),
            new(first, health, int.MinValue),
            new(first, health, 0),
            new(first, immune, 0),
            new(first, reserved, 1),
            new(first, reserved + 1, 1),
            new(first, reserved + 2, 1),
            new(first, -1, 1),
            new(-1, health, 1),
            new(world.Capacity, health, 1),
            new(-1, -1, 1),
            new(dead, health, 9),
        };

        Array.Sort(sets);
        Assert.Equal(9L, world.ApplySortedLaneSets(sets));
        Assert.Equal(int.MaxValue, world.Get(first, health));
        Assert.Equal(1, world.Get(first, immune));
        Assert.Equal(0, world.Get(first, reserved));
        Assert.Equal(0, world.Get(first, reserved + 1));

        world.Step();
        Assert.Equal(
            new[]
            {
                (first, health, int.MinValue), (first, health, 0), (first, health, 0), (first, health, int.MaxValue),
                (first, immune, 0), (first, immune, 1), (second, health, -8),
            },
            LoggedSets(world.Inputs(1)));
    }

    [Theory]
    [InlineData(FrameKernel.Rows)]
    [InlineData(FrameKernel.Scalar)]
    public unsafe void UnityLaneSetOrderMatchesThePlainWorldThroughReplay(FrameKernel kernel)
    {
        using var pack = CompilePack();
        using var previous = new ColumnWorld(pack, 128, history: 4);
        using var fused = new ColumnWorld(pack, 128, writerCount: 2, resolveParts: 3, history: 4);
        for (var i = 0; i <= ColumnWorld.Rows; i++)
        {
            Assert.Equal(previous.Spawn(0), fused.Spawn(0));
        }

        const int first = 0;
        const int dead = 1;
        const int secondChunk = ColumnWorld.Rows;
        previous.Despawn(dead);
        fused.Despawn(dead);
        previous.Step();
        fused.StepFused(kernel);

        var health = pack.Lane("Health");
        var immune = pack.Lane("ImmuneMask");
        var hit = pack.Channel("Hit");
        for (var frame = 1; frame <= 3; frame++)
        {
            var sets = new ColumnLaneSet[]
            {
                new(secondChunk, health, 40 + frame),
                new(first, immune, 1),
                new(first, health, 70 + frame),
                new(dead, health, 100),
                new(first, immune, 0),
                new(secondChunk, immune, 0),
                new(first, health, 60),
                new(first, fused.View.Lanes - 1, 5),
            };

            Assert.Equal(2L, ApplyAsUnityDid(previous, sets));
            Array.Reverse(sets);
            Array.Sort(sets);
            fixed (ColumnLaneSet* sorted = sets)
            {
                Assert.Equal(2L, fused.ApplySortedLaneSets(new ReadOnlySpan<ColumnLaneSet>(sorted, sets.Length)));
            }

            previous.Writer(0).Send(first, hit, 5);
            previous.Writer(0).Send(secondChunk, hit, 5);
            fused.Writer(0).Send(first, hit, 5);
            fused.Writer(1).Send(secondChunk, hit, 5);
            previous.Step();
            fused.StepFused(kernel);

            Assert.Equal(70 + frame, fused.Get(first, health));
            Assert.Equal(35 + frame, fused.Get(secondChunk, health));
            Assert.Equal(LoggedSets(previous.Inputs(frame)), LoggedSets(fused.Inputs(frame)));
            Assert.Equal(previous.Digest(), fused.Digest());
        }

        var digest = fused.Digest();
        var late = Record.Pack(secondChunk, hit, 0, 0, 7);
        previous.Inputs(3).AddRecord(late);
        fused.Inputs(3).AddRecord(late);
        previous.Resimulate();
        fused.ResimulateFused(kernel);

        Assert.Equal(31, fused.Get(secondChunk, health));
        Assert.NotEqual(digest, fused.Digest());
        Assert.Equal(previous.Digest(), fused.Digest());
        Assert.Equal(LoggedSets(previous.Inputs(3)), LoggedSets(fused.Inputs(3)));
    }

    [Fact]
    public void ApplyingSortedLaneSetsAllocatesNoManagedBytesAfterWarmup()
    {
        using var pack = CompilePack();
        using var world = new ColumnWorld(pack, 64, history: 2);
        var slot = world.Spawn(0);
        var sets = new ColumnLaneSet[] { new(slot, pack.Lane("Health"), 80), new(-1, 0, 0) };
        Array.Sort(sets);
        for (var frame = 0; frame < 16; frame++)
        {
            world.ApplySortedLaneSets(sets);
            world.Step();
        }

        var refused = 0L;
        var bytes = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 64; frame++)
        {
            refused += world.ApplySortedLaneSets(sets);
            world.Step();
        }

        var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
        Assert.Equal(0L, allocated);
        Assert.Equal(64L, refused);
    }

    static (int Slot, int Lane, int Value)[] LoggedSets(FrameInputs inputs) =>
        Enumerable.Range(0, inputs.ActionCount).Select(inputs.Action)
            .Where(action => action.Kind == ColumnActionKind.Set)
            .Select(action => (action.Slot, action.Lane, action.Value)).ToArray();

    static long ApplyAsUnityDid(ColumnWorld world, ColumnLaneSet[] sets)
    {
        var view = world.View;
        var refused = 0L;
        foreach (var set in sets.OrderBy(set => set.Slot).ThenBy(set => set.Lane).ThenBy(set => set.Value))
        {
            if (!view.IsAlive(set.Slot) || (uint)set.Lane >= (uint)(view.Lanes - 2))
            {
                refused++;
                continue;
            }

            world.Set(set.Slot, set.Lane, set.Value);
        }

        return refused;
    }
}
