using System;
using System.Collections.Generic;
using System.Numerics;

namespace Sv.Columns
{
    public sealed unsafe class ParamResolver : IDisposable
    {
        readonly int[][] layouts;
        readonly List<string> viewPacks = new List<string>();
        readonly List<string> warnings = new List<string>();
        readonly int chunkCount;
        ParamTables* tables;
        int* snapshots;
        int* boundValues;
        int boundStride;

        public ParamResolver(CompiledPack pack, IReadOnlyList<ParamKind> kindOfParam, int capacity, IReadOnlyDictionary<string, CompiledPack>? anchorPacks = null)
        {
            var sources = pack.Params;
            Sources = sources;
            if (kindOfParam.Count != sources.Names.Count)
            {
                throw new ArgumentException("ParamResolver: " + kindOfParam.Count + " kinds given for " + sources.Names.Count + " params", nameof(kindOfParam));
            }

            if (capacity < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity));
            }

            var problems = new List<string>();
            var anchorRows = new List<ParamAnchorRow>();
            var anchorPack = new List<CompiledPack>();
            foreach (var anchor in sources.Anchors)
            {
                var view = 0;
                var target = pack;
                if (anchor.Pack != null)
                {
                    if (anchorPacks == null || !anchorPacks.TryGetValue(anchor.Pack, out target!))
                    {
                        problems.Add("anchor '" + anchor.Name + "' points into pack '" + anchor.Pack + "', which was not given");
                        target = pack;
                    }
                    else
                    {
                        view = viewPacks.IndexOf(anchor.Pack) + 1;
                        if (view == 0)
                        {
                            viewPacks.Add(anchor.Pack);
                            view = viewPacks.Count;
                        }
                    }
                }

                anchorRows.Add(new ParamAnchorRow { Lane = pack.Lane(anchor.Lane), View = view });
                anchorPack.Add(target);
            }

            int LaneIn(int anchor, string lane, string where)
            {
                var owner = anchor < 0 ? pack : anchorPack[anchor];
                for (var l = 0; l < owner.LaneNames.Count; l++)
                {
                    if (owner.LaneNames[l] == lane && lane[0] != '@')
                    {
                        return l;
                    }
                }

                problems.Add(where + ": lane '" + lane + "' is not in " + (anchor < 0 || sources.Anchors[anchor].Pack == null ? "this pack" : "pack '" + sources.Anchors[anchor].Pack + "'"));
                return 0;
            }

            var templateRows = new ParamTemplateRow[pack.TemplateNames.Count];
            var ruleRows = new List<ParamRuleRow>();
            var termRows = new List<ParamTermRow>();
            var sourceLanes = new List<int>();
            layouts = new int[pack.TemplateNames.Count][];
            var maxSources = 0;
            for (var t = 0; t < templateRows.Length; t++)
            {
                var layout = new List<int>();
                var read = new List<int>();
                var anchored = false;
                var first = ruleRows.Count;
                for (var p = 0; p < sources.Names.Count; p++)
                {
                    var rule = sources.RuleFor(p, t);
                    if (rule == null)
                    {
                        continue;
                    }

                    var kind = kindOfParam[p];
                    if (kind == ParamKind.Bool && !rule.IsBool)
                    {
                        problems.Add(rule.Where + ": param '" + sources.Names[p] + "' is a bool; give it a when or a compare");
                    }
                    else if (kind == ParamKind.Float && rule.IsBool)
                    {
                        problems.Add(rule.Where + ": param '" + sources.Names[p] + "' is a float; give it terms, add or clamp");
                    }

                    var row = new ParamRuleRow { Output = (int)kind, TermFirst = termRows.Count, CompareAnchor = -1 };
                    if (rule.When != null)
                    {
                        row.Kind = ParamRuleRow.When;
                        row.AtomFirst = rule.AtomFirst;
                        row.AtomCount = rule.AtomCount;
                        for (var a = rule.AtomFirst; a < rule.AtomFirst + rule.AtomCount; a++)
                        {
                            Read(read, sources.Atoms[a].Lane);
                            if (sources.Atoms[a].Other >= 0)
                            {
                                Read(read, sources.Atoms[a].Other);
                            }
                        }
                    }
                    else if (rule.CompareFrom is { } from)
                    {
                        row.Kind = ParamRuleRow.Compare;
                        row.CompareAnchor = from.Anchor;
                        row.CompareLane = LaneIn(from.Anchor, from.Lane, rule.Where);
                        row.HasAtLeast = rule.AtLeast != null ? 1 : 0;
                        row.AtLeast = rule.AtLeast ?? 0;
                        row.HasAtMost = rule.AtMost != null ? 1 : 0;
                        row.AtMost = rule.AtMost ?? 0;
                        anchored |= from.Anchor >= 0;
                        Read(read, from.Anchor >= 0 ? anchorRows[from.Anchor].Lane : row.CompareLane);
                    }
                    else
                    {
                        row.Kind = ParamRuleRow.Number;
                        row.Add = rule.Add;
                        row.HasMin = rule.Min != null ? 1 : 0;
                        row.Min = rule.Min ?? 0;
                        row.HasMax = rule.Max != null ? 1 : 0;
                        row.Max = rule.Max ?? 0;
                        var low = (BigInteger)rule.Add;
                        var high = (BigInteger)rule.Add;
                        foreach (var (anchor, lane, times) in rule.Terms)
                        {
                            var index = LaneIn(anchor, lane, rule.Where);
                            termRows.Add(new ParamTermRow { Anchor = anchor, Lane = index, Times = times });
                            anchored |= anchor >= 0;
                            Read(read, anchor >= 0 ? anchorRows[anchor].Lane : index);
                            low += BigInteger.Min((BigInteger)times * int.MinValue, (BigInteger)times * int.MaxValue);
                            high += BigInteger.Max((BigInteger)times * int.MinValue, (BigInteger)times * int.MaxValue);
                        }

                        row.TermCount = termRows.Count - row.TermFirst;
                        low = rule.Min != null ? BigInteger.Max(low, rule.Min.Value) : low;
                        high = rule.Max != null ? BigInteger.Min(high, rule.Max.Value) : high;
                        if (kind == ParamKind.Int && (low < (BigInteger)int.MinValue * ParamRule.Micros || high > (BigInteger)int.MaxValue * ParamRule.Micros))
                        {
                            warnings.Add(rule.Where + ": param '" + sources.Names[p] + "' can saturate at int32; add a clamp");
                        }
                    }

                    ruleRows.Add(row);
                    layout.Add(p);
                }

                layouts[t] = layout.ToArray();
                templateRows[t] = new ParamTemplateRow { RuleFirst = first, RuleCount = layout.Count, SourceFirst = sourceLanes.Count, SourceCount = read.Count, Anchored = anchored ? 1 : 0 };
                sourceLanes.AddRange(read);
                maxSources = Math.Max(maxSources, read.Count);
                Stride = Math.Max(Stride, layout.Count);
            }

