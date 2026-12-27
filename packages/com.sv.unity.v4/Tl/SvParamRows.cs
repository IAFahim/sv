#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Runtime.CompilerServices;
using Sv.Host.Weave;

[assembly: InternalsVisibleTo("Sv.Unity.V4.Tl.Editor")]

namespace Sv.Host
{
    public sealed unsafe class HostParamRows
    {
        const uint Version = 0x31575653;
        const byte When = 1;
        const byte Compare = 2;
        readonly string[] names;
        int requiredLanes;
        readonly ParamKind[] kinds;
        readonly int[] anchorLanes;
        readonly Rule[] rules;
        readonly Term[] terms;
        readonly Node[] nodes;
        readonly int[] parts;
        readonly int[][] layouts;
        readonly int[][] rulesOf;

        internal HostParamRows(string[] names, ParamKind[] kinds, int[] anchorLanes, Rule[] rules, Term[] terms, Node[] nodes, int[] parts, int[][] layouts, int[][] rulesOf)
        {
            this.names = names;
            this.kinds = kinds;
            this.anchorLanes = anchorLanes;
            this.rules = rules;
            this.terms = terms;
            this.nodes = nodes;
            this.parts = parts;
            this.layouts = layouts;
            this.rulesOf = rulesOf;
            Stride = 1;
            foreach (var layout in layouts) Stride = Math.Max(Stride, layout.Length);
        }

        public int Stride { get; }
        public int Templates => layouts.Length;
        public IReadOnlyList<string> Names => names;
        public byte KindOf(int param) => (byte)kinds[param];
        public IReadOnlyList<int> LayoutOf(int template) => layouts[template];

        static bool Live(in WorldView world, int chunks, int slot)
        {
            int chunk = Slot.Chunk(slot);
            return (uint)chunk < (uint)chunks &&
                (Lanes.WordsOf(world, chunk, world.Layout.MetaLane)[ChunkMeta.Live] & Slot.Bit(slot)) != 0;
        }

        public int Sample(World state, int slot, Span<int> row)
        {
            var world = state.View;
            int chunks = state.ChunkCount;
            if (world.Layout.ValueLanes != requiredLanes || world.TemplateCount != Templates)
                throw new ArgumentException("sv: parameter rows and world layouts disagree", nameof(state));
            if (!Live(world, chunks, slot)) return -1;
            int template = ChunkMeta.TemplateOf(Lanes.WordsOf(world, Slot.Chunk(slot), world.Layout.MetaLane)[ChunkMeta.Template]);
            if ((uint)template >= (uint)rulesOf.Length) return -1;
            var indices = rulesOf[template];
            if (row.Length < indices.Length) throw new ArgumentException("sv: timeline row is too short", nameof(row));
            for (int k = 0; k < indices.Length; k++) row[k] = Evaluate(world, chunks, slot, indices[k]);
            return template;
        }

        internal int Evaluate(in WorldView world, int chunks, int slot, int index)
        {
            ref readonly var rule = ref rules[index];
            if (rule.Kind == When)
            {
                return Holds(world, chunks, slot, rule.Node) ? 1 : 0;
            }

            if (rule.Kind == Compare)
            {
                long value = Read(world, chunks, slot, rule.FromAnchor, rule.FromLane);
                return (rule.HasAtLeast == 0 || value >= rule.AtLeast) && (rule.HasAtMost == 0 || value <= rule.AtMost) ? 1 : 0;
            }

            var sum = rule.Add;
            for (var t = rule.TermFirst; t < rule.TermFirst + rule.TermCount; t++)
            {
                sum += Read(world, chunks, slot, terms[t].Anchor, terms[t].Lane) * terms[t].Times;
            }

            sum = rule.HasMax != 0 && sum > rule.Max ? rule.Max : sum;
            sum = rule.HasMin != 0 && sum < rule.Min ? rule.Min : sum;
            return rule.Output == ParamKind.Float ? ParamKernel.FloatBits(sum) : ParamKernel.IntOf(sum);
        }

