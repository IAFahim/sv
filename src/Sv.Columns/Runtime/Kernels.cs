#if NET
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace Sv.Columns
{
    internal static unsafe class Kernels
    {
        const int Rows = Law.Rows;

#if NET
        public static bool Supported => Avx2.IsSupported && Vector256.IsHardwareAccelerated;

        public static bool Supported128 => Vector128.IsHardwareAccelerated;

        static readonly Vector256<long> RowBits = Vector256.Create(1L, 2L, 4L, 8L);
        static readonly Vector128<int> RowBits4 = Vector128.Create(1, 2, 4, 8);
        static readonly Vector128<long> RowBits2 = Vector128.Create(1L, 2L);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> Load(int* at) => Avx2.ConvertToVector256Int64(at);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> RowMask(ulong bits, int row)
        {
            var four = Vector256.Create((long)((bits >> row) & 15ul));
            return Vector256.Equals(four & RowBits, RowBits);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> TimesSmall(Vector256<long> value, Vector256<long> small)
        {
            var low = Avx2.Multiply(value.AsUInt32(), small.AsUInt32()).AsInt64();
            var high = Avx2.Multiply(Vector256.ShiftRightLogical(value, 32).AsInt32(), small.AsInt32());
            return low + Vector256.ShiftLeft(high, 32);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> TimesInt(Vector256<long> narrow, int amount) => Avx2.Multiply(narrow.AsInt32(), Vector256.Create(amount));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> Negative(Vector256<long> value) => Vector256.GreaterThan(Vector256<long>.Zero, value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> Smaller(Vector256<long> a, Vector256<long> b) => Vector256.ConditionalSelect(Vector256.GreaterThan(a, b), b, a);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<long> Larger(Vector256<long> a, Vector256<long> b) => Vector256.ConditionalSelect(Vector256.GreaterThan(a, b), a, b);

        static Vector256<long> AtomMask(in Atom atom, int* lanes, int row)
        {
            var left = Load(lanes + atom.Lane * Rows + row);
            var right = atom.Other >= 0 ? Load(lanes + atom.Other * Rows + row) : Vector256.Create((long)atom.Value);
            Vector256<long> mask;
            switch (atom.Op)
            {
                case AtomOp.Gt:
                    mask = Vector256.GreaterThan(left, right);
                    break;
                case AtomOp.Ge:
                    mask = Vector256.GreaterThan(right, left) ^ Vector256<long>.AllBitsSet;
                    break;
                case AtomOp.Lt:
                    mask = Vector256.GreaterThan(right, left);
                    break;
                case AtomOp.Le:
                    mask = Vector256.GreaterThan(left, right) ^ Vector256<long>.AllBitsSet;
                    break;
                case AtomOp.Eq:
                    mask = Vector256.Equals(left, right);
                    break;
                case AtomOp.Ne:
                    mask = Vector256.Equals(left, right) ^ Vector256<long>.AllBitsSet;
                    break;
                case AtomOp.Below:
                    mask = Vector256.GreaterThan(TimesInt(right, atom.Value), TimesInt(left, 100));
                    break;
                default:
                    var one = Vector256<long>.One;
                    mask = Vector256.Equals(Vector256.ShiftRightLogical(left, atom.Value) & one, one);
                    break;
            }

            return atom.Negated != 0 ? mask ^ Vector256<long>.AllBitsSet : mask;
        }

        static Vector256<long> CondMask(PackTables* pack, int cond, int* lanes, int row)
        {
            var mask = Vector256<long>.AllBitsSet;
            if (cond < 0)
            {
                return mask;
            }

            var range = pack->Conds[cond];
            for (var a = 0; a < range.Count; a++)
            {
                mask &= AtomMask(pack->Atoms[range.First + a], lanes, row);
            }

            return mask;
        }

        public static int AddInChunk(ulong* records, int at, int count, int chunk, long* block, SlotGate* chunkGates, ulong aliveWord, ulong allAdmit, long* factors, bool scaled, out long missed)
        {
            var lost = 0L;
            var amountMask = Vector256.Create(Record.AmountMask);
            var amountSign = Vector256.Create(Record.AmountSign);
            var sixBits = Vector256.Create(63UL);
            var fifteen = Vector256.Create(15UL);
            var oneBit = Vector256<ulong>.One;
            var allVector = Vector256.Create(allAdmit);
            var invalid = Vector256<ulong>.Zero;
            var last = count - 4;
            while (at < count)
            {
                var record = records[at];
                var target = (int)(record >> Record.TargetShift);
                if ((target >> 6) != chunk)
                {
                    break;
                }

                var row = target & (Rows - 1);
                if (((aliveWord >> row) & 1ul) == 0)
                {
                    lost++;
                    at++;
                    continue;
                }

                var gate = chunkGates + row;
                var blockRow = block + row;
                if (at <= last)
                {
                    var targetBits = Vector256.Create(record >> Record.TargetShift);
                    var admitVector = Vector256.Create(gate->Admit);
                    var gateFlags = (uint)gate->Flags & 255u;
                    var flagsVector = Vector256.Create((ulong)gate->Flags);
                    var useScale = scaled && gateFlags != 0u;
                    while (at <= last)
                    {
                        var four = Vector256.Load(records + at);
                        if (!Vector256.EqualsAll(Vector256.ShiftRightLogical(four, Record.TargetShift), targetBits))
                        {
                            break;
                        }

                        var shift = Vector256.ShiftRightLogical(four, Record.KindShift) & sixBits;
                        var admitted = Avx2.ShiftRightLogicalVariable(admitVector, shift) & oneBit;
                        var valid = Avx2.ShiftRightLogicalVariable(allVector, shift) & oneBit;
                        invalid += oneBit - valid;
                        var amount = (((four & amountMask) ^ amountSign) - amountSign).AsInt64();
                        var channel = Vector256.ShiftRightLogical(four, Record.ChannelShift) & fifteen & (Vector256<ulong>.Zero - valid);
                        if (useScale)
                        {
                            var index = Vector256.ShiftLeft(channel, 8) | (flagsVector & Vector256.ShiftRightLogical(four, Record.FlagsShift) & Vector256.Create(255UL));
                            amount = TimesSmall(amount, Avx2.GatherVector256(factors, index.AsInt64(), 8));
                        }

                        var term = amount & (Vector256<long>.Zero - admitted.AsInt64());
                        var cell = Vector256.ShiftLeft(Vector256.ShiftLeft(channel, 1) | Vector256.ShiftRightLogical(term.AsUInt64(), 63), 6).AsInt64();
                        blockRow[cell.GetElement(0)] += term.GetElement(0);
                        blockRow[cell.GetElement(1)] += term.GetElement(1);
                        blockRow[cell.GetElement(2)] += term.GetElement(2);
                        blockRow[cell.GetElement(3)] += term.GetElement(3);
                        at += 4;
                    }

                    if (at >= count)
                    {
                        break;
                    }

                    record = records[at];
                    if ((record >> Record.TargetShift) != (ulong)target)
                    {
                        continue;
                    }
                }

                var single = (int)(record >> Record.ChannelShift) & 15;
                var singleShift = (int)(record >> Record.KindShift) & 63;
                if (((allAdmit >> singleShift) & 1ul) == 0)
                {
                    lost++;
                    at++;
                    continue;
                }

                var admittedOne = -(long)((gate->Admit >> singleShift) & 1ul);
                var amountOne = (long)((record & Record.AmountMask) ^ Record.AmountSign) - (long)Record.AmountSign;
                var termOne = amountOne * factors[(single << 8) | (int)(gate->Flags & (uint)(record >> Record.FlagsShift) & 255u)] & admittedOne;
                blockRow[((single << 1) | (int)((ulong)termOne >> 63)) * Rows] += termOne;
                at++;
            }

            missed = lost + (long)Vector256.Sum(invalid);
            return at;
        }

        public static void ResolveChunk(PackTables* pack, TemplateTable* template, int* lanes, SlotGate* gates, ulong alive, Scratch area)
        {
            AddOps(pack, template, lanes, gates, area);
            if (pack->WideFlows)
            {
                for (var row = 0; row < Rows; row++)
                {
                    if (((alive >> row) & 1ul) != 0)
                    {
                        Law.ResolveRow(pack, lanes, area.Totals, area.Wide, area.Gain, row);
                    }
                }
            }
            else
            {
                Fold(pack, lanes, alive, area);
            }

            Refresh(pack, lanes, gates, alive, area);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector256<int> AtomMask8(Atom* atom, int* lanes, int row)
        {
            var leftAt = lanes + atom->Lane * Rows + row;
            Vector256<int> mask;
            if (atom->Op == AtomOp.Below)
            {
                var rightAt = lanes + atom->Other * Rows + row;
                var hundred = Vector256.Create(100);
                var percent = Vector256.Create(atom->Value);
                var low = Vector256.GreaterThan(Avx2.Multiply(Vector256.Load(rightAt).AsInt32(), percent).AsInt64(), Avx2.Multiply(Vector256.Load(leftAt).AsInt32(), hundred).AsInt64());
                var lowOdd = Vector256.GreaterThan(
                    Avx2.Multiply(Vector256.ShiftRightLogical(Vector256.Load((long*)rightAt), 32).AsInt32(), percent),
                    Avx2.Multiply(Vector256.ShiftRightLogical(Vector256.Load((long*)leftAt), 32).AsInt32(), hundred));
                mask = (low & Vector256.Create(0xFFFFFFFFL)).AsInt32() | (lowOdd & Vector256.Create(unchecked((long)0xFFFFFFFF00000000UL))).AsInt32();
            }
            else
            {
                var left = Vector256.Load(leftAt);
                if (atom->Op == AtomOp.Bit)
                {
                    var one = Vector256<int>.One;
                    mask = Vector256.Equals(Vector256.ShiftRightLogical(left, atom->Value) & one, one);
                }
                else
                {
                    var right = atom->Other >= 0 ? Vector256.Load(lanes + atom->Other * Rows + row) : Vector256.Create(atom->Value);
                    switch (atom->Op)
                    {
                        case AtomOp.Gt:
                            mask = Vector256.GreaterThan(left, right);
                            break;
                        case AtomOp.Ge:
                            mask = Vector256.GreaterThan(right, left) ^ Vector256<int>.AllBitsSet;
                            break;
                        case AtomOp.Lt:
                            mask = Vector256.GreaterThan(right, left);
                            break;
                        case AtomOp.Le:
                            mask = Vector256.GreaterThan(left, right) ^ Vector256<int>.AllBitsSet;
                            break;
                        case AtomOp.Eq:
                            mask = Vector256.Equals(left, right);
                            break;
                        default:
                            mask = Vector256.Equals(left, right) ^ Vector256<int>.AllBitsSet;
                            break;
                    }
                }
            }

            return atom->Negated != 0 ? mask ^ Vector256<int>.AllBitsSet : mask;
        }

        static void CondMasks(PackTables* pack, int cond, int* lanes, int* into)
        {
            var range = pack->Conds[cond];
            var atoms = pack->Atoms + range.First;
            for (var row = 0; row < Rows; row += 8)
            {
                AtomMask8(atoms, lanes, row).Store(into + row);
            }

            for (var a = 1; a < range.Count; a++)
            {
                for (var row = 0; row < Rows; row += 8)
                {
                    (Vector256.Load(into + row) & AtomMask8(atoms + a, lanes, row)).Store(into + row);
                }
            }
        }

        static void AddOps(PackTables* pack, TemplateTable* template, int* lanes, SlotGate* gates, Scratch area)
        {
            if (template->GroupCount == 0)
            {
                return;
            }

            var maskBase = (int*)area.Masks;
            for (var p = 0; p < template->PredCount; p++)
            {
                CondMasks(pack, template->Preds[p], lanes, maskBase + p * Rows);
            }

            var scaled = pack->ScaleCount > 0;
            if (scaled)
            {
                for (var row = 0; row < Rows; row++)
                {
                    var flags = gates[row].Flags;
                    area.OpFlags[row] = flags & (flags >> 8) & 255u;
                }
            }

            var one = Vector256<long>.One;
            var spread = Spread(template, lanes);
            for (var g = 0; g < template->GroupCount; g++)
            {
                var group = template->Groups + g;
                var terms = template->Terms + group->TermFirst;
                var condConstEnd = group->CondConstEnd;
                var laneEnd = group->LaneEnd;
                var termCount = group->TermCount;
                var factors = pack->Factors + group->Channel * 256;
                var gainTotals = area.Totals + (group->Channel * 2) * Rows;
                var lossTotals = gainTotals + Rows;
                var shift = group->AdmitShift;
                if (group->CondBound + group->LaneAmount * spread <= int.MaxValue)
                {
                    AddGroupNarrow(group, terms, lanes, maskBase, gates, area, factors, scaled, shift, gainTotals, lossTotals, one);
                    continue;
                }

                for (var row = 0; row < Rows; row += 16)
                {
                    var g0 = Vector256.Create(group->ConstGain);
                    var g1 = g0;
                    var g2 = g0;
                    var g3 = g0;
                    var l0 = Vector256.Create(group->ConstLoss);
                    var l1 = l0;
                    var l2 = l0;
                    var l3 = l0;
                    var masks = maskBase + row;
                    for (var t = 0; t < condConstEnd; t++)
                    {
                        var term = terms + t;
                        var mask = masks + term->Pred * Rows;
                        var gain = Vector256.Create(term->Gain);
                        var loss = Vector256.Create(term->Loss);
                        var m0 = Load(mask);
                        var m1 = Load(mask + 4);
                        var m2 = Load(mask + 8);
                        var m3 = Load(mask + 12);
                        g0 += gain & m0;
                        g1 += gain & m1;
                        g2 += gain & m2;
                        g3 += gain & m3;
                        l0 += loss & m0;
                        l1 += loss & m1;
                        l2 += loss & m2;
                        l3 += loss & m3;
                    }

                    for (var t = condConstEnd; t < laneEnd; t++)
                    {
                        var term = terms + t;
                        var lane = lanes + term->Lane * Rows + row;
                        var amount = Vector256.Create((int)term->Amount);
                        var v0 = Avx2.Multiply(Load(lane).AsInt32(), amount);
                        var v1 = Avx2.Multiply(Load(lane + 4).AsInt32(), amount);
                        var v2 = Avx2.Multiply(Load(lane + 8).AsInt32(), amount);
                        var v3 = Avx2.Multiply(Load(lane + 12).AsInt32(), amount);
                        var n0 = v0 & Negative(v0);
                        var n1 = v1 & Negative(v1);
                        var n2 = v2 & Negative(v2);
                        var n3 = v3 & Negative(v3);
                        g0 += v0 - n0;
                        g1 += v1 - n1;
                        g2 += v2 - n2;
                        g3 += v3 - n3;
                        l0 += n0;
                        l1 += n1;
                        l2 += n2;
                        l3 += n3;
                    }

                    for (var t = laneEnd; t < termCount; t++)
                    {
                        var term = terms + t;
                        var lane = lanes + term->Lane * Rows + row;
                        var mask = masks + term->Pred * Rows;
                        var amount = Vector256.Create((int)term->Amount);
                        var v0 = Avx2.Multiply(Load(lane).AsInt32(), amount) & Load(mask);
                        var v1 = Avx2.Multiply(Load(lane + 4).AsInt32(), amount) & Load(mask + 4);
                        var v2 = Avx2.Multiply(Load(lane + 8).AsInt32(), amount) & Load(mask + 8);
                        var v3 = Avx2.Multiply(Load(lane + 12).AsInt32(), amount) & Load(mask + 12);
                        var n0 = v0 & Negative(v0);
                        var n1 = v1 & Negative(v1);
                        var n2 = v2 & Negative(v2);
                        var n3 = v3 & Negative(v3);
                        g0 += v0 - n0;
                        g1 += v1 - n1;
                        g2 += v2 - n2;
                        g3 += v3 - n3;
                        l0 += n0;
                        l1 += n1;
                        l2 += n2;
                        l3 += n3;
                    }

                    Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, g0, l0, one);
                    Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 4, g1, l1, one);
                    Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 8, g2, l2, one);
                    Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 12, g3, l3, one);
                }
            }
        }

        static long Spread(TemplateTable* template, int* lanes)
        {
            if (template->TimesLaneCount == 0)
            {
                return 0L;
            }

            var high = Vector256.Create(int.MinValue);
            var low = Vector256.Create(int.MaxValue);
            for (var i = 0; i < template->TimesLaneCount; i++)
            {
                var lane = lanes + template->TimesLanes[i] * Rows;
                for (var row = 0; row < Rows; row += 32)
                {
                    var v0 = Vector256.Load(lane + row);
                    var v1 = Vector256.Load(lane + row + 8);
                    var v2 = Vector256.Load(lane + row + 16);
                    var v3 = Vector256.Load(lane + row + 24);
                    high = Vector256.Max(Vector256.Max(high, v0), Vector256.Max(v1, Vector256.Max(v2, v3)));
                    low = Vector256.Min(Vector256.Min(low, v0), Vector256.Min(v1, Vector256.Min(v2, v3)));
                }
            }

            var high4 = Vector128.Max(high.GetLower(), high.GetUpper());
            var low4 = Vector128.Min(low.GetLower(), low.GetUpper());
            var high2 = Vector128.Max(high4, Vector128.Shuffle(high4, Vector128.Create(2, 3, 0, 1)));
            var low2 = Vector128.Min(low4, Vector128.Shuffle(low4, Vector128.Create(2, 3, 0, 1)));
            var max = System.Math.Max(high2.GetElement(0), high2.GetElement(1));
            var min = System.Math.Min(low2.GetElement(0), low2.GetElement(1));
            var up = (long)max;
            var down = -(long)min;
            var spread = up > down ? up : down;
            return spread > 0 ? spread : 0L;
        }

        static void AddGroupNarrow(OpGroup* group, OpTerm* terms, int* lanes, int* maskBase, SlotGate* gates, Scratch area, long* factors, bool scaled, int shift, long* gainTotals, long* lossTotals, Vector256<long> one)
        {
            var condConstEnd = group->CondConstEnd;
            var laneEnd = group->LaneEnd;
            var termCount = group->TermCount;
            var constGain = Vector256.Create(group->ConstGain);
            var constLoss = Vector256.Create(group->ConstLoss);
            for (var row = 0; row < Rows; row += 32)
            {
                var g0 = Vector256<int>.Zero;
                var g1 = Vector256<int>.Zero;
                var g2 = Vector256<int>.Zero;
                var g3 = Vector256<int>.Zero;
                var l0 = Vector256<int>.Zero;
                var l1 = Vector256<int>.Zero;
                var l2 = Vector256<int>.Zero;
                var l3 = Vector256<int>.Zero;
                var masks = maskBase + row;
                for (var t = 0; t < condConstEnd; t++)
                {
                    var term = terms + t;
                    var mask = masks + term->Pred * Rows;
                    var gain = Vector256.Create((int)term->Gain);
                    var loss = Vector256.Create((int)term->Loss);
                    var m0 = Vector256.Load(mask);
                    var m1 = Vector256.Load(mask + 8);
                    var m2 = Vector256.Load(mask + 16);
                    var m3 = Vector256.Load(mask + 24);
                    g0 += gain & m0;
                    g1 += gain & m1;
                    g2 += gain & m2;
                    g3 += gain & m3;
                    l0 += loss & m0;
                    l1 += loss & m1;
                    l2 += loss & m2;
                    l3 += loss & m3;
                }

                for (var t = condConstEnd; t < laneEnd; t++)
                {
                    var term = terms + t;
                    var lane = lanes + term->Lane * Rows + row;
                    var amount = Vector256.Create((int)term->Amount);
                    var v0 = Vector256.Load(lane) * amount;
                    var v1 = Vector256.Load(lane + 8) * amount;
                    var v2 = Vector256.Load(lane + 16) * amount;
                    var v3 = Vector256.Load(lane + 24) * amount;
                    var n0 = v0 & Vector256.ShiftRightArithmetic(v0, 31);
                    var n1 = v1 & Vector256.ShiftRightArithmetic(v1, 31);
                    var n2 = v2 & Vector256.ShiftRightArithmetic(v2, 31);
                    var n3 = v3 & Vector256.ShiftRightArithmetic(v3, 31);
                    g0 += v0 - n0;
                    g1 += v1 - n1;
                    g2 += v2 - n2;
                    g3 += v3 - n3;
                    l0 += n0;
                    l1 += n1;
                    l2 += n2;
                    l3 += n3;
                }

                for (var t = laneEnd; t < termCount; t++)
                {
                    var term = terms + t;
                    var lane = lanes + term->Lane * Rows + row;
                    var mask = masks + term->Pred * Rows;
                    var amount = Vector256.Create((int)term->Amount);
                    var v0 = (Vector256.Load(lane) * amount) & Vector256.Load(mask);
                    var v1 = (Vector256.Load(lane + 8) * amount) & Vector256.Load(mask + 8);
                    var v2 = (Vector256.Load(lane + 16) * amount) & Vector256.Load(mask + 16);
                    var v3 = (Vector256.Load(lane + 24) * amount) & Vector256.Load(mask + 24);
                    var n0 = v0 & Vector256.ShiftRightArithmetic(v0, 31);
                    var n1 = v1 & Vector256.ShiftRightArithmetic(v1, 31);
                    var n2 = v2 & Vector256.ShiftRightArithmetic(v2, 31);
                    var n3 = v3 & Vector256.ShiftRightArithmetic(v3, 31);
                    g0 += v0 - n0;
                    g1 += v1 - n1;
                    g2 += v2 - n2;
                    g3 += v3 - n3;
                    l0 += n0;
                    l1 += n1;
                    l2 += n2;
                    l3 += n3;
                }

                CommitFrom32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, g0, l0, constGain, constLoss, one);
                CommitFrom32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 8, g1, l1, constGain, constLoss, one);
                CommitFrom32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 16, g2, l2, constGain, constLoss, one);
                CommitFrom32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 24, g3, l3, constGain, constLoss, one);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void CommitFrom32(SlotGate* gates, Scratch area, long* factors, bool scaled, int shift, long* gainTotals, long* lossTotals, int row, Vector256<int> gain, Vector256<int> loss, Vector256<long> constGain, Vector256<long> constLoss, Vector256<long> one)
        {
            Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, Avx2.ConvertToVector256Int64(gain.GetLower()) + constGain, Avx2.ConvertToVector256Int64(loss.GetLower()) + constLoss, one);
            Commit(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 4, Avx2.ConvertToVector256Int64(gain.GetUpper()) + constGain, Avx2.ConvertToVector256Int64(loss.GetUpper()) + constLoss, one);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Commit(SlotGate* gates, Scratch area, long* factors, bool scaled, int shift, long* gainTotals, long* lossTotals, int row, Vector256<long> gain, Vector256<long> loss, Vector256<long> one)
        {
            var admit = Vector256.Create(
                (long)(gates[row].Admit >> shift),
                (long)(gates[row + 1].Admit >> shift),
                (long)(gates[row + 2].Admit >> shift),
                (long)(gates[row + 3].Admit >> shift));
            var admitted = Vector256.Equals(admit & one, one);
            gain &= admitted;
            loss &= admitted;
            if (scaled)
            {
                var factor = Vector256.Create(factors[area.OpFlags[row]], factors[area.OpFlags[row + 1]], factors[area.OpFlags[row + 2]], factors[area.OpFlags[row + 3]]);
                gain = TimesSmall(gain, factor);
                loss = TimesSmall(loss, factor);
            }

            (Vector256.Load(gainTotals + row) + gain).Store(gainTotals + row);
            (Vector256.Load(lossTotals + row) + loss).Store(lossTotals + row);
        }

        static void MaskOf(PackTables* pack, int cond, int* lanes, int* into)
        {
            if (cond >= 0)
            {
                CondMasks(pack, cond, lanes, into);
                return;
            }

            var all = Vector256<int>.AllBitsSet;
            for (var row = 0; row < Rows; row += 8)
            {
                all.Store(into + row);
            }
        }

        static bool IsWritten(PackTables* pack, int lane)
        {
            for (var w = 0; w < pack->WrittenCount; w++)
            {
                if (pack->Written[w] == lane)
                {
                    return true;
                }
            }

            return false;
        }

        static void Fold(PackTables* pack, int* lanes, ulong alive, Scratch area)
        {
            var zero = Vector256<long>.Zero;
            var mask = (int*)area.Work0;
            var other = (int*)area.Work1;
            var wide = area.Wide;
            var gains = area.Gain;
            for (var c = 0; c < pack->ChannelCount; c++)
            {
                System.Buffer.MemoryCopy(area.Totals + c * 2 * Rows, gains + c * Rows, Rows * 8, Rows * 8);
            }

            for (var w = 0; w < pack->WrittenCount; w++)
            {
                var lane = pack->Written[w];
                for (var row = 0; row < Rows; row += 4)
                {
                    Load(lanes + lane * Rows + row).Store(wide + lane * Rows + row);
                }
            }

            for (var i = 0; i < pack->ConvertCount; i++)
            {
                var convert = pack->Converts + i;
                MaskOf(pack, convert->Cond, lanes, mask);
                var fromAt = gains + convert->From * Rows;
                var toAt = gains + convert->To * Rows;
                var numerator = Vector256.Create((long)convert->Numerator);
                var shift = convert->Shift;
                var remainder = Vector256.Create((1L << shift) - 1);
                for (var row = 0; row < Rows; row += 4)
                {
                    var from = Vector256.Load(fromAt + row);
                    var whole = TimesSmall(Vector256.ShiftRightLogical(from, shift), numerator);
                    var part = Vector256.ShiftRightLogical(TimesSmall(from & remainder, numerator), shift);
                    var moved = (whole + part) & Load(mask + row);
                    (from - moved).Store(fromAt + row);
                    (Vector256.Load(toAt + row) + moved).Store(toAt + row);
                }
            }

            for (var i = 0; i < pack->AbsorbCount; i++)
            {
                var absorb = pack->Absorbs + i;
                var budgetAt = wide + absorb->Budget * Rows;
                var channels = pack->AbsorbChannels + absorb->First;
                for (var row = 0; row < Rows; row += 4)
                {
                    var budget = Vector256.Load(budgetAt + row);
                    var pool = zero;
                    for (var a = 0; a < absorb->Count; a++)
                    {
                        pool += Vector256.Load(gains + channels[a] * Rows + row);
                    }

                    var taken = Smaller(budget, pool) & Vector256.GreaterThan(budget, zero);
                    (budget - taken).Store(budgetAt + row);
                    for (var a = 0; a < absorb->Count; a++)
                    {
                        var gainAt = gains + channels[a] * Rows + row;
                        var gain = Vector256.Load(gainAt);
                        var drawn = Smaller(taken, gain);
                        (gain - drawn).Store(gainAt);
                        taken -= drawn;
                    }
                }
            }

            for (var i = 0; i < pack->FlowCount; i++)
            {
                var flow = pack->Flows + i;
                var gainAt = gains + flow->Channel * Rows;
                var lossAt = area.Totals + (flow->Channel * 2 + 1) * Rows;
                var at = wide + flow->Lane * Rows;
                if (flow->Sign > 0)
                {
                    for (var row = 0; row < Rows; row += 4)
                    {
                        (Vector256.Load(at + row) + Vector256.Load(gainAt + row) + Vector256.Load(lossAt + row)).Store(at + row);
                    }
                }
                else
                {
                    for (var row = 0; row < Rows; row += 4)
                    {
                        (Vector256.Load(at + row) - Vector256.Load(gainAt + row) - Vector256.Load(lossAt + row)).Store(at + row);
                    }
                }
            }

            var floors = (long*)mask;
            var ceilings = (long*)other;
            for (var i = 0; i < pack->BoundsCount; i++)
            {
                var bounds = pack->Bounds + i;
                var at = wide + bounds->Lane * Rows;
                if (bounds->HasFloor != 0)
                {
                    LimitOf(pack, lanes, wide, bounds->FloorLane, bounds->Floor, floors);
                }

                if (bounds->HasCeiling != 0)
                {
                    LimitOf(pack, lanes, wide, bounds->CeilingLane, bounds->Ceiling, ceilings);
                }

                for (var row = 0; row < Rows; row += 4)
                {
                    var value = Vector256.Load(at + row);
                    value = bounds->HasFloor != 0 ? Larger(value, Vector256.Load(floors + row)) : value;
                    value = bounds->HasCeiling != 0 ? Smaller(value, Vector256.Load(ceilings + row)) : value;
                    value.Store(at + row);
                }
            }

            var intMax = Vector256.Create((long)int.MaxValue);
            var intMin = Vector256.Create((long)int.MinValue);
            for (var w = 0; w < pack->WrittenCount; w++)
            {
                var lane = pack->Written[w];
                for (var row = 0; row < Rows; row += 4)
                {
                    var value = Larger(Smaller(Vector256.Load(wide + lane * Rows + row), intMax), intMin);
                    StoreLive(lanes + lane * Rows + row, value, RowMask(alive, row));
                }
            }

            if (pack->EventCount == 0)
            {
                return;
            }

            var eventsAt = lanes + pack->EventsLane * Rows;
            var next = area.OpFlags;
            for (var row = 0; row < Rows; row += 4)
            {
                zero.AsUInt64().Store(next + row);
            }

            var oneInt = Vector256<int>.One;
            for (var e = 0; e < pack->EventCount; e++)
            {
                var entry = pack->Events + e;
                MaskOf(pack, entry->Enter, lanes, mask);
                if (entry->Stay != -2)
                {
                    MaskOf(pack, entry->Stay, lanes, other);
                    for (var row = 0; row < Rows; row += 8)
                    {
                        var level = Vector256.Equals(Vector256.ShiftRightLogical(Vector256.Load(eventsAt + row), e) & oneInt, oneInt);
                        Vector256.ConditionalSelect(level, Vector256.Load(other + row), Vector256.Load(mask + row)).Store(mask + row);
                    }
                }

                var bit = Vector256.Create(1L << e).AsUInt64();
                for (var row = 0; row < Rows; row += 4)
                {
                    (Vector256.Load(next + row) | (Load(mask + row).AsUInt64() & bit)).Store(next + row);
                }
            }

            var enteredAt = lanes + pack->EnteredLane * Rows;
            for (var row = 0; row < Rows; row += 4)
            {
                var live = RowMask(alive, row);
                var levels = Load(eventsAt + row);
                var value = Vector256.Load(next + row).AsInt64();
                StoreLive(enteredAt + row, Vector256.AndNot(value, levels), live);
                StoreLive(eventsAt + row, value, live);
            }
        }

        static void LimitOf(PackTables* pack, int* lanes, long* wide, int boundLane, int constant, long* into)
        {
            if (boundLane >= 0 && IsWritten(pack, boundLane))
            {
                System.Buffer.MemoryCopy(wide + boundLane * Rows, into, Rows * 8, Rows * 8);
                return;
            }

            for (var row = 0; row < Rows; row += 4)
            {
                (boundLane >= 0 ? Load(lanes + boundLane * Rows + row) : Vector256.Create((long)constant)).Store(into + row);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void StoreLive(int* at, Vector256<long> value, Vector256<long> live)
        {
            var merged = Vector256.ConditionalSelect(live, value, Load(at));
            var packed = Avx2.PermuteVar8x32(merged.AsInt32(), Vector256.Create(0, 2, 4, 6, 0, 2, 4, 6));
            packed.GetLower().Store(at);
        }

        static void Refresh(PackTables* pack, int* lanes, SlotGate* gates, ulong alive, Scratch area)
        {
            var mask = (int*)area.Work0;
            var admit = area.Admit;
            var flags = area.OpFlags;
            var allAdmit = Vector256.Create(pack->AllAdmit);
            var zero = Vector256<ulong>.Zero;
            for (var row = 0; row < Rows; row += 4)
            {
                allAdmit.Store(admit + row);
                zero.Store(flags + row);
            }

            for (var d = 0; d < pack->DenyCount; d++)
            {
                var deny = pack->Denies + d;
                MaskOf(pack, deny->Cond, lanes, mask);
                var bits = Vector256.Create(deny->Bits);
                for (var row = 0; row < Rows; row += 4)
                {
                    Vector256.AndNot(Vector256.Load(admit + row), bits & Load(mask + row).AsUInt64()).Store(admit + row);
                }
            }

            var one = Vector256<long>.One;
            for (var m = 0; m < pack->MaskCount; m++)
            {
                var entry = pack->Masks + m;
                var laneAt = lanes + entry->Lane * Rows;
                for (var row = 0; row < Rows; row += 4)
                {
                    var bits = Load(laneAt + row);
                    Vector256<long> denied;
                    if (entry->ByKind != 0)
                    {
                        var nibble = Avx2.Multiply((bits & Vector256.Create(15L)).AsUInt32(), Vector256.Create(0x11111111u)).AsInt64();
                        denied = nibble | Vector256.ShiftLeft(nibble, 32);
                    }
                    else
                    {
                        denied = Vector256<long>.Zero;
                        for (var c = 0; c < pack->ChannelCount; c++)
                        {
                            var set = Vector256.Equals(Vector256.ShiftRightLogical(bits, c) & one, one);
                            denied |= set & Vector256.Create((long)(0xFul << (c * PackLimits.Kinds)));
                        }
                    }

                    Vector256.AndNot(Vector256.Load(admit + row), denied.AsUInt64()).Store(admit + row);
                }
            }

            for (var s = 0; s < pack->ScaleCount; s++)
            {
                var scale = pack->Scales + s;
                MaskOf(pack, scale->Cond, lanes, mask);
                var self = Vector256.Create(1UL << s);
                for (var row = 0; row < Rows; row += 4)
                {
                    (Vector256.Load(flags + row) | (Load(mask + row).AsUInt64() & self)).Store(flags + row);
                }

                MaskOf(pack, scale->SourceCond, lanes, mask);
                var source = Vector256.Create(1UL << (s + 8));
                for (var row = 0; row < Rows; row += 4)
                {
                    (Vector256.Load(flags + row) | (Load(mask + row).AsUInt64() & source)).Store(flags + row);
                }
            }

            var kindLane = pack->KindLane >= 0 ? lanes + pack->KindLane * Rows : null;
            var kindCount = pack->KindCount;
            var remaining = alive;
            while (remaining != 0)
            {
                var row = BitIndex(remaining);
                remaining &= remaining - 1;
                var gate = gates + row;
                gate->Admit = admit[row];
                gate->Flags = (uint)flags[row];
                var kind = kindLane != null ? kindLane[row] : 0;
                gate->Kind = kind >= 0 && kind < kindCount ? kind : 0;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int BitIndex(ulong value) => System.Numerics.BitOperations.TrailingZeroCount(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<long> Smaller128(Vector128<long> a, Vector128<long> b) => Vector128.ConditionalSelect(Vector128.GreaterThan(a, b), b, a);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<long> Larger128(Vector128<long> a, Vector128<long> b) => Vector128.ConditionalSelect(Vector128.GreaterThan(a, b), a, b);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> RowMask4(ulong bits, int row)
        {
            var four = Vector128.Create((int)((bits >> row) & 15ul));
            return Vector128.Equals(four & RowBits4, RowBits4);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<long> RowMask2(ulong bits, int row)
        {
            var two = Vector128.Create((long)((bits >> row) & 3ul));
            return Vector128.Equals(two & RowBits2, RowBits2);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void WidenPair(Vector128<int> value, out Vector128<long> lo, out Vector128<long> hi)
        {
            if (AdvSimd.Arm64.IsSupported)
            {
                lo = AdvSimd.SignExtendWideningLower(value.GetLower());
                hi = AdvSimd.SignExtendWideningUpper(value);
                return;
            }

            lo = Vector128.WidenLower(value);
            hi = Vector128.WidenUpper(value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> NarrowPair(Vector128<long> lo, Vector128<long> hi)
        {
            return AdvSimd.Arm64.IsSupported
                ? AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(lo), hi)
                : Vector128.Narrow(lo, hi);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void TimesIntPair(int* lane, int amount, out Vector128<long> lo, out Vector128<long> hi)
        {
            var v = Vector128.Load(lane);
            if (AdvSimd.Arm64.IsSupported)
            {
                var a = Vector128.Create(amount);
                lo = AdvSimd.MultiplyWideningLower(v.GetLower(), a.GetLower());
                hi = AdvSimd.MultiplyWideningUpper(v, a);
                return;
            }

            var vlo = Vector128.WidenLower(v);
            var vhi = Vector128.WidenUpper(v);
            var a64 = Vector128.Create((long)amount);
            lo = vlo * a64;
            hi = vhi * a64;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<int> AtomMask4(Atom* atom, int* lanes, int row)
        {
            var left = Vector128.Load(lanes + atom->Lane * Rows + row);
            Vector128<int> mask;
            if (atom->Op == AtomOp.Below)
            {
                var right = Vector128.Load(lanes + atom->Other * Rows + row);
                Vector128<long> loCmp;
                Vector128<long> hiCmp;
                if (AdvSimd.Arm64.IsSupported)
                {
                    var p = Vector128.Create(atom->Value);
                    var h = Vector128.Create(100);
                    loCmp = Vector128.GreaterThan(AdvSimd.MultiplyWideningLower(right.GetLower(), p.GetLower()), AdvSimd.MultiplyWideningLower(left.GetLower(), h.GetLower()));
                    hiCmp = Vector128.GreaterThan(AdvSimd.MultiplyWideningUpper(right, p), AdvSimd.MultiplyWideningUpper(left, h));
                    mask = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(loCmp), hiCmp);
                }
                else
                {
                    var lLo = Vector128.WidenLower(left);
                    var lHi = Vector128.WidenUpper(left);
                    var rLo = Vector128.WidenLower(right);
                    var rHi = Vector128.WidenUpper(right);
                    var percent = Vector128.Create((long)atom->Value);
                    var hundred = Vector128.Create(100L);
                    loCmp = Vector128.GreaterThan(rLo * percent, lLo * hundred);
                    hiCmp = Vector128.GreaterThan(rHi * percent, lHi * hundred);
                    mask = Vector128.Narrow(loCmp, hiCmp);
                }
            }
            else if (atom->Op == AtomOp.Bit)
            {
                var one = Vector128<int>.One;
                mask = Vector128.Equals(Vector128.ShiftRightLogical(left, atom->Value) & one, one);
            }
            else
            {
                var right = atom->Other >= 0 ? Vector128.Load(lanes + atom->Other * Rows + row) : Vector128.Create(atom->Value);
                switch (atom->Op)
                {
                    case AtomOp.Gt:
                        mask = Vector128.GreaterThan(left, right);
                        break;
                    case AtomOp.Ge:
                        mask = Vector128.GreaterThan(right, left) ^ Vector128<int>.AllBitsSet;
                        break;
                    case AtomOp.Lt:
                        mask = Vector128.GreaterThan(right, left);
                        break;
                    case AtomOp.Le:
                        mask = Vector128.GreaterThan(left, right) ^ Vector128<int>.AllBitsSet;
                        break;
                    case AtomOp.Eq:
                        mask = Vector128.Equals(left, right);
                        break;
                    default:
                        mask = Vector128.Equals(left, right) ^ Vector128<int>.AllBitsSet;
                        break;
                }
            }

            return atom->Negated != 0 ? mask ^ Vector128<int>.AllBitsSet : mask;
        }

        static void CondMasks128(PackTables* pack, int cond, int* lanes, int* into)
        {
            var range = pack->Conds[cond];
            var atoms = pack->Atoms + range.First;
            for (var row = 0; row < Rows; row += 4)
            {
                AtomMask4(atoms, lanes, row).Store(into + row);
            }

            for (var a = 1; a < range.Count; a++)
            {
                for (var row = 0; row < Rows; row += 4)
                {
                    (Vector128.Load(into + row) & AtomMask4(atoms + a, lanes, row)).Store(into + row);
                }
            }
        }

        static void MaskOf128(PackTables* pack, int cond, int* lanes, int* into)
        {
            if (cond >= 0)
            {
                CondMasks128(pack, cond, lanes, into);
                return;
            }

            var all = Vector128<int>.AllBitsSet;
            for (var row = 0; row < Rows; row += 16)
            {
                all.Store(into + row);
                all.Store(into + row + 4);
                all.Store(into + row + 8);
                all.Store(into + row + 12);
            }
        }

        static long Spread128(TemplateTable* template, int* lanes)
        {
            if (template->TimesLaneCount == 0)
            {
                return 0L;
            }

            var high = Vector128.Create(int.MinValue);
            var low = Vector128.Create(int.MaxValue);
            for (var i = 0; i < template->TimesLaneCount; i++)
            {
                var lane = lanes + template->TimesLanes[i] * Rows;
                for (var row = 0; row < Rows; row += 16)
                {
                    var v0 = Vector128.Load(lane + row);
                    var v1 = Vector128.Load(lane + row + 4);
                    var v2 = Vector128.Load(lane + row + 8);
                    var v3 = Vector128.Load(lane + row + 12);
                    high = Vector128.Max(Vector128.Max(high, v0), Vector128.Max(v1, Vector128.Max(v2, v3)));
                    low = Vector128.Min(Vector128.Min(low, v0), Vector128.Min(v1, Vector128.Min(v2, v3)));
                }
            }

            int max;
            int min;
            if (AdvSimd.Arm64.IsSupported)
            {
                max = AdvSimd.Arm64.MaxAcross(high).ToScalar();
                min = AdvSimd.Arm64.MinAcross(low).ToScalar();
            }
            else
            {
                max = int.MinValue;
                min = int.MaxValue;
                for (var i = 0; i < 4; i++)
                {
                    if (high.GetElement(i) > max) max = high.GetElement(i);
                    if (low.GetElement(i) < min) min = low.GetElement(i);
                }
            }

            var up = (long)max;
            var down = -(long)min;
            var spread = up > down ? up : down;
            return spread > 0 ? spread : 0L;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Commit128(SlotGate* gates, Scratch area, long* factors, bool scaled, int shift, long* gainTotals, long* lossTotals, int row, Vector128<long> gain, Vector128<long> loss)
        {
            var m = Vector128.Create(-(long)((gates[row].Admit >> shift) & 1ul), -(long)((gates[row + 1].Admit >> shift) & 1ul));
            gain &= m;
            loss &= m;
            if (scaled)
            {
                var factor = Vector128.Create(factors[area.OpFlags[row]], factors[area.OpFlags[row + 1]]);
                gain *= factor;
                loss *= factor;
            }

            (Vector128.Load(gainTotals + row) + gain).Store(gainTotals + row);
            (Vector128.Load(lossTotals + row) + loss).Store(lossTotals + row);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void Commit128From32(SlotGate* gates, Scratch area, long* factors, bool scaled, int shift, long* gainTotals, long* lossTotals, int row, Vector128<int> gain, Vector128<int> loss, Vector128<long> constGain, Vector128<long> constLoss)
        {
            WidenPair(gain, out var gLo, out var gHi);
            WidenPair(loss, out var lLo, out var lHi);
            Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, gLo + constGain, lLo + constLoss);
            Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 2, gHi + constGain, lHi + constLoss);
        }

        public static void ResolveChunk128(PackTables* pack, TemplateTable* template, int* lanes, SlotGate* gates, ulong alive, Scratch area)
        {
            AddOps128(pack, template, lanes, gates, area);
            if (pack->WideFlows)
            {
                for (var row = 0; row < Rows; row++)
                {
                    if (((alive >> row) & 1ul) != 0)
                    {
                        Law.ResolveRow(pack, lanes, area.Totals, area.Wide, area.Gain, row);
                    }
                }
            }
            else
            {
                Fold128(pack, lanes, alive, area);
            }

            Refresh128(pack, lanes, gates, alive, area);
        }

        static void AddOps128(PackTables* pack, TemplateTable* template, int* lanes, SlotGate* gates, Scratch area)
        {
            if (template->GroupCount == 0)
            {
                return;
            }

            var maskBase = (int*)area.Masks;
            for (var p = 0; p < template->PredCount; p++)
            {
                CondMasks128(pack, template->Preds[p], lanes, maskBase + p * Rows);
            }

            var scaled = pack->ScaleCount > 0;
            if (scaled)
            {
                for (var row = 0; row < Rows; row++)
                {
                    var flags = gates[row].Flags;
                    area.OpFlags[row] = flags & (flags >> 8) & 255u;
                }
            }

            var spread = Spread128(template, lanes);
            for (var g = 0; g < template->GroupCount; g++)
            {
                var group = template->Groups + g;
                var terms = template->Terms + group->TermFirst;
                var condConstEnd = group->CondConstEnd;
                var laneEnd = group->LaneEnd;
                var termCount = group->TermCount;
                var factors = pack->Factors + group->Channel * 256;
                var gainTotals = area.Totals + (group->Channel * 2) * Rows;
                var lossTotals = gainTotals + Rows;
                var shift = group->AdmitShift;
                var constGain = Vector128.Create(group->ConstGain);
                var constLoss = Vector128.Create(group->ConstLoss);

                if (group->CondBound + group->LaneAmount * spread <= int.MaxValue)
                {
                    for (var row = 0; row < Rows; row += 16)
                    {
                        var g0 = Vector128<int>.Zero;
                        var g1 = Vector128<int>.Zero;
                        var g2 = Vector128<int>.Zero;
                        var g3 = Vector128<int>.Zero;
                        var l0 = Vector128<int>.Zero;
                        var l1 = Vector128<int>.Zero;
                        var l2 = Vector128<int>.Zero;
                        var l3 = Vector128<int>.Zero;
                        var masks = maskBase + row;
                        for (var t = 0; t < condConstEnd; t++)
                        {
                            var term = terms + t;
                            var mask = masks + term->Pred * Rows;
                            var gain = Vector128.Create((int)term->Gain);
                            var loss = Vector128.Create((int)term->Loss);
                            var m0 = Vector128.Load(mask);
                            var m1 = Vector128.Load(mask + 4);
                            var m2 = Vector128.Load(mask + 8);
                            var m3 = Vector128.Load(mask + 12);
                            g0 += gain & m0;
                            g1 += gain & m1;
                            g2 += gain & m2;
                            g3 += gain & m3;
                            l0 += loss & m0;
                            l1 += loss & m1;
                            l2 += loss & m2;
                            l3 += loss & m3;
                        }

                        for (var t = condConstEnd; t < laneEnd; t++)
                        {
                            var term = terms + t;
                            var lane = lanes + term->Lane * Rows + row;
                            var amount = Vector128.Create((int)term->Amount);
                            var v0 = Vector128.Load(lane) * amount;
                            var v1 = Vector128.Load(lane + 4) * amount;
                            var v2 = Vector128.Load(lane + 8) * amount;
                            var v3 = Vector128.Load(lane + 12) * amount;
                            var n0 = v0 & Vector128.ShiftRightArithmetic(v0, 31);
                            var n1 = v1 & Vector128.ShiftRightArithmetic(v1, 31);
                            var n2 = v2 & Vector128.ShiftRightArithmetic(v2, 31);
                            var n3 = v3 & Vector128.ShiftRightArithmetic(v3, 31);
                            g0 += v0 - n0;
                            g1 += v1 - n1;
                            g2 += v2 - n2;
                            g3 += v3 - n3;
                            l0 += n0;
                            l1 += n1;
                            l2 += n2;
                            l3 += n3;
                        }

                        for (var t = laneEnd; t < termCount; t++)
                        {
                            var term = terms + t;
                            var lane = lanes + term->Lane * Rows + row;
                            var mask = masks + term->Pred * Rows;
                            var amount = Vector128.Create((int)term->Amount);
                            var v0 = Vector128.Load(lane) * amount & Vector128.Load(mask);
                            var v1 = Vector128.Load(lane + 4) * amount & Vector128.Load(mask + 4);
                            var v2 = Vector128.Load(lane + 8) * amount & Vector128.Load(mask + 8);
                            var v3 = Vector128.Load(lane + 12) * amount & Vector128.Load(mask + 12);
                            var n0 = v0 & Vector128.ShiftRightArithmetic(v0, 31);
                            var n1 = v1 & Vector128.ShiftRightArithmetic(v1, 31);
                            var n2 = v2 & Vector128.ShiftRightArithmetic(v2, 31);
                            var n3 = v3 & Vector128.ShiftRightArithmetic(v3, 31);
                            g0 += v0 - n0;
                            g1 += v1 - n1;
                            g2 += v2 - n2;
                            g3 += v3 - n3;
                            l0 += n0;
                            l1 += n1;
                            l2 += n2;
                            l3 += n3;
                        }

                        Commit128From32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, g0, l0, constGain, constLoss);
                        Commit128From32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 4, g1, l1, constGain, constLoss);
                        Commit128From32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 8, g2, l2, constGain, constLoss);
                        Commit128From32(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 12, g3, l3, constGain, constLoss);
                    }
                }
                else
                {
                    for (var row = 0; row < Rows; row += 8)
                    {
                        var g0 = constGain;
                        var g1 = constGain;
                        var g2 = constGain;
                        var g3 = constGain;
                        var l0 = constLoss;
                        var l1 = constLoss;
                        var l2 = constLoss;
                        var l3 = constLoss;
                        var masks = maskBase + row;
                        for (var t = 0; t < condConstEnd; t++)
                        {
                            var term = terms + t;
                            var mask = masks + term->Pred * Rows;
                            var gain = Vector128.Create(term->Gain);
                            var loss = Vector128.Create(term->Loss);
                            WidenPair(Vector128.Load(mask), out var m0, out var m1);
                            WidenPair(Vector128.Load(mask + 4), out var m2, out var m3);
                            g0 += gain & m0;
                            g1 += gain & m1;
                            g2 += gain & m2;
                            g3 += gain & m3;
                            l0 += loss & m0;
                            l1 += loss & m1;
                            l2 += loss & m2;
                            l3 += loss & m3;
                        }

                        for (var t = condConstEnd; t < laneEnd; t++)
                        {
                            var term = terms + t;
                            var lane = lanes + term->Lane * Rows + row;
                            var amount = (int)term->Amount;
                            TimesIntPair(lane, amount, out var v0, out var v1);
                            TimesIntPair(lane + 4, amount, out var v2, out var v3);
                            var n0 = v0 & Vector128.ShiftRightArithmetic(v0, 63);
                            var n1 = v1 & Vector128.ShiftRightArithmetic(v1, 63);
                            var n2 = v2 & Vector128.ShiftRightArithmetic(v2, 63);
                            var n3 = v3 & Vector128.ShiftRightArithmetic(v3, 63);
                            g0 += v0 - n0;
                            g1 += v1 - n1;
                            g2 += v2 - n2;
                            g3 += v3 - n3;
                            l0 += n0;
                            l1 += n1;
                            l2 += n2;
                            l3 += n3;
                        }

                        for (var t = laneEnd; t < termCount; t++)
                        {
                            var term = terms + t;
                            var lane = lanes + term->Lane * Rows + row;
                            var mask = masks + term->Pred * Rows;
                            var amount = (int)term->Amount;
                            TimesIntPair(lane, amount, out var r0, out var r1);
                            TimesIntPair(lane + 4, amount, out var r2, out var r3);
                            WidenPair(Vector128.Load(mask), out var m0, out var m1);
                            WidenPair(Vector128.Load(mask + 4), out var m2, out var m3);
                            var v0 = r0 & m0;
                            var v1 = r1 & m1;
                            var v2 = r2 & m2;
                            var v3 = r3 & m3;
                            var n0 = v0 & Vector128.ShiftRightArithmetic(v0, 63);
                            var n1 = v1 & Vector128.ShiftRightArithmetic(v1, 63);
                            var n2 = v2 & Vector128.ShiftRightArithmetic(v2, 63);
                            var n3 = v3 & Vector128.ShiftRightArithmetic(v3, 63);
                            g0 += v0 - n0;
                            g1 += v1 - n1;
                            g2 += v2 - n2;
                            g3 += v3 - n3;
                            l0 += n0;
                            l1 += n1;
                            l2 += n2;
                            l3 += n3;
                        }

                        Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row, g0, l0);
                        Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 2, g1, l1);
                        Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 4, g2, l2);
                        Commit128(gates, area, factors, scaled, shift, gainTotals, lossTotals, row + 6, g3, l3);
                    }
                }
            }
        }

        static void Fold128(PackTables* pack, int* lanes, ulong alive, Scratch area)
        {
            var zero = Vector128<long>.Zero;
            var mask = (int*)area.Work0;
            var other = (int*)area.Work1;
            var wide = area.Wide;
            var gains = area.Gain;
            for (var c = 0; c < pack->ChannelCount; c++)
            {
                System.Buffer.MemoryCopy(area.Totals + c * 2 * Rows, gains + c * Rows, Rows * 8, Rows * 8);
            }

            for (var w = 0; w < pack->WrittenCount; w++)
            {
                var lane = pack->Written[w];
                var src = lanes + lane * Rows;
                var dst = wide + lane * Rows;
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(src + row), out var lo, out var hi);
                    lo.Store(dst + row);
                    hi.Store(dst + row + 2);
                }
            }

            for (var i = 0; i < pack->ConvertCount; i++)
            {
                var convert = pack->Converts + i;
                MaskOf128(pack, convert->Cond, lanes, mask);
                var fromAt = gains + convert->From * Rows;
                var toAt = gains + convert->To * Rows;
                var numerator = Vector128.Create((long)convert->Numerator);
                var shift = convert->Shift;
                var remainder = Vector128.Create((1L << shift) - 1);
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(mask + row), out var m0, out var m1);
                    var f0 = Vector128.Load(fromAt + row);
                    var f1 = Vector128.Load(fromAt + row + 2);
                    var w0 = Vector128.ShiftRightLogical(f0, shift) * numerator;
                    var w1 = Vector128.ShiftRightLogical(f1, shift) * numerator;
                    var p0 = Vector128.ShiftRightLogical((f0 & remainder) * numerator, shift);
                    var p1 = Vector128.ShiftRightLogical((f1 & remainder) * numerator, shift);
                    var d0 = (w0 + p0) & m0;
                    var d1 = (w1 + p1) & m1;
                    (f0 - d0).Store(fromAt + row);
                    (f1 - d1).Store(fromAt + row + 2);
                    (Vector128.Load(toAt + row) + d0).Store(toAt + row);
                    (Vector128.Load(toAt + row + 2) + d1).Store(toAt + row + 2);
                }
            }

            for (var i = 0; i < pack->AbsorbCount; i++)
            {
                var absorb = pack->Absorbs + i;
                var budgetAt = wide + absorb->Budget * Rows;
                var channels = pack->AbsorbChannels + absorb->First;
                for (var row = 0; row < Rows; row += 2)
                {
                    var budget = Vector128.Load(budgetAt + row);
                    var pool = zero;
                    for (var a = 0; a < absorb->Count; a++)
                    {
                        pool += Vector128.Load(gains + channels[a] * Rows + row);
                    }

                    var taken = Smaller128(budget, pool) & Vector128.GreaterThan(budget, zero);
                    (budget - taken).Store(budgetAt + row);
                    for (var a = 0; a < absorb->Count; a++)
                    {
                        var gainAt = gains + channels[a] * Rows + row;
                        var gain = Vector128.Load(gainAt);
                        var drawn = Smaller128(taken, gain);
                        (gain - drawn).Store(gainAt);
                        taken -= drawn;
                    }
                }
            }

            for (var i = 0; i < pack->FlowCount; i++)
            {
                var flow = pack->Flows + i;
                var gainAt = gains + flow->Channel * Rows;
                var lossAt = area.Totals + (flow->Channel * 2 + 1) * Rows;
                var at = wide + flow->Lane * Rows;
                if (flow->Sign > 0)
                {
                    for (var row = 0; row < Rows; row += 2)
                    {
                        (Vector128.Load(at + row) + Vector128.Load(gainAt + row) + Vector128.Load(lossAt + row)).Store(at + row);
                    }
                }
                else
                {
                    for (var row = 0; row < Rows; row += 2)
                    {
                        (Vector128.Load(at + row) - Vector128.Load(gainAt + row) - Vector128.Load(lossAt + row)).Store(at + row);
                    }
                }
            }

            var floors = (long*)mask;
            var ceilings = (long*)other;
            for (var i = 0; i < pack->BoundsCount; i++)
            {
                var bounds = pack->Bounds + i;
                var at = wide + bounds->Lane * Rows;
                if (bounds->HasFloor != 0)
                {
                    LimitOf128(pack, lanes, wide, bounds->FloorLane, bounds->Floor, floors);
                }

                if (bounds->HasCeiling != 0)
                {
                    LimitOf128(pack, lanes, wide, bounds->CeilingLane, bounds->Ceiling, ceilings);
                }

                for (var row = 0; row < Rows; row += 2)
                {
                    var value = Vector128.Load(at + row);
                    value = bounds->HasFloor != 0 ? Larger128(value, Vector128.Load(floors + row)) : value;
                    value = bounds->HasCeiling != 0 ? Smaller128(value, Vector128.Load(ceilings + row)) : value;
                    value.Store(at + row);
                }
            }

            var intMax = Vector128.Create((long)int.MaxValue);
            var intMin = Vector128.Create((long)int.MinValue);
            for (var w = 0; w < pack->WrittenCount; w++)
            {
                var lane = pack->Written[w];
                var src = wide + lane * Rows;
                var dst = lanes + lane * Rows;
                for (var row = 0; row < Rows; row += 4)
                {
                    var v0 = Larger128(Smaller128(Vector128.Load(src + row), intMax), intMin);
                    var v1 = Larger128(Smaller128(Vector128.Load(src + row + 2), intMax), intMin);
                    var packed = NarrowPair(v0, v1);
                    Vector128.ConditionalSelect(RowMask4(alive, row), packed, Vector128.Load(dst + row)).Store(dst + row);
                }
            }

            if (pack->EventCount == 0)
            {
                return;
            }

            var eventsAt = lanes + pack->EventsLane * Rows;
            var next = (int*)area.OpFlags;
            var zeroInt = Vector128<int>.Zero;
            for (var row = 0; row < Rows; row += 16)
            {
                zeroInt.Store(next + row);
                zeroInt.Store(next + row + 4);
                zeroInt.Store(next + row + 8);
                zeroInt.Store(next + row + 12);
            }

            var oneInt = Vector128<int>.One;
            for (var e = 0; e < pack->EventCount; e++)
            {
                var entry = pack->Events + e;
                MaskOf128(pack, entry->Enter, lanes, mask);
                if (entry->Stay != -2)
                {
                    MaskOf128(pack, entry->Stay, lanes, other);
                    for (var row = 0; row < Rows; row += 4)
                    {
                        var level = Vector128.Equals(Vector128.ShiftRightLogical(Vector128.Load(eventsAt + row), e) & oneInt, oneInt);
                        Vector128.ConditionalSelect(level, Vector128.Load(other + row), Vector128.Load(mask + row)).Store(mask + row);
                    }
                }

                var bit = Vector128.Create(1 << e);
                for (var row = 0; row < Rows; row += 4)
                {
                    (Vector128.Load(next + row) | (Vector128.Load(mask + row) & bit)).Store(next + row);
                }
            }

            var enteredAt = lanes + pack->EnteredLane * Rows;
            for (var row = 0; row < Rows; row += 4)
            {
                var live = RowMask4(alive, row);
                var levels = Vector128.Load(eventsAt + row);
                var value = Vector128.Load(next + row);
                Vector128.ConditionalSelect(live, Vector128.AndNot(value, levels), Vector128.Load(enteredAt + row)).Store(enteredAt + row);
                Vector128.ConditionalSelect(live, value, levels).Store(eventsAt + row);
            }
        }

        static void LimitOf128(PackTables* pack, int* lanes, long* wide, int boundLane, int constant, long* into)
        {
            if (boundLane >= 0 && IsWritten(pack, boundLane))
            {
                System.Buffer.MemoryCopy(wide + boundLane * Rows, into, Rows * 8, Rows * 8);
                return;
            }

            if (boundLane >= 0)
            {
                var src = lanes + boundLane * Rows;
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(src + row), out var lo, out var hi);
                    lo.Store(into + row);
                    hi.Store(into + row + 2);
                }

                return;
            }

            var constantVector = Vector128.Create((long)constant);
            for (var row = 0; row < Rows; row += 4)
            {
                constantVector.Store(into + row);
                constantVector.Store(into + row + 2);
            }
        }

        static void Refresh128(PackTables* pack, int* lanes, SlotGate* gates, ulong alive, Scratch area)
        {
            var mask = (int*)area.Work0;
            var admit = area.Admit;
            var flags = area.OpFlags;
            var allAdmit = Vector128.Create(pack->AllAdmit);
            var zero = Vector128<ulong>.Zero;
            for (var row = 0; row < Rows; row += 4)
            {
                allAdmit.Store(admit + row);
                allAdmit.Store(admit + row + 2);
                zero.Store(flags + row);
                zero.Store(flags + row + 2);
            }

            for (var d = 0; d < pack->DenyCount; d++)
            {
                var deny = pack->Denies + d;
                MaskOf128(pack, deny->Cond, lanes, mask);
                var bits = Vector128.Create(deny->Bits);
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(mask + row), out var m0, out var m1);
                    Vector128.AndNot(Vector128.Load(admit + row), bits & m0.AsUInt64()).Store(admit + row);
                    Vector128.AndNot(Vector128.Load(admit + row + 2), bits & m1.AsUInt64()).Store(admit + row + 2);
                }
            }

            var one = Vector128<long>.One;
            for (var m = 0; m < pack->MaskCount; m++)
            {
                var entry = pack->Masks + m;
                var laneAt = lanes + entry->Lane * Rows;
                if (entry->ByKind != 0)
                {
                    var spreadMul = Vector128.Create(0x11111111u);
                    var lowMask = Vector128.Create(15u);
                    for (var row = 0; row < Rows; row += 4)
                    {
                        var nib = (Vector128.Load(laneAt + row).AsUInt32() & lowMask) * spreadMul;
                        Vector128<ulong> d0;
                        Vector128<ulong> d1;
                        if (AdvSimd.Arm64.IsSupported)
                        {
                            d0 = AdvSimd.Arm64.ZipLow(nib, nib).AsUInt64();
                            d1 = AdvSimd.Arm64.ZipHigh(nib, nib).AsUInt64();
                        }
                        else
                        {
                            var s0 = (ulong)nib.GetElement(0) | ((ulong)nib.GetElement(0) << 32);
                            var s1 = (ulong)nib.GetElement(1) | ((ulong)nib.GetElement(1) << 32);
                            var s2 = (ulong)nib.GetElement(2) | ((ulong)nib.GetElement(2) << 32);
                            var s3 = (ulong)nib.GetElement(3) | ((ulong)nib.GetElement(3) << 32);
                            d0 = Vector128.Create(s0, s1);
                            d1 = Vector128.Create(s2, s3);
                        }

                        Vector128.AndNot(Vector128.Load(admit + row), d0).Store(admit + row);
                        Vector128.AndNot(Vector128.Load(admit + row + 2), d1).Store(admit + row + 2);
                    }
                }
                else
                {
                    for (var row = 0; row < Rows; row += 4)
                    {
                        WidenPair(Vector128.Load(laneAt + row), out var b0, out var b1);
                        var d0 = Vector128<long>.Zero;
                        var d1 = Vector128<long>.Zero;
                        for (var c = 0; c < pack->ChannelCount; c++)
                        {
                            var cb = Vector128.Create((long)(0xFul << (c * PackLimits.Kinds)));
                            d0 |= Vector128.Equals(Vector128.ShiftRightLogical(b0, c) & one, one) & cb;
                            d1 |= Vector128.Equals(Vector128.ShiftRightLogical(b1, c) & one, one) & cb;
                        }

                        Vector128.AndNot(Vector128.Load(admit + row), d0.AsUInt64()).Store(admit + row);
                        Vector128.AndNot(Vector128.Load(admit + row + 2), d1.AsUInt64()).Store(admit + row + 2);
                    }
                }
            }

            for (var s = 0; s < pack->ScaleCount; s++)
            {
                var scale = pack->Scales + s;
                MaskOf128(pack, scale->Cond, lanes, mask);
                var self = Vector128.Create(1UL << s);
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(mask + row), out var m0, out var m1);
                    (Vector128.Load(flags + row) | (m0.AsUInt64() & self)).Store(flags + row);
                    (Vector128.Load(flags + row + 2) | (m1.AsUInt64() & self)).Store(flags + row + 2);
                }

                MaskOf128(pack, scale->SourceCond, lanes, mask);
                var source = Vector128.Create(1UL << (s + 8));
                for (var row = 0; row < Rows; row += 4)
                {
                    WidenPair(Vector128.Load(mask + row), out var m0, out var m1);
                    (Vector128.Load(flags + row) | (m0.AsUInt64() & source)).Store(flags + row);
                    (Vector128.Load(flags + row + 2) | (m1.AsUInt64() & source)).Store(flags + row + 2);
                }
            }

            var kindLane = pack->KindLane >= 0 ? lanes + pack->KindLane * Rows : null;
            var kindCount = pack->KindCount;
            var remaining = alive;
            while (remaining != 0)
            {
                var row = BitIndex(remaining);
                remaining &= remaining - 1;
                var gate = gates + row;
                gate->Admit = admit[row];
                gate->Flags = (uint)flags[row];
                var kind = kindLane != null ? kindLane[row] : 0;
                gate->Kind = kind >= 0 && kind < kindCount ? kind : 0;
            }
        }
#else
        public static bool Supported => false;

        public static bool Supported128 => false;

        public static int AddInChunk(ulong* records, int at, int count, int chunk, long* block, SlotGate* chunkGates, ulong aliveWord, ulong allAdmit, long* factors, bool scaled, out long missed)
        {
            missed = 0;
            return at;
        }

        public static void ResolveChunk(PackTables* pack, TemplateTable* template, int* lanes, SlotGate* gates, ulong alive, Scratch area)
        {
        }
#endif
    }
}