            if (problems.Count > 0)
            {
                throw new PackException(problems);
            }

            Stride = Math.Max(Stride, 1);
            chunkCount = (capacity + Law.Rows - 1) / Law.Rows;
            tables = Native.Zeroed<ParamTables>(1);
            tables->Rules = Copy(ruleRows);
            tables->Terms = Copy(termRows);
            tables->Atoms = Copy(new List<Atom>(sources.Atoms));
            tables->Templates = Copy(new List<ParamTemplateRow>(templateRows));
            tables->TemplateCount = templateRows.Length;
            tables->Anchors = Copy(anchorRows);
            tables->AnchorCount = anchorRows.Count;
            tables->Sources = Copy(sourceLanes);
            tables->SnapshotInts = ParamKernel.SnapshotHead + maxSources * Law.Rows;
            snapshots = Native.Zeroed<int>((long)chunkCount * tables->SnapshotInts);
        }

        public ParamSources Sources { get; }

        public int Stride { get; }

        public IReadOnlyList<string> ViewPacks => viewPacks;

        public IReadOnlyList<string> Warnings => warnings;

        public ParamTables* Tables => tables != null ? tables : throw new ObjectDisposedException(nameof(ParamResolver));

        public IReadOnlyList<int> LayoutOf(int template) => layouts[template];

        public ParamRun Run => new ParamRun { Tables = Tables, Snapshots = snapshots, Values = boundValues, Stride = boundStride, Chunks = chunkCount };

        public void Bind(int* values, int stride)
        {
            if (values == null || stride < Stride)
            {
                throw new ArgumentException("ParamResolver: bind rows of at least " + Stride + " ints per slot");
            }

            if (values != boundValues || stride != boundStride)
            {
                boundValues = values;
                boundStride = stride;
                Invalidate();
            }
        }

        public void Invalidate() => Native.Clear(snapshots, (long)chunkCount * Tables->SnapshotInts * sizeof(int));

        public void Resolve(ColumnView self, ReadOnlySpan<ColumnView> others) => Resolve(self, others, 0, self.ChunkCount);

        public void Resolve(ColumnView self, ReadOnlySpan<ColumnView> others, int firstChunk, int count)
        {
            if (boundValues == null)
            {
                throw new InvalidOperationException("ParamResolver: call Bind before Resolve");
            }

            if (others.Length != viewPacks.Count || self.ChunkCount > chunkCount || firstChunk < 0 || count < 0 || firstChunk + count > self.ChunkCount)
            {
                throw new ArgumentException("ParamResolver: give one view per anchor pack and a chunk range inside the world's capacity");
            }

            var views = stackalloc ColumnView[others.Length + 1];
            views[0] = self;
            for (var v = 0; v < others.Length; v++)
            {
                views[v + 1] = others[v];
            }

            var run = Run;
            for (var chunk = firstChunk; chunk < firstChunk + count; chunk++)
            {
                run.Resolve(views, chunk);
            }
        }

        public void Dispose()
        {
            if (tables == null)
            {
                return;
            }

            Native.Free(tables->Rules);
            Native.Free(tables->Terms);
            Native.Free(tables->Atoms);
            Native.Free(tables->Templates);
            Native.Free(tables->Anchors);
            Native.Free(tables->Sources);
            Native.Free(tables);
            Native.Free(snapshots);
            tables = null;
            snapshots = null;
        }

        static void Read(List<int> read, int lane)
        {
            if (!read.Contains(lane))
            {
                read.Add(lane);
            }
        }

        static T* Copy<T>(List<T> values) where T : unmanaged
        {
            var copy = Native.Zeroed<T>(values.Count);
            for (var i = 0; i < values.Count; i++)
            {
                copy[i] = values[i];
            }

            return copy;
        }
    }
}
