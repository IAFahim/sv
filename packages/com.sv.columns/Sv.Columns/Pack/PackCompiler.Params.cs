using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sv.Columns
{
    internal static partial class PackCompiler
    {
        sealed partial class Scope
        {
            ParamSources paramSources = ParamSources.Empty;

            internal ParamSources ParamSources => paramSources;

            void CheckParams()
            {
                var glue = pack.Timelines;
                var anchors = new List<ParamAnchor>();
                var anchorIndex = new Dictionary<string, int>(StringComparer.Ordinal);
                for (var i = 0; i < glue.Anchors.Count; i++)
                {
                    var anchor = glue.Anchors[i];
                    var where = "timelines.anchors." + anchor?.Name;
                    if (anchor == null || string.IsNullOrEmpty(anchor.Name) || anchor.Name == "self" || anchor.Name.IndexOf('.') >= 0)
                    {
                        Problem(where + ": an anchor needs a name other than self, without a dot");
                        continue;
                    }

                    if (!anchorIndex.ContainsKey(anchor.Name))
                    {
                        anchorIndex[anchor.Name] = anchors.Count;
                        anchors.Add(anchor);
                    }
                    else
                    {
                        Problem(where + ": anchor '" + anchor.Name + "' is listed twice");
                    }

                    LaneOf(anchor.Lane, where + ".lane");
                    if (anchor.Pack != null && anchor.Pack.Length == 0)
                    {
                        Problem(where + ".pack: name the pack or leave it out");
                    }
                }

                var names = new List<string>();
                var rules = new List<ParamRule>();
                var atomList = new List<Atom>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                for (var i = 0; i < glue.Params.Count; i++)
                {
                    var source = glue.Params[i];
                    if (source == null || string.IsNullOrEmpty(source.Param))
                    {
                        Problem("timelines.params[" + i + "]: a source names its param");
                        continue;
                    }

                    var where = "timelines.params." + source.Param + "." + source.Template;
                    var template = source.Template == "*" ? -1 : templates.TryGetValue(source.Template ?? string.Empty, out var found) ? found : -2;
                    if (template == -2)
                    {
                        Problem(where + ": unknown template '" + source.Template + "' (or \"*\" for every template)");
                        continue;
                    }

                    if (!seen.Add(source.Param + "\n" + source.Template))
                    {
                        Problem(where + ": this param has two sources for one template");
                        continue;
                    }

                    var param = names.IndexOf(source.Param);
                    if (param < 0)
                    {
                        param = names.Count;
                        names.Add(source.Param);
                    }

                    var rule = new ParamRule(param, template, where);
                    var number = source.Terms.Count > 0 || source.Add != null || source.Min != null || source.Max != null;
                    var condition = source.When != null;
                    var compare = source.From != null || source.AtLeast != null || source.AtMost != null;
                    if ((number ? 1 : 0) + (condition ? 1 : 0) + (compare ? 1 : 0) != 1)
                    {
                        Problem(where + ": a source is one of: a number (terms, add, clamp), a condition (when), or a compare (from with atLeast or atMost)");
                        continue;
                    }

                    if (number)
                    {
                        NumberRule(source, rule, where, anchors, anchorIndex);
                    }
                    else if (condition)
                    {
                        rule.When = source.When;
                        rule.AtomFirst = atomList.Count;
                        AtomsOf(source.When!, where + ".when", atomList);
                        rule.AtomCount = atomList.Count - rule.AtomFirst;
                    }
                    else
                    {
                        rule.CompareFrom = FromOf(source.From, where + ".from", anchors, anchorIndex);
                        rule.AtLeast = source.AtLeast;
                        rule.AtMost = source.AtMost;
                        if (source.AtLeast == null && source.AtMost == null)
                        {
                            Problem(where + ": a compare needs atLeast, atMost or both");
                        }
                        else if (source.AtLeast != null && source.AtMost != null && source.AtLeast > source.AtMost)
                        {
                            Problem(where + ": atLeast " + source.AtLeast + " is above atMost " + source.AtMost);
                        }
                    }

                    rules.Add(rule);
                }

                foreach (var lane in glue.Hud.Lanes)
                {
                    LaneOf(lane, "timelines.hud.lanes");
                }

                foreach (var percent in glue.Hud.Percent)
                {
                    LaneOf(percent?.Lane!, "timelines.hud.percent");
                    LaneOf(percent?.Of!, "timelines.hud.percent");
                }

                foreach (var rows in glue.Hud.Rows)
                {
                    LaneOf(rows?.Owner!, "timelines.hud.rows." + rows?.Name);
                }

                if (glue.Hud.Rows.Count != 0 && glue.Hud.Lanes.Count == 0 && glue.Hud.Percent.Count == 0)
                {
                    Problem("timelines.hud.rows: a row shows the hud lanes of one item; list them in timelines.hud.lanes");
                }

                paramSources = new ParamSources(names.ToArray(), anchors, rules, atomList.ToArray(), glue.Hud);
            }

            void NumberRule(ParamSource source, ParamRule rule, string where, List<ParamAnchor> anchors, Dictionary<string, int> anchorIndex)
            {
                if (source.Terms.Count > ParamRule.TermLimit)
                {
                    Problem(where + ": a source adds at most " + ParamRule.TermLimit + " terms, this one has " + source.Terms.Count);
                }

                var reach = BigInteger.Zero;
                for (var t = 0; t < source.Terms.Count; t++)
                {
                    var term = source.Terms[t];
                    var at = where + ".terms[" + t + "]";
                    var from = FromOf(term?.From, at, anchors, anchorIndex);
                    if (!ParamRule.TryMicros(term?.Times, out var times) || Math.Abs(times) > ParamRule.TimesLimit)
                    {
                        Problem(at + ": '" + term?.Times + "' is not a decimal from -1000 to 1000 with at most 6 places");
                    }

                    rule.Terms.Add((from.Anchor, from.Lane, times));
                    reach += BigInteger.Abs(times) * ((BigInteger)int.MaxValue + 1);
                }

                rule.Add = Micros(source.Add, where + ".add") ?? 0;
                rule.Min = Micros(source.Min, where + ".min");
                rule.Max = Micros(source.Max, where + ".max");
                if (rule.Min != null && rule.Max != null && rule.Min > rule.Max)
                {
                    Problem(where + ": clamp low " + source.Min + " is above high " + source.Max);
                }

                if (reach + BigInteger.Abs(rule.Add) > long.MaxValue)
                {
                    Problem(where + ": the sum can overflow 64 bits; use smaller coefficients");
                }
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

                Problem(where + ": '" + text + "' is not a decimal from -1000000000 to 1000000000 with at most 6 places");
                return 0;
            }

            (int Anchor, string Lane) FromOf(string? text, string where, List<ParamAnchor> anchors, Dictionary<string, int> anchorIndex)
            {
                var dot = text?.IndexOf('.') ?? -1;
                if (text == null || dot <= 0 || dot == text.Length - 1)
                {
                    Problem(where + ": '" + text + "' is not self.Lane or anchor.Lane");
                    return (-1, string.Empty);
                }

                var owner = text.Substring(0, dot);
                var lane = text.Substring(dot + 1);
                if (owner == "self")
                {
                    LaneOf(lane, where);
                    return (-1, lane);
                }

                if (!anchorIndex.TryGetValue(owner, out var anchor))
                {
                    Problem(where + ": unknown anchor '" + owner + "' (declare it in timelines.anchors)");
                    return (-1, lane);
                }

                if (anchors[anchor].Pack == null)
                {
                    LaneOf(lane, where);
                }

                return (anchor, lane);
            }
        }
    }
}
