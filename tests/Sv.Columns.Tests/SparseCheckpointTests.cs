namespace Sv.Columns.Tests;

public sealed class SparseCheckpointTests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SparseRecordHistoryGrowsOnLateEditsAndRetainsExactRecordOrder(bool fused)
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, history: 8);
        using var truth = new ColumnWorld(pack, 64);
        var actor = world.Spawn(pack.Template("dummy"));
        Assert.Equal(actor, truth.Spawn(pack.Template("dummy")));
        var channel = pack.Channel("Physical");
        var sparse = Record.Pack(actor, channel, 0, 0, 1);
        var edited = new ulong[33];
        for (var i = 0; i < edited.Length; i++) edited[i] = Record.Pack(actor, channel, 0, 0, i + 2);

        for (var f = 0; f < 18; f++)
        {
            world.Writer(0).SendRecord(sparse);
            truth.Writer(0).SendRecord(sparse);
            if (f == 12)
                foreach (var record in edited) truth.Writer(0).SendRecord(record);
            if (fused) world.StepFused(); else world.Step();
            truth.Step();
            Assert.InRange(world.ReadLog(f).RecordCapacity * sizeof(ulong), sizeof(ulong), Native.Alignment);
        }

        var inputs = world.Inputs(12);
        foreach (var record in edited) inputs.AddRecord(record);
        Assert.Equal(sparse, inputs.Record(0));
        Assert.Equal(1 + edited.Length, inputs.RecordCount);
        for (var i = 0; i < edited.Length; i++) Assert.Equal(edited[i], inputs.Record(i + 1));
        if (fused) world.ResimulateFused(); else world.Resimulate();
        Assert.Equal(truth.Digest(), world.Digest());
        Assert.Equal(truth.Dropped, world.Dropped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WrappedCheckpointsGrowAndRetainUneditedChunkDuringReplay(bool fused)
    {
        var spec = new ColumnPack();
        spec.Lanes.Add(new LaneSpec("Health", 11));
        spec.Channels.Add("Physical");
        spec.Templates.Add(new TemplateSpec("dummy"));
        using var pack = spec.Compile();
        using var world = new ColumnWorld(pack, 1024, resolveParts: 4, history: 4);
        void Step()
        {
            if (fused) world.StepFused();
            else world.Step();
        }

        world.Rewind(0);
        var first = world.Spawn(0);
        for (var frame = 0; frame < 7; frame++) Step();
        var last = first;
        for (var row = 0; row < 64; row++) last = world.Spawn(0);
        Assert.Equal(64, last);
        world.Set(last, 0, 37);
        Step();
        Step();
        Step();
        world.Inputs(8).AddAction(ColumnAction.Set(first, 0, 29));
        if (fused) world.ResimulateFused();
        else world.Resimulate();
        Assert.Equal(29, world.Get(first, 0));
        world.Set(last, 0, 91);
        world.Rewind(9);
        Assert.Equal(29, world.Get(first, 0));
        Assert.Equal(37, world.Get(last, 0));
        world.Rewind(7);
        Assert.Equal(1, world.Count);
        Assert.False(world.IsAlive(last));
        Assert.Equal(11, world.Get(first, 0));
        for (var row = 1; row <= 64; row++) Assert.Equal(row, world.Spawn(0));
        Assert.Equal(11, world.Get(64, 0));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ReorderedLateInputsAcrossWrapsMatchAnOnTimePeer(bool fused)
    {
        using var pack = ArenaPack.Build().Compile();
        using var truth = new ColumnWorld(pack, 1024, writerCount: 3, resolveParts: 7, history: 9);
        using var predicted = new ColumnWorld(pack, 1024, writerCount: 3, resolveParts: 7, history: 9);
        var template = pack.Template("dummy");
        var lane = pack.Lane("Health");
        var channel = pack.Channel("Physical");
        for (var i = 0; i < 65; i++)
        {
            Assert.Equal(i, truth.Spawn(template));
            Assert.Equal(i, predicted.Spawn(template));
        }

        for (var round = 0; round < 10; round++)
        {
            var start = truth.Frame;
            var structural = (round & 1) == 1;
            for (var tick = 0; tick < 7; tick++)
            {
                if (tick == 1) truth.Set(0, lane, 17 + round);
                if (tick == 3) truth.Set(64, lane, 61 + round);
                if (tick == 4 && structural)
                {
                    truth.Despawn(64);
                    Assert.Equal(64, truth.Spawn(template));
                }

                foreach (var world in new[] { truth, predicted })
                {
                    world.Writer(0).Send(0, channel, 2);
                    world.Writer(1).Send(64, channel, 1);
                    world.Writer(2).Send(1023, channel, 1);
                }

                truth.Step();
                if (fused) predicted.StepFused();
                else predicted.Step();
            }

            if (structural)
            {
                var latest = predicted.Inputs(start + 4);
                latest.AddAction(ColumnAction.Despawn(64));
                latest.AddAction(ColumnAction.Spawn(template));
            }

            predicted.Inputs(start + 3).AddAction(ColumnAction.Set(64, lane, 61 + round));
            predicted.Inputs(start + 1).AddAction(ColumnAction.Set(0, lane, 17 + round));
            if (fused) predicted.ResimulateFused();
            else predicted.Resimulate();
            Assert.Equal(truth.Frame, predicted.Frame);
            Assert.Equal(truth.Count, predicted.Count);
            Assert.Equal(truth.Dropped, predicted.Dropped);
            Assert.Equal(truth.Digest(), predicted.Digest());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void RewindingToEmptyRestoresUnassignedTemplates(bool fused)
    {
        var spec = new ColumnPack();
        spec.Lanes.Add(new LaneSpec("Health", 11));
        spec.Channels.Add("Physical");
        spec.Templates.Add(new TemplateSpec("a"));
        spec.Templates.Add(new TemplateSpec("b"));
        using var pack = spec.Compile();
        using var world = new ColumnWorld(pack, 128, history: 4);
        if (fused) world.StepFused(); else world.Step();
        Assert.Equal(0, world.Spawn(0));
        Assert.Equal(64, world.Spawn(1));
        if (fused) world.StepFused(); else world.Step();
        world.Rewind(1);
        Assert.Equal(0, world.Count);
        Assert.Equal(0, world.Spawn(1));
        Assert.Equal(64, world.Spawn(0));
        world.Despawn(64);
        world.Despawn(0);
        if (fused) world.StepFused(); else world.Step();
        Assert.Equal(0, world.Count);
        Assert.Equal(0, world.Spawn(1));
        world.Rewind(2);
        Assert.Equal(0, world.Count);
        Assert.Equal(64, world.Spawn(0));
    }
}
