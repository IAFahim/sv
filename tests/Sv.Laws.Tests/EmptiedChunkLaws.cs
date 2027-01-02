namespace Sv.Laws.Tests;

public sealed unsafe class EmptiedChunkLaws
{
    public static IEnumerable<object[]> Shapes() =>
        from policy in new[] { StoragePolicy.Shared, StoragePolicy.Dense }
        from ring in new[] { 2, 5 }
        from framesPerEpoch in new[] { 1, 2 }
        select new object[] { policy, ring, framesPerEpoch };

    static World Create(StoragePolicy policy, int chunks, int ring, int framesPerEpoch) =>
        TestWorlds.Create(policy, chunks * Slot.Rows, ring, framesPerEpoch);

    static int[] Fill(World world, int template, int count)
    {
        var slots = new int[count];
        for (var at = 0; at < count; at++)
        {
            slots[at] = world.Acquire(template);
        }

        return slots;
    }

    static void EndEpoch(World world)
    {
        for (var frame = 0; frame < world.FramesPerEpoch; frame++)
        {
            world.EndFrame();
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AnEmptiedChunkGoesToAnotherTemplateOnceItsLastDeathLeavesTheRing(StoragePolicy policy, int ring, int framesPerEpoch)
    {
        using var world = Create(policy, 3, ring, framesPerEpoch);
        var heroes = Fill(world, 0, 3 * Slot.Rows);
        Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
        foreach (var slot in heroes)
        {
            Assert.True(world.Write(slot, 1, slot + 5));
            Assert.True(world.WriteLevel(slot, EventId.Of(TestWorlds.EventLane, 1), (slot & 1) == 0));
        }

        EndEpoch(world);
        foreach (var slot in heroes.Where(slot => Slot.Chunk(slot) != 0))
        {
            Assert.True(world.Release(slot));
        }

        for (var epoch = 1; epoch < ring; epoch++)
        {
            EndEpoch(world);
            Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
            Assert.Equal(SlotState.Dying, world.StateOf(Slot.Of(1, 0)));
        }

        EndEpoch(world);
        var crates = Fill(world, 1, 2 * Slot.Rows);
        Assert.Equal(heroes.Where(slot => Slot.Chunk(slot) != 0), crates);
        Assert.Equal(1, world.TemplateOf(1));
        Assert.Equal(1, world.TemplateOf(2));
        Assert.Equal(0, world.TemplateOf(0));
        Assert.Throws<InvalidOperationException>(() => world.Acquire(0));
        Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
        foreach (var slot in crates)
        {
            Assert.Equal(SlotState.Live, world.StateOf(slot));
            foreach (var lane in TestWorlds.NumberLanes)
            {
                Assert.Equal((int)TestWorlds.CrateDefaults[lane], world.Read(slot, lane));
            }

            for (var level = 0; level < 32; level++)
            {
                Assert.False(world.Level(slot, EventId.Of(TestWorlds.EventLane, level)));
            }
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void OneLiveRowKeepsTheChunkWithItsTemplate(StoragePolicy policy, int ring, int framesPerEpoch)
    {
        using var world = Create(policy, 2, ring, framesPerEpoch);
        var heroes = Fill(world, 0, 2 * Slot.Rows);
        foreach (var slot in heroes.Where(slot => slot != 7 && slot != Slot.Of(1, 9)))
        {
            Assert.True(world.Release(slot));
        }

        for (var epoch = 0; epoch <= ring; epoch++)
        {
            EndEpoch(world);
        }

        Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
        Assert.Equal(0, world.Acquire(0));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void UnusedChunksAreTakenBeforeAnEmptiedOne(StoragePolicy policy, int ring, int framesPerEpoch)
    {
        using var world = Create(policy, 3, ring, framesPerEpoch);
        foreach (var slot in Fill(world, 0, Slot.Rows))
        {
            Assert.True(world.Release(slot));
        }

        for (var epoch = 0; epoch <= ring; epoch++)
        {
            EndEpoch(world);
        }

        Assert.Equal(Slot.Of(1, 0), world.Acquire(1));
        Fill(world, 1, Slot.Rows - 1);
        Assert.Equal(Slot.Of(2, 0), world.Acquire(1));
        Fill(world, 1, Slot.Rows - 1);
        Assert.Equal(Slot.Of(0, 0), world.Acquire(1));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void RandomWavesMatchAModelAndReplayToTheSameSlotsAndDigests(StoragePolicy policy, int ring, int framesPerEpoch)
    {
        for (var seed = 0; seed < 12; seed++)
        {
            Waves(policy, ring, framesPerEpoch, seed);
        }
    }

    readonly record struct Step(int Template, int Slot, bool Release, int Value);

    static void Waves(StoragePolicy policy, int ring, int framesPerEpoch, int seed)
    {
        const int chunks = 5;
        var random = new Random(4_200 + seed);
        using var world = Create(policy, chunks, ring, framesPerEpoch);
        var model = new Model(chunks, ring);
        var epochs = new List<(ulong Digest, ulong[] Chunks, Model Model, List<Step> Steps)>();
        var first = world.Epoch;
        for (var epoch = 0; epoch < 14 * ring; epoch++)
        {
            if (epoch > ring && random.Next(4) == 0)
            {
                var back = random.Next(1, ring);
                var target = world.Epoch - (uint)back;
                if (target >= world.OldestEpoch)
                {
                    var at = (int)(target - first);
                    Assert.True(world.Rewind(target));
                    Assert.Equal(epochs[at].Digest, world.Digest());
                    model = epochs[at].Model.Copy();
                    for (; at < epochs.Count; at++)
                    {
                        Assert.Equal(epochs[at].Digest, world.Digest());
                        Assert.Equal(epochs[at].Chunks, Chunks(world));
                        Play(world, model, epochs[at].Steps);
                        EndEpoch(world);
                        model.Epoch++;
                    }
                }
            }

            var steps = new List<Step>();
            var wave = random.Next(2);
            var before = (world.Digest(), Chunks(world), model.Copy(), steps);
            epochs.Add(before);
            for (var count = random.Next(3) == 0 ? random.Next(3 * Slot.Rows) : random.Next(8); count > 0; count--)
            {
                steps.Add(new Step(random.Next(6) == 0 ? 1 - wave : wave, -1, false, random.Next(1, 100)));
            }

            var chance = random.Next(4);
            foreach (var slot in model.Live().Where(_ => random.Next(4) < chance))
            {
                steps.Add(new Step(-1, slot, true, 0));
            }

            Play(world, model, steps);
            Assert.Equal(model.Live(), TestWorlds.LiveSlots(world));
            EndEpoch(world);
            model.Epoch++;
        }
    }

    static ulong[] Chunks(World world) => Enumerable.Range(0, world.ChunkCapacity).Select(world.DigestOfChunk).ToArray();

    static void Play(World world, Model model, List<Step> steps)
    {
        foreach (var step in steps)
        {
            if (step.Release)
            {
                model.Release(step.Slot);
                Assert.True(world.Release(step.Slot));
                continue;
            }

            var expected = model.Acquire(step.Template);
            if (expected < 0)
            {
                Assert.Throws<InvalidOperationException>(() => world.Acquire(step.Template));
                continue;
            }

            Assert.Equal(expected, world.Acquire(step.Template));
            Assert.Equal(step.Template, world.TemplateOf(Slot.Chunk(expected)));
            Assert.True(world.Write(expected, 1, step.Value));
        }
    }

    sealed class Model
    {
        readonly int[] templates;
        readonly int ring;
        readonly Dictionary<int, uint> deaths = new();
        readonly SortedSet<int> live = new();

        public uint Epoch = 1;

        public Model(int chunks, int ring)
        {
            templates = Enumerable.Repeat(-1, chunks).ToArray();
            this.ring = ring;
        }

        Model(Model from)
        {
            templates = (int[])from.templates.Clone();
            ring = from.ring;
            deaths = new(from.deaths);
            live = new(from.live);
            Epoch = from.Epoch;
        }

        public Model Copy() => new(this);

        public List<int> Live() => live.ToList();

        bool Free(int slot) =>
            slot != Slot.Of(Slot.MaxChunks - 1, Slot.Rows - 1) && !live.Contains(slot) && !(deaths.TryGetValue(slot, out var death) && death + (uint)ring > Epoch);

        IEnumerable<int> Rows(int chunk) => Enumerable.Range(chunk * Slot.Rows, Slot.Rows);

        public int Acquire(int template)
        {
            var slot = Enumerable.Range(0, templates.Length).Where(chunk => templates[chunk] == template).SelectMany(Rows).Where(Free).DefaultIfEmpty(-1).First();
            if (slot < 0)
            {
                var chunk = Array.IndexOf(templates, -1);
                chunk = chunk >= 0 ? chunk : Array.FindIndex(Enumerable.Range(0, templates.Length).ToArray(), at => Rows(at).All(Free));
                if (chunk < 0)
                {
                    return -1;
                }

                templates[chunk] = template;
                slot = chunk * Slot.Rows;
            }

            live.Add(slot);
            return slot;
        }

        public void Release(int slot)
        {
            live.Remove(slot);
            deaths[slot] = Epoch;
        }
    }

    [Theory]
    [InlineData(StoragePolicy.Shared)]
    [InlineData(StoragePolicy.Dense)]
    public void AnImportedEmptyChunkCanBeTakenInTheSameEpochAndARewindGivesItBack(StoragePolicy policy)
    {
        using var ended = Create(policy, 1, 4, 1);
        ended.Release(ended.Acquire(0));
        var image = new byte[ChunkImage.MaxBytes(ended.Layout)];
        fixed (byte* bytes = image)
        {
            using var world = Create(policy, 2, 4, 1);
            for (var epoch = 0; epoch < 9; epoch++)
            {
                world.EndFrame();
            }

            Fill(world, 0, 2 * Slot.Rows);
            world.EndFrame();
            var held = world.Epoch;
            var digest = world.Digest();
            Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
            var length = ended.SaveChunk(0, bytes, image.Length);
            Assert.Equal(ChunkImageFault.None, world.LoadChunk(1, bytes, length));
            Assert.Equal(Slot.Of(1, 0), world.Acquire(1));
            Assert.Equal(1, world.TemplateOf(1));
            Assert.True(world.Rewind(held));
            Assert.Equal(digest, world.Digest());
            Assert.Equal(0, world.TemplateOf(1));
            Assert.Throws<InvalidOperationException>(() => world.Acquire(1));
        }
    }
}
