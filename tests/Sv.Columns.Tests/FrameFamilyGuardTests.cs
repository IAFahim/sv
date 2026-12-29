namespace Sv.Columns.Tests;

public sealed unsafe class FrameFamilyGuardTests
{
    [Theory]
    [InlineData(0, FrameKernel.Rows, 0)]
    [InlineData(1, FrameKernel.Rows, 0)]
    [InlineData(2, FrameKernel.Rows, 0)]
    [InlineData(0, FrameKernel.Scalar, 0)]
    [InlineData(1, FrameKernel.Scalar, 0)]
    [InlineData(2, FrameKernel.Scalar, 0)]
    [InlineData(0, FrameKernel.Rows, 8)]
    [InlineData(1, FrameKernel.Rows, 8)]
    [InlineData(2, FrameKernel.Rows, 8)]
    [InlineData(0, FrameKernel.Scalar, 8)]
    [InlineData(1, FrameKernel.Scalar, 8)]
    [InlineData(2, FrameKernel.Scalar, 8)]
    public void ClassicPhasesCannotConsumeAFusedFrame(int phase, FrameKernel kernel, int history)
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 128, 2, 3, history: history);
        using var fresh = new ColumnWorld(pack, 128, 2, 3, history: history);
        var burning = world.Spawn(pack.Template("burning"));
        var neighbor = world.Spawn(pack.Template("dummy"));
        Assert.Equal(burning, fresh.Spawn(pack.Template("burning")));
        Assert.Equal(neighbor, fresh.Spawn(pack.Template("dummy")));
        var health = pack.Lane("Health");
        var physical = pack.Channel("Physical");
        Send(world, 11, 4);
        Send(fresh, 11, 4);
        var open = world.OpenFrame(kernel);
        var before = world.Digest();
        var droppedBefore = world.Dropped;
        var rejected = Xunit.Record.Exception(() =>
        {
            if (phase == 0) world.Reduce(0);
            else if (phase == 1) world.Resolve(1);
            else world.EndFrame();
        });
        var writerLocked = Xunit.Record.Exception(() => world.Writer(0).Send(burning, physical, 1));
        Assert.True(rejected is InvalidOperationException,
            $"classic phase {phase} returned in fused frame={world.Frame}, FrameOpen={world.FrameOpen}, writer={world.Writer(0).Count}, health={world.Get(burning, health)}, dropped={world.Dropped}, writer remained locked={writerLocked is InvalidOperationException}");
        Assert.IsType<InvalidOperationException>(writerLocked);
        Assert.True(world.FrameOpen);
        Assert.Equal(1, world.Frame);
        Assert.Equal(1, world.Writer(0).Count);
        Assert.Equal(1, world.Writer(1).Count);
        Assert.Equal(before, world.Digest());
        Assert.Equal(droppedBefore, world.Dropped);
        Complete(world, open);
        fresh.Step();
        Same();
        Assert.Equal(86, world.Get(burning, health));
        Assert.Equal(96, world.Get(neighbor, health));
        Assert.Equal(1, world.Dropped);
        Assert.False(world.FrameOpen);

        for (var frame = 1; frame <= 4; frame++)
        {
            Send(world, frame, frame + 1);
            Send(fresh, frame, frame + 1);
            if ((frame & 1) == 0) world.StepFused(kernel); else world.Step();
            fresh.Step();
            Same();
        }

        if (history != 0)
        {
            world.Rewind(1);
            fresh.Rewind(1);
            Same();
            world.StepFused(kernel);
            fresh.Step();
            Same();
        }

        void Send(ColumnWorld target, int first, int second)
        {
            target.Writer(0).Send(burning, physical, first);
            target.Writer(0).Send(target.Capacity, physical, 1);
            target.Writer(1).Send(neighbor, physical, second);
        }

        void Same()
        {
            Assert.Equal(fresh.Frame, world.Frame);
            Assert.Equal(fresh.Digest(), world.Digest());
            Assert.Equal(fresh.Dropped, world.Dropped);
            Assert.False(world.FrameOpen);
            Assert.Equal(0, world.Writer(0).Count);
            Assert.Equal(0, world.Writer(1).Count);
        }
    }

    [Fact]
    public void FusedCloserCannotConsumeAClassicFrame()
    {
        using var pack = ArenaPack.Build().Compile();
        using var world = new ColumnWorld(pack, 64, history: 4);
        using var fresh = new ColumnWorld(pack, 64, history: 4);
        var hero = world.Spawn(pack.Template("dummy"));
        fresh.Spawn(pack.Template("dummy"));
        var hit = pack.Channel("Physical");
        world.Writer(0).Send(hero, hit, 12);
        fresh.Writer(0).Send(hero, hit, 12);
        world.BeginFrame();
        Assert.False(world.FrameOpen);
        Assert.Throws<InvalidOperationException>(() => world.CloseFrame());
        Assert.Equal(1, world.Writer(0).Count);
        world.Reduce(0);
        world.Resolve(0);
        world.EndFrame();
        fresh.Step();
        Assert.Equal(fresh.Digest(), world.Digest());
        Assert.Equal(fresh.Dropped, world.Dropped);
        world.StepFused();
        fresh.Step();
        Assert.Equal(fresh.Digest(), world.Digest());
        Assert.Equal(fresh.Frame, world.Frame);
    }

    static void Complete(ColumnWorld world, ColumnFrame open)
    {
        var buckets = stackalloc RecordBucket[open.Writers];
        for (var writer = 0; writer < open.Writers; writer++)
        {
            open.BucketWriter(writer);
            buckets[writer] = open.WriterBucket(writer);
        }

        for (var part = 0; part < open.Parts; part++) open.Resolve(part, buckets, open.Writers);
        world.CloseFrame();
    }
}
