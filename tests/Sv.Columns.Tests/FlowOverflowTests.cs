namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed class FlowOverflowTests
{
    [Theory]
    [InlineData(KernelChoice.Scalar, null)]
    [InlineData(KernelChoice.Vector, null)]
    [InlineData(KernelChoice.Best, null)]
    [InlineData(KernelChoice.Best, FrameKernel.Rows)]
    [InlineData(KernelChoice.Best, FrameKernel.Scalar)]
    public void Repeated_flows_and_lane_bounds_use_exact_intermediates(KernelChoice kernel, FrameKernel? fused)
    {
        var ops = string.Join(",", Enumerable.Repeat("""{"channel":"Hit","amount":-32767,"times":"X"}""", 32)
            .Append("""{"channel":"Hit","amount":-32,"times":"X"}"""));
        var flows = Flows("Positive", "add", 256)
            .Concat(Flows("Negative", "subtract", 256))
            .Concat(Flows("Canceled", "add", 1024))
            .Concat(Flows("Canceled", "subtract", 1024));
        var packSource = PackJson.Read("""
            {
              "lanes":[{"name":"X","default":-2147483648},{"name":"Positive"},{"name":"Negative","default":-1},
                       {"name":"Canceled","default":37},{"name":"Lower"},{"name":"Upper"},{"name":"Chained"},
                       {"name":"Retained","default":71}],
              "channels":["Hit"],
              "templates":[{"name":"unit","ops":[OPS]}],
              "rules":[{"scale":{"channels":["Hit"],"times":16}},FLOWS,
                       {"bounds":{"lane":"Lower","floor":"Positive"}},
                       {"bounds":{"lane":"Upper","ceiling":"Negative"}},
                       {"bounds":{"lane":"Chained","floor":"Lower"}},
                       {"bounds":{"lane":"Retained","floor":"Retained","ceiling":"Positive"}},
                       {"event":{"name":"Overflowed","enter":"Chained == 2147483647"}}]
            }
            """.Replace("OPS", ops).Replace("FLOWS", string.Join(",", flows)));

        using var pack = packSource.Compile();
        using var world = new ColumnWorld(pack, 64, kernels: kernel);
        var slot = world.Spawn(pack.Template("unit"));
        var reference = new ReferenceWorld(packSource);
        reference.Spawn(slot, "unit");
        Step();
        reference.Step();

        Assert.Equal(int.MaxValue, world.Get(slot, pack.Lane("Positive")));
        Assert.Equal(int.MinValue, world.Get(slot, pack.Lane("Negative")));
        Assert.Equal(37, world.Get(slot, pack.Lane("Canceled")));
        Assert.Equal(int.MaxValue, world.Get(slot, pack.Lane("Lower")));
        Assert.Equal(int.MinValue, world.Get(slot, pack.Lane("Upper")));
        Assert.Equal(int.MaxValue, world.Get(slot, pack.Lane("Chained")));
        Assert.Equal(71, world.Get(slot, pack.Lane("Retained")));
        Assert.Equal(reference.Digest(), world.Digest());

        for (var frame = 0; frame < 16; frame++)
        {
            Step();
        }

        var before = GC.GetAllocatedBytesForCurrentThread();
        for (var frame = 0; frame < 32; frame++)
        {
            Step();
        }

        Assert.Equal(0, GC.GetAllocatedBytesForCurrentThread() - before);

        void Step()
        {
            if (fused is FrameKernel path)
            {
                world.StepFused(path);
            }
            else
            {
                world.Step();
            }
        }
    }

    static IEnumerable<string> Flows(string lane, string operation, int count) =>
        Enumerable.Repeat("{\"flow\":{\"lane\":\"" + lane + "\",\"" + operation + "\":[\"Hit\"]}}", count);
}
