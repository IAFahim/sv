using ReferenceKernels = Sv.Kernels.Reference.HostKernels;

namespace Sv.Host.Tests;

public sealed unsafe class LateReplayCapacityTests
{
    [Theory]
    [InlineData(ArenaPolicy.Grow)]
    [InlineData(ArenaPolicy.HardCap)]
    public void ReplayMatchesOnTimeInputWhenTheLateFrameCrossesOneRawSegment(ArenaPolicy policy)
    {
        var plan = Packs.Reference;
        var pack = HostPack.From(plan);
        var options = new HostOptions { Workers = 1, Parts = 1, EntityCapacity = 64,
            RawCapacity = 1, FramesPerEpoch = 1, Arena = policy };
        using var replayed = new FrameLoop<ReferenceKernels>(pack, options);
        using var straight = new FrameLoop<ReferenceKernels>(pack, options);
        var template = Packs.Template(plan, "player");
        var channel = (byte)Packs.Id(plan, Sv.Rules.ValueClass.Channel, "GiveCharges");
        var lane = Packs.Id(plan, Sv.Rules.ValueClass.Intrinsic, "ImmuneCharges");
        var players = new int[8];
        for (var i = 0; i < players.Length; i++)
        {
            players[i] = replayed.Spawn(template);
            Assert.Equal(players[i], straight.Spawn(template));
        }
        replayed.Step();
        straight.Step();
        var frame = replayed.Frame;
        var count = checked((int)replayed.Raw.Capacity + 1);
        Assert.Equal(ArenaCore.SegmentRecords + 1, count);
        var records = new LoggedRecord[count];
        var perPlayer = (count + players.Length - 1) / players.Length;
        for (var i = 0; i < count; i++)
        {
            var target = players[i / perPlayer];
            var amount = 1 + i % perPlayer;
            records[i] = new LoggedRecord(EffectKey.Pack(target, EffectKey.NoSource, 0, channel, Origin.Direct, 0), amount, 1);
            Assert.Equal(policy == ArenaPolicy.Grow || i < count - 1,
                straight.Send(target, EffectKey.NoSource, 0, channel, amount));
        }

        straight.Step();
        replayed.Step();
        fixed (LoggedRecord* input = records)
            Assert.Equal(frame, replayed.Late(frame, input, records.Length));
        Assert.Equal(count, replayed.Log.RecordCount(frame));
        Assert.Equal(0L, replayed.Log.DroppedRecords);
        Assert.True(replayed.Resolve());
        Assert.Equal(straight.Frame, replayed.Frame);
        Assert.True(straight.Digest() == replayed.Digest(),
            $"straight lane={straight.Read(players[^1], lane)}, late lane={replayed.Read(players[^1], lane)}, straight dropped={straight.ExternalDropped}, late dropped={replayed.ExternalDropped}");
        Assert.Equal(straight.ExternalDropped, replayed.ExternalDropped);
        Assert.Equal(count, replayed.Log.RecordCount(frame));
        Assert.Equal(0L, replayed.Log.DroppedRecords);
        Assert.Equal(0L, replayed.ReplayFaults);
        if (policy == ArenaPolicy.HardCap) Assert.Equal(ArenaCore.SegmentRecords, replayed.Raw.Capacity);
        else Assert.True(replayed.Raw.Capacity >= count);
    }

}
