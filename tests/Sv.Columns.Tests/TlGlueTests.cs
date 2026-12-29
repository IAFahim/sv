using Sv.Pack;

namespace Sv.Columns.Tests;

public sealed class TlGlueTests
{
    const string EntitiesPackage = "packages/com.sv.columns.entities";

    static string Root
    {
        get
        {
            var folder = AppContext.BaseDirectory;
            while (folder != null && !Directory.Exists(Path.Combine(folder, EntitiesPackage)))
            {
                folder = Path.GetDirectoryName(folder);
            }

            Assert.NotNull(folder);
            return folder!;
        }
    }

    static string Repo(string path) => Path.Combine(Root, path);

    static string TestPack() => File.ReadAllText(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestGlue/Pack~/arena-tl.json"));

    static bool Rewrite => Environment.GetEnvironmentVariable("SV_UPDATE_GLUE") == "1";

    static void RewriteOrCompare(string path, string emitted)
    {
        if (Rewrite)
        {
            File.WriteAllText(path, emitted);
            return;
        }

        Assert.Equal(File.ReadAllText(path).Replace("\r\n", "\n"), emitted);
    }

    static string WithTimelines(string timelines)
    {
        var arena = File.ReadAllText(Repo("packs/columns/arena.json")).TrimEnd();
        return arena.Substring(0, arena.Length - 1).TrimEnd() + ",\n  \"timelines\": " + timelines + "\n}\n";
    }

    static string Problems(string json)
    {
        var pack = PackJson.Read(json);
        var error = Assert.Throws<PackException>(() => pack.Compile().Dispose());
        return string.Join("\n", error.Problems);
    }

    [Fact]
    public void The_clock_test_cells_are_the_generated_entities_glue()
    {
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestGlue/GlueEntities.g.cs"), ColumnsGlue.EmitEntities(PackJson.Read(TestPack()), "Sv.Columns.Entities.Tests"));
    }

    [Fact]
    public void The_tl_test_glue_is_the_generated_tl_and_entities_glue()
    {
        var pack = PackJson.Read(TestPack());
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TlTestGlue/Glue.g.cs"), ColumnsGlue.Emit(pack, "Sv.Columns.Entities.TlTests", true));
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TlTestGlue/GlueEntities.g.cs"), ColumnsGlue.EmitEntities(pack, "Sv.Columns.Entities.TlTests"));
    }

    [Fact]
    public void Every_listed_card_and_outbox_channel_gets_a_cell_a_registration_a_kind_a_clip_and_a_track()
    {
        var pack = PackJson.Read(TestPack());
        var tl = ColumnsGlue.Emit(pack, "Game", true);
        var entities = ColumnsGlue.EmitEntities(pack, "Game");
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsCardSystem<global::Game.Glue.PoisonCard>))", entities);
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsOutboxSystem<global::Game.Glue.FireOut>))", entities);
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsOutboxSystem<global::Game.Glue.HealingOut>))", entities);
        Assert.Contains("public string Card => \"poison\";", entities);
        Assert.Contains("public string TargetLane => \"Aim\";", entities);
        Assert.Contains("public string TargetLane => \"\";", entities);
        Assert.Contains("Event = pack.Event(\"LowHealth\"), Timeline = findTimeline(\"poison\")", entities);
        foreach (var type in new[] { "PoisonCardFeed", "PoisonCardClip", "PoisonCardTrack", "FireFeed", "FireClip", "FireTrack", "HealingFeed", "HealingClip", "HealingTrack" })
        {
            Assert.Contains("public struct " + type, tl);
        }

        Assert.Contains("frame.Has(FrameFlags.ClipStart) && !frame.IsBackward ? frame.Clip.Level : 0", tl);
        Assert.Contains("[TlClip(\"Game/poison card\")]", tl);
        Assert.Contains("[TlClip(\"Game/Fire\")]", tl);
    }

    [Fact]
    public void With_the_unity_host_the_cell_fields_live_in_the_entities_file_so_cells_work_without_tl()
    {
        var pack = PackJson.Read(TestPack());
        var unity = ColumnsGlue.Files(pack, "Game", true);
        Assert.Equal(new[] { ColumnsGlue.FileName, ColumnsGlue.EntitiesFileName }, unity.Select(file => file.Name));
        Assert.Contains("public partial struct PoisonCard { }", unity[0].Text);
        Assert.Contains("public int Value;", unity[1].Text);
        var plain = ColumnsGlue.Files(pack, "Game", false);
        Assert.Single(plain);
        Assert.Contains("public partial struct PoisonCard { public int Value; }", plain[0].Text);
        Assert.Contains("public partial struct FireOut { public int Value; }", plain[0].Text);
    }

    [Fact]
    public void The_plain_host_gets_a_timeline_requests_class_and_the_unity_host_gets_rules_for_the_request_system()
    {
        var pack = PackJson.Read(TestPack());
        var plain = ColumnsGlue.Emit(pack, "Game", false);
        Assert.Contains("public sealed class TimelineRequests", plain);
        Assert.Contains("public void Apply(PlaybackTable players, global::Sv.Columns.ColumnWorld world)", plain);
        Assert.Contains("\"LowHealth\",", plain);
        Assert.Contains("\"poison\",", plain);
        Assert.Contains("players.Start(slot, resolved[i]);", plain);
        Assert.Contains("players.Stop(slot, resolved[i]);", plain);
        Assert.DoesNotContain("TimelineRequests", ColumnsGlue.Emit(pack, "Game", true));
        Assert.DoesNotContain("TimelineRequests", ColumnsGlue.Emit(PackJson.Read(File.ReadAllText(Repo("packs/columns/arena.json"))), "Game", false));
    }

    [Fact]
    public void A_hud_becomes_one_struct_with_its_lanes_percents_and_the_pack_events()
    {
        var pack = PackJson.Read(File.ReadAllText(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json")));
        pack.Compile().Dispose();
        var entities = ColumnsGlue.EmitEntities(pack, "Sv.Columns.Entities.HudTests");
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/GlueEntities.g.cs"), entities);
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.HudTests.Glue.Hud>))", entities);
        Assert.Contains("[global::Unity.Properties.GeneratePropertyBag]", entities);
        Assert.Contains("public int Health;", entities);
        Assert.Contains("public int Shield;", entities);
        Assert.Contains("public float Health_Percent;", entities);
        Assert.Contains("public bool Dead;", entities);
        Assert.Contains("public bool LowHealth;", entities);
        Assert.Contains("public string Lanes => \"Health,MaxHealth,Shield\";", entities);
        Assert.Contains("public string Events => \"Dead,LowHealth\";", entities);
        Assert.Contains("Health_Percent = lane1 == 0 ? 0f : (float)lane0 / lane1;", entities);
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.HudTests.Glue.WeaveHud>))", entities);
        Assert.Contains("public Hud Self;", entities);
        Assert.Contains("public Hud Hand;", entities);
        Assert.Contains("public bool HasHand;", entities);
        Assert.Contains("public string Anchors => \"HandSlot\";", entities);
        Assert.Contains("if (HasHand) Hand.Read(view, at0, lanes, events, anchors);", entities);
        Assert.DoesNotContain("ColumnsHudSystem", ColumnsGlue.EmitEntities(PackJson.Read(TestPack()), "Game"));
    }

    [Fact]
    public void GeneratedHudSchemaIncludesFormulasAndRowsEvenWhenTheLanesMatch()
    {
        var json = File.ReadAllText(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json"));
        var original = PackJson.Read(json);
        var changed = PackJson.Read(json);
        var hud = changed.Timelines.Hud;
        var percent = hud.Percent[0];
        var originalSchema = HudSpec.SchemaOf(original);
        Assert.Equal(originalSchema, HudSpec.SchemaOf(changed));

        hud.Percent[0] = new HudPercent(percent.Lane, "Shield");
        var changedFormula = HudSpec.SchemaOf(changed);
        Assert.NotEqual(originalSchema, changedFormula);
        Assert.Contains("ColumnsHudSchemaAttribute(\"" + changedFormula + "\"", ColumnsGlue.EmitEntities(changed, "Game"));

        hud.Percent[0] = percent;
        var row = hud.Rows[0];
        hud.Rows[0] = new HudRows(row.Name, "HandSlot");
        Assert.NotEqual(originalSchema, HudSpec.SchemaOf(changed));
    }

    [Fact]
    public void A_percent_of_a_lane_the_hud_does_not_list_reads_it_without_a_field()
    {
        var pack = PackJson.Read(WithTimelines("{ \"hud\": { \"percent\": [[\"Shield\", \"MaxHealth\"]] } }"));
        var entities = ColumnsGlue.EmitEntities(pack, "Game");
        Assert.Contains("public string Lanes => \"Shield,MaxHealth\";", entities);
        Assert.Contains("Shield_Percent = lane1 == 0 ? 0f : (float)lane0 / lane1;", entities);
        Assert.DoesNotContain("public int Shield;", entities);
        Assert.DoesNotContain("public int MaxHealth;", entities);
    }

    [Fact]
    public void Two_percents_of_one_lane_would_share_a_field_so_they_are_refused()
    {
        var pack = PackJson.Read(WithTimelines("{ \"hud\": { \"percent\": [[\"Health\", \"MaxHealth\"], [\"Health\", \"Shield\"]] } }"));
        var error = Assert.Throws<PackException>(() => ColumnsGlue.Files(pack, "Game", true));
        Assert.Contains("timelines.hud: percent 'Health' of 'MaxHealth' and percent 'Health' of 'Shield' both become the hud field Health_Percent; rename one", error.Problems);
    }

    [Fact]
    public void An_anchor_that_would_share_a_weave_hud_field_is_refused()
    {
        var json = WithTimelines("{ \"anchors\": { \"Self\": { \"lane\": \"Shield\" } }, \"hud\": { \"lanes\": [\"Health\"] } }");
        var pack = PackJson.Read(json);
        var error = Assert.Throws<PackException>(() => ColumnsGlue.Files(pack, "Game", true));
        Assert.Contains("timelines.hud: the entity itself and anchor 'Self' both become the weave hud field Self; rename one", error.Problems);
    }

    [Fact]
    public void Hud_rows_become_a_buffer_of_the_hud_read_from_each_item_whose_owner_lane_holds_the_slot()
    {
        var pack = PackJson.Read(File.ReadAllText(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json")));
        pack.Compile().Dispose();
        var entities = ColumnsGlue.EmitEntities(pack, "Sv.Columns.Entities.HudTests");
        Assert.Contains("RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudRowsSystem<global::Sv.Columns.Entities.HudTests.Glue.BackpackRow>))", entities);
        Assert.Contains("public partial struct BackpackRow : global::Unity.Entities.IBufferElementData, global::Sv.Columns.Entities.IColumnsHudRow", entities);
        Assert.Contains("public Hud Item;", entities);
        Assert.Contains("public int Slot;", entities);
        Assert.Contains("public string Owner => \"Owner\";", entities);
        Assert.Contains("Item.Read(view, slot, lanes, events, default(global::Unity.Collections.FixedList32Bytes<int>));", entities);
        using var compiled = pack.Compile();
        Assert.Contains("hud rows backpack: the live entities whose Owner holds the shown entity's slot + 1", compiled.Params.Dump(compiled));
    }

    [Fact]
    public void With_the_assembly_name_the_glue_adds_a_weave_hud_screen_and_a_row_template_whose_data_source_types_ui_builder_lists()
    {
        var pack = PackJson.Read(File.ReadAllText(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json")));
        var files = ColumnsGlue.Files(pack, "Sv.Columns.Entities.HudTests", true, "Sv.Columns.Entities.TestHud");
        var screen = files.Find(file => file.Name == "WeaveHud.uxml")!.Text;
        var row = files.Find(file => file.Name == "BackpackRow.uxml")!.Text;
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/WeaveHud.uxml"), screen);
        RewriteOrCompare(Repo(EntitiesPackage + "/Sv.Columns.Entities.TestHud/Pack~/BackpackRow.uxml"), row);
        Assert.Contains("<ui:VisualElement name=\"weave-hud\" data-source-type=\"Sv.Columns.Entities.HudTests.Glue.WeaveHud, Sv.Columns.Entities.TestHud\">", screen);
        Assert.Contains("<ui:VisualElement name=\"hand\" data-source-path=\"Hand\" />", screen);
        Assert.Contains("<ui:ListView name=\"backpack\" />", screen);
        Assert.Contains("data-source-type=\"Sv.Columns.Entities.HudTests.Glue.BackpackRow, Sv.Columns.Entities.TestHud\"", row);
        Assert.Contains("data-source-path=\"Item\"", row);
        Assert.DoesNotContain(ColumnsGlue.Files(pack, "Sv.Columns.Entities.HudTests", true), file => file.Name.EndsWith(".uxml", StringComparison.Ordinal));
    }

    [Fact]
    public void Hud_rows_need_a_known_owner_lane_the_hud_lanes_and_their_own_type_name()
    {
        Assert.Contains("timelines.hud.rows.backpack: unknown lane 'Nope'", Problems(WithTimelines("{ \"hud\": { \"lanes\": [\"Health\"], \"rows\": { \"backpack\": { \"owner\": \"Nope\" } } } }")));
        Assert.Contains("timelines.hud.rows: a row shows the hud lanes of one item; list them in timelines.hud.lanes", Problems(WithTimelines("{ \"hud\": { \"rows\": { \"backpack\": { \"owner\": \"Shield\" } } } }")));
        var other = Assert.Throws<PackException>(() => PackJson.Read(WithTimelines("{ \"hud\": { \"lanes\": [\"Health\"], \"rows\": { \"backpack\": { \"owner\": \"Shield\", \"pack\": \"bags\" } } } }")));
        Assert.Contains(other.Problems, problem => problem.Contains("pack.timelines.hud.rows.backpack") && problem.Contains("pack"));
        var twice = PackJson.Read(WithTimelines("{ \"hud\": { \"lanes\": [\"Health\"], \"rows\": { \"bag\": { \"owner\": \"Shield\" }, \"Bag\": { \"owner\": \"Shield\" } } } }"));
        var error = Assert.Throws<PackException>(() => ColumnsGlue.Files(twice, "Game", true));
        Assert.Contains("timelines: hud rows 'bag' and hud rows 'Bag' both become the glue type BagRow; rename one", error.Problems);
    }

    [Fact]
    public void A_pack_without_timelines_emits_empty_glue_and_reads_as_before()
    {
        var arena = PackJson.Read(File.ReadAllText(Repo("packs/columns/arena.json")));
        Assert.Empty(arena.Timelines.Cards);
        Assert.Empty(arena.Timelines.Outbox);
        Assert.Empty(arena.Timelines.Starts);
        var entities = ColumnsGlue.EmitEntities(arena, "Game");
        Assert.DoesNotContain("RegisterGenericSystemType", entities);
        Assert.DoesNotContain("TimelineRules", entities);
    }

    [Fact]
    public void The_timelines_section_reads_into_the_pack_and_does_not_change_the_compiled_world()
    {
        var pack = PackJson.Read(TestPack());
        Assert.Equal(new[] { "poison" }, pack.Timelines.Cards);
        Assert.Equal(new[] { "Fire", "Healing" }, pack.Timelines.Outbox.Select(outbox => outbox.Channel));
        Assert.Equal("Aim", pack.Timelines.Outbox[0].Target);
        Assert.Null(pack.Timelines.Outbox[1].Target);
        Assert.Equal("LowHealth", pack.Timelines.Starts[0].Event);
        Assert.Equal("poison", pack.Timelines.Starts[0].Timeline);
        var json = File.ReadAllText(Repo("packs/columns/arena.json"));
        using var plain = PackJson.Read(json).Compile();
        using var glued = PackJson.Read(WithTimelines("{ \"cards\": [\"poison\"], \"outbox\": [{ \"channel\": \"Fire\" }] }")).Compile();
        using var left = new ColumnWorld(plain, 1024);
        using var right = new ColumnWorld(glued, 1024);
        foreach (var template in plain.TemplateNames)
        {
            Assert.Equal(left.Spawn(plain.Template(template)), right.Spawn(glued.Template(template)));
        }

        for (var frame = 0; frame < 6; frame++)
        {
            left.Writer(0).Send(frame % 4, plain.Channel("Fire"), 7 + frame);
            right.Writer(0).Send(frame % 4, glued.Channel("Fire"), 7 + frame);
            left.Step();
            right.Step();
            Assert.Equal(left.Digest(), right.Digest());
        }
    }

    [Theory]
    [InlineData("{ \"cards\": [\"frozen\"] }", "timelines.cards[0]: unknown card 'frozen'")]
    [InlineData("{ \"cards\": [\"poison\", \"poison\"] }", "timelines.cards[1]: card 'poison' is listed twice")]
    [InlineData("{ \"outbox\": [{ \"channel\": \"Ice\" }] }", "timelines.outbox[0]: unknown channel 'Ice'")]
    [InlineData("{ \"outbox\": [{ \"channel\": \"Fire\" }, { \"channel\": \"Fire\" }] }", "timelines.outbox[1]: channel 'Fire' is listed twice")]
    [InlineData("{ \"outbox\": [{ \"channel\": \"Fire\", \"target\": \"Nowhere\" }] }", "timelines.outbox[0].target: unknown lane 'Nowhere'")]
    [InlineData("{ \"starts\": [{ \"event\": \"Stunned\", \"timeline\": \"stun\" }] }", "timelines.starts[0]: unknown event 'Stunned'")]
    [InlineData("{ \"starts\": [{ \"event\": \"Dead\", \"timeline\": \"\" }] }", "timelines.starts[0]: a start names its timeline")]
    public void Every_timelines_entry_must_name_something_the_pack_declares(string timelines, string problem)
    {
        Assert.Contains(problem, Problems(WithTimelines(timelines)));
    }

    [Theory]
    [InlineData("{ \"card\": [\"poison\"] }", "pack.timelines: unknown key 'card' (expected cards, outbox, starts)")]
    [InlineData("{ \"outbox\": [{ \"channel\": \"Fire\", \"aim\": \"Kind\" }] }", "pack.timelines.outbox[0]: unknown key 'aim' (expected channel, target)")]
    [InlineData("[]", "pack.timelines: expected an object")]
    public void The_timelines_section_rejects_unknown_shapes(string timelines, string problem)
    {
        var error = Assert.Throws<PackException>(() => PackJson.Read(WithTimelines(timelines)));
        Assert.Contains(problem, error.Problems);
    }

    [Theory]
    [InlineData("pack.json", true)]
    [InlineData("packs/columns/arena.json", true)]
    [InlineData("tests/Sv.Kernels.NorthStar3/pack", false)]
    [InlineData("values.sv.json", false)]
    [InlineData("Generated/pack.svb", false)]
    public void Sv_pack_treats_a_json_file_as_a_v4_column_pack(string path, bool columns)
    {
        Assert.Equal(columns, ColumnsGlue.IsColumnPack(path));
    }
}
