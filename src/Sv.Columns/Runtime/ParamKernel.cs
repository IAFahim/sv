using System.Runtime.CompilerServices;

namespace Sv.Columns
{
    public struct ParamTermRow
    {
        public int Anchor;
        public int Lane;
        public long Times;
    }

    public struct ParamRuleRow
    {
        public const int Number = 0;
        public const int When = 1;
        public const int Compare = 2;

        public int Kind;
        public int Output;
        public int TermFirst;
        public int TermCount;
        public int AtomFirst;
        public int AtomCount;
        public int HasMin;
        public int HasMax;
        public long Add;
        public long Min;
        public long Max;
        public int CompareAnchor;
        public int CompareLane;
        public int HasAtLeast;
        public int HasAtMost;
        public int AtLeast;
        public int AtMost;
    }

    public struct ParamTemplateRow
    {
        public int RuleFirst;
        public int RuleCount;
        public int SourceFirst;
        public int SourceCount;
        public int Anchored;
    }

    public struct ParamAnchorRow
    {
        public int Lane;
        public int View;
    }

    public unsafe struct ParamTables
    {
        public ParamRuleRow* Rules;
        public ParamTermRow* Terms;
        public Atom* Atoms;
        public ParamTemplateRow* Templates;
        public int TemplateCount;
        public ParamAnchorRow* Anchors;
        public int AnchorCount;
        public int* Sources;
        public int SnapshotInts;
    }

    public unsafe struct ParamRun
    {
        public ParamTables* Tables;
        public int* Snapshots;
        public int* Values;
        public int Stride;
        public int Chunks;

        public void Resolve(ColumnView* views, int chunk)
        {
            if (Tables == null || Values == null || (uint)chunk >= (uint)Chunks)
            {
                return;
            }

            ParamKernel.ResolveChunk(Tables, views, chunk, Values, Stride, Snapshots + (long)chunk * Tables->SnapshotInts);
        }
    }

    public static unsafe class ParamKernel
    {
        public const int SnapshotHead = 4;
        const long Micros = 1000000;
        const ulong Mantissa = 1ul << 23;

