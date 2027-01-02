using System.Runtime.CompilerServices;
using System;
using System.Collections.Generic;
#if NET
using System.Numerics;
using System.Runtime.Intrinsics;
#endif

[assembly: InternalsVisibleTo("Sv.Columns.Entities")]

namespace Sv.Columns
{
    public readonly struct ColumnLaneSet : IComparable<ColumnLaneSet>
    {
        public readonly int Slot;
        public readonly int Lane;
        public readonly int Value;

        public ColumnLaneSet(int slot, int lane, int value)
        {
            Slot = slot;
            Lane = lane;
            Value = value;
        }

        public int CompareTo(ColumnLaneSet other)
        {
            var bySlot = Slot.CompareTo(other.Slot);
            if (bySlot != 0)
            {
                return bySlot;
            }

            var byLane = Lane.CompareTo(other.Lane);
            return byLane != 0 ? byLane : Value.CompareTo(other.Value);
        }
    }

    public sealed unsafe partial class ColumnWorld : IDisposable
    {
        public const int Rows = Law.Rows;
        readonly CompiledPack pack;
        readonly PackTables* tables;
        readonly int laneCount;
        readonly int chunkInts;
        readonly int classLongs;
        readonly int chunkCount;
        readonly int* dynamicLanes;
        readonly int dynamicCount;
        readonly RecordWriter[] writers;
        readonly List<int>[] openChunks;
        readonly bool[] listed;
        readonly int parts;
        int* lanes;
        int* chunkTemplates;
        ulong* alive;
        SlotGate* gates;
        long** blocks;
        int* stamps;
        long* dropped;
        byte* scratch;
        int scratchBytes;
        int frame;
        int nextChunk;
        bool stepping;
        int** hostCounts;
        int hostSources;
        int[] cutCounts = Array.Empty<int>();
        int cuts;
        int[]? cutOfSlot;
        int[] cutSlots = Array.Empty<int>();
        int cutSlotCount;

        public ColumnWorld(CompiledPack pack, int capacity, int writerCount = 1, int resolveParts = 1, KernelChoice kernels = KernelChoice.Best, int history = 0)
        {
            if (capacity < 1 || capacity > Record.SlotLimit)
            {
                throw new ArgumentOutOfRangeException(nameof(capacity), "capacity is 1 to " + Record.SlotLimit + " entities");
            }

            if (history < 0 || history > HistoryLimit)
            {
                throw new ArgumentOutOfRangeException(nameof(history), "history is 0 to " + HistoryLimit + " frames");
            }

            this.pack = pack;
            tables = pack.Tables;
            laneCount = tables->LaneCount;
            chunkInts = laneCount * Rows;
            classLongs = tables->ClassCount * Rows;
            chunkCount = (capacity + Rows - 1) / Rows;
            Capacity = chunkCount * Rows;
            parts = Math.Max(1, resolveParts);
            KernelPath = kernels == KernelChoice.Best && Kernels.Supported ? KernelPath.Vector256 : kernels != KernelChoice.Scalar && Simd.Supported ? KernelPath.Vector : KernelPath.Scalar;
            Vectorized = KernelPath == KernelPath.Vector256;
            lanes = Native.Zeroed<int>((long)chunkCount * chunkInts);
            chunkTemplates = Native.Zeroed<int>(chunkCount);
            for (var c = 0; c < chunkCount; c++)
            {
                chunkTemplates[c] = -1;
            }

            alive = Native.Zeroed<ulong>(chunkCount);
            gates = Native.Zeroed<SlotGate>(Capacity);
            writers = new RecordWriter[Math.Max(1, writerCount)];
            for (var w = 0; w < writers.Length; w++)
            {
                writers[w] = new RecordWriter(this, 1024);
            }

            blocks = (long**)Native.Zeroed((long)writers.Length * chunkCount * sizeof(long*));
            stamps = Native.Zeroed<int>((long)writers.Length * chunkCount);
            dropped = Native.Zeroed<long>(writers.Length * 8L);
            scratchBytes = Scratch.BytesFor(tables);
            scratch = (byte*)Native.Zeroed((long)parts * scratchBytes);
            listed = new bool[chunkCount];
            openChunks = new List<int>[tables->TemplateCount];
            for (var t = 0; t < openChunks.Length; t++)
            {
                openChunks[t] = new List<int>();
            }

            NoSourceFlags = tables->NoSourceFlags;
            var dyn = Native.Zeroed<int>(laneCount);
            var dynSeen = 0ul;
            var dynCount = 0;
            for (var w = 0; w < tables->WrittenCount; w++)
            {
                var lane = tables->Written[w];
                var bit = 1ul << lane;
                if ((dynSeen & bit) == 0)
                {
                    dynSeen |= bit;
                    dyn[dynCount++] = lane;
                }
            }

            if (tables->EventCount > 0)
            {
                if ((dynSeen & (1ul << tables->EventsLane)) == 0)
                {
                    dynSeen |= 1ul << tables->EventsLane;
                    dyn[dynCount++] = tables->EventsLane;
                }

                if ((dynSeen & (1ul << tables->EnteredLane)) == 0)
                {
                    dyn[dynCount++] = tables->EnteredLane;
                }
            }

            dynamicLanes = dyn;
            dynamicCount = dynCount;
            OpenHistory(history);
        }

