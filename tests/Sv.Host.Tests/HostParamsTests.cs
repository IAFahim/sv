using System.Numerics;
using Sv.Columns;
using Sv.Pack;

namespace Sv.Host.Tests;

public sealed unsafe class HostParamsTests
{
    const string Params = """
        {
          "anchors": { "hand": { "lane": "Hand" } },
          "params": {
            "run_speed": { "*": { "terms": [["self.MoveSpeed", "2"]], "add": "0.5" } },
            "crit": { "player": { "terms": [["self.Crit", "100"], ["hand.Health", "0.5"]] } },
            "panic": { "*": { "when": "event LowHealth" } },
            "fast": { "*": { "when": "MoveSpeed > 3" } },
            "armed": { "player": { "from": "hand.Health", "atLeast": 1 } },
            "hurt": { "player": { "when": "Health < 50% of MaxHealth and not event Warded" } }
          }
        }
        """;

    static readonly Dictionary<string, ParamKind> Kinds = new()
    {
        ["run_speed"] = ParamKind.Float,
        ["crit"] = ParamKind.Int,
        ["panic"] = ParamKind.Bool,
        ["fast"] = ParamKind.Bool,
        ["armed"] = ParamKind.Bool,
        ["hurt"] = ParamKind.Bool,
    };

    readonly ITestOutputHelper output;

    public HostParamsTests(ITestOutputHelper output) => this.output = output;

    static float Float(int? bits) => BitConverter.Int32BitsToSingle(bits!.Value);

    sealed class Cast
    {
        public int Player;
        public int Warded;
        public int Grunt;
        public int Sword;
    }

    static Cast Spawn<TKernels>(FrameLoop<TKernels> host, PackPlan plan)
        where TKernels : struct, IPackKernels => new Cast
    {
        Player = host.Spawn(Packs.Template(plan, "player")),
        Warded = host.Spawn(Packs.Template(plan, "warded")),
        Grunt = host.Spawn(Packs.Template(plan, "grunt")),
        Sword = host.Spawn(Packs.Template(plan, "sword")),
    };

    static int Param(HostParams weave, string name) => weave.Names.ToList().IndexOf(name);

    static string EachEntityGetsItsParams<TKernels>(PackPlan plan)
        where TKernels : struct, IPackKernels
    {
        var weave = HostParams.Compile(plan.Schema, Params, Kinds);
        using var host = new FrameLoop<TKernels>(HostPack.From(plan), Packs.Options(capacity: 256));
        var cast = Spawn(host, plan);
        host.Step();
        var world = host.World;
        Assert.Equal(10.5f, Float(weave.Value(world, cast.Player, Param(weave, "run_speed"))));
        Assert.Equal(5.5f, Float(weave.Value(world, cast.Warded, Param(weave, "run_speed"))));
        Assert.Equal(25, weave.Value(world, cast.Player, Param(weave, "crit")));
        Assert.Null(weave.Value(world, cast.Grunt, Param(weave, "crit")));
        Assert.Equal(1, weave.Value(world, cast.Player, Param(weave, "fast")));
        Assert.Equal(0, weave.Value(world, cast.Warded, Param(weave, "fast")));
        Assert.Equal(0, weave.Value(world, cast.Player, Param(weave, "armed")));
        Assert.Equal(0, weave.Value(world, cast.Player, Param(weave, "panic")));

        var hand = plan.Schema.FindByName(ValueClass.Intrinsic, "Hand")!.Lane;
        Assert.True(world.Write(cast.Player, hand, cast.Sword + 1));
        Assert.Equal(52, weave.Value(world, cast.Player, Param(weave, "crit")));
        Assert.Equal(1, weave.Value(world, cast.Player, Param(weave, "armed")));

        var physical = Packs.Id(plan, ValueClass.Channel, "Physical");
        host.Send(cast.Player, cast.Grunt, 1, physical, 80);
        host.Step();
        host.Step();
        Assert.Equal(20, host.Read(cast.Player, plan.Schema.FindByName(ValueClass.Intrinsic, "Health")!.Lane));
        Assert.Equal(1, weave.Value(world, cast.Player, Param(weave, "panic")));
        Assert.Equal(1, weave.Value(world, cast.Player, Param(weave, "hurt")));

        Assert.True(host.Kill(cast.Sword));
        host.Step();
        Assert.Equal(25, weave.Value(world, cast.Player, Param(weave, "crit")));
        Assert.Equal(0, weave.Value(world, cast.Player, Param(weave, "armed")));
        return weave.Dump(world);
    }