        public static void ResolveChunk(ParamTables* tables, ColumnView* views, int chunk, int* values, int stride, int* snapshot)
        {
            var self = views[0];
            var alive = self.ChunkAlive(chunk);
            if (alive == 0)
            {
                return;
            }

            var template = self.ChunkTemplate(chunk);
            if ((uint)template >= (uint)tables->TemplateCount)
            {
                return;
            }

            var plan = tables->Templates[template];
            if (plan.RuleCount == 0)
            {
                return;
            }

            if (snapshot != null)
            {
                if (plan.Anchored != 0)
                {
                    snapshot[0] = 0;
                }
                else if (Unchanged(tables, self, chunk, alive, template, plan, snapshot))
                {
                    return;
                }
            }

            var sums = stackalloc long[Law.Rows];
            var block = stackalloc int[4 * Law.Rows];
            var lanes = self.ChunkLane(chunk, 0);
            var rows = values + (long)chunk * Law.Rows * stride;
            for (var k0 = 0; k0 < plan.RuleCount; k0 += 4)
            {
                var group = plan.RuleCount - k0 < 4 ? plan.RuleCount - k0 : 4;
                var held = 0;
                for (var j = 0; j < group; j++)
                {
                    var k = k0 + j;
                    var rule = tables->Rules + plan.RuleFirst + k;
                    var into = rows + k;
                    if (rule->Kind != ParamRuleRow.Number)
                    {
                        for (var row = 0; row < Law.Rows; row++)
                        {
                            if (((alive >> row) & 1ul) != 0)
                            {
                                into[(long)row * stride] = (rule->Kind == ParamRuleRow.When ? Holds(tables, rule, lanes, row) : Compares(tables, views, rule, lanes, row)) ? 1 : 0;
                            }
                        }

                        continue;
                    }

                    var low = rule->HasMin != 0 ? rule->Min : long.MinValue;
                    var high = rule->HasMax != 0 ? rule->Max : long.MaxValue;
                    var asFloat = rule->Output == (int)ParamKind.Float;
                    var add = rule->Add;
                    int* l0 = lanes, l1 = lanes, l2 = lanes, l3 = lanes;
                    long t0 = 0, t1 = 0, t2 = 0, t3 = 0;
                    var anchored = false;
                    for (var t = 0; t < rule->TermCount; t++)
                    {
                        var term = tables->Terms[rule->TermFirst + t];
                        anchored |= term.Anchor >= 0;
                        var lane = lanes + term.Lane * Law.Rows;
                        switch (t)
                        {
                            case 0: l0 = lane; t0 = term.Times; break;
                            case 1: l1 = lane; t1 = term.Times; break;
                            case 2: l2 = lane; t2 = term.Times; break;
                            default: l3 = lane; t3 = term.Times; break;
                        }
                    }

                    if (!anchored && !asFloat && add % Micros == 0 && t0 % Micros == 0 && t1 % Micros == 0 && t2 % Micros == 0 && t3 % Micros == 0 && (rule->HasMin == 0 || low % Micros == 0) && (rule->HasMax == 0 || high % Micros == 0))
                    {
                        Whole(rule->TermCount, add / Micros, rule->HasMin != 0 ? low / Micros : long.MinValue, rule->HasMax != 0 ? high / Micros : long.MaxValue, l0, l1, l2, l3, (int)(t0 / Micros), (int)(t1 / Micros), (int)(t2 / Micros), (int)(t3 / Micros), block + j * Law.Rows);
                        held |= 1 << j;
                        continue;
                    }

                    if (anchored)
                    {
                        Sum(tables, views, rule, lanes, sums);
                    }
                    else if (rule->TermCount <= 2)
                    {
                        for (var row = 0; row < Law.Rows; row++)
                        {
                            sums[row] = add + l0[row] * t0 + l1[row] * t1;
                        }
                    }
                    else
                    {
                        for (var row = 0; row < Law.Rows; row++)
                        {
                            sums[row] = add + l0[row] * t0 + l1[row] * t1 + l2[row] * t2 + l3[row] * t3;
                        }
                    }

                    if (alive == ulong.MaxValue)
                    {
                        for (var row = 0; row < Law.Rows; row++)
                        {
                            var exact = sums[row];
                            exact = exact > high ? high : exact < low ? low : exact;
                            into[(long)row * stride] = asFloat ? FloatBits(exact) : IntOf(exact);
                        }

                        continue;
                    }

                    for (var row = 0; row < Law.Rows; row++)
                    {
                        if (((alive >> row) & 1ul) != 0)
                        {
                            var exact = sums[row];
                            exact = exact > high ? high : exact < low ? low : exact;
                            into[(long)row * stride] = asFloat ? FloatBits(exact) : IntOf(exact);
                        }
                    }
                }

                if (held != 0)
                {
                    Place(rows + k0, stride, alive, block, group, held);
                }
            }
        }

        static void Place(int* rows, int stride, ulong alive, int* block, int group, int held)
        {
            if (held == 15 && alive == ulong.MaxValue)
            {
                int* b0 = block, b1 = block + Law.Rows, b2 = block + 2 * Law.Rows, b3 = block + 3 * Law.Rows;
                for (var row = 0; row < Law.Rows; row++)
                {
                    var into = rows + (long)row * stride;
                    into[0] = b0[row];
                    into[1] = b1[row];
                    into[2] = b2[row];
                    into[3] = b3[row];
                }

                return;
            }

            for (var j = 0; j < group; j++)
            {
                if ((held >> j & 1) == 0)
                {
                    continue;
                }

                var into = rows + j;
                var from = block + j * Law.Rows;
                for (var row = 0; row < Law.Rows; row++)
                {
                    if (((alive >> row) & 1ul) != 0)
                    {
                        into[(long)row * stride] = from[row];
                    }
                }
            }
        }

