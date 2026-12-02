using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using Sv.Columns;
using Sv.Rules;

namespace Sv.Host
{
    public sealed unsafe class HostParams
    {
        const byte Number = 0;
        const byte When = 1;
        const byte Compare = 2;

        readonly PackSchema schema;
        readonly string[] names;
        readonly ParamKind[] kinds;
        readonly string[] anchorNames;
        readonly int[] anchorLanes;
        readonly Rule[] rules;
        readonly Term[] terms;
        readonly Node[] nodes;
        readonly int[] parts;
        readonly int[][] layouts;
        readonly int[][] rulesOf;
        readonly string[] texts;
        readonly List<string> warnings;

        HostParams(PackSchema schema, string[] names, ParamKind[] kinds, string[] anchorNames, int[] anchorLanes, Rule[] rules, Term[] terms, Node[] nodes, int[] parts, int[][] layouts, int[][] rulesOf, string[] texts, List<string> warnings)
        {
            this.schema = schema;
            this.names = names;
            this.kinds = kinds;
            this.anchorNames = anchorNames;
            this.anchorLanes = anchorLanes;
            this.rules = rules;
            this.terms = terms;
            this.nodes = nodes;
            this.parts = parts;
            this.layouts = layouts;
            this.rulesOf = rulesOf;
            this.texts = texts;
            this.warnings = warnings;
            var stride = 1;
            foreach (var layout in layouts)
            {
                stride = Math.Max(stride, layout.Length);
            }

            Stride = stride;
        }

        public IReadOnlyList<string> Names => names;

        public IReadOnlyList<string> Warnings => warnings;

        public int Stride { get; }

        public IReadOnlyList<int> LayoutOf(int template) => layouts[template];

        public static HostParams Compile(PackSchema schema, string json, IReadOnlyDictionary<string, ParamKind> kinds)
        {
            var glue = PackJson.ReadTimelines(json);
            return new Compiler(schema, kinds).Run(glue);
        }

        public void Resolve(World world, int* values, int stride, int slots)
        {
            if (stride < Stride)
            {
                throw new ArgumentOutOfRangeException(nameof(stride), "a row holds " + stride + " values, a template here needs " + Stride);
            }

            for (var chunk = 0; chunk < world.ChunkCount; chunk++)
            {
                var live = world.LiveMask(chunk);
                var template = world.TemplateOf(chunk);
                if (live == 0ul || (uint)template >= (uint)rulesOf.Length)
                {
                    continue;
                }

                var row = rulesOf[template];
                for (var r = 0; r < Slot.Rows; r++)
                {
                    var slot = (chunk << Slot.RowBits) | r;
                    if (((live >> r) & 1ul) == 0ul || slot >= slots)
                    {
                        continue;
                    }

                    var at = values + (long)slot * stride;
                    for (var k = 0; k < row.Length; k++)
                    {
                        at[k] = Evaluate(world, slot, row[k]);
                    }
                }
            }
        }

        public int? Value(World world, int slot, int param)
        {
            var rule = RuleOf(world, slot, param);
            return rule < 0 ? null : Evaluate(world, slot, rule);
        }

        public string Dump(World world)
        {
            var text = new StringBuilder();
            for (var chunk = 0; chunk < world.ChunkCount; chunk++)
            {
                var live = world.LiveMask(chunk);
                var template = world.TemplateOf(chunk);
                for (var r = 0; r < Slot.Rows && (uint)template < (uint)layouts.Length; r++)
                {
                    if (((live >> r) & 1ul) == 0ul)
                    {
                        continue;
                    }

                    var slot = (chunk << Slot.RowBits) | r;
                    for (var k = 0; k < layouts[template].Length; k++)
                    {
                        var rule = rulesOf[template][k];
                        var param = layouts[template][k];
                        text.Append("entity ").Append(slot).Append(' ').Append(schema.Templates[template].Name).Append(": ")
                            .Append(names[param]).Append(" = ").Append(ReferenceParams.Show(kinds[param], Evaluate(world, slot, rule)))
                            .Append(" <- ").Append(Explain(world, slot, rule)).Append('\n');
                    }
                }
            }

            return text.ToString();
        }

