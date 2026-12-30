#nullable enable
using System.IO;
using System.Runtime.CompilerServices;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Numerics;
using System.Text;
using Sv.Host.Weave;
using Sv.Rules;
using Rule = Sv.Host.HostParamRows.Rule;
using Term = Sv.Host.HostParamRows.Term;
using Node = Sv.Host.HostParamRows.Node;

namespace Sv.Host
{
    internal sealed unsafe class HostParams
    {
        const byte Number = 0;
        const byte When = 1;
        const byte Compare = 2;

        readonly HostParamRows rows;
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
            rows = new HostParamRows(names, kinds, anchorLanes, rules, terms, nodes, parts, layouts, rulesOf);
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
            Stride = rows.Stride;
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

        public byte[] Bake(ulong packHash) => rows.Bake(packHash);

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

namespace Sv.Host.Weave
{
    internal sealed class PackException : Exception
    {
        public PackException(IReadOnlyList<string> problems)
            : base("pack does not compile:" + Environment.NewLine + "  " + string.Join(Environment.NewLine + "  ", problems))
        {
            Problems = problems;
        }

        public IReadOnlyList<string> Problems { get; }
    }

    internal sealed class Cond
    {
        public CondOp Op { get; }

        public string Lane { get; }

        public string? Other { get; }

        public int Value { get; }

        public bool Negated { get; }

        public Cond[] Parts { get; }

        Cond(CondOp op, string lane, string? other, int value, bool negated, Cond[] parts)
        {
            Op = op;
            Lane = lane;
            Other = other;
            Value = value;
            Negated = negated;
            Parts = parts;
        }

        public static Cond Compare(CondOp op, string lane, int value) => op <= CondOp.Ne
            ? new Cond(op, lane, null, value, false, Array.Empty<Cond>())
            : throw new ArgumentOutOfRangeException(nameof(op), "Compare takes Gt, Ge, Lt, Le, Eq or Ne");

        public static Cond Compare(CondOp op, string lane, string otherLane) => op <= CondOp.Ne
            ? new Cond(op, lane, otherLane, 0, false, Array.Empty<Cond>())
            : throw new ArgumentOutOfRangeException(nameof(op), "Compare takes Gt, Ge, Lt, Le, Eq or Ne");

        public static Cond Gt(string lane, int value) => Compare(CondOp.Gt, lane, value);

        public static Cond Ge(string lane, int value) => Compare(CondOp.Ge, lane, value);

        public static Cond Lt(string lane, int value) => Compare(CondOp.Lt, lane, value);

        public static Cond Le(string lane, int value) => Compare(CondOp.Le, lane, value);

        public static Cond Eq(string lane, int value) => Compare(CondOp.Eq, lane, value);

        public static Cond Ne(string lane, int value) => Compare(CondOp.Ne, lane, value);

        public static Cond Below(string lane, string ofLane, int percent) => new Cond(CondOp.Below, lane, ofLane, percent, false, Array.Empty<Cond>());

        public static Cond Bit(string lane, int bit) => new Cond(CondOp.Bit, lane, null, bit, false, Array.Empty<Cond>());

        public static Cond Event(string name) => new Cond(CondOp.Event, name, null, 0, false, Array.Empty<Cond>());

        public static Cond Entered(string name) => new Cond(CondOp.Entered, name, null, 0, false, Array.Empty<Cond>());

        public static Cond All(params Cond[] parts) => new Cond(CondOp.All, string.Empty, null, 0, false, parts);

        public static Cond Not(Cond atom) => atom.Op != CondOp.All
            ? new Cond(atom.Op, atom.Lane, atom.Other, atom.Value, !atom.Negated, atom.Parts)
            : throw new ArgumentException("Not takes a single test, not All", nameof(atom));

