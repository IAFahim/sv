namespace Sv.Columns.Tests;

public sealed class ReplaySendOutcomeTests
{
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void RefusedEditedSendsCountAsDroppedAndNotApplied(bool fused, bool sourced)
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, 1, 1, KernelChoice.Scalar, history: 4);
        var hero = world.Spawn(pack.Template("regen"));
        if (fused) world.StepFused(); else world.Step();
        if (fused) world.StepFused(); else world.Step();
        var log = world.Inputs(1);
        var channel = pack.Channel("Physical");
        ColumnAction Send(int target, int kind) => sourced
            ? ColumnAction.SendFrom(hero, target, kind, 1)
            : ColumnAction.Send(target, kind, 1);

        var cases = new[] { Send(-1, channel), Send(world.Capacity, channel),
            Send(hero, -1), Send(hero, RecordWriter.ChannelLimit), Send(hero, channel) };
        foreach (var action in cases)
        {
            log.AddAction(action);
        }

        if (fused) world.ResimulateFused(); else world.Resimulate();
        Assert.Equal(4L, world.Dropped);
        Assert.Equal(5, log.ActionCount);
        Assert.True(log.Action(4).Applied);
        for (var i = 0; i < 4; i++)
        {
            Assert.False(log.Action(i).Applied);
        }
    }
}