    [Fact]
    public void Each_v3_entity_gets_its_params_with_the_stat_scale_inside_the_math()
    {
        var dump = (string)Packs.Call(typeof(HostParamsTests), nameof(EachEntityGetsItsParams), WeavePack.Kernels, WeavePack.Plan)!;
        output.WriteLine(dump);
        Assert.Contains("entity 0 player: run_speed = 10.5 <- 0.5 + 2 x MoveSpeed 5.00", dump);
        Assert.Contains("entity 0 player: crit = 25 <- 0 + 100 x Crit 0.2500 + 0.5 x hand.Health 0", dump);
        Assert.Contains("entity 64 warded: run_speed = 5.5 <- 0.5 + 2 x MoveSpeed 2.50", dump);
    }

    static ulong[] Digests<TKernels>(PackPlan plan, bool read)
        where TKernels : struct, IPackKernels
    {
        var weave = HostParams.Compile(plan.Schema, Params, Kinds);
        using var host = new FrameLoop<TKernels>(HostPack.From(plan), Packs.Options(capacity: 256));
        var cast = Spawn(host, plan);
        var physical = Packs.Id(plan, ValueClass.Channel, "Physical");
        var rows = new int[256 * weave.Stride];
        var digests = new ulong[12];
        for (var frame = 0; frame < digests.Length; frame++)
        {
            host.Send(cast.Player, cast.Grunt, 1, physical, frame % 4 * 5);
            host.Step();
            if (read)
            {
                fixed (int* values = rows)
                {
                    weave.Resolve(host.World, values, weave.Stride, 256);
                }
            }

            digests[frame] = host.Digest();
        }

        return digests;
    }

    [Fact]
    public void The_reader_only_reads_so_every_digest_is_the_same_with_it_on()
    {
        var off = (ulong[])Packs.Call(typeof(HostParamsTests), nameof(Digests), WeavePack.Kernels, WeavePack.Plan, false)!;
        var on = (ulong[])Packs.Call(typeof(HostParamsTests), nameof(Digests), WeavePack.Kernels, WeavePack.Plan, true)!;
        Assert.Equal(off, on);
    }

