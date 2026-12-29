using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sv.Columns
{
    public sealed class ReferenceParams
    {
        static readonly BigInteger Million = 1000000;
        readonly CompiledPack pack;
        readonly IReadOnlyList<ParamKind> kinds;
        readonly IReadOnlyDictionary<string, CompiledPack> others;

        public ReferenceParams(CompiledPack pack, IReadOnlyList<ParamKind> kinds, IReadOnlyDictionary<string, CompiledPack>? anchorPacks = null)
        {
            this.pack = pack;
            this.kinds = kinds;
            others = anchorPacks ?? new Dictionary<string, CompiledPack>();
        }

        public int? Value(ColumnView self, IReadOnlyDictionary<string, ColumnView>? anchorViews, int slot, int param)
        {
            var template = self.TemplateOf(slot);
            var rule = template < 0 ? null : pack.Params.RuleFor(param, template);
            if (rule == null)
            {
                return null;
            }

            if (rule.When != null)
            {
                return Holds(rule.When, self, slot) ? 1 : 0;
            }

            if (rule.CompareFrom is { } from)
            {
                var value = Read(from.Anchor, from.Lane, self, anchorViews, slot);
                return (rule.AtLeast == null || value >= rule.AtLeast) && (rule.AtMost == null || value <= rule.AtMost) ? 1 : 0;
            }

            var sum = (BigInteger)rule.Add;
            foreach (var (anchor, lane, times) in rule.Terms)
            {
                sum += (BigInteger)Read(anchor, lane, self, anchorViews, slot) * times;
            }

            sum = rule.Max != null && sum > rule.Max.Value ? rule.Max.Value : sum;
            sum = rule.Min != null && sum < rule.Min.Value ? rule.Min.Value : sum;
            return kinds[param] == ParamKind.Float ? FloatBits(sum) : IntOf(sum);
        }

        public string Dump(ColumnView self, IReadOnlyDictionary<string, ColumnView>? anchorViews)
        {
            var text = new System.Text.StringBuilder();
            for (var slot = 0; slot < self.Capacity; slot++)
            {
                for (var p = 0; p < pack.Params.Names.Count && self.IsAlive(slot); p++)
                {
                    if (Value(self, anchorViews, slot, p) != null)
                    {
                        text.Append("entity ").Append(slot).Append(' ').Append(pack.TemplateNames[self.TemplateOf(slot)]).Append(": ").Append(Explain(self, anchorViews, slot, p)).Append('\n');
                    }
                }
            }

            return text.ToString();
        }

        public string Explain(ColumnView self, IReadOnlyDictionary<string, ColumnView>? anchorViews, int slot, int param)
        {
            var name = pack.Params.Names[param];
            var value = Value(self, anchorViews, slot, param);
            var rule = value == null ? null : pack.Params.RuleFor(param, self.TemplateOf(slot));
            if (rule == null || value == null)
            {
                return name + " unset, the clip's own value applies";
            }

            string From(int anchor, string lane) => (anchor < 0 ? string.Empty : pack.Params.Anchors[anchor].Name + ".") + lane + " " + Read(anchor, lane, self, anchorViews, slot).ToString(System.Globalization.CultureInfo.InvariantCulture);
            string why;
            if (rule.When != null)
            {
                why = rule.When.ToString();
            }
            else if (rule.CompareFrom is { } from)
            {
                why = From(from.Anchor, from.Lane) + (rule.AtLeast != null ? ", at least " + rule.AtLeast : string.Empty) + (rule.AtMost != null ? ", at most " + rule.AtMost : string.Empty);
            }
            else
            {
                var sum = new System.Text.StringBuilder(ParamRule.Decimal(rule.Add));
                foreach (var (anchor, lane, times) in rule.Terms)
                {
                    sum.Append(times < 0 ? " - " : " + ").Append(ParamRule.Decimal(Math.Abs(times))).Append(" x ").Append(From(anchor, lane));
                }

                if (rule.Min != null || rule.Max != null)
                {
                    sum.Append(", clamped to ").Append(rule.Min != null ? ParamRule.Decimal(rule.Min.Value) : "-").Append("..").Append(rule.Max != null ? ParamRule.Decimal(rule.Max.Value) : "-");
                }

                why = sum.ToString();
            }

            return name + " = " + Show(kinds[param], value.Value) + " <- " + why;
        }

        public static string Show(ParamKind kind, int value) => kind switch
        {
            ParamKind.Float => BitConverter.Int32BitsToSingle(value).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            ParamKind.Bool => value != 0 ? "true" : "false",
            _ => value.ToString(System.Globalization.CultureInfo.InvariantCulture),
        };

        int Read(int anchor, string lane, ColumnView self, IReadOnlyDictionary<string, ColumnView>? anchorViews, int slot)
        {
            if (anchor < 0)
            {
                return self.Get(slot, pack.Lane(lane));
            }

            var spec = pack.Params.Anchors[anchor];
            var target = unchecked(self.Get(slot, pack.Lane(spec.Lane)) - 1);
            if (target < 0)
            {
                return 0;
            }

            if (spec.Pack == null)
            {
                return self.Get(target, pack.Lane(lane));
            }

            return anchorViews![spec.Pack].Get(target, others[spec.Pack].Lane(lane));
        }

        bool Holds(Cond cond, ColumnView self, int slot)
        {
            if (cond.Op == CondOp.All)
            {
                foreach (var part in cond.Parts)
                {
                    if (!Holds(part, self, slot))
                    {
                        return false;
                    }
                }

                return true;
            }

            bool holds;
            switch (cond.Op)
            {
                case CondOp.Event:
                    holds = self.Event(slot, pack.Event(cond.Lane));
                    break;
                case CondOp.Entered:
                    holds = self.Entered(slot, pack.Event(cond.Lane));
                    break;
                case CondOp.Bit:
                    holds = (self.Get(slot, pack.Lane(cond.Lane)) >> cond.Value & 1) != 0;
                    break;
                case CondOp.Below:
                    holds = (long)self.Get(slot, pack.Lane(cond.Lane)) * 100 < (long)self.Get(slot, pack.Lane(cond.Other!)) * cond.Value;
                    break;
                default:
                    long left = self.Get(slot, pack.Lane(cond.Lane));
                    long right = cond.Other != null ? self.Get(slot, pack.Lane(cond.Other)) : cond.Value;
                    holds = cond.Op switch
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

            return holds != cond.Negated;
        }

        public static int IntOf(BigInteger micros)
        {
            var whole = BigInteger.DivRem(micros, Million, out var rest);
            var twice = BigInteger.Abs(rest) * 2;
            if (twice > Million || (twice == Million && !whole.IsEven))
            {
                whole += micros.Sign;
            }

            return whole > int.MaxValue ? int.MaxValue : whole < int.MinValue ? int.MinValue : (int)whole;
        }

        public static int FloatBits(BigInteger micros)
        {
            if (micros.IsZero)
            {
                return 0;
            }

            var magnitude = BigInteger.Abs(micros);
            var guess = BitConverter.SingleToInt32Bits((float)((double)magnitude / 1e6));
            var best = guess;
            var bestDistance = Distance(guess, magnitude);
            foreach (var candidate in new[] { guess - 1, guess + 1 })
            {
                var distance = Distance(candidate, magnitude);
                if (distance < bestDistance || (distance == bestDistance && (candidate & 1) == 0))
                {
                    best = candidate;
                    bestDistance = distance;
                }
            }

            return micros.Sign < 0 ? best | int.MinValue : best;
        }

        static BigInteger Distance(int bits, BigInteger magnitude)
        {
            var field = (bits >> 23) & 0xFF;
            var mantissa = (BigInteger)(bits & 0x7FFFFF);
            var shift = 1;
            if (field != 0)
            {
                mantissa += 1 << 23;
                shift = field;
            }

            return BigInteger.Abs(mantissa * Million * BigInteger.Pow(2, shift) - magnitude * BigInteger.Pow(2, 150));
        }
    }
}
