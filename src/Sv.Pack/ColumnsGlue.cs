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
            code.Blank();
            code.Line("public long Started;");
            code.Blank();
            code.Line("public long Stopped;");
            code.Blank();
            code.Open("public TimelineRequests(TimelineWorld world, global::Sv.Columns.CompiledPack pack)");
            code.Open("for (var i = 0; i < Events.Length; i++)");
            code.Line("events[i] = pack.Event(Events[i]);");
            code.Line("resolved[i] = world.Find(Timelines[i]);");
            code.Close();
            code.Close();
            code.Blank();
            code.Open("public void Apply(PlaybackTable players, global::Sv.Columns.ColumnWorld world)");
            code.Open("if (held.Length < world.Capacity)");
            code.Line("global::System.Array.Resize(ref held, world.Capacity);");
            code.Close();
            code.Blank();
            code.Open("for (var slot = 0; slot < world.Capacity; slot++)");
            code.Open("if (!world.IsAlive(slot))");
            code.Line("held[slot] = 0;");
            code.Line("continue;");
            code.Close();
            code.Blank();
            code.Line("var now = 0;");
            code.Open("for (var i = 0; i < events.Length; i++)");
            code.Line("var bit = 1 << (events[i] & 31);");
            code.Line("var on = world.Event(slot, events[i]);");
            code.Open("if (on)");
            code.Line("now |= bit;");
            code.Close();
            code.Blank();
            code.Open("if (resolved[i] == 0)");
            code.Line("continue;");
            code.Close();
            code.Blank();
            code.Open("if (world.Entered(slot, events[i]))");
            code.Line("players.Start(slot, resolved[i]);");
            code.Line("Started++;");
            code.Close();
            code.Open("else if (!on && (held[slot] & bit) != 0)");
            code.Line("players.Stop(slot, resolved[i]);");
            code.Line("Stopped++;");
            code.Close();
            code.Close();
            code.Blank();
            code.Line("held[slot] = now;");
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

            return problems;
        }

        public static List<EmittedFile> Files(ColumnPack pack, string rootNamespace, bool unity)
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