    static int RandomWorldsEqualTheReference<TKernels>(PackPlan plan, int seed)
        where TKernels : struct, IPackKernels
    {
        var weave = HostParams.Compile(plan.Schema, Params, Kinds);
        var reference = new Reference(plan.Schema, Params, Kinds);
        using var host = new FrameLoop<TKernels>(HostPack.From(plan), Packs.Options(capacity: 512));
        var random = new Random(seed);
        var names = new[] { "player", "warded", "grunt", "sword" };
        var slots = new List<int>();
        for (var i = 0; i < 200; i++)
        {
            slots.Add(host.Spawn(Packs.Template(plan, names[random.Next(names.Length)])));
        }

        host.Step();
        foreach (var slot in slots.Where(_ => random.Next(6) == 0).ToList())
        {
            host.Kill(slot);
        }

        host.Step();
        var world = host.World;
        int[] extremes = { int.MinValue, int.MaxValue, 0, 1, -1, 50, 49, 99, 100, 101, 25, 75, 5, -5 };
        int Pick() => random.Next(3) == 0 ? extremes[random.Next(extremes.Length)] : random.Next(-100000, 100000);
        var lanes = new[] { "MoveSpeed", "Crit", "Health", "MaxHealth" }.Select(n => (plan.Schema.FindByName(ValueClass.Stat, n) ?? plan.Schema.FindByName(ValueClass.Intrinsic, n))!.Lane).ToArray();
        var hand = plan.Schema.FindByName(ValueClass.Intrinsic, "Hand")!.Lane;
        var events = new[] { "LowHealth", "Warded" }.Select(n => plan.Schema.FindByName(ValueClass.Event, n)!.Id).ToArray();
        foreach (var slot in slots)
        {
            if (world.StateOf(slot) != SlotState.Live)
            {
                continue;
            }

            foreach (var lane in lanes)
            {
                world.Write(slot, lane, Pick());
            }

            world.Write(slot, hand, random.Next(4) == 0 ? 0 : slots[random.Next(slots.Count)] + 1);
            foreach (var raised in events)
            {
                world.WriteLevel(slot, raised, random.Next(2) == 0);
            }
        }

        var rows = new int[512 * weave.Stride];
        fixed (int* values = rows)
        {
            weave.Resolve(world, values, weave.Stride, 512);
        }

        var compared = 0;
        foreach (var slot in slots)
        {
            var template = world.StateOf(slot) == SlotState.Live ? world.TemplateOf(Slot.Chunk(slot)) : -1;
            for (var p = 0; p < weave.Names.Count; p++)
            {
                var expected = reference.Value(world, slot, weave.Names[p]);
                Assert.True(expected == weave.Value(world, slot, p), $"seed {seed} slot {slot} {weave.Names[p]}: reference {expected}, reader {weave.Value(world, slot, p)}");
                if (expected == null)
                {
                    continue;
                }

                var at = Array.IndexOf(weave.LayoutOf(template).ToArray(), p);
                Assert.Equal(expected.Value, rows[slot * weave.Stride + at]);
                compared++;
            }
        }

        return compared;
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public void Random_worlds_with_extreme_lanes_equal_the_BigInteger_reference(int seed)
    {
        var compared = (int)Packs.Call(typeof(HostParamsTests), nameof(RandomWorldsEqualTheReference), WeavePack.Kernels, WeavePack.Plan, seed)!;
        output.WriteLine(compared + " values compared");
        Assert.True(compared > 300);
    }

    static long WarmBytes<TKernels>(PackPlan plan)
        where TKernels : struct, IPackKernels
    {
        var weave = HostParams.Compile(plan.Schema, Params, Kinds);
        using var host = new FrameLoop<TKernels>(HostPack.From(plan), Packs.Options(capacity: 256));
        Spawn(host, plan);
        host.Step();
        var rows = new int[256 * weave.Stride];
        fixed (int* values = rows)
        {
            weave.Resolve(host.World, values, weave.Stride, 256);
            var least = long.MaxValue;
            for (var window = 0; window < 3; window++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var i = 0; i < 100; i++)
                {
                    weave.Resolve(host.World, values, weave.Stride, 256);
                }

                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            return least;
        }
    }

    [Fact]
    public void Resolving_allocates_nothing_once_warm()
    {
        Assert.Equal(0L, (long)Packs.Call(typeof(HostParamsTests), nameof(WarmBytes), WeavePack.Kernels, WeavePack.Plan)!);
    }

    [Fact]
    public void The_v3_dump_shows_one_entity_per_template_in_designer_units()
    {
        var dump = HostParamsDump.Dump(WeavePack.Plan, Params, "MoveSpeed=2.5,Crit=0.3", "crit");
        output.WriteLine(dump);
        Assert.Contains("entity 0 player: run_speed = 5.5 <- 0.5 + 2 x MoveSpeed 2.50", dump);
        Assert.Contains("entity 0 player: crit = 30 <- 0 + 100 x Crit 0.3000 + 0.5 x hand.Health 0", dump);
        Assert.Contains("entity 64 warded: run_speed = 5.5", dump);
        Assert.Throws<ArgumentException>(() => HostParamsDump.Dump(WeavePack.Plan, Params, "MoveSpeed=2.555", null));
    }

    static string Refused(string json, Dictionary<string, ParamKind>? kinds = null)
    {
        var error = Assert.Throws<PackException>(() => HostParams.Compile(WeavePack.Plan.Schema, json, kinds ?? Kinds));
        return string.Join("\n", error.Problems);
    }

    [Fact]
    public void Times_finer_than_a_lane_keeps_are_refused_with_the_lane_and_its_decimals()
    {
        var problems = Refused("""{ "params": { "crit": { "*": { "terms": [["self.Crit", "0.125"], ["self.MoveSpeed", "0.00001"]] } } } }""");
        Assert.Contains("timelines.params.crit.*.terms[0]: Crit keeps 4 decimals (scale 10000), so its times can have at most 2; '0.125' has more", problems);
        Assert.Contains("timelines.params.crit.*.terms[1]: MoveSpeed keeps 2 decimals (scale 100), so its times can have at most 4; '0.00001' has more", problems);
        HostParams.Compile(WeavePack.Plan.Schema, """{ "params": { "crit": { "*": { "terms": [["self.Crit", "0.12"], ["self.MoveSpeed", "0.0001"]] } } } }""", Kinds);
    }

    [Fact]
    public void What_v3_cannot_read_is_refused_by_name()
    {
        var problems = Refused("""
            {
              "anchors": { "far": { "lane": "Hand", "pack": "other" }, "odd": { "lane": "MoveSpeed" } },
              "params": {
                "panic": { "*": { "when": "entered LowHealth" } },
                "fast": { "*": { "terms": [["self.Crit", "1"]] } },
                "run_speed": { "*": { "when": "Health > 1" }, "nobody": { "add": "1" } },
                "crit": { "*": { "terms": [["self.LowHealth", "1"]] } },
                "hurt": { "*": { "when": "Health < 50% of MoveSpeed" } },
                "unknown": { "*": { "add": "1" } }
              },
              "hud": { "lanes": ["Health"] }
            }
            """);
        Assert.Contains("timelines.anchors.far.pack: v3 reads anchors inside its own world only", problems);
        Assert.Contains("timelines.anchors.odd.lane: MoveSpeed holds slot + 1 as a whole number, so its scale must be 1, not 100", problems);
        Assert.Contains("timelines.params.panic.*.when: v3 keeps each event's level, not the frame it was entered; use event(LowHealth)", problems);
        Assert.Contains("timelines.params.fast.*: param 'fast' is a bool; give it a when or a compare", problems);
        Assert.Contains("timelines.params.run_speed.*: param 'run_speed' is a float; give it terms, add or clamp", problems);
        Assert.Contains("timelines.params.run_speed.nobody: unknown template 'nobody' (or \"*\" for every template)", problems);
        Assert.Contains("timelines.params.crit.*.terms[0]: 'LowHealth' is not a stat or intrinsic of this pack; it is an event, read it with when: event", problems);
        Assert.Contains("timelines.params.hurt.*.when: below() compares lanes of one scale; Health has 1 and MoveSpeed has 100", problems);
        Assert.Contains("timelines.params.unknown.*: param 'unknown' is not declared in tl", problems);
        Assert.Contains("timelines.hud: v3 has no HUD data yet; HUD data is a v4 feature", problems);
    }

    sealed class Reference
    {
        static readonly BigInteger Million = 1000000;
        readonly PackSchema schema;
        readonly TimelineGlue glue;
        readonly IReadOnlyDictionary<string, ParamKind> kinds;

        public Reference(PackSchema schema, string json, IReadOnlyDictionary<string, ParamKind> kinds)
        {
            this.schema = schema;
            glue = PackJson.ReadTimelines(json);
            this.kinds = kinds;
        }

        public int? Value(World world, int slot, string param)
        {
            if (world.StateOf(slot) != SlotState.Live)
            {
                return null;
            }

            var template = schema.Templates[world.TemplateOf(Slot.Chunk(slot))].Name;
            var source = glue.Params.FirstOrDefault(s => s.Param == param && s.Template == template) ?? glue.Params.FirstOrDefault(s => s.Param == param && s.Template == "*");
            if (source == null)
            {
                return null;
            }

            if (source.When != null)
            {
                return Holds(source.When, world, slot) ? 1 : 0;
            }

            if (source.From != null)
            {
                var (raw, scale) = Read(source.From, world, slot);
                return (source.AtLeast == null || raw >= (BigInteger)source.AtLeast.Value * scale) && (source.AtMost == null || raw <= (BigInteger)source.AtMost.Value * scale) ? 1 : 0;
            }

            var numerator = Micros(source.Add) * Million;
            foreach (var term in source.Terms)
            {
                var (raw, scale) = Read(term.From, world, slot);
                numerator += raw * Micros(term.Times) * (Million / scale);
            }

            var micros = BigInteger.DivRem(numerator, Million, out var rest);
            Assert.True(rest.IsZero, "the reader rounded where the reference did not");
            micros = source.Max != null && micros > Micros(source.Max) ? Micros(source.Max) : micros;
            micros = source.Min != null && micros < Micros(source.Min) ? Micros(source.Min) : micros;
            return kinds[param] == ParamKind.Float ? ReferenceParams.FloatBits(micros) : ReferenceParams.IntOf(micros);
        }

        static BigInteger Micros(string? text)
        {
            if (text == null)
            {
                return BigInteger.Zero;
            }

            Assert.True(ParamRule.TryMicros(text, out var micros));
            return micros;
        }

        (BigInteger Raw, int Scale) Lane(string name, World world, int slot)
        {
            var def = (schema.FindByName(ValueClass.Stat, name) ?? schema.FindByName(ValueClass.Intrinsic, name))!;
            return (world.Read(slot, def.Lane), def.Scale < 1 ? 1 : def.Scale);
        }

        (BigInteger Raw, int Scale) Read(string from, World world, int slot)
        {
            var dot = from.IndexOf('.');
            var owner = from.Substring(0, dot);
            var name = from.Substring(dot + 1);
            if (owner != "self")
            {
                var anchor = glue.Anchors.First(a => a.Name == owner);
                var target = (long)Lane(anchor.Lane, world, slot).Raw - 1;
                if (target < 0 || target >= int.MaxValue || world.StateOf((int)target) != SlotState.Live)
                {
                    return (BigInteger.Zero, Lane(name, world, slot).Scale);
                }

                slot = (int)target;
            }

            return Lane(name, world, slot);
        }

        bool Holds(Cond cond, World world, int slot)
        {
            if (cond.Op == CondOp.All)
            {
                return cond.Parts.All(part => Holds(part, world, slot));
            }

            bool holds;
            if (cond.Op == CondOp.Event)
            {
                holds = world.Level(slot, schema.FindByName(ValueClass.Event, cond.Lane)!.Id);
            }
            else if (cond.Op == CondOp.Below)
            {
                var (part, partScale) = Lane(cond.Lane, world, slot);
                var (whole, wholeScale) = Lane(cond.Other!, world, slot);
                holds = part * 100 * wholeScale < whole * cond.Value * partScale;
            }
            else
            {
                var (left, leftScale) = Lane(cond.Lane, world, slot);
                var (right, rightScale) = cond.Other != null ? Lane(cond.Other, world, slot) : (cond.Value, 1);
                var a = left * rightScale;
                var b = right * leftScale;
                holds = cond.Op switch
                {
                    CondOp.Gt => a > b,
                    CondOp.Ge => a >= b,
                    CondOp.Lt => a < b,
                    CondOp.Le => a <= b,
                    CondOp.Eq => a == b,
                    _ => a != b,
                };
            }

            return holds != cond.Negated;
        }
    }
}

public static class WeavePack
{
    public const string Namespace = "HostTests.WeavePack";