        int RuleOf(World world, int slot, int param)
        {
            if (world.StateOf(slot) != SlotState.Live)
            {
                return -1;
            }

            var template = world.TemplateOf(Slot.Chunk(slot));
            if ((uint)template >= (uint)layouts.Length)
            {
                return -1;
            }

            var at = Array.IndexOf(layouts[template], param);
            return at < 0 ? -1 : rulesOf[template][at];
        }

        int Evaluate(World world, int slot, int index)
        {
            ref readonly var rule = ref rules[index];
            if (rule.Kind == When)
            {
                return Holds(world, slot, rule.Node) ? 1 : 0;
            }

            if (rule.Kind == Compare)
            {
                long value = Read(world, slot, rule.FromAnchor, rule.FromLane);
                return (rule.HasAtLeast == 0 || value >= rule.AtLeast) && (rule.HasAtMost == 0 || value <= rule.AtMost) ? 1 : 0;
            }

            var sum = rule.Add;
            for (var t = rule.TermFirst; t < rule.TermFirst + rule.TermCount; t++)
            {
                sum += Read(world, slot, terms[t].Anchor, terms[t].Lane) * terms[t].Times;
            }

            sum = rule.HasMax != 0 && sum > rule.Max ? rule.Max : sum;
            sum = rule.HasMin != 0 && sum < rule.Min ? rule.Min : sum;
            return rule.Output == ParamKind.Float ? ParamKernel.FloatBits(sum) : ParamKernel.IntOf(sum);
        }

        long Read(World world, int slot, int anchor, int lane)
        {
            if (anchor >= 0)
            {
                var target = unchecked(world.Read(slot, anchorLanes[anchor]) - 1);
                if (target < 0 || world.StateOf(target) != SlotState.Live)
                {
                    return 0;
                }

                slot = target;
            }

            return world.Read(slot, lane);
        }

        bool Holds(World world, int slot, int index)
        {
            ref readonly var node = ref nodes[index];
            if (node.Op == CondOp.All)
            {
                for (var p = node.PartFirst; p < node.PartFirst + node.PartCount; p++)
                {
                    if (!Holds(world, slot, parts[p]))
                    {
                        return false;
                    }
                }

                return true;
            }

            bool holds;
            switch (node.Op)
            {
                case CondOp.Event:
                    holds = world.Level(slot, node.Lane);
                    break;
                case CondOp.Bit:
                    holds = ((world.Read(slot, node.Lane) >> (int)node.Value) & 1) != 0;
                    break;
                case CondOp.Below:
                    holds = (long)world.Read(slot, node.Lane) * 100 < (long)world.Read(slot, node.Other) * node.Value;
                    break;
                default:
                    var left = (long)world.Read(slot, node.Lane) * node.LeftTimes;
                    var right = node.Other >= 0 ? (long)world.Read(slot, node.Other) * node.RightTimes : node.Value;
                    holds = node.Op switch
                    {
                        CondOp.Gt => left > right,
                        CondOp.Ge => left >= right,
                        CondOp.Lt => left < right,
                        CondOp.Le => left <= right,
                        CondOp.Eq => left == right,
                        _ => left != right,
                    };
                    break;
            }

            return holds != node.Negated;
        }

        string Explain(World world, int slot, int index)
        {
            ref readonly var rule = ref rules[index];
            if (rule.Kind != Number)
            {
                return texts[index];
            }

            var sum = new StringBuilder(ParamRule.Decimal(rule.Add));
            for (var t = rule.TermFirst; t < rule.TermFirst + rule.TermCount; t++)
            {
                var term = terms[t];
                var times = term.Times * term.Scale;
                sum.Append(times < 0 ? " - " : " + ").Append(ParamRule.Decimal(Math.Abs(times))).Append(" x ")
                    .Append(term.Anchor < 0 ? string.Empty : anchorNames[term.Anchor] + ".").Append(term.Name).Append(' ')
                    .Append(Scaled(Read(world, slot, term.Anchor, term.Lane), term.Scale));
            }

            if (rule.HasMin != 0 || rule.HasMax != 0)
            {
                sum.Append(", clamped to ").Append(rule.HasMin != 0 ? ParamRule.Decimal(rule.Min) : "-").Append("..").Append(rule.HasMax != 0 ? ParamRule.Decimal(rule.Max) : "-");
            }

            return sum.ToString();
        }

