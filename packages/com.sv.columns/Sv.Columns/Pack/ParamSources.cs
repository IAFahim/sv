using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Sv.Columns
{
    public enum ParamKind : byte
    {
        Float = 0,
        Int = 1,
        Bool = 2,
    }

    public sealed class ParamRule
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

        internal string Text(IReadOnlyList<ParamAnchor> anchors)
        {
            string From(int anchor, string lane) => (anchor < 0 ? "self" : anchors[anchor].Name) + "." + lane;
            if (When != null)
            {
                return "bool = " + When;
            }

            if (CompareFrom is { } from)
            {
                var parts = new List<string>();
                if (AtLeast != null)
                {
                    parts.Add(From(from.Anchor, from.Lane) + " >= " + AtLeast.Value.ToString(CultureInfo.InvariantCulture));
                }

                if (AtMost != null)
                {
                    parts.Add(From(from.Anchor, from.Lane) + " <= " + AtMost.Value.ToString(CultureInfo.InvariantCulture));
                }

                return "bool = " + string.Join(" and ", parts);
            }

            var sum = new StringBuilder(Decimal(Add));
            foreach (var (anchor, lane, times) in Terms)
            {
                sum.Append(times < 0 ? " - " : " + ").Append(Decimal(Math.Abs(times))).Append(" x ").Append(From(anchor, lane));
            }

            var text = sum.ToString();
            if (Min != null || Max != null)
            {
                text = "clamp(" + text + ", " + (Min != null ? Decimal(Min.Value) : "-") + ", " + (Max != null ? Decimal(Max.Value) : "-") + ")";
            }

            return "number = " + text;
        }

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

    public sealed class ParamSources
    {
        public static readonly ParamSources Empty = new ParamSources(Array.Empty<string>(), new List<ParamAnchor>(), new List<ParamRule>(), Array.Empty<Atom>(), new HudSpec());

        internal ParamSources(string[] names, List<ParamAnchor> anchors, List<ParamRule> rules, Atom[] atoms, HudSpec hud)
        {
            Names = names;
            Anchors = anchors;
            Rules = rules;
            Atoms = atoms;
            Hud = hud;
        }

        public IReadOnlyList<string> Names { get; }

        public IReadOnlyList<ParamAnchor> Anchors { get; }

        public IReadOnlyList<ParamRule> Rules { get; }

        public HudSpec Hud { get; }

        internal Atom[] Atoms { get; }

        public bool IsEmpty => Rules.Count == 0;

        public int IndexOf(string name) => Array.IndexOf((string[])Names, name);

        public ParamRule? RuleFor(int param, int template)
        {
            ParamRule? every = null;
            foreach (var rule in Rules)
            {
                if (rule.Param != param)
                {
                    continue;
                }

                if (rule.Template == template)
                {
                    return rule;
                }

                if (rule.Template < 0)
                {
                    every = rule;
                }
            }

            return every;
        }

        public string? Rule(int param, int template) => RuleFor(param, template)?.Text(Anchors);

        public string Source(CompiledPack pack, int param)
        {
            var specific = false;
            foreach (var rule in Rules)
            {
                specific |= rule.Param == param && rule.Template >= 0;
            }

            var parts = new List<string>();
            var every = false;
            foreach (var rule in Rules)
            {
                if (rule.Param == param)
                {
                    every |= rule.Template < 0;
                    parts.Add((rule.Template >= 0 ? pack.TemplateNames[rule.Template] : specific ? "other templates" : "every template") + ": " + rule.Text(Anchors));
                }
            }

            if (!every)
            {
                parts.Add("other templates: no source, the clip's default");
            }

            return string.Join("; ", parts);
        }

        public string Dump(CompiledPack pack)
        {
            var text = new StringBuilder();
            for (var p = 0; p < Names.Count; p++)
            {
                text.Append("param ").Append(Names[p]).Append('\n');
                foreach (var rule in Rules)
                {
                    if (rule.Param == p)
                    {
                        text.Append("  ").Append(rule.Template < 0 ? "every template" : "template " + pack.TemplateNames[rule.Template]).Append(": ").Append(rule.Text(Anchors)).Append('\n');
                    }
                }
            }

            foreach (var anchor in Anchors)
            {
                text.Append("anchor ").Append(anchor.Name).Append(": lane ").Append(anchor.Lane).Append(" holds slot + 1").Append(anchor.Pack != null ? " in pack " + anchor.Pack : " in this pack").Append('\n');
            }

            if (Hud.Lanes.Count > 0 || Hud.Percent.Count > 0)
            {
                text.Append("hud lanes: ").Append(string.Join(", ", Hud.Lanes));
                foreach (var percent in Hud.Percent)
                {
                    text.Append("; ").Append(percent.Lane).Append("_Percent of ").Append(percent.Of);
                }

                text.Append('\n');
            }

            foreach (var rows in Hud.Rows)
            {
                text.Append("hud rows ").Append(rows.Name).Append(": the live entities whose ").Append(rows.Owner).Append(" holds the shown entity's slot + 1\n");
            }

            return text.ToString();
        }
    }
}