        internal long Read(in WorldView world, int chunks, int slot, int anchor, int lane)
        {
            if (anchor >= 0)
            {
                var target = unchecked(Lanes.Read(world, slot, anchorLanes[anchor]) - 1);
                if (target < 0 || !Live(world, chunks, target))
                {
                    return 0;
                }

                slot = target;
            }

            return Lanes.Read(world, slot, lane);
        }

        bool Holds(in WorldView world, int chunks, int slot, int index)
        {
            ref readonly var node = ref nodes[index];
            if (node.Op == CondOp.All)
            {
                for (var p = node.PartFirst; p < node.PartFirst + node.PartCount; p++)
                {
                    if (!Holds(world, chunks, slot, parts[p]))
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
                    holds = Lanes.Level(world, slot, node.Lane);
                    break;
                case CondOp.Bit:
                    holds = ((Lanes.Read(world, slot, node.Lane) >> (int)node.Value) & 1) != 0;
                    break;
                case CondOp.Below:
                    holds = (long)Lanes.Read(world, slot, node.Lane) * 100 < (long)Lanes.Read(world, slot, node.Other) * node.Value;
                    break;
                default:
                    var left = (long)Lanes.Read(world, slot, node.Lane) * node.LeftTimes;
                    var right = node.Other >= 0 ? (long)Lanes.Read(world, slot, node.Other) * node.RightTimes : node.Value;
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

        internal byte[] Bake(ulong hash)
        {
            using var buffer = new MemoryStream();
            using var writer = new BinaryWriter(buffer, Encoding.UTF8, true);
            writer.Write(Version);
            writer.Write(hash);
            writer.Write(names.Length);
            for (int i = 0; i < names.Length; i++)
            {
                writer.Write(names[i]);
                writer.Write((byte)kinds[i]);
            }
            writer.Write(layouts.Length);
            for (int i = 0; i < layouts.Length; i++)
            {
                writer.Write(layouts[i].Length);
                for (int k = 0; k < layouts[i].Length; k++)
                {
                    writer.Write(layouts[i][k]);
                    writer.Write(rulesOf[i][k]);
                }
            }
            writer.Write(anchorLanes.Length);
            foreach (int lane in anchorLanes) writer.Write(lane);
            writer.Write(parts.Length);
            foreach (int part in parts) writer.Write(part);
            writer.Write(terms.Length);
            foreach (var term in terms) term.Write(writer);
            writer.Write(nodes.Length);
            foreach (var node in nodes) node.Write(writer);
            writer.Write(rules.Length);
            foreach (var rule in rules) rule.Write(writer);
            return buffer.ToArray();
        }

        static int Count(BinaryReader reader, int bytes)
        {
            int count = reader.ReadInt32();
            if (count < 0 || (long)count * bytes > reader.BaseStream.Length - reader.BaseStream.Position)
                throw new InvalidDataException("sv: invalid weave table length");
            return count;
        }

        public static HostParamRows Load(byte[] bytes, HostPack pack)
        {
            if (bytes.Length < 12) throw new InvalidDataException("sv: incomplete timeline source header");
            using var buffer = new MemoryStream(bytes, false);
            using var reader = new BinaryReader(buffer, Encoding.UTF8, true);
            if (reader.ReadUInt32() != Version || reader.ReadUInt64() != pack.PackHash)
                throw new InvalidDataException("sv: rebuild the timeline sources for the current v3 pack");
            var names = new string[Count(reader, 2)];
            var kinds = new ParamKind[names.Length];
            var unique = new HashSet<string>(StringComparer.Ordinal);
            for (int p = 0; p < names.Length; p++)
            {
                names[p] = reader.ReadString();
                kinds[p] = (ParamKind)reader.ReadByte();
                if (names[p].Length == 0 || !unique.Add(names[p]) || kinds[p] > ParamKind.Bool)
                    throw new InvalidDataException("sv: invalid timeline parameter declaration");
            }
            if (reader.ReadInt32() != pack.Templates) throw new InvalidDataException("sv: wrong template count");
            var layouts = new int[pack.Templates][];
            var rulesOf = new int[pack.Templates][];
            for (int i = 0; i < layouts.Length; i++)
            {
                int n = Count(reader, 8);
                layouts[i] = new int[n];
                rulesOf[i] = new int[n];
                for (int k = 0; k < n; k++)
                {
                    layouts[i][k] = reader.ReadInt32();
                    rulesOf[i][k] = reader.ReadInt32();
                }
            }
            var anchors = new int[Count(reader, 4)];
            for (int i = 0; i < anchors.Length; i++) anchors[i] = reader.ReadInt32();
            var parts = new int[Count(reader, 4)];
            for (int i = 0; i < parts.Length; i++) parts[i] = reader.ReadInt32();
            var terms = new Term[Count(reader, 16)];
            for (int i = 0; i < terms.Length; i++) terms[i] = new Term(reader);
            var nodes = new Node[Count(reader, 42)];
            for (int i = 0; i < nodes.Length; i++) nodes[i] = new Node(reader);
            var rules = new Rule[Count(reader, 70)];
            for (int i = 0; i < rules.Length; i++) rules[i] = new Rule(reader);
            if (buffer.Position != buffer.Length) throw new InvalidDataException("sv: trailing timeline data");
            var rows = new HostParamRows(names, kinds, anchors, rules, terms, nodes, parts, layouts, rulesOf);
            rows.Check(pack.Classes);
            rows.requiredLanes = pack.Classes.Length;
            return rows;
        }

        void Check(LaneClass[] lanes)
        {
            bool Numeric(int lane) => (uint)lane < (uint)lanes.Length && (lanes[lane] == LaneClass.Stat || lanes[lane] == LaneClass.Intrinsic);
            bool ValidSource(int anchor, int lane) => anchor >= -1 && anchor < anchorLanes.Length && Numeric(lane);
            static void Require(bool ok)
            {
                if (!ok) throw new InvalidDataException("sv: invalid timeline source, rebuild the bindings");
            }
            foreach (int lane in anchorLanes) Require(Numeric(lane));
            foreach (var term in terms) Require(ValidSource(term.Anchor, term.Lane));
            var depth = new int[nodes.Length];
            for (int i = 0; i < nodes.Length; i++)
            {
                var node = nodes[i];
                if (node.Op == CondOp.All)
                {
                    Require(node.PartFirst >= 0 && node.PartCount > 0 && node.PartFirst <= parts.Length - node.PartCount);
                    for (int j = node.PartFirst; j < node.PartFirst + node.PartCount; j++)
                    {
                        int child = parts[j];
                        Require((uint)child < (uint)i && depth[child] < 32);
                        depth[i] = Math.Max(depth[i], 1 + depth[child]);
                    }
                }
                else if (node.Op == CondOp.Event)
                {
                    int lane = EventId.Lane(node.Lane);
                    Require((uint)lane < (uint)lanes.Length && lanes[lane] == LaneClass.Event);
                }
                else
                {
                    Require(node.Op <= CondOp.Bit && Numeric(node.Lane) && (node.Other == -1 || Numeric(node.Other)));
                    if (node.Op == CondOp.Below) Require(Numeric(node.Other));
                }
            }
            foreach (var rule in rules)
            {
                Require(rule.Kind <= Compare && rule.Output <= ParamKind.Bool);
                if (rule.Kind == When) Require(rule.Output != ParamKind.Float);
                if (rule.Kind == Compare) Require(rule.Output != ParamKind.Float);
                if (rule.Kind == 0) Require(rule.Output != ParamKind.Bool);
                if (rule.Kind == When) Require((uint)rule.Node < (uint)nodes.Length);
                else if (rule.Kind == Compare) Require(ValidSource(rule.FromAnchor, rule.FromLane));
                else Require(rule.TermFirst >= 0 && (uint)rule.TermCount <= 4 && rule.TermFirst <= terms.Length - rule.TermCount);
            }
            for (int t = 0; t < layouts.Length; t++)
            {
                int last = -1;
                for (int k = 0; k < layouts[t].Length; k++)
                {
                    int index = rulesOf[t][k];
                    int param = layouts[t][k];
                    Require(param > last && param < names.Length && (uint)index < (uint)rules.Length && kinds[param] == rules[index].Output);
                    last = param;
                }
            }
        }

        internal struct Rule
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
            internal void Write(BinaryWriter writer)
            {
                writer.Write(Kind);
                writer.Write((byte)Output);
                writer.Write(TermFirst);
                writer.Write(TermCount);
                writer.Write(Add);
                writer.Write(HasMin);
                writer.Write(Min);
                writer.Write(HasMax);
                writer.Write(Max);
                writer.Write(Node);
                writer.Write(FromAnchor);
                writer.Write(FromLane);
                writer.Write(HasAtLeast);
                writer.Write(AtLeast);
                writer.Write(HasAtMost);
                writer.Write(AtMost);
            }

            internal Rule(BinaryReader reader)
            {
                Kind = reader.ReadByte();
                Output = (ParamKind)reader.ReadByte();
                TermFirst = reader.ReadInt32();
                TermCount = reader.ReadInt32();
                Add = reader.ReadInt64();
                HasMin = reader.ReadInt32();
                Min = reader.ReadInt64();
                HasMax = reader.ReadInt32();
                Max = reader.ReadInt64();
                Node = reader.ReadInt32();
                FromAnchor = reader.ReadInt32();
                FromLane = reader.ReadInt32();
                HasAtLeast = reader.ReadInt32();
                AtLeast = reader.ReadInt64();
                HasAtMost = reader.ReadInt32();
                AtMost = reader.ReadInt64();
            }
        }

        internal struct Term
        {
            public int Anchor;
            public int Lane;
            public long Times;
            public int Scale;
            public string Name;
            internal void Write(BinaryWriter writer)
            {
                writer.Write(Anchor);
                writer.Write(Lane);
                writer.Write(Times);
            }

            internal Term(BinaryReader reader)
            {
                Anchor = reader.ReadInt32();
                Lane = reader.ReadInt32();
                Times = reader.ReadInt64();
                Name = string.Empty;
                Scale = 1;
            }
        }

        internal struct Node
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
            internal void Write(BinaryWriter writer)
            {
                writer.Write((byte)Op);
                writer.Write(Negated);
                writer.Write(Lane);
                writer.Write(Other);
                writer.Write(Value);
                writer.Write(LeftTimes);
                writer.Write(RightTimes);
                writer.Write(PartFirst);
                writer.Write(PartCount);
            }

            internal Node(BinaryReader reader)
            {
                Op = (CondOp)reader.ReadByte();
                Negated = reader.ReadBoolean();
                Lane = reader.ReadInt32();
                Other = reader.ReadInt32();
                Value = reader.ReadInt64();
                LeftTimes = reader.ReadInt64();
                RightTimes = reader.ReadInt64();
                PartFirst = reader.ReadInt32();
                PartCount = reader.ReadInt32();
            }
        }
    }
}

namespace Sv.Host.Weave
{
    internal enum CondOp : byte
    {
        Gt = 0,
        Ge = 1,
        Lt = 2,
        Le = 3,
        Eq = 4,
        Ne = 5,
        Below = 6,
        Bit = 7,
        Event = 8,
        Entered = 9,
        All = 10,
    }

    internal enum ParamKind : byte
    {
        Float = 0,
        Int = 1,
        Bool = 2,
    }

    internal static class ParamKernel
    {
        const long Micros = 1000000;
        const ulong Mantissa = 1ul << 23;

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