        static string Scaled(long raw, int scale)
        {
            if (scale == 1)
            {
                return raw.ToString(CultureInfo.InvariantCulture);
            }

            var whole = BigInteger.DivRem(raw, scale, out var rest);
            var digits = scale.ToString(CultureInfo.InvariantCulture).Length - 1;
            var sign = raw < 0 && whole.IsZero ? "-" : string.Empty;
            return sign + whole.ToString(CultureInfo.InvariantCulture) + "." + BigInteger.Abs(rest).ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0');
        }

        struct Rule
        {
            public byte Kind;
            public ParamKind Output;
            public int TermFirst;
            public int TermCount;
            public long Add;
            public int HasMin;
            public long Min;
            public int HasMax;
            public long Max;
            public int Node;
            public int FromAnchor;
            public int FromLane;
            public int HasAtLeast;
            public long AtLeast;
            public int HasAtMost;
            public long AtMost;
        }

        struct Term
        {
            public int Anchor;
            public int Lane;
            public long Times;
            public int Scale;
            public string Name;
        }

        struct Node
        {
            public CondOp Op;
            public bool Negated;
            public int Lane;
            public int Other;
            public long Value;
            public long LeftTimes;
            public long RightTimes;
            public int PartFirst;
            public int PartCount;
        }

        sealed class Compiler
        {
            readonly PackSchema schema;
            readonly IReadOnlyDictionary<string, ParamKind> declared;
            readonly List<string> problems = new List<string>();
            readonly List<string> warnings = new List<string>();
            readonly List<Rule> rules = new List<Rule>();
            readonly List<string> texts = new List<string>();
            readonly List<Term> terms = new List<Term>();
            readonly List<Node> nodes = new List<Node>();
            readonly List<int> parts = new List<int>();
            readonly Dictionary<string, int> anchorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
            readonly List<string> anchorNames = new List<string>();
            readonly List<int> anchorLanes = new List<int>();

            public Compiler(PackSchema schema, IReadOnlyDictionary<string, ParamKind> declared)
            {
                this.schema = schema;
                this.declared = declared;
            }

            public HostParams Run(TimelineGlue glue)
            {
                if (glue.Cards.Count != 0 || glue.Outbox.Count != 0 || glue.Starts.Count != 0)
                {
                    problems.Add("timelines: the v3 reader takes anchors and params; a v3 pack declares its timeline channels and starts itself");
                }

                if (glue.Hud.Lanes.Count != 0 || glue.Hud.Percent.Count != 0 || glue.Hud.Rows.Count != 0)
                {
                    problems.Add("timelines.hud: v3 has no HUD data yet; HUD data is a v4 feature");
                }

                foreach (var anchor in glue.Anchors)
                {
                    Anchor(anchor);
                }

                var names = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                var byTemplate = new Dictionary<(int Param, int Template), int>();
                foreach (var source in glue.Params)
                {
                    if (source == null || string.IsNullOrEmpty(source.Param))
                    {
                        problems.Add("timelines.params: a source names its param");
                        continue;
                    }

                    var where = "timelines.params." + source.Param + "." + source.Template;
                    var template = source.Template == "*" ? -1 : TemplateOf(source.Template);
                    if (template == -2)
                    {
                        problems.Add(where + ": unknown template '" + source.Template + "' (or \"*\" for every template)");
                        continue;
                    }

                    if (!seen.Add(source.Param + "\n" + source.Template))
                    {
                        problems.Add(where + ": this param has two sources for one template");
                        continue;
                    }

                    if (!declared.TryGetValue(source.Param, out var kind))
                    {
                        problems.Add(where + ": param '" + source.Param + "' is not declared in tl");
                        continue;
                    }

                    var param = names.IndexOf(source.Param);
                    if (param < 0)
                    {
                        param = names.Count;
                        names.Add(source.Param);
                    }

                    var rule = RuleOf(source, kind, where);
                    if (rule != null)
                    {
                        byTemplate[(param, template)] = rules.Count;
                        rules.Add(rule.Value);
                    }
                }

                var templates = schema.Templates.Length;
                var layouts = new int[templates][];
                var rulesOf = new int[templates][];
                for (var t = 0; t < templates; t++)
                {
                    var layout = new List<int>();
                    var row = new List<int>();
                    for (var p = 0; p < names.Count; p++)
                    {
                        if (byTemplate.TryGetValue((p, t), out var rule) || byTemplate.TryGetValue((p, -1), out rule))
                        {
                            layout.Add(p);
                            row.Add(rule);
                        }
                    }

                    layouts[t] = layout.ToArray();
                    rulesOf[t] = row.ToArray();
                }

                if (problems.Count > 0)
                {
                    throw new PackException(problems);
                }

                var kinds = new ParamKind[names.Count];
                for (var p = 0; p < names.Count; p++)
                {
                    kinds[p] = declared[names[p]];
                }

                return new HostParams(schema, names.ToArray(), kinds, anchorNames.ToArray(), anchorLanes.ToArray(), rules.ToArray(), terms.ToArray(), nodes.ToArray(), parts.ToArray(), layouts, rulesOf, texts.ToArray(), warnings);
            }