    const string Values = """
        {"schema":1,"nextLane":10,"rows":[
        {"id":0,"name":"MaxHealth","class":"stat","default":100},
        {"id":1,"name":"MoveSpeed","class":"stat","default":5.0,"scale":100},
        {"id":2,"name":"Health","class":"intrinsic","default":100},
        {"id":3,"name":"Kind","class":"intrinsic","default":0,"role":"kind"},
        {"id":4,"name":"Owner","class":"intrinsic","default":-1,"role":"owner"},
        {"id":5,"name":"Ward","class":"intrinsic","default":0},
        {"id":6,"name":"Fortify","class":"intrinsic","default":0},
        {"lane":7,"word":0,"name":"LowHealth","class":"event","default":false},
        {"lane":7,"word":1,"name":"Warded","class":"event","default":false},
        {"id":8,"name":"Hand","class":"intrinsic","default":0},
        {"id":9,"name":"Crit","class":"stat","default":0.25,"scale":10000},
        {"id":0,"name":"Physical","class":"channel"},
        {"id":1,"name":"Healing","class":"channel"},
        {"id":2,"name":"GrantWard","class":"channel","into":"Ward"},
        {"id":3,"name":"GrantFortify","class":"channel","into":"Fortify"},
        {"id":0,"name":"None","class":"kind"},
        {"id":1,"name":"Grunt","class":"kind"}
        ]}
        """;