        static long Reach(int* lane)
        {
            var low = int.MaxValue;
            var high = int.MinValue;
            for (var row = 0; row < Law.Rows; row++)
            {
                low = lane[row] < low ? lane[row] : low;
                high = lane[row] > high ? lane[row] : high;
            }

            return -(long)low > high ? -(long)low : high;
        }

        static void Whole(int terms, long add, long low, long high, int* l0, int* l1, int* l2, int* l3, int w0, int w1, int w2, int w3, int* into)
        {
            var bound = add < 0 ? -add : add;
            bound += terms > 0 ? Reach(l0) * (w0 < 0 ? -(long)w0 : w0) : 0;
            bound += terms > 1 ? Reach(l1) * (w1 < 0 ? -(long)w1 : w1) : 0;
            bound += terms > 2 ? Reach(l2) * (w2 < 0 ? -(long)w2 : w2) : 0;
            bound += terms > 3 ? Reach(l3) * (w3 < 0 ? -(long)w3 : w3) : 0;
            if (bound <= int.MaxValue)
            {
                var a = (int)add;
                var top = high > int.MaxValue ? int.MaxValue : high < int.MinValue ? int.MinValue : (int)high;
                var floor = low > int.MaxValue ? int.MaxValue : low < int.MinValue ? int.MinValue : (int)low;
                if (terms <= 1)
                {
                    for (var row = 0; row < Law.Rows; row++)
                    {
                        var sum = a + l0[row] * w0;
                        into[row] = sum > top ? top : sum < floor ? floor : sum;
                    }

                    return;
                }

                for (var row = 0; row < Law.Rows; row++)
                {
                    var sum = a + l0[row] * w0 + l1[row] * w1 + l2[row] * w2 + l3[row] * w3;
                    into[row] = sum > top ? top : sum < floor ? floor : sum;
                }

                return;
            }

            if (terms <= 2)
            {
                for (var row = 0; row < Law.Rows; row++)
                {
                    var sum = add + (long)l0[row] * w0 + (long)l1[row] * w1;
                    sum = sum > high ? high : sum < low ? low : sum;
                    into[row] = sum > int.MaxValue ? int.MaxValue : sum < int.MinValue ? int.MinValue : (int)sum;
                }

                return;
            }

            for (var row = 0; row < Law.Rows; row++)
            {
                var sum = add + (long)l0[row] * w0 + (long)l1[row] * w1 + (long)l2[row] * w2 + (long)l3[row] * w3;
                sum = sum > high ? high : sum < low ? low : sum;
                into[row] = sum > int.MaxValue ? int.MaxValue : sum < int.MinValue ? int.MinValue : (int)sum;
            }
        }