            void Anchor(ParamAnchor anchor)
            {
                var where = "timelines.anchors." + anchor?.Name;
                if (anchor == null || string.IsNullOrEmpty(anchor.Name) || anchor.Name == "self" || anchor.Name.IndexOf('.') >= 0)
                {
                    problems.Add(where + ": an anchor needs a name other than self, without a dot");
                    return;
                }

                if (anchorIndex.ContainsKey(anchor.Name))
                {
                    problems.Add(where + ": anchor '" + anchor.Name + "' is listed twice");
                    return;
                }

                if (anchor.Pack != null)
                {
                    problems.Add(where + ".pack: v3 reads anchors inside its own world only");
                }

                var lane = Value(anchor.Lane, where + ".lane");
                if (lane != null && lane.Value.Scale != 1)
                {
                    problems.Add(where + ".lane: " + anchor.Lane + " holds slot + 1 as a whole number, so its scale must be 1, not " + lane.Value.Scale);
                }

                anchorIndex[anchor.Name] = anchorNames.Count;
                anchorNames.Add(anchor.Name);
                anchorLanes.Add(lane?.Lane ?? 0);
            }

            int TemplateOf(string? name)
            {
                for (var t = 0; t < schema.Templates.Length; t++)
                {
                    if (string.CompareOrdinal(schema.Templates[t].Name, name) == 0)
                    {
                        return t;
                    }
                }

                return -2;
            }

            (int Lane, int Scale)? Value(string? name, string where)
            {
                var def = name == null ? null : schema.FindByName(ValueClass.Stat, name) ?? schema.FindByName(ValueClass.Intrinsic, name);
                if (def == null)
                {
                    problems.Add(where + ": '" + name + "' is not a stat or intrinsic of this pack" + (name != null && schema.FindByName(ValueClass.Event, name) != null ? "; it is an event, read it with when: event" : string.Empty));
                    return null;
                }

                return (def.Lane, StatLaw.ScaleOrOne(def.Scale));
            }