    const string Rules = """
        {"schema":1,"rows":[
        {"id":4001,"name":"health_flow","layer":"flow","then":[{"add":["Health","Healing"]},{"subtract":["Health","Physical"]}]},
        {"id":4002,"name":"health_bounds","layer":"fold","value":"Health","floor":0,"ceiling":{"stat":"MaxHealth"}},
        {"id":4201,"name":"low_health","layer":"event","event":"LowHealth","enter":{"below":["Health","MaxHealth",30,100]},"stay":{"below":["Health","MaxHealth",40,100]}},
        {"id":4202,"name":"warded","layer":"event","event":"Warded","enter":{"gt":["self.Ward",0]},"stay":{"gt":["self.Ward",0]}}
        ]}
        """;

    const string Cards = """
        {"schema":1,"rows":[
        {"id":1,"name":"ward","value":"Ward","modifiers":[{"stat":"MoveSpeed","multi":-0.5}]}
        ]}
        """;

    const string Templates = """
        {"schema":1,"rows":[
        {"id":1,"name":"player","values":{"Health":100}},
        {"id":2,"name":"warded","cards":{"ward":1}},
        {"id":3,"name":"grunt","values":{"Kind":1}},
        {"id":4,"name":"sword","values":{"Health":55}}
        ]}
        """;

    public static PackSource Source => new(Values, Rules, Cards, Templates);

    public static PackPlan Plan => Packs.Plan(Source);

    public static Type Kernels => Packs.Kernels(Namespace, Plan);
}
