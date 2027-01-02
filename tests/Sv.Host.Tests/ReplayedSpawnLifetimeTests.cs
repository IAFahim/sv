using ReferenceKernels = Sv.Kernels.Reference.HostKernels;

namespace Sv.Host.Tests;

public sealed unsafe class ReplayedSpawnLifetimeTests
{
    static FrameLoop<ReferenceKernels> Open(int ring = 8, int framesPerEpoch = 2) =>
        new FrameLoop<ReferenceKernels>(HostPack.From(Packs.Reference), new HostOptions
        {
            Workers = 1, Parts = 1, EntityCapacity = 256, RingEpochs = ring, FramesPerEpoch = framesPerEpoch,
        });

    static int Player => Packs.Template(Packs.Reference, "player");

    static void Late(FrameLoop<ReferenceKernels> host, long frame, int target)
    {
        var channel = (byte)Packs.Id(Packs.Reference, ValueClass.Channel, "GiveCharges");
        var record = new LoggedRecord(EffectKey.Pack(target, EffectKey.NoSource, 0, channel, Origin.Direct, 0), 1, 1);
        Assert.Equal(frame, host.Late(frame, &record, 1));
        Assert.True(host.Resolve());
        Assert.Equal(0L, host.ReplayFaults);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void ALateInputFromBeforeTheSpawnKeepsTheUnitsIdentity(int framesPerEpoch)
    {
        for (var lateFrame = 4L; lateFrame < 14L; lateFrame++)
        {
            using var host = Open(ring: 16, framesPerEpoch);
            using var watch = host.World.TrackSlots();
            var other = host.Spawn(Player);
            for (var frame = 0; frame < 10; frame++)
            {
                host.Step();
            }

            var unit = host.Spawn(Player);
            var bound = watch.LifetimeOf(unit);
            var neighbor = watch.LifetimeOf(other);
            Assert.NotEqual(0ul, bound);
            for (var frame = 0; frame < 4; frame++)
            {
                host.Step();
            }

            Late(host, lateFrame, other);
            Assert.Equal(bound, watch.LifetimeOf(unit));
            Assert.Equal(neighbor, watch.LifetimeOf(other));
            Late(host, lateFrame, other);
            Assert.Equal(bound, watch.LifetimeOf(unit));
        }
    }

    [Fact]
    public void AUnitSpawnedAgainAfterTheGamesOwnRewindIsANewOccupant()
    {
        using var host = Open();
        using var watch = host.World.TrackSlots();
        var survivor = host.Spawn(Player);
        host.Step();
        host.Step();
        var epoch = host.World.Epoch;
        var unit = host.Spawn(Player);
        var bound = watch.LifetimeOf(unit);
        var surviving = watch.LifetimeOf(survivor);
        host.Step();
        Assert.True(host.Rewind(epoch));
        Assert.Equal(0ul, watch.LifetimeOf(unit));
        Assert.Equal(unit, host.Spawn(Player));
        Assert.NotEqual(bound, watch.LifetimeOf(unit));
        Assert.Equal(surviving, watch.LifetimeOf(survivor));
    }

    [Fact]
    public void RandomSessionsKeepOneLifetimePerUnitAndNeverShareIt()
    {
        for (var seed = 0; seed < 60; seed++)
        {
            var random = new Random(61_000 + seed);
            using var host = Open(ring: random.Next(2, 6), framesPerEpoch: random.Next(1, 4));
            using var watch = host.World.TrackSlots();
            var held = (long)host.World.RingEpochs * host.World.FramesPerEpoch;
            var anchor = host.Spawn(Player);
            var units = new Dictionary<int, ulong> { [anchor] = watch.LifetimeOf(anchor) };
            var used = new HashSet<(int, ulong)> { (anchor, units[anchor]) };
            for (var frame = 0L; frame < 12L * held; frame++)
            {
                for (var count = random.Next(4); count > 0; count--)
                {
                    var unit = host.Spawn(Player);
                    units.Add(unit, watch.LifetimeOf(unit));
                    Assert.True(used.Add((unit, units[unit])), $"seed {seed}: slot {unit} got the lifetime of an earlier unit at frame {frame}");
                }

                foreach (var unit in units.Keys.Where(unit => unit != anchor && random.Next(8) == 0).ToList())
                {
                    Assert.True(host.Kill(unit));
                    units.Remove(unit);
                }

                host.Step();
                if (random.Next(3) == 0)
                {
                    var oldest = host.World.Journal.BeginOf(host.World.OldestEpoch);
                    Late(host, oldest + random.NextInt64(host.Frame - oldest), anchor);
                }

                foreach (var (unit, lifetime) in units)
                {
                    Assert.True(lifetime == watch.LifetimeOf(unit), $"seed {seed}: unit {unit} changed its lifetime at frame {frame}");
                }
            }
        }
    }
}
