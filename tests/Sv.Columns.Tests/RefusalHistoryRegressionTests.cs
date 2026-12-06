using Sv.Host;

namespace Sv.Columns.Tests;

public sealed class RefusalHistoryRegressionTests
{
    [Fact]
    public void Parallel_reductions_keep_every_refused_send_in_history()
    {
        const int writerCount = 16;
        const int frames = 256;
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, writerCount, history: frames + 1);
        using var workers = new Workers(8);
        using var runner = new ColumnRunner(world, workers);
        var slot = world.Spawn(pack.Template("dummy"));
        var lane = pack.Lane("Health");
        var channel = pack.Channel("Physical");
        for (var frame = 0; frame < frames; frame++)
        {
            for (var writer = 0; writer < writerCount; writer++)
            {
                world.Writer(writer).Send(-1, channel, 1);
            }

            runner.Step();
        }

        Assert.Equal(frames * writerCount, world.Dropped);
        world.Inputs(0).AddAction(ColumnAction.Set(slot, lane, world.Get(slot, lane)));
        runner.Resimulate();

        Assert.Equal(frames * writerCount, world.Dropped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Resimulation_refuses_to_discard_a_pending_refused_send(bool fused)
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, writerCount: 2, history: 2);
        var slot = world.Spawn(pack.Template("dummy"));
        var lane = pack.Lane("Health");
        world.Step();
        world.Inputs(0).AddAction(ColumnAction.Set(slot, lane, 85));
        world.Writer(1).Send(-1, pack.Channel("Physical"), 1);

        if (fused)
        {
            Assert.Throws<InvalidOperationException>(() => world.ResimulateFused());
            world.StepFused();
            world.ResimulateFused();
        }
        else
        {
            Assert.Throws<InvalidOperationException>(() => world.Resimulate());
            world.Step();
            world.Resimulate();
        }

        Assert.Equal(1, world.Dropped);
        Assert.Equal(85, world.Get(slot, lane));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(ColumnWorld.HistoryLimit + 1)]
    public void Invalid_history_is_rejected_before_the_constructor_accesses_pack_tables(int history)
    {
        using var pack = ArenaPack.Build().Compile();
        pack.Dispose();

        var error = Assert.Throws<ArgumentOutOfRangeException>(() => new ColumnWorld(pack, 64, history: history));

        Assert.Equal("history", error.ParamName);
    }
}
