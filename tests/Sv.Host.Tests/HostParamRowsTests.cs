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
            var template = rows.Sample(world, player, values);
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

    [Fact]
    public void Bound_data_rejects_other_packs_unknown_versions_and_short_rows()
    {
        var plan = WeavePack.Plan;
        var pack = HostPack.From(plan);
        var compiled = HostParams.Compile(plan.Schema, Data, Types);
        var bytes = compiled.Bake(plan.Hash);
        Assert.Equal(bytes, compiled.Bake(plan.Hash));
        Assert.Throws<InvalidDataException>(() => HostParamRows.Load(compiled.Bake(plan.Hash ^ 1), pack));
        Assert.Throws<InvalidDataException>(() => HostParamRows.Load(bytes.Concat(new byte[] { 1 }).ToArray(), pack));
        Assert.Throws<InvalidDataException>(() => HostParamRows.Load(bytes[..3], pack));
        bytes[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => HostParamRows.Load(bytes, pack));
        var rows = HostParamRows.Load(compiled.Bake(plan.Hash), pack);
        using var world = World.Create(pack.Classes, pack.Channels, 256);
        foreach (var template in pack.TemplateValues) world.AddTemplate(template.Select(x => unchecked((uint)x)).ToArray());
        int slot = world.Acquire(Packs.Template(plan, "player"));
        Assert.Throws<ArgumentException>(() => rows.Sample(world, slot, new int[1]));
        Assert.Equal(-1, rows.Sample(world, -1, Span<int>.Empty));
        Assert.True(world.Release(slot));
        Assert.Equal(-1, rows.Sample(world, slot, Span<int>.Empty));
    }

    [Fact]
    public void The_portable_reader_follows_live_anchors_events_and_scaled_float_lanes()
    {
        const string json = """
            {"anchors":{"hand":{"lane":"Hand"}},"params":{
              "speed":{"*":{"terms":[["self.MoveSpeed","2"]],"add":"0.5"}},
              "armed":{"player":{"from":"hand.Health","atLeast":1}},
              "hurt":{"player":{"when":"Health < 50% of MaxHealth and not event Warded"}}
            }}
            """;
        var plan = WeavePack.Plan;
        var pack = HostPack.From(plan);
        var declared = new Dictionary<string, ParamKind>
        {
            ["speed"] = ParamKind.Float,
            ["armed"] = ParamKind.Bool,
            ["hurt"] = ParamKind.Bool
        };
        var compiled = HostParams.Compile(plan.Schema, json, declared);
        var program = HostParamRows.Load(compiled.Bake(plan.Hash), pack);
        using var state = World.Create(pack.Classes, pack.Channels, 256);
        foreach (var template in pack.TemplateValues)
            state.AddTemplate(template.Select(x => unchecked((uint)x)).ToArray());
        int player = state.Acquire(Packs.Template(plan, "player"));
        int sword = state.Acquire(Packs.Template(plan, "sword"));
        int hand = plan.Schema.FindByName(ValueClass.Intrinsic, "Hand")!.Lane;
        int health = plan.Schema.FindByName(ValueClass.Intrinsic, "Health")!.Lane;
        int speed = plan.Schema.FindByName(ValueClass.Stat, "MoveSpeed")!.Lane;
        int warded = plan.Schema.FindByName(ValueClass.Event, "Warded")!.Id;
        var row = new int[program.Stride];
        state.Write(player, hand, sword + 1);
        state.Write(player, speed, 525);
        state.Write(sword, health, 3);
        state.Write(player, health, 22);
        state.WriteLevel(player, warded, false);
        int templateId = program.Sample(state, player, row);
        Assert.Equal(11f, BitConverter.Int32BitsToSingle(row[0]));
        Assert.Equal(1, row[1]);
        Assert.Equal(1, row[2]);
        state.WriteLevel(player, warded, true);
        state.Release(sword);
        program.Sample(state, player, row);
        Assert.Equal(0, row[1]);
        Assert.Equal(0, row[2]);
        foreach (int anchor in new[] { 0, int.MinValue, int.MaxValue, -1 })
        {
            state.Write(player, hand, anchor);
            Assert.Equal(templateId, program.Sample(state, player, row));
            Assert.Equal(0, row[1]);
        }
    }

    static readonly Dictionary<string, ParamKind> Types = new()
    {
        ["health"] = ParamKind.Int,
        ["low_health"] = ParamKind.Bool,
        ["speed"] = ParamKind.Float,
    };

    static void Replay<TKernels>(PackPlan plan) where TKernels : struct, IPackKernels
    {
        var pack = HostPack.From(plan);
        using var loop = new FrameLoop<TKernels>(pack, Packs.Options(capacity: 256));
        var rows = HostParamRows.Load(HostParams.Compile(plan.Schema, Data, Types).Bake(plan.Hash), pack);
        int player = loop.Spawn(Packs.Template(plan, "player"));
        int attacker = loop.Spawn(Packs.Template(plan, "grunt"));
        int channel = Packs.Id(plan, ValueClass.Channel, "Physical");
        int lane = plan.Schema.FindByName(ValueClass.Intrinsic, "Health")!.Lane;
        var row = new int[rows.Stride];
        loop.Step();
        for (int i = 0; i < 32 && loop.World.Journal.BeginOf(loop.World.Epoch) != loop.Frame; i++) loop.Step();
        Assert.Equal(loop.Frame, loop.World.Journal.BeginOf(loop.World.Epoch));
        var epoch = loop.World.Epoch;
        int Sample()
        {
            rows.Sample(loop.World, player, row);
            Assert.Equal(loop.Read(player, lane), row[0]);
            return row[0];
        }
        Assert.Equal(100, Sample());
        for (int pass = 0; pass < 2; pass++)
        {
            Assert.True(loop.Send(player, attacker, 1, channel, 80));
            loop.Step();
            loop.Step();
            Assert.Equal(20, Sample());
            Assert.Equal(1, row[1]);
            if (pass == 0)
            {
                Assert.True(loop.Rewind(epoch));
                Assert.Equal(100, Sample());
                Assert.Equal(0, row[1]);
            }
        }
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1000; i++) rows.Sample(loop.World, player, row);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    [Fact]
    public void Damage_rewind_and_replay_resample_without_cached_values() =>
        Packs.Call(typeof(HostParamRowsTests), nameof(Replay), WeavePack.Kernels, WeavePack.Plan);
}