        public override string ToString()
        {
            var text = Op switch
            {
                CondOp.All => "all(" + string.Join(", ", Array.ConvertAll(Parts, p => p.ToString())) + ")",
                CondOp.Below => "below(" + Lane + ", " + Other + ", " + Value + "%)",
                CondOp.Bit => "bit(" + Lane + ", " + Value + ")",
                CondOp.Event => "event(" + Lane + ")",
                CondOp.Entered => "entered(" + Lane + ")",
                _ => Op.ToString().ToLowerInvariant() + "(" + Lane + ", " + (Other ?? Value.ToString(System.Globalization.CultureInfo.InvariantCulture)) + ")",
            };
            return Negated ? "not " + text : text;
        }
    }
    internal static class CondText
    {
        public static Cond Parse(string text)
        {
            var words = Split(text);
            var parts = new List<Cond>();
            var at = 0;
            while (true)
            {
                parts.Add(Atom(words, ref at, text));
                if (at == words.Count)
                {
                    break;
                }

                if (words[at] != "and")
                {
                    throw new FormatException("expected 'and' at '" + words[at] + "' in \"" + text + "\"");
                }

                at++;
            }

            return parts.Count == 1 ? parts[0] : Cond.All(parts.ToArray());
        }

        static Cond Atom(List<string> words, ref int at, string text)
        {
            var negated = false;
            if (Word(words, at) == "not" && !IsComparison(Word(words, at + 1)))
            {
                negated = true;
                at++;
            }

            Cond atom;
            var first = Need(words, ref at, text);
            var keyword = !IsComparison(Word(words, at));
            if (keyword && (first == "event" || first == "entered"))
            {
                var name = Need(words, ref at, text);
                atom = first == "event" ? Cond.Event(name) : Cond.Entered(name);
            }
            else if (keyword && first == "bit")
            {
                var lane = Need(words, ref at, text);
                atom = Cond.Bit(lane, Number(Need(words, ref at, text), text));
            }
            else
            {
                var op = Need(words, ref at, text);
                var right = Need(words, ref at, text);
                if (op == "<" && right.EndsWith("%", StringComparison.Ordinal))
                {
                    var percent = Number(right.Substring(0, right.Length - 1), text);
                    if (Word(words, at) == "of" && at + 1 < words.Count
                        && (words[at + 1] != "and" || at + 2 == words.Count
                            || (Word(words, at + 2) == "and" && !IsComparison(Word(words, at + 3)))))
                    {
                        at++;
                    }

                    atom = Cond.Below(first, Need(words, ref at, text), percent);
                }
                else
                {
                    var compare = op switch
                    {
                        ">" => CondOp.Gt,
                        ">=" => CondOp.Ge,
                        "<" => CondOp.Lt,
                        "<=" => CondOp.Le,
                        "==" => CondOp.Eq,
                        "!=" => CondOp.Ne,
                        _ => throw new FormatException("unknown comparison '" + op + "' in \"" + text + "\" (use > >= < <= == !=)"),
                    };
                    atom = IsNumber(right) ? Cond.Compare(compare, first, Number(right, text)) : Cond.Compare(compare, first, right);
                }
            }

            return negated ? Cond.Not(atom) : atom;
        }

        static List<string> Split(string text)
        {
            var words = new List<string>();
            var at = 0;
            while (at < text.Length)
            {
                var c = text[at];
                if (char.IsWhiteSpace(c))
                {
                    at++;
                    continue;
                }

                var start = at;
                if (c == '<' || c == '>' || c == '=' || c == '!')
                {
                    at++;
                    if (at < text.Length && text[at] == '=')
                    {
                        at++;
                    }
                }
                else
                {
                    while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] != '<' && text[at] != '>' && text[at] != '=' && text[at] != '!')
                    {
                        at++;
                    }
                }

                words.Add(text.Substring(start, at - start));
            }

            return words;
        }

        static string? Word(List<string> words, int at) => at < words.Count ? words[at] : null;

        static string Need(List<string> words, ref int at, string text)
        {
            if (at >= words.Count)
            {
                throw new FormatException("condition \"" + text + "\" ends too early");
            }

            return words[at++];
        }

        static bool IsComparison(string? word) => word == ">" || word == ">=" || word == "<" || word == "<=" || word == "==" || word == "!=";

        static bool IsNumber(string word) => word.Length > 0 && (char.IsDigit(word[0]) || ((word[0] == '-' || word[0] == '+') && word.Length > 1));