            Rule? RuleOf(ParamSource source, ParamKind kind, string where)
            {
                var number = source.Terms.Count > 0 || source.Add != null || source.Min != null || source.Max != null;
                var condition = source.When != null;
                var compare = source.From != null || source.AtLeast != null || source.AtMost != null;
                if ((number ? 1 : 0) + (condition ? 1 : 0) + (compare ? 1 : 0) != 1)
                {
                    problems.Add(where + ": a source is one of: a number (terms, add, clamp), a condition (when), or a compare (from with atLeast or atMost)");
                    return null;
                }

                if (kind == ParamKind.Bool && number)
                {
                    problems.Add(where + ": param '" + source.Param + "' is a bool; give it a when or a compare");
                    return null;
                }

                if (kind == ParamKind.Float && !number)
                {
                    problems.Add(where + ": param '" + source.Param + "' is a float; give it terms, add or clamp");
                    return null;
                }

                var rule = new Rule { Output = kind, FromAnchor = -1 };
                if (condition)
                {
                    rule.Kind = When;
                    rule.Node = NodeOf(source.When!, where + ".when");
                    texts.Add(source.When!.ToString());
                    return rule;
                }

                if (compare)
                {
                    rule.Kind = Compare;
                    var (anchor, lane, scale) = From(source.From, where + ".from");
                    rule.FromAnchor = anchor;
                    rule.FromLane = lane;
                    rule.HasAtLeast = source.AtLeast != null ? 1 : 0;
                    rule.AtLeast = (long)(source.AtLeast ?? 0) * scale;
                    rule.HasAtMost = source.AtMost != null ? 1 : 0;
                    rule.AtMost = (long)(source.AtMost ?? 0) * scale;
                    if (source.AtLeast == null && source.AtMost == null)
                    {
                        problems.Add(where + ": a compare needs atLeast, atMost or both");
                    }
                    else if (source.AtLeast != null && source.AtMost != null && source.AtLeast > source.AtMost)
                    {
                        problems.Add(where + ": atLeast " + source.AtLeast + " is above atMost " + source.AtMost);
                    }

                    texts.Add(source.From + (source.AtLeast != null ? ", at least " + source.AtLeast : string.Empty) + (source.AtMost != null ? ", at most " + source.AtMost : string.Empty));
                    return rule;
                }

                rule.Kind = Number;
                rule.TermFirst = terms.Count;
                if (source.Terms.Count > ParamRule.TermLimit)
                {
                    problems.Add(where + ": a source adds at most " + ParamRule.TermLimit + " terms, this one has " + source.Terms.Count);
                }

                var low = BigInteger.Zero;
                var high = BigInteger.Zero;
                var reach = BigInteger.Zero;
                for (var t = 0; t < source.Terms.Count; t++)
                {
                    var term = source.Terms[t];
                    var at = where + ".terms[" + t + "]";
                    var (anchor, lane, scale) = From(term?.From, at);
                    if (!ParamRule.TryMicros(term?.Times, out var times) || Math.Abs(times) > ParamRule.TimesLimit)
                    {
                        problems.Add(at + ": '" + term?.Times + "' is not a decimal from -1000 to 1000 with at most 6 places");
                        times = 0;
                    }

                    if (times % scale != 0)
                    {
                        var kept = scale.ToString(CultureInfo.InvariantCulture).Length - 1;
                        problems.Add(at + ": " + LaneName(term!.From) + " keeps " + kept + " decimals (scale " + scale + "), so its times can have at most " + (6 - kept) + "; '" + term.Times + "' has more");
                    }

                    var per = times / scale;
                    terms.Add(new Term { Anchor = anchor, Lane = lane, Times = per, Scale = scale, Name = LaneName(term?.From) });
                    reach += BigInteger.Abs(per) * ((BigInteger)int.MaxValue + 1);
                    low += BigInteger.Min((BigInteger)per * int.MinValue, (BigInteger)per * int.MaxValue);
                    high += BigInteger.Max((BigInteger)per * int.MinValue, (BigInteger)per * int.MaxValue);
                }

                rule.TermCount = terms.Count - rule.TermFirst;
                rule.Add = Micros(source.Add, where + ".add") ?? 0;
                var min = Micros(source.Min, where + ".min");
                var max = Micros(source.Max, where + ".max");
                rule.HasMin = min != null ? 1 : 0;
                rule.Min = min ?? 0;
                rule.HasMax = max != null ? 1 : 0;
                rule.Max = max ?? 0;
                if (min != null && max != null && min > max)
                {
                    problems.Add(where + ": clamp low " + source.Min + " is above high " + source.Max);
                }

                if (reach + BigInteger.Abs(rule.Add) > long.MaxValue)
                {
                    problems.Add(where + ": the sum can overflow 64 bits; use smaller coefficients");
                }

                low = min != null ? BigInteger.Max(low + rule.Add, min.Value) : low + rule.Add;
                high = max != null ? BigInteger.Min(high + rule.Add, max.Value) : high + rule.Add;
                if (kind == ParamKind.Int && (low < (BigInteger)int.MinValue * ParamRule.Micros || high > (BigInteger)int.MaxValue * ParamRule.Micros))
                {
                    warnings.Add(where + ": param '" + source.Param + "' can saturate at int32; add a clamp");
                }

                texts.Add(string.Empty);
                return rule;
            }

