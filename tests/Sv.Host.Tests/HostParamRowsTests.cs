using Sv.Columns;
using Sv.Pack;

namespace Sv.Host.Tests;

public sealed unsafe class HostParamRowsTests
{
    const string Data = """
        {"params":{
          "health":{"*":{"terms":[["self.Health","1"]]}},
          "low_health":{"player":{"when":"Health < 30"}},
          "speed":{"*":{"terms":[["self.MoveSpeed","2"]],"add":"0.5"}}
        }}
        """;

    [Fact]
    public void Baked_rows_read_the_live_v3_slot_after_a_health_change()
    {
        var plan = WeavePack.Plan;
        var pack = HostPack.From(plan);
        var compiled = HostParams.Compile(plan.Schema, Data, new Dictionary<string, ParamKind>
        {
            ["health"] = ParamKind.Int,
            ["low_health"] = ParamKind.Bool,
            ["speed"] = ParamKind.Float,
        });
        var rows = HostParamRows.Load(compiled.Bake(pack.PackHash), pack);
        using var world = World.Create(pack.Classes, pack.Channels, 256);
        foreach (var template in pack.TemplateValues) world.AddTemplate(template.Select(x => unchecked((uint)x)).ToArray());
        int player = world.Acquire(Packs.Template(plan, "player"));
        int lane = plan.Schema.FindByName(ValueClass.Intrinsic, "Health")!.Lane;
        int[] values = new int[rows.Stride];
        foreach (int health in new[] { 100, 30, 29, 1, 100 })
        {
            world.Write(player, lane, health);
            var template = rows.Sample(world.View, world.ChunkCount, player, values);
            Assert.Equal(Packs.Template(plan, "player"), template);
            for (int i = 0; i < rows.LayoutOf(template).Count; i++)
            {
                int p = rows.LayoutOf(template)[i];
                Assert.Equal(compiled.Value(world, player, p), values[i]);
            }
            Assert.Equal(health, values[0]);
            Assert.Equal(health < 30 ? 1 : 0, values[1]);
        }
    }
}
