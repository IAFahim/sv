using System;
using System.Collections.Generic;
using Sv.Columns;
using Sv.Rules.Emit;

namespace Sv.Pack
{
    public static class ColumnsGlue
    {
        public const string FileName = TlGlueEmitter.FileName;
        public const string EntitiesFileName = TlGlueEmitter.EntitiesFileName;
        public const string CardSuffix = "Card";
        public const string OutSuffix = TlGlueEmitter.OutSuffix;
        public const string FeedSuffix = TlGlueEmitter.FeedSuffix;
        public const string ClipSuffix = TlGlueEmitter.ClipSuffix;
        public const string TrackSuffix = TlGlueEmitter.TrackSuffix;

        public static bool IsColumnPack(string path) =>
            path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) && !path.EndsWith(".sv.json", StringComparison.OrdinalIgnoreCase);

        public static string CardCell(string card) => Pascal(card) + CardSuffix;

        public static string DumpParams(string json, string? set, string? ints)
        {
            using var pack = PackJson.Read(json).Compile();
            var sources = pack.Params;
            var asInt = new HashSet<string>((ints ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            var kinds = new ParamKind[sources.Names.Count];
            foreach (var rule in sources.Rules)
            {
                kinds[rule.Param] = asInt.Contains(sources.Names[rule.Param]) ? ParamKind.Int : rule.IsBool ? ParamKind.Bool : ParamKind.Float;
            }

            using var world = new ColumnWorld(pack, Math.Max(1, pack.TemplateNames.Count) * 64);
            var views = new Dictionary<string, ColumnView>();
            for (var t = 0; t < pack.TemplateNames.Count; t++)
            {
                var slot = world.Spawn(t);
                foreach (var pair in (set ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split('=');
                    if (parts.Length != 2 || !int.TryParse(parts[1], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out var value))
                    {
                        throw new ArgumentException("--set takes Lane=whole number pairs, not '" + pair + "'");
                    }

                    world.Set(slot, pack.Lane(parts[0]), value);
                }
            }

            return sources.Dump(pack) + new ReferenceParams(pack, kinds).Dump(world.View, views);
        }

        public static string OutboxCell(string channel) => Pascal(channel) + OutSuffix;

        public static string Emit(ColumnPack pack, string rootNamespace, bool entities)
        {
            var code = new CodeWriter();
            var glue = pack.Timelines;
            code.Line("using Tl;");
            code.Blank();
            code.Open("namespace " + rootNamespace + ".Glue");
            var first = true;
            foreach (var card in glue.Cards)
            {
                if (!first)
                {
                    code.Blank();
                }

                first = false;
                var cell = CardCell(card);
                var feed = cell + FeedSuffix;
                var clip = cell + ClipSuffix;
                State(code, cell, entities);
                code.Blank();
                code.Line("[TlKind]");
                code.Open("public struct " + feed);
                code.Line("public static void Combine(ref int total, in int next) => total = next > total ? next : total;");
                code.Blank();
                code.Line("public static void Apply(in int total, ref " + cell + " card) => card.Value = total > card.Value ? total : card.Value;");
                code.Close();
                code.Blank();
                code.Line("[TlClip(" + Names.Literal(rootNamespace + "/" + card + " card") + ")]");
                code.Line("public struct " + clip + " { public int Level; }");
                code.Blank();
                code.Open("public struct " + cell + TrackSuffix + " : ITlTrack<" + clip + ">");
                code.Line("[Feeds(typeof(" + feed + "))]");
                code.Line("public static int Tick(in TlFrame<" + clip + "> frame) => frame.Has(FrameFlags.ClipStart) && !frame.IsBackward ? frame.Clip.Level : 0;");
                code.Close();
            }

            foreach (var outbox in glue.Outbox)
            {
                if (!first)
                {
                    code.Blank();
                }

                first = false;
                var name = Pascal(outbox.Channel);
                var cell = OutboxCell(outbox.Channel);
                State(code, cell, entities);
                code.Blank();
                code.Line("[TlKind]");
                code.Open("public struct " + name + FeedSuffix);
                code.Line("public static void Combine(ref int total, in int next) => total += next;");
                code.Blank();
                code.Line("public static void Apply(in int total, ref " + cell + " outbox) => outbox.Value += total;");
                code.Close();
                code.Blank();
                code.Line("[TlClip(" + Names.Literal(rootNamespace + "/" + outbox.Channel) + ")]");
                code.Line("public struct " + name + ClipSuffix + " { public int Amount; }");
                code.Blank();
                code.Open("public struct " + name + TrackSuffix + " : ITlTrack<" + name + ClipSuffix + ">");
                code.Line("[Feeds(typeof(" + name + FeedSuffix + "))]");
                code.Line("public static int Tick(in TlFrame<" + name + ClipSuffix + "> frame) => frame.Direction * frame.Clip.Amount;");
                code.Close();
            }

            if (!entities && glue.Starts.Count > 0)
            {
                if (!first)
                {
                    code.Blank();
                }

                Requests(code, glue.Starts);
            }

            code.Close();
            return code.ToString();
        }

        static void Requests(CodeWriter code, List<TimelineStart> starts)
        {
            code.Open("public sealed class TimelineRequests");
            code.Line("static readonly string[] Events =");
            code.Block();
            foreach (var start in starts)
            {
                code.Line(Literal(start.Event) + ",");
            }

            code.Close("};");
            code.Blank();
            code.Line("static readonly string[] Timelines =");
            code.Block();
            foreach (var start in starts)
            {
                code.Line(Literal(start.Timeline) + ",");
            }

            code.Close("};");
            code.Blank();
            code.Line("readonly int[] events = new int[Events.Length];");
            code.Blank();
            code.Line("readonly ushort[] resolved = new ushort[Events.Length];");
            code.Blank();
            code.Line("int[] held = global::System.Array.Empty<int>();");
            code.Line("ulong[] tracked = global::System.Array.Empty<ulong>();");
            code.Line("readonly int watched;");
            code.Line("readonly int lastEvent;");
            code.Blank();
            code.Line("public long Started;");
            code.Blank();
            code.Line("public long Stopped;");
            code.Blank();
            code.Open("public TimelineRequests(TimelineWorld world, global::Sv.Columns.CompiledPack pack)");
            code.Open("for (var i = 0; i < Events.Length; i++)");
            code.Line("events[i] = pack.Event(Events[i]);");
            code.Line("resolved[i] = world.Find(Timelines[i]);");
            code.Line("watched |= 1 << events[i];");
            code.Line("lastEvent = global::System.Math.Max(lastEvent, events[i]);");
            code.Close();
            code.Close();
            code.Blank();
            code.Line("public void RestoreEventState(global::Sv.Columns.ColumnWorld world) => Visit(null!, world, false);");
            code.Blank();
            code.Line("public void Apply(PlaybackTable players, global::Sv.Columns.ColumnWorld world) => Visit(players, world, true);");
            code.Blank();
            code.Open("void Visit(PlaybackTable players, global::Sv.Columns.ColumnWorld world, bool emit)");
            code.Open("if (held.Length < world.Capacity)");
            code.Line("global::System.Array.Resize(ref held, world.Capacity);");
            code.Line("global::System.Array.Resize(ref tracked, world.Chunks);");
            code.Close();
            code.Blank();
            code.Line("var view = world.View;");
            code.Line("var pack = world.Pack;");
            code.Line("var levels = pack.Lane(global::Sv.Columns.PackLimits.EventsLane);");
            code.Line("var edges = pack.Lane(global::Sv.Columns.PackLimits.EnteredLane);");
            code.Line("var validate = lastEvent >= pack.EventNames.Count;");
            code.Open("for (var chunk = 0; chunk < view.ChunkCount; chunk++)");
            code.Line("var start = chunk * global::Sv.Columns.Law.Rows;");
            code.Line("var live = view.ChunkAlive(chunk);");
            code.Open("for (var dead = tracked[chunk] & ~live; dead != 0; dead &= dead - 1)");
            code.Line("held[start + KindStore.TrailingZeros(dead)] = 0;");
            code.Close();
            code.Line("var stillHeld = 0ul;");
            code.Open("for (var bits = live; bits != 0; bits &= bits - 1)");
            code.Line("var row = KindStore.TrailingZeros(bits);");
            code.Line("var slot = start + row;");
            code.Line("var now = view.Get(slot, levels) & watched;");
            code.Line("var entered = emit ? view.Get(slot, edges) & watched : 0;");
            code.Line("var stopped = emit ? held[slot] & ~now : 0;");
            code.Open("if (validate || (entered | stopped) != 0)");
            code.Open("for (var i = 0; i < events.Length; i++)");
            code.Line("if (validate) _ = world.Event(slot, events[i]);");
            code.Line("if (!emit || resolved[i] == 0) continue;");
            code.Line("var bit = 1 << events[i];");
            code.Open("if ((entered & bit) != 0)");
            code.Line("players.Start(slot, resolved[i]);");
            code.Line("Started++;");
            code.Close();
            code.Open("else if ((stopped & bit) != 0)");
            code.Line("players.Stop(slot, resolved[i]);");
            code.Line("Stopped++;");
            code.Close();
            code.Close();
            code.Close();
            code.Line("held[slot] = now;");
            code.Line("if (now != 0) stillHeld |= 1ul << row;");
            code.Close();
            code.Line("tracked[chunk] = stillHeld;");
            code.Close();
            code.Close();
            code.Close();
        }

        public static string EmitEntities(ColumnPack pack, string rootNamespace)
        {
            var code = new CodeWriter();
            var glue = pack.Timelines;
            var prefix = "global::" + rootNamespace + ".Glue.";
            foreach (var card in glue.Cards)
            {
                code.Line("[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsCardSystem<" + prefix + CardCell(card) + ">))]");
            }

            foreach (var outbox in glue.Outbox)
            {
                code.Line("[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsOutboxSystem<" + prefix + OutboxCell(outbox.Channel) + ">))]");
            }

            var hud = HasHud(pack);
            if (hud)
            {
                code.Line("[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<" + prefix + HudType + ">))]");
                code.Line("[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<" + prefix + WeaveHudType + ">))]");
                foreach (var rows in pack.Timelines.Hud.Rows)
                {
                    code.Line("[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudRowsSystem<" + prefix + RowType(rows) + ">))]");
                }
            }

            code.Blank();
            code.Open("namespace " + rootNamespace + ".Glue");
            var first = true;
            foreach (var card in glue.Cards)
            {
                if (!first)
                {
                    code.Blank();
                }

                first = false;
                code.Open("public partial struct " + CardCell(card) + " : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsCardCell");
                code.Line("public int Value;");
                code.Blank();
                code.Line("public string Card => " + Literal(card) + ";");
                code.Blank();
                Property(code, "Level");
                code.Close();
            }

            foreach (var outbox in glue.Outbox)
            {
                if (!first)
                {
                    code.Blank();
                }

                first = false;
                code.Open("public partial struct " + OutboxCell(outbox.Channel) + " : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsOutboxCell");
                code.Line("public int Value;");
                code.Blank();
                code.Line("public string Channel => " + Literal(outbox.Channel) + ";");
                code.Blank();
                code.Line("public string TargetLane => " + Literal(outbox.Target ?? string.Empty) + ";");
                code.Blank();
                Property(code, "Amount");
                code.Close();
            }

            if (hud)
            {
                if (!first)
                {
                    code.Blank();
                }

                first = false;
                Hud(code, pack);
                code.Blank();
                WeaveHud(code, pack);
                foreach (var rows in pack.Timelines.Hud.Rows)
                {
                    code.Blank();
                    HudRow(code, rows);
                }
            }

            if (glue.Starts.Count > 0)
            {
                if (!first)
                {
                    code.Blank();
                }

                code.Open("public static class TimelineRules");
                code.Open("public static void AddTo(global::Unity.Entities.DynamicBuffer<global::Sv.Columns.Entities.ColumnsTimelineRule> rules, global::Sv.Columns.CompiledPack pack, global::System.Func<string, ushort> findTimeline)");
                foreach (var start in glue.Starts)
                {
                    code.Line("rules.Add(new global::Sv.Columns.Entities.ColumnsTimelineRule { Event = pack.Event(" + Literal(start.Event) + "), Timeline = findTimeline(" + Literal(start.Timeline) + ") });");
                }

                code.Close();
                code.Close();
            }

            code.Close();
            return code.ToString();
        }

        public const string HudType = "Hud";

        public static bool HasHud(ColumnPack pack) => pack.Timelines.Hud.Lanes.Count > 0 || pack.Timelines.Hud.Percent.Count > 0;

        static List<string> HudLanes(ColumnPack pack)
        {
            var lanes = new List<string>();
            foreach (var lane in pack.Timelines.Hud.Lanes)
            {
                if (!lanes.Contains(lane))
                {
                    lanes.Add(lane);
                }
            }

            foreach (var percent in pack.Timelines.Hud.Percent)
            {
                foreach (var lane in new[] { percent.Lane, percent.Of })
                {
                    if (!lanes.Contains(lane))
                    {
                        lanes.Add(lane);
                    }
                }
            }

            return lanes;
        }

        static List<string> HudEvents(ColumnPack pack)
        {
            var events = new List<string>();
            foreach (var rule in pack.Rules)
            {
                if (rule is EventRule named && !events.Contains(named.Name))
                {
                    events.Add(named.Name);
                }
            }

            return events;
        }

        static void Hud(CodeWriter code, ColumnPack pack)
        {
            var hud = pack.Timelines.Hud;
            var lanes = HudLanes(pack);
            var events = HudEvents(pack);
            code.Line("[global::Unity.Properties.GeneratePropertyBag]");
            code.Open("public partial struct " + HudType + " : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsHud");
            foreach (var lane in hud.Lanes)
            {
                if (lanes.IndexOf(lane) == hud.Lanes.IndexOf(lane))
                {
                    code.Line("public int " + Pascal(lane) + ";");
                }
            }

            foreach (var percent in hud.Percent)
            {
                code.Line("public float " + Pascal(percent.Lane) + PercentSuffix + ";");
            }

            foreach (var name in events)
            {
                code.Line("public bool " + Pascal(name) + ";");
            }

            code.Blank();
            code.Line("public string Lanes => " + Literal(string.Join(",", lanes)) + ";");
            code.Blank();
            code.Line("public string Events => " + Literal(string.Join(",", events)) + ";");
            code.Blank();
            code.Line("public string Anchors => \"\";");
            code.Blank();
            code.Open(ReadSignature);
            for (var i = 0; i < lanes.Count; i++)
            {
                code.Line("var lane" + i + " = view.Get(slot, lanes[" + i + "]);");
            }

            foreach (var lane in hud.Lanes)
            {
                if (lanes.IndexOf(lane) == hud.Lanes.IndexOf(lane))
                {
                    code.Line(Pascal(lane) + " = lane" + lanes.IndexOf(lane) + ";");
                }
            }

            foreach (var percent in hud.Percent)
            {
                var of = "lane" + lanes.IndexOf(percent.Of);
                code.Line(Pascal(percent.Lane) + PercentSuffix + " = " + of + " == 0 ? 0f : (float)lane" + lanes.IndexOf(percent.Lane) + " / " + of + ";");
            }

            for (var e = 0; e < events.Count; e++)
            {
                code.Line(Pascal(events[e]) + " = view.Event(slot, events[" + e + "]);");
            }

            code.Close();
            code.Close();
        }

        const string PercentSuffix = "_Percent";

        public static string RowType(HudRows rows) => Pascal(rows.Name) + "Row";

        static void HudRow(CodeWriter code, HudRows rows)
        {
            code.Line("[global::Unity.Properties.GeneratePropertyBag]");
            code.Open("public partial struct " + RowType(rows) + " : global::Unity.Entities.IBufferElementData, global::Sv.Columns.Entities.IColumnsHudRow");
            code.Line("public " + HudType + " Item;");
            code.Line("public int Slot;");
            code.Blank();
            code.Line("public string Lanes => default(" + HudType + ").Lanes;");
            code.Blank();
            code.Line("public string Events => default(" + HudType + ").Events;");
            code.Blank();
            code.Line("public string Owner => " + Literal(rows.Owner) + ";");
            code.Blank();
            code.Open("public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events)");
            code.Line("Slot = slot;");
            code.Line("Item = default;");
            code.Line("Item.Read(view, slot, lanes, events, default(global::Unity.Collections.FixedList32Bytes<int>));");
            code.Close();
            code.Close();
        }

        public const string WeaveHudType = "WeaveHud";

        const string ReadSignature = "public void Read(in global::Sv.Columns.ColumnView view, int slot, in global::Unity.Collections.FixedList128Bytes<int> lanes, in global::Unity.Collections.FixedList64Bytes<int> events, in global::Unity.Collections.FixedList32Bytes<int> anchors)";

        const int MaxHudAnchors = 7;

        static List<ParamAnchor> HudAnchors(ColumnPack pack)
        {
            var anchors = new List<ParamAnchor>();
            foreach (var anchor in pack.Timelines.Anchors)
            {
                if (anchor != null && anchor.Pack == null && !string.IsNullOrEmpty(anchor.Name))
                {
                    anchors.Add(anchor);
                }
            }

            return anchors;
        }

        static void WeaveHud(CodeWriter code, ColumnPack pack)
        {
            var anchors = HudAnchors(pack);
            code.Line("[global::Unity.Properties.GeneratePropertyBag]");
            code.Open("public partial struct " + WeaveHudType + " : global::Unity.Entities.IComponentData, global::Sv.Columns.Entities.IColumnsHud");
            code.Line("public " + HudType + " Self;");
            foreach (var anchor in anchors)
            {
                code.Line("public " + HudType + " " + Pascal(anchor.Name) + ";");
                code.Line("public bool Has" + Pascal(anchor.Name) + ";");
            }

            code.Blank();
            code.Line("public string Lanes => default(" + HudType + ").Lanes;");
            code.Blank();
            code.Line("public string Events => default(" + HudType + ").Events;");
            code.Blank();
            var lanes = new List<string>();
            foreach (var anchor in anchors)
            {
                lanes.Add(anchor.Lane);
            }

            code.Line("public string Anchors => " + Literal(string.Join(",", lanes)) + ";");
            code.Blank();
            code.Open(ReadSignature);
            code.Line("Self.Read(view, slot, lanes, events, anchors);");
            for (var a = 0; a < anchors.Count; a++)
            {
                var name = Pascal(anchors[a].Name);
                code.Line("var at" + a + " = view.Get(slot, anchors[" + a + "]) - 1;");
                code.Line("Has" + name + " = view.IsAlive(at" + a + ");");
                code.Line(name + " = default;");
                code.Line("if (Has" + name + ") " + name + ".Read(view, at" + a + ", lanes, events, anchors);");
            }

            code.Close();
            code.Close();
        }

        const int MaxHudLanes = 31;

        const int MaxHudEvents = 15;

        public static List<string> Problems(ColumnPack pack)
        {
            var problems = new List<string>();
            var owners = new Dictionary<string, string>(StringComparer.Ordinal);
            void Claim(string type, string owner)
            {
                if (owners.TryGetValue(type, out var other))
                {
                    if (other != owner)
                    {
                        problems.Add("timelines: " + other + " and " + owner + " both become the glue type " + type + "; rename one");
                    }

                    return;
                }

                owners[type] = owner;
            }

            Claim("TimelineRequests", "the timeline requests class");
            Claim("TimelineRules", "the timeline rules class");
            foreach (var card in pack.Timelines.Cards)
            {
                var cell = CardCell(card);
                var owner = "card '" + card + "'";
                foreach (var type in new[] { cell, cell + FeedSuffix, cell + ClipSuffix, cell + TrackSuffix })
                {
                    Claim(type, owner);
                }
            }

            foreach (var outbox in pack.Timelines.Outbox)
            {
                var name = Pascal(outbox.Channel);
                var owner = "outbox channel '" + outbox.Channel + "'";
                foreach (var type in new[] { OutboxCell(outbox.Channel), name + FeedSuffix, name + ClipSuffix, name + TrackSuffix })
                {
                    Claim(type, owner);
                }
            }

            if (HasHud(pack))
            {
                Claim(HudType, "the hud struct");
                var lanes = HudLanes(pack);
                var events = HudEvents(pack);
                if (lanes.Count > MaxHudLanes)
                {
                    problems.Add("timelines.hud: " + lanes.Count + " lanes are read, at most " + MaxHudLanes + " fit");
                }

                if (events.Count > MaxHudEvents)
                {
                    problems.Add("timelines.hud: the pack has " + events.Count + " events, at most " + MaxHudEvents + " fit in the hud");
                }

                Claim(WeaveHudType, "the weave hud struct");
                foreach (var rows in pack.Timelines.Hud.Rows)
                {
                    Claim(RowType(rows), "hud rows '" + rows.Name + "'");
                }
                var anchors = HudAnchors(pack);
                if (anchors.Count > MaxHudAnchors)
                {
                    problems.Add("timelines.hud: the pack has " + anchors.Count + " anchors, at most " + MaxHudAnchors + " fit in the weave hud");
                }

                var roots = new Dictionary<string, string>(StringComparer.Ordinal) { ["Self"] = "the entity itself", ["Lanes"] = "a hud member", ["Events"] = "a hud member", ["Anchors"] = "a hud member", ["Read"] = "a hud member" };
                foreach (var anchor in anchors)
                {
                    foreach (var field in new[] { Pascal(anchor.Name), "Has" + Pascal(anchor.Name) })
                    {
                        if (roots.TryGetValue(field, out var other))
                        {
                            problems.Add("timelines.hud: " + other + " and anchor '" + anchor.Name + "' both become the weave hud field " + field + "; rename one");
                            continue;
                        }

                        roots[field] = "anchor '" + anchor.Name + "'";
                    }
                }

                var fields = new Dictionary<string, string>(StringComparer.Ordinal) { ["Lanes"] = "a hud member", ["Events"] = "a hud member", ["Anchors"] = "a hud member", ["Read"] = "a hud member" };
                void Field(string field, string owner)
                {
                    if (fields.TryGetValue(field, out var other))
                    {
                        if (other != owner)
                        {
                            problems.Add("timelines.hud: " + other + " and " + owner + " both become the hud field " + field + "; rename one");
                        }

                        return;
                    }

                    fields[field] = owner;
                }

                foreach (var lane in pack.Timelines.Hud.Lanes)
                {
                    Field(Pascal(lane), "lane '" + lane + "'");
                }

                foreach (var percent in pack.Timelines.Hud.Percent)
                {
                    Field(Pascal(percent.Lane) + PercentSuffix, "percent '" + percent.Lane + "' of '" + percent.Of + "'");
                }

                foreach (var name in events)
                {
                    Field(Pascal(name), "event '" + name + "'");
                }
            }

            return problems;
        }

        public const string ScreenFileName = "WeaveHud.uxml";

        public static string EmitScreen(ColumnPack pack, string rootNamespace, string assembly)
        {
            var text = new System.Text.StringBuilder();
            text.Append("<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n");
            text.Append("    <ui:VisualElement name=\"weave-hud\" data-source-type=\"").Append(rootNamespace).Append(".Glue.").Append(WeaveHudType).Append(", ").Append(assembly).Append("\">\n");
            text.Append("        <ui:VisualElement name=\"self\" data-source-path=\"Self\" />\n");
            foreach (var anchor in HudAnchors(pack))
            {
                text.Append("        <ui:VisualElement name=\"").Append(anchor.Name).Append("\" data-source-path=\"").Append(Pascal(anchor.Name)).Append("\" />\n");
            }

            foreach (var rows in pack.Timelines.Hud.Rows)
            {
                text.Append("        <ui:ListView name=\"").Append(rows.Name).Append("\" />\n");
            }

            text.Append("    </ui:VisualElement>\n</ui:UXML>\n");
            return text.ToString();
        }

        public static string EmitRowTemplate(HudRows rows, string rootNamespace, string assembly) =>
            "<ui:UXML xmlns:ui=\"UnityEngine.UIElements\">\n    <ui:VisualElement name=\"" + rows.Name + "-row\" data-source-type=\"" + rootNamespace + ".Glue." + RowType(rows) + ", " + assembly + "\">\n        <ui:VisualElement name=\"item\" data-source-path=\"Item\" />\n    </ui:VisualElement>\n</ui:UXML>\n";

        public static List<EmittedFile> Files(ColumnPack pack, string rootNamespace, bool unity, string? assembly = null)
        {
            var problems = Problems(pack);
            if (problems.Count > 0)
            {
                throw new PackException(problems);
            }

            var files = new List<EmittedFile> { new EmittedFile(FileName, Emit(pack, rootNamespace, unity)) };
            if (unity)
            {
                files.Add(new EmittedFile(EntitiesFileName, EmitEntities(pack, rootNamespace)));
                if (assembly != null && HasHud(pack))
                {
                    files.Add(new EmittedFile(ScreenFileName, EmitScreen(pack, rootNamespace, assembly)));
                    foreach (var rows in pack.Timelines.Hud.Rows)
                    {
                        files.Add(new EmittedFile(RowType(rows) + ".uxml", EmitRowTemplate(rows, rootNamespace, assembly)));
                    }
                }
            }

            return files;
        }

        static void State(CodeWriter code, string cell, bool entities)
        {
            code.Line("[TlState]");
            code.Line(entities ? "public partial struct " + cell + " { }" : "public partial struct " + cell + " { public int Value; }");
        }

        static void Property(CodeWriter code, string name)
        {
            code.Open("public int " + name);
            code.Line("get => Value;");
            code.Line("set => Value = value;");
            code.Close();
        }

        static string Pascal(string name)
        {
            var identifier = Names.Identifier(name).TrimStart('@');
            return identifier[0] >= 'a' && identifier[0] <= 'z' ? char.ToUpperInvariant(identifier[0]) + identifier.Substring(1) : identifier;
        }

        static string Literal(string text) => Names.Literal(text);
    }
}
