using ReferenceKernels = Sv.Kernels.Reference.HostKernels;

namespace Sv.Host.Tests;

public sealed unsafe class LateAfterRewindTests
{
    const int Ring = 4;
    const long Played = 20;

    static FrameLoop<ReferenceKernels> Open(int framesPerEpoch, LatePolicy late) =>
        new FrameLoop<ReferenceKernels>(HostPack.From(Packs.Reference), new HostOptions
        {
            Workers = 1, Parts = 1, EntityCapacity = 64, RingEpochs = Ring, FramesPerEpoch = framesPerEpoch, Late = late,
        });

    static void Play(FrameLoop<ReferenceKernels> host, int player, int channel, long to, long extraFrame = -1, int extra = 0)
    {
        while (host.Frame < to)
        {
            host.Send(player, EffectKey.NoSource, 0, channel, 1);
            if (host.Frame == extraFrame)
            {
                host.Send(player, EffectKey.NoSource, 0, channel, extra);
            }

            host.Step();
        }
    }

    public static IEnumerable<object[]> Rewinds() =>
        from framesPerEpoch in new[] { 1, 2, 3 }
        from back in new[] { 0u, 1u, 2u, 3u }
        from late in new[] { LatePolicy.Clamp, LatePolicy.Reject }
        select new object[] { framesPerEpoch, back, late };

    [Theory]
    [MemberData(nameof(Rewinds))]
    public void AnInputOlderThanTheRingIsClampedOrRejectedRightAfterARewind(int framesPerEpoch, uint back, LatePolicy late)
    {
        var plan = Packs.Reference;
        var channel = Packs.Id(plan, ValueClass.Channel, "GiveCharges");
        var played = Played * framesPerEpoch;
        for (var veryOld = 0L; veryOld < played; veryOld++)
        {
            using var host = Open(framesPerEpoch, late);
            var player = host.Spawn(Packs.Template(plan, "player"));
            Play(host, player, channel, played);
            var oldest = host.World.OldestEpoch;
            var oldestFrame = host.World.Journal.BeginOf(oldest);
            Assert.True(host.Rewind(host.World.Epoch - back));
            Assert.Equal(oldest, host.World.OldestEpoch);
            Assert.Equal(oldestFrame, host.World.Journal.BeginOf(host.World.OldestEpoch));
            var record = new LoggedRecord(EffectKey.Pack(player, EffectKey.NoSource, 0, (byte)channel, Origin.Direct, 0), 1000, 1);
            var rewound = host.Frame;
            var expected = veryOld >= rewound || (veryOld < oldestFrame && late == LatePolicy.Reject) ? -1L : Math.Max(veryOld, oldestFrame);
            expected = expected >= rewound ? -1L : expected;
            Assert.Equal(expected, host.Late(veryOld, &record, 1));
            Assert.Equal(expected >= 0L, host.Resolve());
            Assert.Equal(rewound, host.Frame);
            for (var frame = oldestFrame; frame < rewound; frame++)
            {
                Assert.Equal(frame == expected ? 2 : 1, host.Log.RecordCount(frame));
            }

            Play(host, player, channel, played);
            using var straight = Open(framesPerEpoch, late);
            Assert.Equal(player, straight.Spawn(Packs.Template(plan, "player")));
            Play(straight, player, channel, played, expected, 1000);
            Assert.True(straight.Digest() == host.Digest(), $"input for frame {veryOld} landed at {expected}: digest differs from a run that had it on time");
            Assert.Equal(0L, host.ReplayFaults);
        }
    }

    [Fact]
    public void AVeryOldInputLeavesTheNewerFrameOfItsLogSlotAlone()
    {
        var plan = Packs.Reference;
        var channel = Packs.Id(plan, ValueClass.Channel, "GiveCharges");
        using var host = Open(1, LatePolicy.Clamp);
        using var straight = Open(1, LatePolicy.Clamp);
        var player = host.Spawn(Packs.Template(plan, "player"));
        Assert.Equal(player, straight.Spawn(Packs.Template(plan, "player")));
        Play(host, player, channel, Played);
        Play(straight, player, channel, Played);
        Assert.True(host.Rewind(host.World.Epoch - 1u));
        var nothing = new LoggedRecord(EffectKey.Pack(player, EffectKey.NoSource, 0, (byte)channel, Origin.Direct, 0), 0, 1);
        for (var veryOld = 0L; veryOld < host.Frame - Ring; veryOld++)
        {
            host.Late(veryOld, &nothing, 1);
        }

        host.Resolve();
        Play(host, player, channel, Played);
        Assert.Equal(straight.Digest(), host.Digest());
    }
}