        public CompiledPack Pack => pack;

        public int Capacity { get; }

        public int Chunks => chunkCount;

        int UsedChunkLimit => nextChunk == 0 && chunkTemplates[0] < 0 ? 0 : Math.Min(chunkCount, nextChunk + 1);

        public int Writers => writers.Length;

        public int ResolveParts => parts;

        public bool Vectorized { get; }

        public KernelPath KernelPath { get; }

        public int Frame => frame;

        public int Count { get; private set; }

        internal uint NoSourceFlags { get; }

        public RecordWriter Writer(int index)
        {
            Live();
            return writers[index];
        }

        public long Dropped
        {
            get
            {
                Live();
                var sum = 0L;
                for (var w = 0; w < writers.Length; w++)
                {
                    sum += dropped[w * 8];
                }

                return sum;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal SlotGate SourceGateOf(int slot) => (uint)slot < (uint)Capacity && ((alive[(int)((uint)slot >> 6)] >> (slot & (Rows - 1))) & 1ul) != 0 ? gates[slot] : new SlotGate { Flags = NoSourceFlags << 8 };

        void Live()
        {
            if (lanes == null)
            {
                throw new ObjectDisposedException(nameof(ColumnWorld));
            }

            if (pack.IsDisposed)
            {
                throw new ObjectDisposedException(nameof(CompiledPack), "the pack this world runs was disposed before the world");
            }
        }

        void Running()
        {
            Live();
            if (!stepping)
            {
                throw new InvalidOperationException("no frame is running: call BeginFrame first");
            }

            if (framed)
            {
                throw new InvalidOperationException("a fused frame is running: use its buckets and CloseFrame");
            }
        }

        void Editable()
        {
            Live();
            if (stepping)
            {
                throw new InvalidOperationException("a frame is running: spawn, despawn and set only before BeginFrame or after EndFrame");
            }
        }

        int* ChunkLanes(int chunk) => lanes + (long)chunk * chunkInts;

        public int Spawn(int template)
        {
            Editable();
            if ((uint)template >= (uint)tables->TemplateCount)
            {
                throw new ArgumentOutOfRangeException(nameof(template));
            }

            if (TrySpawnCore(template, out var slot))
            {
                return slot;
            }

            throw new InvalidOperationException("the world is full: no chunk is free for template '" + pack.TemplateNames[template] + "'");
        }

        public bool TrySpawn(int template, out int slot)
        {
            if (lanes == null || pack.IsDisposed || stepping || (resimulating && !applying) ||
                (uint)template >= (uint)tables->TemplateCount)
            {
                slot = -1;
                return false;
            }

            return TrySpawnCore(template, out slot);
        }

        bool TrySpawnCore(int template, out int slot)
        {
            BeforeEdit();
            var open = openChunks[template];
            var last = open.Count - 1;
            while (last >= 0 && alive[open[last]] == ulong.MaxValue)
            {
                last--;
            }

            var firstUnused = nextChunk;
            if (last < 0)
            {
                while (firstUnused < chunkCount && chunkTemplates[firstUnused] >= 0)
                {
                    firstUnused++;
                }
            }

            var chunk = last >= 0 ? open[last] : firstUnused;
            if (chunk == chunkCount)
            {
                chunk = FindEmptyChunk();
            }

            if (chunk < 0)
            {
                slot = -1;
                return false;
            }

            while (open.Count > last + 1)
            {
                listed[open[open.Count - 1]] = false;
                open.RemoveAt(open.Count - 1);
            }

            if (last < 0)
            {
                nextChunk = firstUnused;
                if (listed[chunk])
                {
                    openChunks[chunkTemplates[chunk]].Remove(chunk);
                }

                chunkTemplates[chunk] = template;
                open.Add(chunk);
                listed[chunk] = true;
            }

            RecordPendingChunk(chunk);
            var row = TrailingZeros(~alive[chunk]);
            alive[chunk] |= 1ul << row;
            var defaults = tables->Templates[template].Defaults;
            var chunkLanes = ChunkLanes(chunk);
            for (var l = 0; l < laneCount; l++)
            {
                chunkLanes[l * Rows + row] = defaults[l];
            }

            slot = chunk * Rows + row;
            gates[slot] = Law.GateOf(tables, chunkLanes, row);
            Count++;
            CutEarlierSends(slot);
            Note(ColumnAction.Spawned(template, slot));
            return true;
        }

        internal void WatchHostSends(int** counts, int sources)
        {
            hostCounts = counts;
            hostSources = sources;
        }

        int SendSources => writers.Length + hostSources;

        int SentBy(int source) => source < writers.Length ? writers[source].Count : *hostCounts[source - writers.Length];

        void CutEarlierSends(int slot)
        {
            var sources = SendSources;
            var last = (cuts - 1) * sources;
            var sent = false;
            var moved = cuts == 0;
            for (var s = 0; s < sources; s++)
            {
                var count = SentBy(s);
                sent |= count != 0;
                moved = moved || cutCounts[last + s] != count;
            }

            if (!sent)
            {
                return;
            }

            if (moved)
            {
                if ((cuts + 1) * sources > cutCounts.Length)
                {
                    Array.Resize(ref cutCounts, Math.Max((cuts + 1) * sources, cutCounts.Length * 2));
                }

                for (var s = 0; s < sources; s++)
                {
                    cutCounts[cuts * sources + s] = SentBy(s);
                }

                cuts++;
            }

            cutOfSlot ??= new int[Capacity];
            if (cutOfSlot[slot] == 0)
            {
                if (cutSlotCount == cutSlots.Length)
                {
                    Array.Resize(ref cutSlots, Math.Max(64, cutSlots.Length * 2));
                }

                cutSlots[cutSlotCount++] = slot;
            }

            cutOfSlot[slot] = cuts;
        }

        internal int DropEarlierSends(int source, ulong* records, int count)
        {
            if (cuts == 0)
            {
                return 0;
            }

            var sources = SendSources;
            var end = Math.Min(count, cutCounts[(cuts - 1) * sources + source]);
            var kept = 0;
            for (var at = 0; at < end; at++)
            {
                var record = records[at];
                var target = (int)(record >> Record.TargetShift);
                var cut = (uint)target < (uint)Capacity ? cutOfSlot![target] : 0;
                if (cut == 0 || at >= cutCounts[(cut - 1) * sources + source])
                {
                    records[kept++] = record;
                }
            }

            if (kept != end)
            {
                Buffer.MemoryCopy(records + end, records + kept, (long)(count - kept) * 8, (long)(count - end) * 8);
            }

            return end - kept;
        }

        void DropEarlierSends()
        {
            if (cuts == 0)
            {
                return;
            }

            for (var w = 0; w < writers.Length; w++)
            {
                writers[w].Drop(DropEarlierSends(w, writers[w].Records, writers[w].Count));
            }

            ForgetCuts();
        }

        void ForgetCuts()
        {
            for (var at = 0; at < cutSlotCount; at++)
            {
                cutOfSlot![cutSlots[at]] = 0;
            }

            cutSlotCount = 0;
            cuts = 0;
        }

        int FindEmptyChunk()
        {
            for (var c = 0; c < chunkCount; c++)
            {
                if (alive[c] == 0)
                {
                    return c;
                }
            }

            return -1;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int TrailingZeros(ulong value)
        {
#if NET
            return BitOperations.TrailingZeroCount(value);
#else
            var count = 0;
            while ((value & 1ul) == 0)
            {
                value >>= 1;
                count++;
            }

            return count;
#endif
        }

        public void Despawn(int slot)
        {
            Editable();
            CheckAlive(slot);
            BeforeEdit();
            var chunk = slot / Rows;
            RecordPendingChunk(chunk);
            var row = slot % Rows;
            alive[chunk] &= ~(1ul << row);
            var chunkLanes = ChunkLanes(chunk);
            for (var l = 0; l < laneCount; l++)
            {
                chunkLanes[l * Rows + row] = 0;
            }

            gates[slot] = default;
            Count--;
            if (!listed[chunk])
            {
                openChunks[chunkTemplates[chunk]].Add(chunk);
                listed[chunk] = true;
            }

            Note(ColumnAction.Despawn(slot));
        }

        public bool IsAlive(int slot)
        {
            Live();
            return (uint)slot < (uint)Capacity && ((alive[slot / Rows] >> (slot % Rows)) & 1ul) != 0;
        }

        void CheckAlive(int slot)
        {
            if (!IsAlive(slot))
            {
                throw new ArgumentException("slot " + slot + " is not a live entity", nameof(slot));
            }
        }

        public int TemplateOf(int slot)
        {
            CheckAlive(slot);
            return chunkTemplates[slot / Rows];
        }

        public int Get(int slot, int lane)
        {
            CheckAlive(slot);
            if ((uint)lane >= (uint)laneCount)
            {
                throw new ArgumentOutOfRangeException(nameof(lane));
            }

            return ChunkLanes(slot / Rows)[lane * Rows + slot % Rows];
        }

        public void Set(int slot, int lane, int value)
        {
            Editable();
            CheckAlive(slot);
            if (!IsSettableLane(lane))
            {
                throw new ArgumentOutOfRangeException(nameof(lane), "only pack lanes can be set");
            }

            SetLane(slot, lane, value);
        }

        public long ApplySortedLaneSets(ReadOnlySpan<ColumnLaneSet> sets)
        {
            Editable();
            var refused = 0L;
            foreach (var set in sets)
            {
                if (CanSetLane(set.Slot, set.Lane))
                {
                    SetLane(set.Slot, set.Lane, set.Value);
                }
                else
                {
                    refused++;
                }
            }

            return refused;
        }

        bool CanSetLane(int slot, int lane) => IsAlive(slot) && IsSettableLane(lane);

        bool IsSettableLane(int lane) => (uint)lane < (uint)(laneCount - 2);

        void SetLane(int slot, int lane, int value)
        {
            BeforeEdit();
            var chunk = slot / Rows;
            RecordPendingLane(chunk, lane);
            var chunkLanes = ChunkLanes(chunk);
            chunkLanes[lane * Rows + slot % Rows] = value;
            gates[slot] = Law.GateOf(tables, chunkLanes, slot % Rows);
            Note(ColumnAction.Set(slot, lane, value));
        }

        public bool Event(int slot, int eventIndex) => ((uint)Get(slot, tables->EventsLane) >> CheckEvent(eventIndex) & 1u) != 0;

        public bool Entered(int slot, int eventIndex) => ((uint)Get(slot, tables->EnteredLane) >> CheckEvent(eventIndex) & 1u) != 0;

        int CheckEvent(int eventIndex) => (uint)eventIndex < (uint)tables->EventCount ? eventIndex : throw new ArgumentOutOfRangeException(nameof(eventIndex), "the pack declares " + tables->EventCount + " events");

        public ulong ChunkAlive(int chunk)
        {
            Live();
            return (uint)chunk < (uint)chunkCount ? alive[chunk] : throw new ArgumentOutOfRangeException(nameof(chunk));
        }

        public ulong ChunkEntered(int chunk, int eventIndex)
        {
            ChunkAlive(chunk);
            CheckEvent(eventIndex);
            var entered = ChunkLanes(chunk) + tables->EnteredLane * Rows;
            var mask = 0ul;
            for (var row = 0; row < Rows; row++)
            {
                mask |= (ulong)(((uint)entered[row] >> eventIndex) & 1u) << row;
            }

            return mask & alive[chunk];
        }

        public void Step()
        {
            BeginFrame();
            for (var w = 0; w < writers.Length; w++)
            {
                Reduce(w);
            }

            for (var p = 0; p < parts; p++)
            {
                Resolve(p);
            }

            EndFrame();
        }

        public void BeginFrame()
        {
            Live();
            if (stepping)
            {
                throw new InvalidOperationException("a frame is already running: call EndFrame before the next BeginFrame");
            }

            LoadLoggedInputs();
            DropEarlierSends();
            var total = 0L;
            for (var w = 0; w < writers.Length; w++)
            {
                total += writers[w].Count;
            }

            if (total > int.MaxValue)
            {
                throw new InvalidOperationException("a frame holds at most " + int.MaxValue + " records");
            }

            OpenRecordLog((int)total);
            PrepareCheckpoint(frame + 1);
            frame++;
            oldestKept = OldestFrame;
            stepping = true;
            for (var w = 0; w < writers.Length; w++)
            {
                writers[w].Lock();
            }
        }

        public void Reduce(int writer)
        {
            Running();
            if ((uint)writer >= (uint)writers.Length)
            {
                throw new ArgumentOutOfRangeException(nameof(writer), "writer is 0 to " + (writers.Length - 1));
            }

            var source = writers[writer];
            var lost = Fold(writer, source.Records, source.Count);
            if (resimulating)
            {
                var records = LoggedRecords(writer, out var count);
                lost += Fold(writer, records, count);
            }

            var refused = source.TakeRefused();
            dropped[writer * 8] += lost + refused;
            LogRecords(writer, source.Records, source.Count);
            source.Clear();
        }

        long Fold(int writer, ulong* records, int count)
        {
            var writerBlocks = blocks + (long)writer * chunkCount;
            var writerStamps = stamps + (long)writer * chunkCount;
            var lost = 0L;
            var capacity = (uint)Capacity;
            var allAdmit = tables->AllAdmit;
            var factors = tables->Factors;
            var i = 0;
            while (i < count)
            {
                var target = (int)(records[i] >> Record.TargetShift);
                if ((uint)target >= capacity)
                {
                    lost++;
                    i++;
                    continue;
                }

                var chunk = target >> 6;
                if (!Replays(chunk))
                {
                    i = CountLostInChunk(records, i, count, chunk, alive[chunk], allAdmit, ref lost);
                    continue;
                }

                var block = BlockFor(writerBlocks, writerStamps, chunk);
                long missed;
                i = Vectorized
                    ? Kernels.AddInChunk(records, i, count, chunk, block, gates + (long)chunk * Rows, alive[chunk], allAdmit, factors, tables->ScaleCount > 0, out missed)
                    : AddInChunk(records, i, count, chunk, block, gates + (long)chunk * Rows, alive[chunk], allAdmit, factors, out missed);
                lost += missed;
            }

            return lost;
        }

#if NET
        [MethodImpl(MethodImplOptions.AggressiveOptimization)]
#endif
        internal static int AddInChunk(ulong* records, int at, int count, int chunk, long* block, SlotGate* chunkGates, ulong aliveWord, ulong allAdmit, long* factors, out long missed)
        {
            var lost = 0L;
            while (at < count)
            {
                var record = records[at];
                var target = (int)(record >> Record.TargetShift);
                if ((target >> 6) != chunk)
                {
                    break;
                }

                var row = target & (Rows - 1);
                var targetKey = record >> Record.TargetShift;
                if (((aliveWord >> row) & 1ul) == 0)
                {
                    do
                    {
                        lost++;
                        at++;
                    }
                    while (at < count && (records[at] >> Record.TargetShift) == targetKey);
                    continue;
                }

                var gate = chunkGates + row;
                var admit = gate->Admit;
                var gateFlags = gate->Flags & 255u;
                var blockRow = block + row;
                if (gateFlags == 0u)
                {
                    do
                    {
                        var shift = (int)(record >> Record.KindShift) & 63;
                        if (((allAdmit >> shift) & 1ul) == 0)
                        {
                            lost++;
                        }
                        else if (((admit >> shift) & 1ul) != 0)
                        {
                            var term = (long)(record << (64 - Record.AmountBits)) >> (64 - Record.AmountBits);
                            var channel = shift >> 2;
                            blockRow[((channel << 1) | (int)((ulong)term >> 63)) << 6] += term;
                        }

                        at++;
                        if (at >= count)
                        {
                            break;
                        }

                        record = records[at];
                    }
                    while ((record >> Record.TargetShift) == targetKey);
                }
                else
                {
                    do
                    {
                        var shift = (int)(record >> Record.KindShift) & 63;
                        if (((allAdmit >> shift) & 1ul) == 0)
                        {
                            lost++;
                        }
                        else if (((admit >> shift) & 1ul) != 0)
                        {
                            var amount = (long)(record << (64 - Record.AmountBits)) >> (64 - Record.AmountBits);
                            var channel = shift >> 2;
                            var term = amount * factors[(channel << 8) | (int)(gateFlags & (uint)(record >> Record.FlagsShift))];
                            blockRow[((channel << 1) | (int)((ulong)term >> 63)) << 6] += term;
                        }

                        at++;
                        if (at >= count)
                        {
                            break;
                        }

                        record = records[at];
                    }
                    while ((record >> Record.TargetShift) == targetKey);
                }
            }

            missed = lost;
            return at;
        }

        internal static int CountLostInChunk(ulong* records, int at, int count, int chunk, ulong aliveWord, ulong allAdmit, ref long lost)
        {
            for (; at < count; at++)
            {
                var record = records[at];
                var target = (int)(record >> Record.TargetShift);
                if ((target >> 6) != chunk)
                {
                    break;
                }

                var shift = (((int)(record >> Record.ChannelShift) & 15) << 2) | ((int)(record >> Record.KindShift) & 3);
                if (((aliveWord >> (target & (Rows - 1))) & (allAdmit >> shift) & 1ul) == 0)
                {
                    lost++;
                }
            }

            return at;
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        long* BlockFor(long** writerBlocks, int* writerStamps, int chunk)
        {
            var block = writerBlocks[chunk];
            if (block == null)
            {
                block = Native.Zeroed<long>(classLongs);
                writerBlocks[chunk] = block;
            }
            else if (writerStamps[chunk] != frame)
            {
                Native.Clear(block, (long)classLongs * 8);
            }

            writerStamps[chunk] = frame;
            return block;
        }

        public void Resolve(int part)
        {
            Running();
            if ((uint)part >= (uint)parts)
            {
                throw new ArgumentOutOfRangeException(nameof(part), "part is 0 to " + (parts - 1));
            }

            var from = (int)((long)chunkCount * part / parts);
            var to = Math.Min(UsedChunkLimit, (int)((long)chunkCount * (part + 1) / parts));
            var area = new Scratch(scratch + (long)part * scratchBytes, tables);
            for (var chunk = from; chunk < to; chunk++)
            {
                var chunkAlive = alive[chunk];
                if (chunkAlive == 0 || !Replays(chunk))
                {
                    continue;
                }

                Native.Clear(area.Totals, (long)classLongs * 8);
                for (var w = 0; w < writers.Length; w++)
                {
                    if (stamps[(long)w * chunkCount + chunk] == frame)
                    {
                        var block = blocks[(long)w * chunkCount + chunk];
                        var i = 0;
#if NET
                        if (Vector256.IsHardwareAccelerated)
                        {
                            for (; i + 4 <= classLongs; i += 4)
                            {
                                (Vector256.Load(area.Totals + i) + Vector256.Load(block + i)).Store(area.Totals + i);
                            }
                        }
                        else if (Vector128.IsHardwareAccelerated)
                        {
                            for (; i + 2 <= classLongs; i += 2)
                            {
                                (Vector128.Load(area.Totals + i) + Vector128.Load(block + i)).Store(area.Totals + i);
                            }
                        }
#endif
                        for (; i < classLongs; i++)
                        {
                            area.Totals[i] += block[i];
                        }
                    }
                }

                var template = tables->Templates + chunkTemplates[chunk];
                var chunkLanes = ChunkLanes(chunk);
                var chunkGates = gates + (long)chunk * Rows;
                var track = logs != null && dynamicCount > 0;
                int* stageChunk = null;
                if (track)
                {
                    stageChunk = stageLanes + (long)chunk * dynamicCount * Rows;
                    SnapshotDynamic(chunkLanes, dynamicLanes, dynamicCount, stageChunk);
                }

                if (Vectorized)
                {
                    Kernels.ResolveChunk(tables, template, chunkLanes, chunkGates, chunkAlive, area);
                    if (track)
                    {
                        CommitDynamicStage(chunkLanes, dynamicLanes, dynamicCount, stageChunk, stageUniformVal + (long)chunk * dynamicCount, out stageChanged[chunk], out stageUniform[chunk]);
                    }

                    continue;
                }

                if (KernelPath == KernelPath.Vector)
                {
#if NET
                    if (Kernels.Supported128)
                    {
                        Kernels.ResolveChunk128(tables, template, chunkLanes, chunkGates, chunkAlive, area);
                        if (track)
                        {
                            CommitDynamicStage(chunkLanes, dynamicLanes, dynamicCount, stageChunk, stageUniformVal + (long)chunk * dynamicCount, out stageChanged[chunk], out stageUniform[chunk]);
                        }

                        continue;
                    }
#endif
                    Simd.AddOps(tables, template, chunkLanes, chunkGates, chunkAlive, area);
                }
                else
                {
                    Law.AddOps(tables, template, chunkLanes, chunkGates, chunkAlive, area.Totals, area.Preds);
                }

                for (var row = 0; row < Rows; row++)
                {
                    if (((chunkAlive >> row) & 1ul) != 0)
                    {
                        Law.ResolveRow(tables, chunkLanes, area.Totals, area.Wide, area.Gain, row);
                        chunkGates[row] = Law.GateOf(tables, chunkLanes, row);
                    }
                }

                if (track)
                {
                    CommitDynamicStage(chunkLanes, dynamicLanes, dynamicCount, stageChunk, stageUniformVal + (long)chunk * dynamicCount, out stageChanged[chunk], out stageUniform[chunk]);
                }
            }
        }

        public void EndFrame()
        {
            Running();
            stepping = false;
            for (var w = 0; w < writers.Length; w++)
            {
                writers[w].Unlock();
            }

            KeepFrame();
        }

        public ulong Digest()
        {
            Live();
            var hash = 0xCBF29CE484222325ul;
            var extent = UsedChunkLimit;
            for (var chunk = 0; chunk < extent; chunk++)
            {
                var chunkAlive = alive[chunk];
                if (chunkAlive == 0)
                {
                    continue;
                }

                var chunkLanes = ChunkLanes(chunk);
                for (var row = 0; row < Rows; row++)
                {
                    if (((chunkAlive >> row) & 1ul) == 0)
                    {
                        continue;
                    }

                    hash = Mix(hash, (ulong)(chunk * Rows + row));
                    hash = Mix(hash, (ulong)chunkTemplates[chunk]);
                    for (var l = 0; l < laneCount; l++)
                    {
                        hash = Mix(hash, (ulong)(uint)chunkLanes[l * Rows + row]);
                    }
                }
            }

            return hash;
        }

        static ulong Mix(ulong hash, ulong value)
        {
            hash ^= value;
            hash *= 0x100000001B3ul;
            hash ^= hash >> 29;
            return hash;
        }

        public void Dispose()
        {
            if (lanes == null)
            {
                return;
            }

            FreeFrames();
            foreach (var writer in writers)
            {
                writer.Dispose();
            }

            FreeHistory();

            for (long i = 0; i < (long)writers.Length * chunkCount; i++)
            {
                Native.Free(blocks[i]);
            }

            Native.Free(blocks);
            Native.Free(stamps);
            Native.Free(dropped);
            Native.Free(scratch);
            Native.Free(gates);
            Native.Free(alive);
            Native.Free(chunkTemplates);
            Native.Free(lanes);
            Native.Free(dynamicLanes);
            blocks = null;
            stamps = null;
            dropped = null;
            scratch = null;
            gates = null;
            alive = null;
            chunkTemplates = null;
            lanes = null;
        }
    }

    public enum KernelChoice
    {
        Best = 0,
        Scalar = 1,
        Vector = 2,
    }

    public enum KernelPath
    {
        Scalar = 0,
        Vector = 1,
        Vector256 = 2,
    }

    internal unsafe readonly struct Scratch
    {
        public readonly long* Totals;
        public readonly long* Wide;
        public readonly long* Gain;
        public readonly long* Masks;
        public readonly ulong* Admit;
        public readonly ulong* OpFlags;
        public readonly long* Work0;
        public readonly long* Work1;
        public readonly bool* Preds;

        public Scratch(byte* at, PackTables* pack)
        {
            Totals = (long*)at;
            Wide = Totals + pack->ClassCount * Law.Rows;
            Gain = Wide + pack->LaneCount * Law.Rows;
            Masks = Gain + PackLimits.Channels * Law.Rows;
            Admit = (ulong*)(Masks + MaxPreds(pack) * Law.Rows);
            OpFlags = Admit + Law.Rows;
            Work0 = (long*)(OpFlags + Law.Rows);
            Work1 = Work0 + Law.Rows;
            Preds = (bool*)(Work1 + Law.Rows);
        }

        static int MaxPreds(PackTables* pack)
        {
            var max = 0;
            for (var t = 0; t < pack->TemplateCount; t++)
            {
                max = Math.Max(max, pack->Templates[t].PredCount);
            }

            return max;
        }

        public static int BytesFor(PackTables* pack) =>
            ((pack->ClassCount + pack->LaneCount + PackLimits.Channels + MaxPreds(pack) + 4) * Law.Rows * 8 + MaxPreds(pack) + 63) & ~63;
    }
}
