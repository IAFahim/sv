namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed class NarrowOpsTests
{
    const int Bound = (int.MaxValue - 7) / 1024;

    static ColumnPack Source() => PackJson.Read("""
        {
          "lanes":[{"name":"X"},{"name":"Y"},{"name":"Out","default":5},{"name":"Healed"},{"name":"Shield","default":40}],
          "channels":["Hit","Heal"],
          "templates":[{"name":"unit","ops":[
            {"channel":"Hit","amount":1000,"times":"X"},
            {"channel":"Hit","amount":-24,"times":"Y","when":"X > 0"},
            {"channel":"Hit","amount":7,"when":"Y < 5"},
            {"channel":"Hit","amount":-3,"when":"X > 0"},
            {"channel":"Heal","amount":2,"times":"Y"}]}],
          "rules":[
            {"convert":{"from":"Hit","to":"Heal","numerator":1,"denominator":2,"when":"Y > 0"}},
            {"absorb":{"budget":"Shield","channels":["Hit"]}},
            {"flow":{"lane":"Out","add":["Heal"],"subtract":["Hit"]}},
            {"flow":{"lane":"Healed","add":["Heal"]}}]
        }
        """);

    static readonly int[][] Chunks =
    {
        new[] { Bound, -Bound, Bound - 1, 0, 1, -1 },
        new[] { Bound + 1, -Bound - 1, 3, -7 },
        new[] { -Bound - 1, Bound, 0 },
        new[] { int.MinValue, int.MaxValue, 0 },
    };

    [Theory]
    [InlineData(KernelChoice.Vector)]
    [InlineData(KernelChoice.Best)]
    public void Ops_equal_the_scalar_law_on_both_sides_of_the_narrow_bound(KernelChoice kernel)
    {
        var source = Source();
        using var pack = source.Compile();
        using var scalar = new ColumnWorld(pack, Chunks.Length * 64, kernels: KernelChoice.Scalar);
        using var world = new ColumnWorld(pack, Chunks.Length * 64, kernels: kernel);
        var reference = new ReferenceWorld(source);
        var x = pack.Lane("X");
        var y = pack.Lane("Y");
        for (var chunk = 0; chunk < Chunks.Length; chunk++)
        {
            var values = Chunks[chunk];
            for (var row = 0; row < 64; row++)
            {
                var slot = scalar.Spawn(pack.Template("unit"));
                Assert.Equal(slot, world.Spawn(pack.Template("unit")));
                Assert.Equal(chunk * 64 + row, slot);
                reference.Spawn(slot, "unit");
                var xValue = values[row % values.Length];
                var yValue = values[(row * 5 + 1) % values.Length];
                scalar.Set(slot, x, xValue);
                world.Set(slot, x, xValue);
                reference.Set(slot, "X", xValue);
                scalar.Set(slot, y, yValue);
                world.Set(slot, y, yValue);
                reference.Set(slot, "Y", yValue);
            }
        }

        for (var frame = 0; frame < 6; frame++)
        {
            scalar.Step();
            world.Step();
            reference.Step();
            for (var slot = 0; slot < Chunks.Length * 64; slot++)
            {
                for (var lane = 0; lane < pack.LaneNames.Count; lane++)
                {
                    Assert.Equal(scalar.Get(slot, lane), world.Get(slot, lane));
                }
            }

            Assert.Equal(scalar.Digest(), world.Digest());
            Assert.Equal(reference.Digest(), world.Digest());
        }
    }
}