        static void Sum(ParamTables* tables, ColumnView* views, ParamRuleRow* rule, int* lanes, long* sums)
        {
            for (var row = 0; row < Law.Rows; row++)
            {
                sums[row] = rule->Add;
            }

            for (var t = 0; t < rule->TermCount; t++)
            {
                var term = tables->Terms[rule->TermFirst + t];
                if (term.Anchor < 0)
                {
                    var lane = lanes + term.Lane * Law.Rows;
                    for (var row = 0; row < Law.Rows; row++)
                    {
                        sums[row] += lane[row] * term.Times;
                    }

                    continue;
                }

                var anchor = tables->Anchors[term.Anchor];
                var slots = lanes + anchor.Lane * Law.Rows;
                var view = views + anchor.View;
                for (var row = 0; row < Law.Rows; row++)
                {
                    sums[row] += view->Get(unchecked(slots[row] - 1), term.Lane) * term.Times;
                }
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Holds(ParamTables* tables, ParamRuleRow* rule, int* lanes, int row)
        {
            for (var a = 0; a < rule->AtomCount; a++)
            {
                if (!Law.AtomHolds(in tables->Atoms[rule->AtomFirst + a], lanes, row))
                {
                    return false;
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool Compares(ParamTables* tables, ColumnView* views, ParamRuleRow* rule, int* lanes, int row)
        {
            int value;
            if (rule->CompareAnchor < 0)
            {
                value = lanes[rule->CompareLane * Law.Rows + row];
            }
            else
            {
                var anchor = tables->Anchors[rule->CompareAnchor];
                value = views[anchor.View].Get(unchecked(lanes[anchor.Lane * Law.Rows + row] - 1), rule->CompareLane);
            }

            return (rule->HasAtLeast == 0 || value >= rule->AtLeast) && (rule->HasAtMost == 0 || value <= rule->AtMost);
        }

        static bool Unchanged(ParamTables* tables, ColumnView self, int chunk, ulong alive, int template, ParamTemplateRow plan, int* snapshot)
        {
            var differ = snapshot[0] == 1 && snapshot[1] == template && snapshot[2] == unchecked((int)alive) && snapshot[3] == unchecked((int)(alive >> 32)) ? 0ul : 1ul;
            for (var s = 0; s < plan.SourceCount; s++)
            {
                var lane = (ulong*)self.ChunkLane(chunk, tables->Sources[plan.SourceFirst + s]);
                var kept = (ulong*)(snapshot + SnapshotHead + s * Law.Rows);
                for (var pair = 0; pair < Law.Rows / 2; pair++)
                {
                    differ |= kept[pair] ^ lane[pair];
                    kept[pair] = lane[pair];
                }
            }

            snapshot[0] = 1;
            snapshot[1] = template;
            snapshot[2] = unchecked((int)alive);
            snapshot[3] = unchecked((int)(alive >> 32));
            return differ == 0;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int IntOf(long micros)
        {
            var whole = micros / Micros;
            var rest = micros - whole * Micros;
            var half = rest < 0 ? -rest : rest;
            if (half > Micros / 2 || (half == Micros / 2 && (whole & 1) != 0))
            {
                whole += micros < 0 ? -1 : 1;
            }

            return whole > int.MaxValue ? int.MaxValue : whole < int.MinValue ? int.MinValue : (int)whole;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int FloatBits(long micros)
        {
            if (micros == 0)
            {
                return 0;
            }

            var sign = micros < 0 ? int.MinValue : 0;
            var magnitude = micros < 0 ? (ulong)(-(micros + 1)) + 1ul : (ulong)micros;
            var exponent = Length(magnitude) - 43;
            var quotient = Split(magnitude, exponent, out var twice, out var divisor);
            if (quotient < Mantissa)
            {
                exponent--;
                quotient = Split(magnitude, exponent, out twice, out divisor);
            }

            if (twice > divisor || (twice == divisor && (quotient & 1) != 0))
            {
                quotient++;
                if (quotient == Mantissa << 1)
                {
                    quotient = Mantissa;
                    exponent++;
                }
            }

            return sign | ((exponent + 150) << 23) | (int)(quotient & (Mantissa - 1));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong Split(ulong magnitude, int exponent, out ulong twice, out ulong divisor)
        {
            ulong quotient;
            if (exponent >= 0)
            {
                quotient = (magnitude >> exponent) / 1000000ul;
                divisor = 1000000ul << exponent;
                twice = (magnitude - quotient * divisor) << 1;
                return quotient;
            }

            var scaled = magnitude << -exponent;
            quotient = scaled / 1000000ul;
            divisor = 1000000ul;
            twice = (scaled - quotient * 1000000ul) << 1;
            return quotient;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Length(ulong value)
        {
            var length = 1;
            if (value >= 1ul << 32)
            {
                value >>= 32;
                length += 32;
            }

            if (value >= 1ul << 16)
            {
                value >>= 16;
                length += 16;
            }

            if (value >= 1ul << 8)
            {
                value >>= 8;
                length += 8;
            }

            if (value >= 1ul << 4)
            {
                value >>= 4;
                length += 4;
            }

            if (value >= 1ul << 2)
            {
                value >>= 2;
                length += 2;
            }

            return value >= 2ul ? length + 1 : length;
        }
    }
}