            static string LaneName(string? from)
            {
                var dot = from?.IndexOf('.') ?? -1;
                return from == null || dot < 0 ? from ?? string.Empty : from.Substring(dot + 1);
            }

            long? Micros(string? text, string where)
            {
                if (text == null)
                {
                    return null;
                }

                if (ParamRule.TryMicros(text, out var micros))
                {
                    return micros;
                }

                problems.Add(where + ": '" + text + "' is not a decimal from -1000000000 to 1000000000 with at most 6 places");
                return 0;
            }

            (int Anchor, int Lane, int Scale) From(string? text, string where)
            {
                var dot = text?.IndexOf('.') ?? -1;
                if (text == null || dot <= 0 || dot == text.Length - 1)
                {
                    problems.Add(where + ": '" + text + "' is not self.Lane or anchor.Lane");
                    return (-1, 0, 1);
                }

                var owner = text.Substring(0, dot);
                var anchor = -1;
                if (owner != "self" && !anchorIndex.TryGetValue(owner, out anchor))
                {
                    problems.Add(where + ": unknown anchor '" + owner + "' (declare it in timelines.anchors)");
                    anchor = -1;
                }

                var value = Value(text.Substring(dot + 1), where);
                return (anchor, value?.Lane ?? 0, value?.Scale ?? 1);
            }

            int NodeOf(Cond cond, string where)
            {
                var node = new Node { Op = cond.Op, Negated = cond.Negated, Other = -1, LeftTimes = 1, RightTimes = 1 };
                switch (cond.Op)
                {
                    case CondOp.All:
                        var children = new int[cond.Parts.Length];
                        for (var p = 0; p < children.Length; p++)
                        {
                            children[p] = NodeOf(cond.Parts[p], where);
                        }

                        node.PartFirst = parts.Count;
                        node.PartCount = children.Length;
                        parts.AddRange(children);
                        break;
                    case CondOp.Event:
                        var raised = schema.FindByName(ValueClass.Event, cond.Lane);
                        if (raised == null)
                        {
                            problems.Add(where + ": '" + cond.Lane + "' is not an event of this pack");
                        }

                        node.Lane = raised?.Id ?? 0;
                        break;
                    case CondOp.Entered:
                        problems.Add(where + ": v3 keeps each event's level, not the frame it was entered; use event(" + cond.Lane + ")");
                        break;
                    case CondOp.Bit:
                        var bits = Value(cond.Lane, where);
                        if (bits != null && bits.Value.Scale != 1)
                        {
                            problems.Add(where + ": bit() reads whole-number bits, and " + cond.Lane + " has scale " + bits.Value.Scale);
                        }

                        node.Lane = bits?.Lane ?? 0;
                        node.Value = cond.Value;
                        break;
                    case CondOp.Below:
                        var part = Value(cond.Lane, where);
                        var whole = Value(cond.Other, where);
                        if (part != null && whole != null && part.Value.Scale != whole.Value.Scale)
                        {
                            problems.Add(where + ": below() compares lanes of one scale; " + cond.Lane + " has " + part.Value.Scale + " and " + cond.Other + " has " + whole.Value.Scale);
                        }

                        node.Lane = part?.Lane ?? 0;
                        node.Other = whole?.Lane ?? 0;
                        node.Value = cond.Value;
                        break;
                    default:
                        var left = Value(cond.Lane, where);
                        node.Lane = left?.Lane ?? 0;
                        var leftScale = left?.Scale ?? 1;
                        if (cond.Other != null)
                        {
                            var right = Value(cond.Other, where);
                            var rightScale = right?.Scale ?? 1;
                            var common = Math.Max(leftScale, rightScale);
                            node.Other = right?.Lane ?? 0;
                            node.LeftTimes = common / leftScale;
                            node.RightTimes = common / rightScale;
                        }
                        else
                        {
                            node.Value = (long)cond.Value * leftScale;
                        }

                        break;
                }

                nodes.Add(node);
                return nodes.Count - 1;
            }
        }
    }
}
