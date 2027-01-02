using ReferenceKernels = Sv.Kernels.Reference.HostKernels;

namespace Sv.Host.Tests;

public sealed unsafe class EmptiedChunkHostTests
{
    static readonly string[] Kinds = { "player", "sniper", "rifleman", "hand", "shield", "worked_example_player" };

    [Fact]
    public void WavesOfDifferentUnitsKeepSpawningInAWorldWithRoomForTwoOfThem()
    {
        var plan = Packs.Reference;
        using var host = new FrameLoop<ReferenceKernels>(HostPack.From(plan), new HostOptions { Workers = 1, Parts = 1, EntityCapacity = 1024 });
        for (var wave = 0; wave < 12; wave++)
        {
            var template = Packs.Template(plan, Kinds[wave % Kinds.Length]);
            var units = Enumerable.Range(0, 300).Select(_ => host.Spawn(template)).ToArray();
            host.Step();
            Assert.All(units, unit => Assert.Equal(template, host.World.TemplateOf(Slot.Chunk(unit))));
            foreach (var unit in units)
            {
                Assert.True(host.Kill(unit));
            }

            for (var frame = 0; frame < host.World.RingEpochs * host.World.FramesPerEpoch; frame++)
            {
                host.Step();
            }
        }
    }

    public static IEnumerable<object[]> Shapes() =>
        from policy in new[] { StoragePolicy.Shared, StoragePolicy.Dense }
        from shape in new[] { (Ring: 4, Frames: 1, Workers: 1), (Ring: 6, Frames: 2, Workers: 1), (Ring: 5, Frames: 1, Workers: 3) }
        select new object[] { policy, shape.Ring, shape.Frames, shape.Workers };

    [Theory]
    [MemberData(nameof(Shapes))]
    public void LateInputsAcrossARecycledChunkGiveTheStraightRun(StoragePolicy policy, int ring, int framesPerEpoch, int workers)
    {
        var recycled = 0;
        for (var seed = 0; seed < 25; seed++)
        {
            recycled += Session(policy, ring, framesPerEpoch, workers, seed);
        }

        Assert.True(recycled > 100, $"only {recycled} chunks changed their template");
    }

    static int Session(StoragePolicy policy, int ring, int framesPerEpoch, int workers, int seed)
    {
        const int capacity = 5 * 64;
        var random = new Random(91_000 + seed);
        var plan = Packs.Reference;
        var pack = HostPack.From(plan);
        HostOptions Options(int threads) => new HostOptions
        {
            Workers = threads, Parts = threads == 1 ? 1 : 7, EntityCapacity = capacity, Policy = policy, RingEpochs = ring, FramesPerEpoch = framesPerEpoch, RawCapacity = 256,
        };
        using var straight = new FrameLoop<ReferenceKernels>(pack, Options(1));
        using var late = new FrameLoop<ReferenceKernels>(pack, Options(workers));
        var channels = plan.Schema.Channels.Select(channel => channel.Id).ToArray();
        var stat = plan.Schema.Stats[0].Id;
        var live = new List<int>();
        var owed = new List<(long Frame, LoggedRecord Record)>();
        var templates = new int[capacity / 64];
        Array.Fill(templates, -1);
        var recycled = 0;
        var frames = 30L * ring * framesPerEpoch;
        for (var frame = 0L; frame < frames; frame++)
        {
            if (random.Next(2 * framesPerEpoch) == 0)
            {
                foreach (var unit in live.Where(_ => random.Next(10) != 0).ToList())
                {
                    Assert.True(straight.Kill(unit));
                    Assert.True(late.Kill(unit));
                    live.Remove(unit);
                }
            }

            var template = Packs.Template(plan, Kinds[random.Next(Kinds.Length)]);
            for (var count = random.Next(3) == 0 ? random.Next(90) : 0; count > 0; count--)
            {
                var unit = Spawn(straight, template);
                Assert.Equal(unit, Spawn(late, template));
                if (unit < 0)
                {
                    break;
                }

                live.Add(unit);
                var chunk = Slot.Chunk(unit);
                recycled += templates[chunk] >= 0 && templates[chunk] != template ? 1 : 0;
                templates[chunk] = template;
            }

            for (var count = live.Count == 0 ? 0 : random.Next(12); count > 0; count--)
            {
                var target = live[random.Next(live.Count)];
                var source = random.Next(3) == 0 ? EffectKey.NoSource : live[random.Next(live.Count)];
                var channel = channels[random.Next(channels.Length)];
                var amount = random.Next(1, 30);
                straight.Send(target, source, 0, channel, amount);
                if (random.Next(4) == 0)
                {
                    owed.Add((frame, new LoggedRecord(EffectKey.Pack(target, source, 0, (byte)channel, Origin.Direct, 0), amount, 1)));
                }
                else
                {
                    late.Send(target, source, 0, channel, amount);
                }
            }

            if (live.Count > 0 && random.Next(3) == 0)
            {
                var op = StatOp.Add(live[random.Next(live.Count)], stat, ShapeKind.Added, random.Next(1, 50), 9, random.Next(2) == 0 ? long.MaxValue : frame + random.Next(1, 9), StatLayer.Core);
                straight.Modify(op);
                late.Modify(op);
            }

            straight.Step();
            late.Step();
            if (owed.Count > 0 && (random.Next(3) == 0 || frame - owed[0].Frame >= (ring - 2) * framesPerEpoch || frame == frames - 1L))
            {
                foreach (var (at, input) in owed)
                {
                    var record = input;
                    Assert.Equal(at, late.Late(at, &record, 1));
                }

                Assert.True(late.Resolve());
                owed.Clear();
                Assert.Equal(0L, late.ReplayFaults);
                Assert.True(straight.Digest() == late.Digest(), $"seed {seed}: the run with late inputs differs after frame {frame}");
            }
        }

        Assert.Equal(straight.World.Digest(), late.World.Digest());
        return recycled;
    }

    static int Spawn(FrameLoop<ReferenceKernels> host, int template)
    {
        try
        {
            return host.Spawn(template);
        }
        catch (InvalidOperationException full) when (full.Message == "sv: the world is full")
        {
            return -1;
        }
    }
}
