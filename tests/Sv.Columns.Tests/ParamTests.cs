using System.Numerics;
using System.Runtime.CompilerServices;

namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed unsafe class ParamTests
{
    const string Hero = """
        {
          "lanes": [
            { "name": "Health", "default": 100 }, { "name": "MaxHealth", "default": 100 },
            { "name": "Dexterity", "default": 10 }, { "name": "ArmorBonus", "default": 0 }, { "name": "Weight", "default": 0 },
            { "name": "CanGoBack", "default": 0 }, { "name": "HandSlot", "default": 0 }, { "name": "BagSlot", "default": 0 }
          ],
          "channels": ["Physical"],
          "templates": [ { "name": "player" }, { "name": "goblin" }, { "name": "sword", "values": { "Weight": 12 } } ],
          "rules": [
            { "flow": { "lane": "Health", "subtract": ["Physical"] } },
            { "event": { "name": "Dead", "enter": "Health <= 0" } }
          ],
          "timelines": {
            "anchors": { "hand": { "lane": "HandSlot" }, "bag": { "lane": "BagSlot", "pack": "bags" } },
            "params": {
              "jump_height": { "player": { "terms": [ ["self.Dexterity", "0.1"], ["self.ArmorBonus", "1"], ["self.Weight", "-0.5"] ], "add": "2", "clamp": ["1", "12"] } },
              "can_come_back": { "*": { "when": "CanGoBack == 1" } },
              "hand_heavy": { "*": { "from": "hand.Weight", "atLeast": 10 } },
              "bag_count": { "player": { "terms": [ ["bag.Count", "1"] ], "add": "1" } },
              "low": { "player": { "when": "Health < 30% of MaxHealth and not event Dead" } }
            },
            "hud": { "lanes": ["Health", "MaxHealth", "Weight"], "percent": [ ["Health", "MaxHealth"] ] }
          }
        }
        """;

    const string Bags = """
        { "lanes": [ { "name": "Count", "default": 0 } ], "channels": ["Add"], "templates": [ { "name": "bag" } ] }
        """;

    static readonly ParamKind[] HeroKinds = { ParamKind.Float, ParamKind.Bool, ParamKind.Bool, ParamKind.Int, ParamKind.Bool };

    static int Bits(float value) => BitConverter.SingleToInt32Bits(value);

    [Fact]
    public void PlanExampleCompilesAndDumps()
    {
        using var hero = PackJson.Read(Hero).Compile();
        var sources = hero.Params;
        Assert.Equal(new[] { "jump_height", "can_come_back", "hand_heavy", "bag_count", "low" }, sources.Names);
        Assert.Equal(new[] { "hand", "bag" }, sources.Anchors.Select(a => a.Name));
        Assert.Equal(new[] { "Health", "MaxHealth", "Weight" }, sources.Hud.Lanes);
        var dump = sources.Dump(hero);
        Assert.Contains("template player: number = clamp(2 + 0.1 x self.Dexterity + 1 x self.ArmorBonus - 0.5 x self.Weight, 1, 12)", dump);
        Assert.Contains("every template: bool = eq(CanGoBack, 1)", dump);
        Assert.Contains("every template: bool = hand.Weight >= 10", dump);
        Assert.Contains("anchor bag: lane BagSlot holds slot + 1 in pack bags", dump);
        using var bags = PackJson.Read(Bags).Compile();
        using var resolver = new ParamResolver(hero, HeroKinds, 64, new Dictionary<string, CompiledPack> { ["bags"] = bags });
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, resolver.LayoutOf(hero.Template("player")));
        Assert.Equal(new[] { 1, 2 }, resolver.LayoutOf(hero.Template("goblin")));
        Assert.Equal(5, resolver.Stride);
        Assert.Equal(new[] { "bags" }, resolver.ViewPacks);
        Assert.Contains(resolver.Warnings, w => w.Contains("bag_count") && w.Contains("saturate"));
    }

    [Fact]
    public void SourceNamesEachTemplateForTheGuide()
    {
        using var hero = PackJson.Read(Hero).Compile();
        var sources = hero.Params;
        Assert.Equal("player: number = clamp(2 + 0.1 x self.Dexterity + 1 x self.ArmorBonus - 0.5 x self.Weight, 1, 12); other templates: no source, the clip's default", sources.Source(hero, sources.IndexOf("jump_height")));
        Assert.Equal("every template: bool = eq(CanGoBack, 1)", sources.Source(hero, sources.IndexOf("can_come_back")));
        Assert.Equal("number = clamp(2 + 0.1 x self.Dexterity + 1 x self.ArmorBonus - 0.5 x self.Weight, 1, 12)", sources.Rule(sources.IndexOf("jump_height"), hero.Template("player")));
        Assert.Null(sources.Rule(sources.IndexOf("jump_height"), hero.Template("goblin")));
        Assert.Equal("bool = eq(CanGoBack, 1)", sources.Rule(sources.IndexOf("can_come_back"), hero.Template("goblin")));
    }

    [Fact]
    public void PlanExampleResolvesToExactValues()
    {
        using var hero = PackJson.Read(Hero).Compile();
        using var bags = PackJson.Read(Bags).Compile();
        using var world = new ColumnWorld(hero, 256);
        using var bagWorld = new ColumnWorld(bags, 64);
        var others = new Dictionary<string, CompiledPack> { ["bags"] = bags };
        using var resolver = new ParamResolver(hero, HeroKinds, world.Capacity, others);
        var player = world.Spawn(hero.Template("player"));
        var goblin = world.Spawn(hero.Template("goblin"));
        var sword = world.Spawn(hero.Template("sword"));
        var bag = bagWorld.Spawn(bags.Template("bag"));
        world.Set(player, hero.Lane("Dexterity"), 37);
        world.Set(player, hero.Lane("ArmorBonus"), 3);
        world.Set(player, hero.Lane("Weight"), 5);
        world.Set(player, hero.Lane("HandSlot"), sword + 1);
        world.Set(player, hero.Lane("BagSlot"), bag + 1);
        world.Set(goblin, hero.Lane("CanGoBack"), 1);
        bagWorld.Set(bag, bags.Lane("Count"), 7);
        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            resolver.Resolve(world.View, new[] { bagWorld.View });
            var stride = resolver.Stride;
            int Value(int slot, int k) => values[slot * stride + k];
            Assert.Equal(Bits(6.2f), Value(player, 0));
            Assert.Equal(0, Value(player, 1));
            Assert.Equal(1, Value(player, 2));
            Assert.Equal(8, Value(player, 3));
            Assert.Equal(0, Value(player, 4));
            Assert.Equal(1, Value(goblin, 0));
            Assert.Equal(0, Value(goblin, 1));

            world.Set(player, hero.Lane("Dexterity"), 1000);
            world.Set(player, hero.Lane("Health"), 20);
            world.Set(player, hero.Lane("HandSlot"), 0);
            resolver.Resolve(world.View, new[] { bagWorld.View });
            Assert.Equal(Bits(12f), Value(player, 0));
            Assert.Equal(0, Value(player, 2));
            Assert.Equal(1, Value(player, 4));

            var reference = new ReferenceParams(hero, HeroKinds, others);
            var views = new Dictionary<string, ColumnView> { ["bags"] = bagWorld.View };
            var dump = reference.Dump(world.View, views);
            Assert.Contains("entity " + player + " player: jump_height = 12 <- 2 + 0.1 x Dexterity 1000 + 1 x ArmorBonus 3 - 0.5 x Weight 5, clamped to 1..12", dump);
            Assert.Contains("entity " + player + " player: hand_heavy = false <- hand.Weight 0, at least 10", dump);
            Assert.Contains("entity " + player + " player: bag_count = 8 <- 1 + 1 x bag.Count 7", dump);
            Assert.Contains("entity " + player + " player: low = true <- all(below(Health, MaxHealth, 30%), not event(Dead))", dump);
            Assert.Contains("entity " + goblin + " goblin: can_come_back = true <- eq(CanGoBack, 1)", dump);
        }
    }

    [Theory]
    [InlineData("\"anchors\": { \"hand\": { \"lane\": \"Nope\" } }", "timelines.anchors.hand.lane: unknown lane 'Nope'")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"from\": \"hand.Weight\", \"atLeast\": 1 } } }", "unknown anchor 'hand'")]
    [InlineData("\"params\": { \"p\": { \"ghost\": { \"add\": \"1\" } } }", "unknown template 'ghost'")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"add\": \"1\", \"when\": \"Health > 0\" } } }", "a source is one of")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"add\": \"0.1234567\" } } }", "is not a decimal")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"terms\": [[\"self.Health\", \"1001\"]] } } }", "-1000 to 1000")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"clamp\": [\"5\", \"1\"] } } }", "clamp low 5 is above high 1")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"terms\": [[\"self.Health\", \"1\"], [\"self.Health\", \"1\"], [\"self.Health\", \"1\"], [\"self.Health\", \"1\"], [\"self.Health\", \"1\"]] } } }", "at most 4 terms")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"terms\": [[\"Health\", \"1\"]] } } }", "is not self.Lane or anchor.Lane")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"when\": \"Mana > 0\" } } }", "unknown lane 'Mana'")]
    [InlineData("\"params\": { \"p\": { \"*\": { \"from\": \"self.Health\" } } }", "needs atLeast, atMost or both")]
    [InlineData("\"hud\": { \"lanes\": [\"Mana\"] }", "timelines.hud.lanes: unknown lane 'Mana'")]
    [InlineData("\"curve\": [1, 2]", "weave params use the keys anchors, params and hud")]
    public void BadSourcesAreNamed(string timelines, string expected)
    {
        var json = "{ \"lanes\": [ { \"name\": \"Health\", \"default\": 10 } ], \"channels\": [\"Hit\"], \"templates\": [ { \"name\": \"player\" } ], \"timelines\": { " + timelines + " } }";
        var error = Assert.Throws<PackException>(() => PackJson.Read(json).Compile());
        Assert.Contains(error.Problems, p => p.Contains(expected));
    }

    [Fact]
    public void KindsMustMatchSources()
    {
        using var hero = PackJson.Read(Hero).Compile();
        using var bags = PackJson.Read(Bags).Compile();
        var others = new Dictionary<string, CompiledPack> { ["bags"] = bags };
        var wrong = new[] { ParamKind.Bool, ParamKind.Float, ParamKind.Bool, ParamKind.Int, ParamKind.Bool };
        var error = Assert.Throws<PackException>(() => new ParamResolver(hero, wrong, 64, others));
        Assert.Contains(error.Problems, p => p.Contains("'jump_height' is a bool"));
        Assert.Contains(error.Problems, p => p.Contains("'can_come_back' is a float"));
        var missing = Assert.Throws<PackException>(() => new ParamResolver(hero, HeroKinds, 64));
        Assert.Contains(missing.Problems, p => p.Contains("pack 'bags', which was not given"));
    }

    [Fact]
    public void FloatRoundingIsCorrectAndMatchesReference()
    {
        Assert.Equal(Bits(16777216f), ParamKernel.FloatBits(16777217_000000));
        Assert.Equal(Bits(16777220f), ParamKernel.FloatBits(16777219_000000));
        Assert.Equal(Bits(0.1f), ParamKernel.FloatBits(100000));
        Assert.Equal(Bits(1e-6f), ParamKernel.FloatBits(1));
        Assert.Equal(Bits(-6.2f), ParamKernel.FloatBits(-6200000));
        Assert.Equal(Bits(9223372036854.775807f), ParamKernel.FloatBits(long.MaxValue));
        Assert.Equal(Bits(-9223372036854.775808f), ParamKernel.FloatBits(long.MinValue));
        var dice = new Dice(11);
        for (var i = 0; i < 400_000; i++)
        {
            var magnitude = dice.Range(0, 62);
            var micros = ((long)dice.Next(int.MaxValue) << 32 | (uint)dice.Next(int.MaxValue)) >> (62 - magnitude);
            micros = dice.Chance(50) ? -micros : micros;
            if (dice.Chance(25))
            {
                var odd = (long)dice.Range(1 << 23, (1 << 24) - 1) * 2 + 1;
                micros = odd * 15625 << (5 + dice.Range(-5, 18));
                micros = dice.Chance(50) ? -micros : micros;
            }

            Assert.Equal(ReferenceParams.FloatBits(micros), ParamKernel.FloatBits(micros));
        }
    }

    [Fact]
    public void IntRoundingIsHalfEvenAndSaturates()
    {
        var cases = new (long Micros, int Want)[]
        {
            (500000, 0), (1500000, 2), (2500000, 2), (2500001, 3), (-500000, 0), (-1500000, -2), (-2500000, -2), (-2500001, -3),
            (499999, 0), (-499999, 0), (long.MaxValue, int.MaxValue), (long.MinValue, int.MinValue), (2147483647_499999, int.MaxValue), (2147483647_500000, int.MaxValue),
        };
        foreach (var (micros, want) in cases)
        {
            Assert.Equal(want, ParamKernel.IntOf(micros));
            Assert.Equal(want, ReferenceParams.IntOf(micros));
        }

        var dice = new Dice(5);
        for (var i = 0; i < 200_000; i++)
        {
            var micros = ((long)dice.Next(int.MaxValue) << 32 | (uint)dice.Next(int.MaxValue)) >> dice.Range(0, 62);
            micros = dice.Chance(50) ? -micros : micros;
            micros = dice.Chance(20) ? micros / 500000 * 500000 : micros;
            Assert.Equal(ReferenceParams.IntOf(micros), ParamKernel.IntOf(micros));
        }
    }

    [Theory]
    [InlineData(1ul)]
    [InlineData(2ul)]
    [InlineData(3ul)]
    [InlineData(4ul)]
    [InlineData(5ul)]
    [InlineData(6ul)]
    [InlineData(7ul)]
    [InlineData(8ul)]
    public void RandomWorldsMatchReference(ulong seed)
    {
        var dice = new Dice(seed * 7919);
        var spec = RandomPacks.Build(seed);
        var laneNames = spec.Lanes.Select(l => l.Name).ToList();
        spec.Lanes.Add(new LaneSpec("Hand"));
        spec.Lanes.Add(new LaneSpec("Bag"));
        spec.Timelines.Anchors.Add(new ParamAnchor("hand", "Hand"));
        spec.Timelines.Anchors.Add(new ParamAnchor("bag", "Bag", "bags"));
        var events = spec.Rules.OfType<EventRule>().Select(e => e.Name).ToList();
        var paramCount = dice.Range(1, 6);
        var kinds = new ParamKind[paramCount];
        for (var p = 0; p < paramCount; p++)
        {
            kinds[p] = (ParamKind)dice.Next(3);
            var bool_ = kinds[p] == ParamKind.Bool || (kinds[p] == ParamKind.Int && dice.Chance(30));
            var targets = new List<string> { "*" };
            targets.AddRange(spec.Templates.Select(t => t.Name).Where(_ => dice.Chance(40)));
            foreach (var target in targets.Where((t, i) => i > 0 || dice.Chance(60)).DefaultIfEmpty("*"))
            {
                spec.Timelines.Params.Add(bool_ ? BoolSource(dice, "p" + p, target, laneNames, events) : NumberSource(dice, "p" + p, target, laneNames));
            }
        }

        using var pack = spec.Compile();
        using var bags = PackJson.Read(Bags).Compile();
        var others = new Dictionary<string, CompiledPack> { ["bags"] = bags };
        var resolved = pack.Params.Names.Select(n => kinds[int.Parse(n.Substring(1))]).ToArray();
        using var world = new ColumnWorld(pack, 320);
        using var bagWorld = new ColumnWorld(bags, 64);
        using var resolver = new ParamResolver(pack, resolved, world.Capacity, others);
        var reference = new ReferenceParams(pack, resolved, others);
        var bagSlots = Enumerable.Range(0, 20).Select(_ => bagWorld.Spawn(0)).ToList();
        foreach (var b in bagSlots)
        {
            bagWorld.Set(b, 0, Value(dice));
        }

        var slots = new List<int>();
        for (var i = 0; i < 200; i++)
        {
            slots.Add(world.Spawn(dice.Next(pack.TemplateNames.Count)));
        }

        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            for (var round = 0; round < 12; round++)
            {
                foreach (var slot in slots.Where(_ => dice.Chance(round == 0 ? 100 : 10)))
                {
                    world.Set(slot, pack.Lane(dice.Pick(laneNames)), Value(dice));
                    world.Set(slot, pack.Lane("Hand"), dice.Chance(70) ? dice.Pick(slots) + 1 : Value(dice));
                    world.Set(slot, pack.Lane("Bag"), dice.Chance(70) ? dice.Pick(bagSlots) + 1 : Value(dice));
                }

                if (round % 3 == 2)
                {
                    var gone = dice.Pick(slots);
                    world.Despawn(gone);
                    slots.Remove(gone);
                    slots.Add(world.Spawn(dice.Next(pack.TemplateNames.Count)));
                    world.Step();
                }

                resolver.Resolve(world.View, new[] { bagWorld.View });
                var views = new Dictionary<string, ColumnView> { ["bags"] = bagWorld.View };
                foreach (var slot in slots)
                {
                    var layout = resolver.LayoutOf(world.View.TemplateOf(slot));
                    for (var p = 0; p < pack.Params.Names.Count; p++)
                    {
                        var want = reference.Value(world.View, views, slot, p);
                        var k = layout.ToList().IndexOf(p);
                        Assert.Equal(want == null, k < 0);
                        if (want != null)
                        {
                            Assert.True(want.Value == rows[slot * resolver.Stride + k], "seed " + seed + " round " + round + " slot " + slot + " param " + pack.Params.Names[p] + ": want " + want + " got " + rows[slot * resolver.Stride + k]);
                        }
                    }
                }
            }
        }
    }

    const string Shapes = """
        {
          "lanes": [ { "name": "A", "default": 1 }, { "name": "B", "default": 2 }, { "name": "C", "default": 3 }, { "name": "D", "default": 4 }, { "name": "E", "default": 5 } ],
          "channels": ["Hit"],
          "templates": [ { "name": "full" }, { "name": "part" } ],
          "timelines": { "params": {
            "one": { "*": { "terms": [ ["self.A", "0.5"] ] } },
            "two": { "*": { "terms": [ ["self.A", "1.25"], ["self.B", "-3"] ], "add": "0.5" } },
            "three": { "*": { "terms": [ ["self.A", "0.1"], ["self.B", "0.01"], ["self.C", "-7.5"] ], "clamp": ["-500000000", "500000000"] } },
            "four": { "*": { "terms": [ ["self.A", "1"], ["self.B", "2"], ["self.C", "3"], ["self.D", "-0.000001"] ], "add": "-1.5" } },
            "flat": { "*": { "add": "2.5" } },
            "fourf": { "*": { "terms": [ ["self.A", "0.3"], ["self.B", "0.7"], ["self.C", "-0.9"], ["self.D", "999.999999"] ], "max": "1000" } }
          } }
        }
        """;

    static readonly ParamKind[] ShapeKinds = { ParamKind.Int, ParamKind.Float, ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Float };

    [Theory]
    [InlineData(21ul)]
    [InlineData(22ul)]
    [InlineData(23ul)]
    public void FullChunksAndEveryTermCountMatchReference(ulong seed)
    {
        using var pack = PackJson.Read(Shapes).Compile();
        using var world = new ColumnWorld(pack, 64 * 6);
        using var resolver = new ParamResolver(pack, ShapeKinds, world.Capacity);
        var reference = new ReferenceParams(pack, ShapeKinds);
        var dice = new Dice(seed);
        var slots = new List<int>();
        for (var i = 0; i < 64 * 2 + 9; i++)
        {
            slots.Add(world.Spawn(pack.Template("full")));
        }

        for (var i = 0; i < 40; i++)
        {
            slots.Add(world.Spawn(pack.Template("part")));
        }

        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            for (var round = 0; round < 4; round++)
            {
                foreach (var slot in slots)
                {
                    for (var lane = 0; lane < 5; lane++)
                    {
                        if (round == 0 || dice.Chance(15))
                        {
                            world.Set(slot, lane, Value(dice));
                        }
                    }
                }

                resolver.Resolve(world.View, default);
                foreach (var slot in slots)
                {
                    for (var p = 0; p < ShapeKinds.Length; p++)
                    {
                        Assert.True(reference.Value(world.View, null, slot, p) == rows[slot * resolver.Stride + p], "seed " + seed + " round " + round + " slot " + slot + " param " + pack.Params.Names[p]);
                    }
                }
            }
        }
    }

    [Theory]
    [InlineData(3ul)]
    [InlineData(17ul)]
    [InlineData(29ul)]
    [InlineData(101ul)]
    [InlineData(4099ul)]
    public void WholeNumberRulesMatchReference(ulong seed)
    {
        var dice = new Dice(seed * 104729);
        var lanes = new[] { "A", "B", "C", "D", "E" };
        var sources = new List<string>();
        var kinds = new List<ParamKind>();
        for (var p = 0; p < 8; p++)
        {
            var terms = new List<string>();
            var count = p < 5 ? p : dice.Range(0, 4);
            for (var t = 0; t < count; t++)
            {
                var times = dice.Next(4) switch { 0 => 1000, 1 => -1000, 2 => dice.Range(-3, 3), _ => dice.Range(-1000, 1000) };
                terms.Add("[\"self." + lanes[dice.Next(lanes.Length)] + "\", \"" + times + "\"]");
            }

            var parts = new List<string> { "\"terms\": [" + string.Join(", ", terms) + "]" };
            if (count == 0 || dice.Chance(60))
            {
                parts.Add("\"add\": \"" + (dice.Chance(30) ? (dice.Chance(50) ? 1000000000 : -1000000000) : dice.Range(-100000, 100000)) + "\"");
            }

            if (dice.Chance(50))
            {
                var low = dice.Chance(20) ? -1000000000 : dice.Range(-5000, 5000);
                var high = dice.Chance(20) ? 1000000000 : low + dice.Range(0, 5000);
                if (dice.Chance(70))
                {
                    parts.Add("\"min\": \"" + low + "\"");
                }

                if (dice.Chance(70))
                {
                    parts.Add("\"max\": \"" + high + "\"");
                }
            }

            sources.Add("\"w" + p + "\": { \"*\": { " + string.Join(", ", parts) + " } }");
            kinds.Add(ParamKind.Int);
        }

        sources.Add("\"half\": { \"*\": { \"terms\": [ [\"self.A\", \"0.5\"], [\"self.B\", \"3\"] ], \"add\": \"0.25\" } }");
        kinds.Add(ParamKind.Int);
        sources.Add("\"real\": { \"*\": { \"terms\": [ [\"self.C\", \"2\"] ], \"add\": \"1\" } }");
        kinds.Add(ParamKind.Float);
        var json = "{ \"lanes\": [ { \"name\": \"A\" }, { \"name\": \"B\" }, { \"name\": \"C\" }, { \"name\": \"D\" }, { \"name\": \"E\" } ], \"channels\": [\"Hit\"], \"templates\": [ { \"name\": \"full\" }, { \"name\": \"part\" } ], \"timelines\": { \"params\": { " + string.Join(", ", sources) + " } } }";
        using var pack = PackJson.Read(json).Compile();
        var shape = kinds.ToArray();
        using var world = new ColumnWorld(pack, 64 * 6);
        using var resolver = new ParamResolver(pack, shape, world.Capacity);
        var reference = new ReferenceParams(pack, shape);
        var slots = new List<int>();
        for (var i = 0; i < 64 * 2 + 9; i++)
        {
            slots.Add(world.Spawn(pack.Template("full")));
        }

        for (var i = 0; i < 40; i++)
        {
            slots.Add(world.Spawn(pack.Template("part")));
        }

        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            for (var round = 0; round < 5; round++)
            {
                foreach (var slot in slots)
                {
                    for (var lane = 0; lane < lanes.Length; lane++)
                    {
                        if (round == 0 || dice.Chance(20))
                        {
                            world.Set(slot, lane, Value(dice));
                        }
                    }
                }

                resolver.Resolve(world.View, default);
                foreach (var slot in slots)
                {
                    for (var p = 0; p < shape.Length; p++)
                    {
                        Assert.True(reference.Value(world.View, null, slot, p) == rows[slot * resolver.Stride + p], "seed " + seed + " round " + round + " slot " + slot + " param " + pack.Params.Names[p]);
                    }
                }
            }
        }
    }

    const string Ranges = """
        {
          "lanes": [ { "name": "A" }, { "name": "B" }, { "name": "C" }, { "name": "D" }, { "name": "E" } ],
          "channels": ["Hit"],
          "templates": [ { "name": "full" }, { "name": "part" } ],
          "timelines": { "params": {
            "top": { "*": { "terms": [ ["self.A", "1000"] ], "add": "647" } },
            "bottom": { "*": { "terms": [ ["self.A", "-1000"] ], "add": "-647" } },
            "lowest": { "*": { "terms": [ ["self.A", "-1000"] ], "add": "-648" } },
            "pair": { "*": { "terms": [ ["self.B", "3"], ["self.C", "-2"] ], "add": "5", "min": "-50", "max": "50" } },
            "half": { "*": { "terms": [ ["self.A", "0.5"] ], "add": "0.25" } },
            "four": { "*": { "terms": [ ["self.A", "1"], ["self.B", "-7"], ["self.C", "1000"], ["self.D", "-1000"] ], "add": "-1000000000", "max": "1000000000" } },
            "flat": { "*": { "add": "12" } },
            "real": { "*": { "terms": [ ["self.E", "2"] ], "add": "1" } },
            "three": { "*": { "terms": [ ["self.D", "2"], ["self.E", "3"], ["self.A", "-4"] ], "min": "-1000000000" } }
          } }
        }
        """;

    static readonly ParamKind[] RangeKinds = { ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Int, ParamKind.Float, ParamKind.Int };

    [Theory]
    [InlineData(5ul)]
    [InlineData(23ul)]
    [InlineData(977ul)]
    public void WholeNumberRulesOnSmallAndExtremeChunksMatchReference(ulong seed)
    {
        using var pack = PackJson.Read(Ranges).Compile();
        using var world = new ColumnWorld(pack, 64 * 6);
        using var resolver = new ParamResolver(pack, RangeKinds, world.Capacity);
        var reference = new ReferenceParams(pack, RangeKinds);
        var dice = new Dice(seed);
        var slots = new List<int>();
        for (var i = 0; i < 64 * 3 + 9; i++)
        {
            slots.Add(world.Spawn(pack.Template("full")));
        }

        for (var i = 0; i < 40; i++)
        {
            slots.Add(world.Spawn(pack.Template("part")));
        }

        var dead = new HashSet<int>();
        int Pick(int slot, int lane, int round)
        {
            var small = dice.Range(-100, 100);
            switch ((slot / 64 + round) % 4)
            {
                case 0:
                    return small;
                case 1:
                    return Value(dice);
                case 2:
                    return slot % 64 == 17 ? (dice.Chance(50) ? int.MaxValue : int.MinValue) : small;
                default:
                    return lane == 0 ? (dice.Chance(50) ? 1 : -1) * (dice.Chance(70) ? 2147483 : 2147484) : lane == 2 || lane == 3 ? dice.Range(-2147, 2147) * 1000 : small;
            }
        }

        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            for (var round = 0; round < 8; round++)
            {
                foreach (var slot in slots.Where(s => !dead.Contains(s)))
                {
                    for (var lane = 0; lane < 5; lane++)
                    {
                        world.Set(slot, lane, Pick(slot, lane, round));
                    }
                }

                if (round == 3)
                {
                    foreach (var slot in slots.Where((s, i) => i % 7 == 3))
                    {
                        world.Despawn(slot);
                        dead.Add(slot);
                    }
                }

                resolver.Resolve(world.View, default);
                foreach (var slot in slots.Where(s => !dead.Contains(s)))
                {
                    for (var p = 0; p < RangeKinds.Length; p++)
                    {
                        Assert.True(reference.Value(world.View, null, slot, p) == rows[slot * resolver.Stride + p], "seed " + seed + " round " + round + " slot " + slot + " param " + pack.Params.Names[p]);
                    }
                }
            }
        }
    }

    [Fact]
    public void ChunkSplitOrderAndThreadsDoNotChangeRows()
    {
        using var pack = PackJson.Read(Shapes).Compile();
        using var world = new ColumnWorld(pack, 64 * 40);
        var dice = new Dice(77);
        for (var i = 0; i < 64 * 30 + 17; i++)
        {
            var slot = world.Spawn(dice.Next(2));
            for (var lane = 0; lane < 5; lane++)
            {
                world.Set(slot, lane, Value(dice));
            }
        }

        using var whole = new ParamResolver(pack, ShapeKinds, world.Capacity);
        using var split = new ParamResolver(pack, ShapeKinds, world.Capacity);
        using var threaded = new ParamResolver(pack, ShapeKinds, world.Capacity);
        var a = new int[world.Capacity * whole.Stride];
        var b = new int[world.Capacity * whole.Stride];
        var c = new int[world.Capacity * whole.Stride];
        fixed (int* ra = a, rb = b, rc = c)
        {
            whole.Bind(ra, whole.Stride);
            split.Bind(rb, split.Stride);
            threaded.Bind(rc, threaded.Stride);
            whole.Resolve(world.View, default);
            var chunks = world.View.ChunkCount;
            var cuts = new[] { 0, 1, 2, 7, 8, 19, 33, chunks };
            for (var i = cuts.Length - 2; i >= 0; i--)
            {
                split.Resolve(world.View, default, cuts[i], cuts[i + 1] - cuts[i]);
            }

            var view = world.View;
            Parallel.For(0, chunks, new ParallelOptions { MaxDegreeOfParallelism = 4 }, chunk => threaded.Resolve(view, default, chunk, 1));
        }

        Assert.Equal(a, b);
        Assert.Equal(a, c);
    }

    [Fact]
    public void UnchangedChunksAreSkippedUntilInvalidated()
    {
        const string Flags = """
            { "lanes": [ { "name": "Flag", "default": 0 }, { "name": "Other", "default": 0 } ], "channels": ["Hit"], "templates": [ { "name": "t" } ],
              "timelines": { "params": { "flag": { "*": { "when": "Flag == 1" } } } } }
            """;
        using var pack = PackJson.Read(Flags).Compile();
        using var world = new ColumnWorld(pack, 128);
        using var resolver = new ParamResolver(pack, new[] { ParamKind.Bool }, world.Capacity);
        var slot = world.Spawn(0);
        world.Set(slot, pack.Lane("Flag"), 1);
        var values = new int[world.Capacity * resolver.Stride];
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            resolver.Resolve(world.View, default);
            Assert.Equal(1, rows[slot]);
            rows[slot] = 99;
            resolver.Resolve(world.View, default);
            Assert.Equal(99, rows[slot]);
            world.Set(slot, pack.Lane("Other"), 5);
            world.Set(slot, pack.Lane("Flag"), 1);
            resolver.Resolve(world.View, default);
            Assert.Equal(99, rows[slot]);
            world.Set(slot, pack.Lane("Flag"), 2);
            resolver.Resolve(world.View, default);
            Assert.Equal(0, rows[slot]);
            var second = world.Spawn(0);
            world.Set(second, pack.Lane("Flag"), 1);
            rows[slot] = 99;
            resolver.Resolve(world.View, default);
            Assert.Equal(0, rows[slot]);
            Assert.Equal(1, rows[second]);
            rows[slot] = 99;
            resolver.Invalidate();
            resolver.Resolve(world.View, default);
            Assert.Equal(0, rows[slot]);
        }
    }

    [Fact]
    public void WarmResolveAllocatesNothing()
    {
        using var hero = PackJson.Read(Hero).Compile();
        using var bags = PackJson.Read(Bags).Compile();
        using var world = new ColumnWorld(hero, 4096);
        using var bagWorld = new ColumnWorld(bags, 64);
        using var resolver = new ParamResolver(hero, HeroKinds, world.Capacity, new Dictionary<string, CompiledPack> { ["bags"] = bags });
        for (var i = 0; i < 4000; i++)
        {
            world.Spawn(i % 3);
        }

        var values = GC.AllocateArray<int>(world.Capacity * resolver.Stride, true);
        var others = new[] { bagWorld.View };
        fixed (int* rows = values)
        {
            resolver.Bind(rows, resolver.Stride);
            var least = long.MaxValue;
            for (var window = 0; window < 3; window++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                Churn(resolver, world, others);
                least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
            }

            Assert.Equal(0, least);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    static void Churn(ParamResolver resolver, ColumnWorld world, ColumnView[] others)
    {
        for (var i = 0; i < 200; i++)
        {
            resolver.Invalidate();
            resolver.Resolve(world.View, others);
        }
    }

    static int Value(Dice dice) => dice.Next(4) switch
    {
        0 => dice.Range(-5, 60),
        1 => dice.Chance(50) ? int.MaxValue - dice.Next(3) : int.MinValue + dice.Next(3),
        2 => dice.Next(int.MaxValue) - (dice.Chance(50) ? int.MaxValue : 0),
        _ => dice.Range(-1000, 1000),
    };

    static string Decimal(Dice dice, long limit)
    {
        var micros = dice.Next(3) switch
        {
            0 => (long)dice.Range(-20, 20) * 250000,
            1 => (long)dice.Range(-1000, 1000) * dice.Range(1, 1000),
            _ => ((long)dice.Next(int.MaxValue) << 31 | (uint)dice.Next(int.MaxValue)) % (limit + 1) * (dice.Chance(50) ? -1 : 1),
        };
        return ParamRule.Decimal(Math.Clamp(micros, -limit, limit));
    }

    static ParamSource NumberSource(Dice dice, string param, string template, List<string> lanes)
    {
        var source = new ParamSource(param, template);
        var terms = dice.Range(0, 4);
        for (var t = 0; t < terms; t++)
        {
            var from = dice.Next(5) switch
            {
                0 => "hand." + dice.Pick(lanes),
                1 => "bag.Count",
                _ => "self." + dice.Pick(lanes),
            };
            source.Terms.Add(new ParamTerm(from, Decimal(dice, ParamRule.TimesLimit)));
        }

        source.Add = dice.Chance(70) ? Decimal(dice, ParamRule.AddLimit) : null;
        if (dice.Chance(50))
        {
            var a = long.Parse(Decimal(dice, 1000).Split('.')[0]) * ParamRule.Micros;
            var b = a + dice.Range(0, 2000) * ParamRule.Micros / 4;
            source.Min = dice.Chance(80) ? ParamRule.Decimal(a) : null;
            source.Max = dice.Chance(80) ? ParamRule.Decimal(b) : null;
        }

        source.Add ??= terms == 0 && source.Min == null && source.Max == null ? "0" : null;
        return source;
    }

    static ParamSource BoolSource(Dice dice, string param, string template, List<string> lanes, List<string> events)
    {
        var source = new ParamSource(param, template);
        if (dice.Chance(40))
        {
            source.From = dice.Next(3) switch { 0 => "hand." + dice.Pick(lanes), 1 => "bag.Count", _ => "self." + dice.Pick(lanes) };
            source.AtLeast = dice.Chance(70) ? dice.Range(-10, 60) : null;
            source.AtMost = dice.Chance(70) || source.AtLeast == null ? (source.AtLeast ?? 0) + dice.Range(0, 60) : null;
            return source;
        }

        var atoms = new List<Cond>();
        for (var a = dice.Range(1, 3); a > 0; a--)
        {
            Cond atom = dice.Next(5) switch
            {
                0 when events.Count > 0 => dice.Chance(50) ? Cond.Event(dice.Pick(events)) : Cond.Entered(dice.Pick(events)),
                1 => Cond.Below(dice.Pick(lanes), dice.Pick(lanes), dice.Range(0, 100)),
                2 => Cond.Bit(dice.Pick(lanes), dice.Range(0, 31)),
                3 => Cond.Compare((CondOp)dice.Next(6), dice.Pick(lanes), dice.Pick(lanes)),
                _ => Cond.Compare((CondOp)dice.Next(6), dice.Pick(lanes), dice.Range(-10, 60)),
            };
            atoms.Add(dice.Chance(30) ? Cond.Not(atom) : atom);
        }

        source.When = atoms.Count == 1 ? atoms[0] : Cond.All(atoms.ToArray());
        return source;
    }
}