        static int Number(string word, string text)
        {
            if (!int.TryParse(word, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
            {
                throw new FormatException("expected a whole number at '" + word + "' in \"" + text + "\"");
            }

            return value;
        }
    }
    internal sealed class TimelineOutbox
    {
        public TimelineOutbox(string channel, string? target = null)
        {
            Channel = channel;
            Target = target;
        }

        public string Channel { get; }

        public string? Target { get; }
    }

    internal sealed class TimelineStart
    {
        public TimelineStart(string eventName, string timeline)
        {
            Event = eventName;
            Timeline = timeline;
        }

        public string Event { get; }

        public string Timeline { get; }
    }

    internal sealed class ParamAnchor
    {
        public ParamAnchor(string name, string lane, string? pack = null)
        {
            Name = name;
            Lane = lane;
            Pack = pack;
        }

        public string Name { get; }

        public string Lane { get; }

        public string? Pack { get; }
    }

    internal sealed class ParamTerm
    {
        public ParamTerm(string from, string times)
        {
            From = from;
            Times = times;
        }

        public string From { get; }

        public string Times { get; }
    }

    internal sealed class ParamSource
    {
        public ParamSource(string param, string template)
        {
            Param = param;
            Template = template;
        }

        public string Param { get; }

        public string Template { get; }

        public List<ParamTerm> Terms { get; } = new List<ParamTerm>();

        public string? Add { get; set; }

        public string? Min { get; set; }

        public string? Max { get; set; }

        public Cond? When { get; set; }

        public string? From { get; set; }

        public int? AtLeast { get; set; }

        public int? AtMost { get; set; }
    }

    internal sealed class HudPercent
    {
        public HudPercent(string lane, string of)
        {
            Lane = lane;
            Of = of;
        }

        public string Lane { get; }

        public string Of { get; }
    }

    internal sealed class HudSpec
    {
        public List<string> Lanes { get; } = new List<string>();

        public List<HudPercent> Percent { get; } = new List<HudPercent>();

        public List<HudRows> Rows { get; } = new List<HudRows>();

    }

    internal sealed class HudRows
    {
        public HudRows(string name, string owner)
        {
            Name = name;
            Owner = owner;
        }

        public string Name { get; }

        public string Owner { get; }
    }

    internal sealed class TimelineGlue
    {
        public List<string> Cards { get; } = new List<string>();

        public List<TimelineOutbox> Outbox { get; } = new List<TimelineOutbox>();

        public List<TimelineStart> Starts { get; } = new List<TimelineStart>();

        public List<ParamAnchor> Anchors { get; } = new List<ParamAnchor>();

        public List<ParamSource> Params { get; } = new List<ParamSource>();

        public HudSpec Hud { get; } = new HudSpec();
    }

    internal sealed class ParamRule
    {
        public const int TermLimit = 4;
        public const long Micros = 1000000;
        public const long TimesLimit = 1000 * Micros;
        public const long AddLimit = 1000000000L * Micros;

        internal ParamRule(int param, int template, string where)
        {
            Param = param;
            Template = template;
            Where = where;
        }

        public int Param { get; }

        public int Template { get; }

        public string Where { get; }

        public bool IsBool => When != null || CompareFrom != null;

        internal List<(int Anchor, string Lane, long Times)> Terms { get; } = new List<(int, string, long)>();

        internal long Add { get; set; }

        internal long? Min { get; set; }

        internal long? Max { get; set; }

        internal Cond? When { get; set; }

        internal int AtomFirst { get; set; }

        internal int AtomCount { get; set; }

        internal (int Anchor, string Lane)? CompareFrom { get; set; }

        internal int? AtLeast { get; set; }

        internal int? AtMost { get; set; }

        public static bool TryMicros(string? text, out long micros)
        {
            micros = 0;
            if (string.IsNullOrEmpty(text))
            {
                return false;
            }

            var at = 0;
            var negative = text![0] == '-';
            if (text[0] == '-' || text[0] == '+')
            {
                at++;
            }

            long whole = 0;
            var digits = 0;
            while (at < text.Length && text[at] >= '0' && text[at] <= '9')
            {
                if (whole > AddLimit)
                {
                    return false;
                }

                whole = whole * 10 + (text[at++] - '0');
                digits++;
            }

            long fraction = 0;
            var places = 0;
            if (at < text.Length && text[at] == '.')
            {
                at++;
                while (at < text.Length && text[at] >= '0' && text[at] <= '9')
                {
                    if (++places > 6)
                    {
                        return false;
                    }

                    fraction = fraction * 10 + (text[at++] - '0');
                }

                if (places == 0)
                {
                    return false;
                }
            }

            if (at != text.Length || digits == 0 || whole > AddLimit / Micros)
            {
                return false;
            }

            for (var p = places; p < 6; p++)
            {
                fraction *= 10;
            }

            micros = whole * Micros + fraction;
            micros = negative ? -micros : micros;
            return true;
        }

        public static string Decimal(long micros)
        {
            var sign = micros < 0 ? "-" : string.Empty;
            var magnitude = micros < 0 ? -(decimal)micros : micros;
            var whole = decimal.Truncate(magnitude / Micros);
            var fraction = (long)(magnitude - whole * Micros);
            var text = sign + whole.ToString(CultureInfo.InvariantCulture);
            return fraction == 0 ? text : text + "." + fraction.ToString("000000", CultureInfo.InvariantCulture).TrimEnd('0');
        }
    }

    internal static class PackJson
    {
        public static TimelineGlue ReadTimelines(string json)
        {
            var problems = new List<string>();
            object? root;
            try
            {
                root = new Parser(json).Document();
            }
            catch (FormatException error)
            {
                throw new PackException(new[] { error.Message });
            }

            var glue = new TimelineGlue();
            Timelines(new List<KeyValuePair<string, object?>> { new KeyValuePair<string, object?>("timelines", root) }, glue, problems);
            if (problems.Count > 0)
            {
                throw new PackException(problems);
            }

            return glue;
        }

        static void Timelines(List<KeyValuePair<string, object?>> top, TimelineGlue glue, List<string> problems)
        {
            if (Field(top, "timelines") == null)
            {
                return;
            }

            var timelines = Object(Field(top, "timelines"), "pack.timelines", problems);
            if (timelines == null)
            {
                return;
            }

            foreach (var pair in timelines)
            {
                if (Array.IndexOf(new[] { "cards", "outbox", "starts", "anchors", "params", "hud" }, pair.Key) < 0)
                {
                    problems.Add("pack.timelines: unknown key '" + pair.Key + "' (expected cards, outbox, starts)");
                    problems.Add("pack.timelines: weave params use the keys anchors, params and hud");
                }
            }

            glue.Cards.AddRange(Names(timelines, "cards", "pack.timelines", problems));
            foreach (var (item, where) in Items(timelines, "outbox", "pack.timelines", problems))
            {
                var outbox = Object(item, where, problems);
                if (outbox != null)
                {
                    Known(outbox, where, problems, "channel", "target");
                    glue.Outbox.Add(new TimelineOutbox(Text(outbox, "channel", where, problems) ?? string.Empty, Field(outbox, "target") != null ? Text(outbox, "target", where, problems) : null));
                }
            }

            foreach (var (item, where) in Items(timelines, "starts", "pack.timelines", problems))
            {
                var start = Object(item, where, problems);
                if (start != null)
                {
                    Known(start, where, problems, "event", "timeline");
                    glue.Starts.Add(new TimelineStart(Text(start, "event", where, problems) ?? string.Empty, Text(start, "timeline", where, problems) ?? string.Empty));
                }
            }

            Anchors(timelines, glue, problems);
            Params(timelines, glue, problems);
            Hud(timelines, glue, problems);
        }

        static void Anchors(List<KeyValuePair<string, object?>> timelines, TimelineGlue glue, List<string> problems)
        {
            if (Field(timelines, "anchors") == null)
            {
                return;
            }

            var anchors = Object(Field(timelines, "anchors"), "pack.timelines.anchors", problems);
            foreach (var pair in anchors ?? new List<KeyValuePair<string, object?>>())
            {
                var where = "pack.timelines.anchors." + pair.Key;
                var anchor = Object(pair.Value, where, problems);
                if (anchor != null)
                {
                    Known(anchor, where, problems, "lane", "pack");
                    glue.Anchors.Add(new ParamAnchor(pair.Key, Text(anchor, "lane", where, problems) ?? string.Empty, Field(anchor, "pack") != null ? Text(anchor, "pack", where, problems) : null));
                }
            }
        }

        static void Params(List<KeyValuePair<string, object?>> timelines, TimelineGlue glue, List<string> problems)
        {
            if (Field(timelines, "params") == null)
            {
                return;
            }

            var paramsByName = Object(Field(timelines, "params"), "pack.timelines.params", problems);
            foreach (var param in paramsByName ?? new List<KeyValuePair<string, object?>>())
            {
                var rows = Object(param.Value, "pack.timelines.params." + param.Key, problems);
                foreach (var row in rows ?? new List<KeyValuePair<string, object?>>())
                {
                    var where = "pack.timelines.params." + param.Key + "." + row.Key;
                    var body = Object(row.Value, where, problems);
                    if (body == null)
                    {
                        continue;
                    }

                    Known(body, where, problems, "terms", "add", "clamp", "min", "max", "when", "from", "atLeast", "atMost");
                    var source = new ParamSource(param.Key, row.Key)
                    {
                        Add = Decimal(body, "add", where, problems),
                        Min = Decimal(body, "min", where, problems),
                        Max = Decimal(body, "max", where, problems),
                        When = When(body, "when", where, problems),
                        From = Field(body, "from") != null ? Text(body, "from", where, problems) : null,
                        AtLeast = Int(body, "atLeast", where, problems),
                        AtMost = Int(body, "atMost", where, problems),
                    };
                    foreach (var (item, at) in Items(body, "clamp", where, problems))
                    {
                        if (source.Min == null)
                        {
                            source.Min = DecimalOf(item, at, problems);
                        }
                        else if (source.Max == null)
                        {
                            source.Max = DecimalOf(item, at, problems);
                        }
                        else
                        {
                            problems.Add(at + ": clamp is [low, high]");
                        }
                    }

                    foreach (var (item, at) in Items(body, "terms", where, problems))
                    {
                        if (item is List<object?> term && term.Count == 2 && term[0] is string from)
                        {
                            source.Terms.Add(new ParamTerm(from, DecimalOf(term[1], at + "[1]", problems) ?? "0"));
                        }
                        else
                        {
                            problems.Add(at + ": a term is [\"self.Lane\" or \"anchor.Lane\", \"decimal\"]");
                        }
                    }

                    glue.Params.Add(source);
                }
            }
        }

        static void Hud(List<KeyValuePair<string, object?>> timelines, TimelineGlue glue, List<string> problems)
        {
            if (Field(timelines, "hud") == null)
            {
                return;
            }

            var hud = Object(Field(timelines, "hud"), "pack.timelines.hud", problems);
            if (hud == null)
            {
                return;
            }

            Known(hud, "pack.timelines.hud", problems, "lanes", "percent", "rows");
            glue.Hud.Lanes.AddRange(Names(hud, "lanes", "pack.timelines.hud", problems));
            foreach (var (item, at) in Items(hud, "percent", "pack.timelines.hud", problems))
            {
                if (item is List<object?> pair && pair.Count == 2 && pair[0] is string lane && pair[1] is string of)
                {
                    glue.Hud.Percent.Add(new HudPercent(lane, of));
                }
                else
                {
                    problems.Add(at + ": a percent is [\"Lane\", \"OfLane\"]");
                }
            }

            if (Field(hud, "rows") == null)
            {
                return;
            }

            foreach (var pair in Object(Field(hud, "rows"), "pack.timelines.hud.rows", problems) ?? new List<KeyValuePair<string, object?>>())
            {
                var where = "pack.timelines.hud.rows." + pair.Key;
                var rows = Object(pair.Value, where, problems);
                if (rows != null)
                {
                    Known(rows, where, problems, "owner");
                    glue.Hud.Rows.Add(new HudRows(pair.Key, Text(rows, "owner", where, problems) ?? string.Empty));
                }
            }
        }

        static string? Decimal(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            return value == null ? null : DecimalOf(value, where + "." + key, problems);
        }

        static string? DecimalOf(object? value, string where, List<string> problems)
        {
            if (value is string text)
            {
                return text;
            }

            if (value is long whole)
            {
                return whole.ToString(CultureInfo.InvariantCulture);
            }

            problems.Add(where + ": expected a decimal such as \"0.25\"");
            return null;
        }

        static Cond? When(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            if (value == null)
            {
                return null;
            }

            if (value is not string text)
            {
                problems.Add(where + "." + key + ": a condition is a string such as \"Health < 30% of MaxHealth and Execute > 0\"");
                return null;
            }

            try
            {
                return CondText.Parse(text);
            }
            catch (FormatException error)
            {
                problems.Add(where + "." + key + ": " + error.Message);
                return null;
            }
        }

        static void Known(List<KeyValuePair<string, object?>> owner, string where, List<string> problems, params string[] keys)
        {
            foreach (var pair in owner)
            {
                if (Array.IndexOf(keys, pair.Key) < 0)
                {
                    problems.Add(where + ": unknown key '" + pair.Key + "' (expected " + string.Join(", ", keys) + ")");
                }
            }
        }

        static object? Field(List<KeyValuePair<string, object?>> owner, string key)
        {
            foreach (var pair in owner)
            {
                if (pair.Key == key)
                {
                    return pair.Value;
                }
            }

            return null;
        }

        static List<KeyValuePair<string, object?>>? Object(object? value, string where, List<string> problems)
        {
            if (value is List<KeyValuePair<string, object?>> map)
            {
                return map;
            }

            problems.Add(where + ": expected an object");
            return null;
        }

        static IEnumerable<(object? Item, string Where)> Items(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            if (value == null)
            {
                yield break;
            }

            if (value is not List<object?> list)
            {
                problems.Add(where + "." + key + ": expected an array");
                yield break;
            }

            for (var i = 0; i < list.Count; i++)
            {
                yield return (list[i], where + "." + key + "[" + i.ToString(CultureInfo.InvariantCulture) + "]");
            }
        }

        static List<string> Names(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var names = new List<string>();
            foreach (var (item, at) in Items(owner, key, where, problems))
            {
                if (item is string name)
                {
                    names.Add(name);
                }
                else
                {
                    problems.Add(at + ": expected a name");
                }
            }

            return names;
        }

        static IEnumerable<(string Key, int Value)> Pairs(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            if (value == null)
            {
                yield break;
            }

            var map = Object(value, where + "." + key, problems);
            if (map == null)
            {
                yield break;
            }

            foreach (var pair in map)
            {
                if (pair.Value is long number && number >= int.MinValue && number <= int.MaxValue)
                {
                    yield return (pair.Key, (int)number);
                }
                else
                {
                    problems.Add(where + "." + key + "." + pair.Key + ": expected a whole number in int32 range");
                }
            }
        }

        static string? Text(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            if (Field(owner, key) is string text)
            {
                return text;
            }

            problems.Add(where + "." + key + ": expected a string");
            return null;
        }

        static int? Int(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            if (value == null)
            {
                return null;
            }

            if (value is long number && number >= int.MinValue && number <= int.MaxValue)
            {
                return (int)number;
            }

            problems.Add(where + "." + key + ": expected a whole number in int32 range");
            return null;
        }

        static bool Bool(List<KeyValuePair<string, object?>> owner, string key, string where, List<string> problems)
        {
            var value = Field(owner, key);
            if (value == null)
            {
                return false;
            }

            if (value is bool flag)
            {
                return flag;
            }

            problems.Add(where + "." + key + ": expected true or false");
            return false;
        }

        sealed class Parser
        {
            public const int DepthLimit = 64;
            readonly string text;
            int at;
            int depth;

            public Parser(string text)
            {
                this.text = text;
            }

            public object? Document()
            {
                var value = Value();
                Space();
                if (at != text.Length)
                {
                    Fail("unexpected text after the pack");
                }

                return value;
            }

            object? Value()
            {
                Space();
                if (at >= text.Length)
                {
                    Fail("unexpected end of text");
                }

                var c = text[at];
                switch (c)
                {
                    case '{':
                        Nest();
                        var map = ObjectValue();
                        depth--;
                        return map;
                    case '[':
                        Nest();
                        var list = ArrayValue();
                        depth--;
                        return list;
                    case '"':
                        return StringValue();
                    case 't':
                        Word("true");
                        return true;
                    case 'f':
                        Word("false");
                        return false;
                    case 'n':
                        Word("null");
                        return null;
                    default:
                        if (c == '-' || (c >= '0' && c <= '9'))
                        {
                            return Number();
                        }

                        Fail("unexpected character '" + c + "'");
                        return null;
                }
            }

            void Nest()
            {
                if (++depth > DepthLimit)
                {
                    Fail("nesting deeper than " + DepthLimit);
                }
            }

            List<KeyValuePair<string, object?>> ObjectValue()
            {
                var map = new List<KeyValuePair<string, object?>>();
                var keys = new HashSet<string>(StringComparer.Ordinal);
                at++;
                Space();
                if (Peek('}'))
                {
                    at++;
                    return map;
                }

                while (true)
                {
                    Space();
                    if (!Peek('"'))
                    {
                        Fail("expected a key");
                    }

                    var key = StringValue();
                    if (!keys.Add(key))
                    {
                        Fail("duplicate key '" + key + "'");
                    }

                    Space();
                    Expect(':');
                    map.Add(new KeyValuePair<string, object?>(key, Value()));
                    Space();
                    if (Peek(','))
                    {
                        at++;
                        continue;
                    }

                    Expect('}');
                    return map;
                }
            }

            List<object?> ArrayValue()
            {
                var list = new List<object?>();
                at++;
                Space();
                if (Peek(']'))
                {
                    at++;
                    return list;
                }

                while (true)
                {
                    list.Add(Value());
                    Space();
                    if (Peek(','))
                    {
                        at++;
                        continue;
                    }

                    Expect(']');
                    return list;
                }
            }

            string StringValue()
            {
                at++;
                var builder = new StringBuilder();
                while (true)
                {
                    if (at >= text.Length)
                    {
                        Fail("unterminated string");
                    }

                    var c = text[at++];
                    if (c == '"')
                    {
                        return builder.ToString();
                    }

                    if (c != '\\')
                    {
                        if (c < ' ')
                        {
                            Fail("unescaped control character in string");
                        }

                        builder.Append(c);
                        continue;
                    }

                    if (at >= text.Length)
                    {
                        Fail("unterminated string");
                    }

                    var escape = text[at++];
                    switch (escape)
                    {
                        case '"':
                        case '\\':
                        case '/':
                            builder.Append(escape);
                            break;
                        case 'n':
                            builder.Append('\n');
                            break;
                        case 't':
                            builder.Append('\t');
                            break;
                        case 'r':
                            builder.Append('\r');
                            break;
                        case 'b':
                            builder.Append('\b');
                            break;
                        case 'f':
                            builder.Append('\f');
                            break;
                        case 'u':
                            var code = 0;
                            for (var i = 0; i < 4; i++)
                            {
                                if (at >= text.Length)
                                {
                                    Fail("bad \\u escape");
                                }

                                var hex = text[at++];
                                var digit = hex >= '0' && hex <= '9' ? hex - '0'
                                    : hex >= 'a' && hex <= 'f' ? hex - 'a' + 10
                                    : hex >= 'A' && hex <= 'F' ? hex - 'A' + 10 : -1;
                                if (digit < 0)
                                {
                                    Fail("bad \\u escape");
                                }

                                code = (code << 4) | digit;
                            }

                            builder.Append((char)code);
                            break;
                        default:
                            Fail("bad escape '\\" + escape + "'");
                            break;
                    }
                }
            }

            object Number()
            {
                var start = at;
                if (Peek('-'))
                {
                    at++;
                }

                if (Peek('0') && at + 1 < text.Length && text[at + 1] >= '0' && text[at + 1] <= '9')
                {
                    Fail("numbers in JSON cannot have leading zeroes");
                }

                while (at < text.Length && text[at] >= '0' && text[at] <= '9')
                {
                    at++;
                }

                if (at < text.Length && (text[at] == '.' || text[at] == 'e' || text[at] == 'E'))
                {
                    Fail("numbers in a pack are whole numbers");
                }

                if (!long.TryParse(text.Substring(start, at - start), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
                {
                    Fail("bad number '" + text.Substring(start, at - start) + "'");
                }

                return value;
            }

            void Word(string word)
            {
                if (string.CompareOrdinal(text, at, word, 0, word.Length) != 0)
                {
                    Fail("expected '" + word + "'");
                }

                at += word.Length;
            }

            void Space()
            {
                while (at < text.Length && text[at] is ' ' or '\t' or '\r' or '\n')
                {
                    at++;
                }
            }

            bool Peek(char c) => at < text.Length && text[at] == c;

            void Expect(char c)
            {
                if (!Peek(c))
                {
                    Fail("expected '" + c + "'");
                }

                at++;
            }

            void Fail(string message)
            {
                var line = 1;
                var column = 1;
                for (var i = 0; i < at && i < text.Length; i++)
                {
                    if (text[i] == '\n')
                    {
                        line++;
                        column = 1;
                    }
                    else
                    {
                        column++;
                    }
                }

                throw new FormatException("json line " + line.ToString(CultureInfo.InvariantCulture) + " column " + column.ToString(CultureInfo.InvariantCulture) + ": " + message);
            }
        }
    }
}
