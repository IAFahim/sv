using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Sv.Columns;
using Sv.Host;
using Sv.Rules;

namespace Sv.Pack
{
    public static class HostParamsDump
    {
        public static HostParams Compile(PackPlan plan, string json, string? ints)
        {
            var glue = PackJson.ReadTimelines(json);
            var asInt = new HashSet<string>((ints ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries), StringComparer.Ordinal);
            var kinds = new Dictionary<string, ParamKind>(StringComparer.Ordinal);
            foreach (var source in glue.Params)
            {
                var flag = source.When != null || source.From != null || source.AtLeast != null || source.AtMost != null;
                kinds[source.Param] = flag ? ParamKind.Bool : asInt.Contains(source.Param) ? ParamKind.Int : ParamKind.Float;
            }

            return HostParams.Compile(plan.Schema, json, kinds);
        }

        public static string Dump(PackPlan plan, string json, string? set, string? ints)
        {
            var weave = Compile(plan, json, ints);
            var pack = HostPack.From(plan);
            var templates = pack.Templates;
            using var world = World.Create(pack.Classes, pack.Channels, Math.Max(1, templates) * Slot.Rows);
            var stats = new StatMachine(world, pack.Stats, pack.Sources, pack.CurveValues, pack.Cards, 2);
            var values = new int[pack.Classes.Length];
            var bits = new uint[values.Length];
            for (var template = 0; template < templates; template++)
            {
                Array.Copy(pack.TemplateValues[template], values, values.Length);
                foreach (var stat in pack.Stats)
                {
                    stats.SetTemplateBase(template, stat.Lane, values[stat.Lane]);
                }

                stats.FoldTemplate(template, values);
                for (var lane = 0; lane < values.Length; lane++)
                {
                    bits[lane] = (uint)values[lane];
                }

                world.AddTemplate(bits);
            }

            for (var template = 0; template < templates; template++)
            {
                var slot = world.Acquire(template);
                foreach (var pair in (set ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries))
                {
                    var parts = pair.Split('=');
                    var def = parts.Length == 2 ? plan.Schema.FindByName(ValueClass.Stat, parts[0]) ?? plan.Schema.FindByName(ValueClass.Intrinsic, parts[0]) : null;
                    if (def == null || !ParamRule.TryMicros(parts[1], out var micros))
                    {
                        throw new ArgumentException("--set takes Lane=number pairs for stats and intrinsics, not '" + pair + "'");
                    }

                    var scale = StatLaw.ScaleOrOne(def.Scale);
                    if (micros * scale % ParamRule.Micros != 0)
                    {
                        throw new ArgumentException("--set " + pair + ": " + parts[0] + " keeps " + (scale.ToString(CultureInfo.InvariantCulture).Length - 1) + " decimals");
                    }

                    world.Write(slot, def.Lane, checked((int)(micros * scale / ParamRule.Micros)));
                }
            }

            var text = string.Join(string.Empty, weave.Warnings.Select(w => "warning: " + w + "\n"));
            stats.Dispose();
            return text + weave.Dump(world);
        }
    }
}
