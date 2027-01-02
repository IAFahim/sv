using System;
using System.Runtime.CompilerServices;
#if NET
using System.Numerics;
using System.Runtime.Intrinsics;
#endif

namespace Sv.Columns
{
    public enum ColumnActionKind
    {
        Spawn = 0,
        Despawn = 1,
        Set = 2,
        Send = 3,
        SendFrom = 4,
    }

    public readonly struct ColumnAction
    {
        ColumnAction(ColumnActionKind kind, int slot, int template, int lane, int value, int source, int channel, long amount, int hits, bool applied)
        {
            Kind = kind;
            Slot = slot;
            Template = template;
            Lane = lane;
            Value = value;
            Source = source;
            Channel = channel;
            Amount = amount;
            Hits = hits;
            Applied = applied;
        }

        public ColumnActionKind Kind { get; }

        public int Slot { get; }

        public int Template { get; }

        public int Lane { get; }

        public int Value { get; }

        public int Source { get; }

        public int Channel { get; }

        public long Amount { get; }

        public int Hits { get; }

        public bool Applied { get; }

        public static ColumnAction Spawn(int template) => new ColumnAction(ColumnActionKind.Spawn, -1, template, 0, 0, -1, 0, 0, 0, false);

        public static ColumnAction Despawn(int slot) => new ColumnAction(ColumnActionKind.Despawn, slot, -1, 0, 0, -1, 0, 0, 0, false);

        public static ColumnAction Set(int slot, int lane, int value) => new ColumnAction(ColumnActionKind.Set, slot, -1, lane, value, -1, 0, 0, 0, false);

        public static ColumnAction Send(int target, int channel, long amount, int hits = 1) => new ColumnAction(ColumnActionKind.Send, target, -1, 0, 0, -1, channel, amount, hits, false);

        public static ColumnAction SendFrom(int source, int target, int channel, long amount, int hits = 1) => new ColumnAction(ColumnActionKind.SendFrom, target, -1, 0, 0, source, channel, amount, hits, false);

        internal static ColumnAction Spawned(int template, int slot) => new ColumnAction(ColumnActionKind.Spawn, slot, template, 0, 0, -1, 0, 0, 0, true);

        internal ColumnAction Done(int slot, bool applied) => new ColumnAction(Kind, slot, Template, Lane, Value, Source, Channel, Amount, Hits, applied);
    }

    public readonly struct FrameInputs
    {
        readonly ColumnWorld world;

        internal FrameInputs(ColumnWorld world, int frame)
        {
            this.world = world;
            Frame = frame;
        }

        public int Frame { get; }

        public int ActionCount => world.ReadLog(Frame).ActionCount;

        public ColumnAction Action(int index) => world.ReadAction(Frame, index);

        public void AddAction(ColumnAction action) => world.InsertAction(Frame, ActionCount, action);

        public void InsertAction(int index, ColumnAction action) => world.InsertAction(Frame, index, action);

        public void ReplaceAction(int index, ColumnAction action) => world.ReplaceAction(Frame, index, action);

        public void RemoveAction(int index) => world.RemoveAction(Frame, index);

        public int RecordCount => world.ReadLog(Frame).RecordCount;

        public ulong Record(int index) => world.ReadRecord(Frame, index);

        public void AddRecord(ulong record) => world.InsertRecord(Frame, record);

        public void ReplaceRecord(int index, ulong record) => world.ReplaceRecord(Frame, index, record);

        public void RemoveRecord(int index) => world.RemoveRecord(Frame, index);
    }

    internal unsafe struct FrameLog
    {
        public ulong* Records;
        public int RecordCount;
        public int RecordCapacity;
        public long Refused;
        public ColumnAction* Actions;
        public int ActionCount;
        public int ActionCapacity;
    }

    internal struct UndoHeader
    {
        public int Chunk;
        public int Lane;
        public int PageOrValue;
        public int Uniform;
    }

    internal unsafe struct Checkpoint
    {
        public UndoHeader* Undo;
        public int UndoCount;
        public int UndoCapacity;
        public int* UndoPages;
        public int UndoPageCount;
        public int UndoPageCapacity;
        public int StoredChunks;
        public int UsedChunks;
        public ulong* Alive;
        public int* Templates;
        public int* Open;
        public int OpenCapacity;
        public int NextChunk;
        public int Count;
    }

    public sealed unsafe partial class ColumnWorld
    {
        public const int HistoryLimit = 1 << 12;
        int historyFrames;
        int ring;
        FrameLog* logs;
        Checkpoint* checkpoints;
        long* checkpointDropped;
        int* writerOffsets;
        int editedFrom = int.MaxValue;
        int oldestKept;
        int resimulateTo;
        bool resimulating;
        bool applying;
        ulong* editedChunks;
        ulong* replayChunks;
        ulong* replayMask;
        bool structureEdited;
        ulong* pendingMask;
        int* pendingChunks;
        int pendingChunkCount;
        UndoHeader* pendingUndo;
        int pendingUndoCount;
        int pendingUndoCapacity;
        int* pendingPages;
        int pendingPageCount;
        int pendingPageCapacity;
        UndoHeader* mergeUndo;
        int mergeUndoCapacity;
        int* mergePages;
        int mergePageCapacity;
        int* stageLanes;
        ulong* stageChanged;
        ulong* stageUniform;
        int* stageUniformVal;
        int stageChunks;
        ulong* dirtyGates;

        public int History => historyFrames;

        public int OldestFrame => Math.Max(oldestKept, frame - historyFrames);

        public bool Resimulating => resimulating;

        void OpenHistory(int history)
        {
            if (history == 0)
            {
                return;
            }

            historyFrames = history;
            ring = history + 1;
            logs = Native.Zeroed<FrameLog>(ring);
            checkpoints = Native.Zeroed<Checkpoint>(ring);
            checkpointDropped = Native.Zeroed<long>((long)ring * writers.Length);
            writerOffsets = Native.Zeroed<int>(writers.Length);
            editedChunks = Native.Zeroed<ulong>(MaskWords);
            replayChunks = Native.Zeroed<ulong>(MaskWords);
            dirtyGates = Native.Zeroed<ulong>(MaskWords);
            pendingMask = Native.Zeroed<ulong>(chunkCount);
            pendingChunks = Native.Zeroed<int>(chunkCount);
            for (var s = 0; s < ring; s++)
            {
                var ck = checkpoints + s;
                ck->OpenCapacity = tables->TemplateCount;
                ck->Open = Native.Zeroed<int>(ck->OpenCapacity);
            }
        }

        int MaskWords => (chunkCount + 63) >> 6;

        FrameLog* LogOf(int at) => logs + at % ring;

        bool Replays(int chunk) => replayMask == null || ((replayMask[chunk >> 6] >> (chunk & 63)) & 1ul) != 0;

        static void MarkSlot(ulong* mask, int slot, int capacity)
        {
            if ((uint)slot < (uint)capacity)
            {
                var chunk = slot >> 6;
                mask[chunk >> 6] |= 1ul << (chunk & 63);
            }
        }

        void MarkEdited(ColumnAction action)
        {
            if (action.Kind == ColumnActionKind.Spawn || action.Kind == ColumnActionKind.Despawn)
            {
                structureEdited = true;
            }

            MarkSlot(editedChunks, action.Slot, Capacity);
            if (action.Kind == ColumnActionKind.SendFrom)
            {
                MarkSlot(editedChunks, action.Source, Capacity);
            }
        }

        void MarkEdited(ulong record) => MarkSlot(editedChunks, (int)(record >> Record.TargetShift), Capacity);

        void ForgetEdits()
        {
            editedFrom = int.MaxValue;
            structureEdited = false;
            Native.Clear(editedChunks, (long)MaskWords * 8);
        }

        ulong* ReplayMaskFrom(int from)
        {
            if (structureEdited)
            {
                return null;
            }

            var words = MaskWords;
            Buffer.MemoryCopy(editedChunks, replayChunks, (long)words * 8, (long)words * 8);
            for (var at = from; at <= frame; at++)
            {
                var log = LogOf(at);
                for (var i = 0; i < log->ActionCount; i++)
                {
                    var action = log->Actions[i];
                    MarkSlot(replayChunks, action.Slot, Capacity);
                    if (action.Kind == ColumnActionKind.SendFrom)
                    {
                        MarkSlot(replayChunks, action.Source, Capacity);
                    }
                }
            }

            return replayChunks;
        }

        Checkpoint* CheckpointOf(int at) => checkpoints + at % ring;

        long* DroppedOf(Checkpoint* checkpoint) => checkpointDropped + (checkpoint - checkpoints) * writers.Length;

        void BeforeEdit()
        {
            if (resimulating && !applying)
            {
                throw new InvalidOperationException("the world is resimulating: step it until Resimulating is false before spawn, despawn or set");
            }
        }

        void Note(ColumnAction action)
        {
            if (logs == null || applying)
            {
                return;
            }

            var log = LogOf(frame);
            if (log->ActionCount == log->ActionCapacity)
            {
                GrowActions(log);
            }

            log->Actions[log->ActionCount++] = action;
        }

        static void GrowActions(FrameLog* log)
        {
            var capacity = Math.Max(16, log->ActionCapacity * 2);
            var grown = Native.Zeroed<ColumnAction>(capacity);
            Buffer.MemoryCopy(log->Actions, grown, (long)capacity * sizeof(ColumnAction), (long)log->ActionCount * sizeof(ColumnAction));
            Native.Free(log->Actions);
            log->Actions = grown;
            log->ActionCapacity = capacity;
        }

        static void EnsureRecords(FrameLog* log, int count)
        {
            if (count <= log->RecordCapacity)
            {
                return;
            }

            var capacity = Math.Max(Native.Alignment / sizeof(ulong), log->RecordCapacity);
            while (capacity < count)
            {
                capacity = capacity > int.MaxValue / 2 ? int.MaxValue : capacity * 2;
            }

            var grown = Native.Zeroed<ulong>(capacity);
            Buffer.MemoryCopy(log->Records, grown, (long)capacity * 8, (long)log->RecordCount * 8);
            Native.Free(log->Records);
            log->Records = grown;
            log->RecordCapacity = capacity;
        }

        void LoadLoggedInputs()
        {
            if (!resimulating)
            {
                return;
            }

            var log = LogOf(frame);
            for (var w = 0; w < writers.Length; w++)
            {
                writers[w].Replay(w == 0 ? log->Refused : 0);
            }

            ApplyLoggedActions(log);
        }

        void ApplyLoggedActions(FrameLog* log)
        {
            applying = true;
            try
            {
                for (var i = 0; i < log->ActionCount; i++)
                {
                    log->Actions[i] = Apply(log->Actions[i]);
                }
            }
            finally
            {
                applying = false;
            }
        }

        ColumnAction Apply(ColumnAction action)
        {
            switch (action.Kind)
            {
                case ColumnActionKind.Spawn:
                    if ((uint)action.Template >= (uint)tables->TemplateCount)
                    {
                        return action.Done(-1, false);
                    }

                    var spawned = TrySpawnCore(action.Template, out var slot);
                    return action.Done(slot, spawned);
                case ColumnActionKind.Despawn:
                    if (!IsAlive(action.Slot))
                    {
                        return action.Done(action.Slot, false);
                    }

                    Despawn(action.Slot);
                    return action.Done(action.Slot, true);
                case ColumnActionKind.Set:
                    if (!CanSetLane(action.Slot, action.Lane))
                    {
                        return action.Done(action.Slot, false);
                    }

                    Set(action.Slot, action.Lane, action.Value);
                    return action.Done(action.Slot, true);
                case ColumnActionKind.Send:
                case ColumnActionKind.SendFrom:
                    var writer = writers[0];
                    var before = writer.Count;
                    if (action.Kind == ColumnActionKind.Send)
                    {
                        writer.Send(action.Slot, action.Channel, action.Amount, action.Hits);
                    }
                    else
                    {
                        writer.SendFrom(action.Source, action.Slot, action.Channel, action.Amount, action.Hits);
                    }

                    return action.Done(action.Slot, writer.Count != before);
                default:
                    return action.Done(action.Slot, false);
            }
        }

        void OpenRecordLog(int total)
        {
            if (logs == null || resimulating)
            {
                return;
            }

            var log = LogOf(frame);
            EnsureRecords(log, total);
            log->RecordCount = total;
            log->Refused = 0;
            var at = 0;
            for (var w = 0; w < writers.Length; w++)
            {
                writerOffsets[w] = at;
                at += writers[w].Count;
                log->Refused += writers[w].PendingRefusals;
            }
        }

        ulong* LoggedRecords(int writer, out int count)
        {
            var log = LogOf(frame - 1);
            var from = (int)((long)log->RecordCount * writer / writers.Length);
            count = (int)((long)log->RecordCount * (writer + 1) / writers.Length) - from;
            return log->Records + from;
        }

        void LogRecords(int writer, ulong* records, int count)
        {
            if (logs == null || resimulating)
            {
                return;
            }

            var log = LogOf(frame - 1);
            Buffer.MemoryCopy(records, log->Records + writerOffsets[writer], (long)count * 8, (long)count * 8);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool IsUniformLane(int* lane, out int value)
        {
            var first = lane[0];
#if NET
            if (Vector128.IsHardwareAccelerated)
            {
                var diff = Vector128<int>.Zero;
                var target = Vector128.Create(first);
                for (var row = 0; row < Rows; row += 16)
                {
                    diff |= Vector128.Load(lane + row) ^ target;
                    diff |= Vector128.Load(lane + row + 4) ^ target;
                    diff |= Vector128.Load(lane + row + 8) ^ target;
                    diff |= Vector128.Load(lane + row + 12) ^ target;
                }

                var wide = diff.AsUInt64();
                value = first;
                return (wide.GetElement(0) | wide.GetElement(1)) == 0ul;
            }
#endif
            for (var row = 1; row < Rows; row++)
            {
                if (lane[row] != first)
                {
                    value = 0;
                    return false;
                }
            }

            value = first;
            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static bool LanesEqual(int* a, int* b)
        {
#if NET
            if (Vector128.IsHardwareAccelerated)
            {
                var diff = Vector128<int>.Zero;
                for (var row = 0; row < Rows; row += 16)
                {
                    diff |= Vector128.Load(a + row) ^ Vector128.Load(b + row);
                    diff |= Vector128.Load(a + row + 4) ^ Vector128.Load(b + row + 4);
                    diff |= Vector128.Load(a + row + 8) ^ Vector128.Load(b + row + 8);
                    diff |= Vector128.Load(a + row + 12) ^ Vector128.Load(b + row + 12);
                }

                var wide = diff.AsUInt64();
                return (wide.GetElement(0) | wide.GetElement(1)) == 0ul;
            }
#endif
            for (var row = 0; row < Rows; row++)
            {
                if (a[row] != b[row])
                {
                    return false;
                }
            }

            return true;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void FillLane(int* dst, int value)
        {
#if NET
            if (Vector128.IsHardwareAccelerated)
            {
                var fill = Vector128.Create(value);
                for (var row = 0; row < Rows; row += 16)
                {
                    fill.Store(dst + row);
                    fill.Store(dst + row + 4);
                    fill.Store(dst + row + 8);
                    fill.Store(dst + row + 12);
                }

                return;
            }
#endif
            for (var row = 0; row < Rows; row++)
            {
                dst[row] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CopyLane(int* src, int* dst)
        {
            Buffer.MemoryCopy(src, dst, (long)Rows * sizeof(int), (long)Rows * sizeof(int));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void SnapshotDynamic(int* chunkLanes, int* dynamicLanes, int dynamicCount, int* stageChunk)
        {
            for (var d = 0; d < dynamicCount; d++)
            {
                CopyLane(chunkLanes + (long)dynamicLanes[d] * Rows, stageChunk + (long)d * Rows);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static void CommitDynamicStage(int* chunkLanes, int* dynamicLanes, int dynamicCount, int* stageChunk, int* stageUniChunk, out ulong changed, out ulong uniform)
        {
            var ch = 0ul;
            var uni = 0ul;
            for (var d = 0; d < dynamicCount; d++)
            {
                var pre = stageChunk + (long)d * Rows;
                var post = chunkLanes + (long)dynamicLanes[d] * Rows;
                if (LanesEqual(pre, post))
                {
                    continue;
                }

                ch |= 1ul << d;
                if (IsUniformLane(pre, out var val))
                {
                    uni |= 1ul << d;
                    stageUniChunk[d] = val;
                }
            }

            changed = ch;
            uniform = uni;
        }

        static void EnsureUndoSpace(ref UndoHeader* undo, ref int capacity, int needed)
        {
            if (needed <= capacity)
            {
                return;
            }

            var grown = Math.Max(needed, Math.Max(64, capacity * 2));
            var next = Native.Zeroed<UndoHeader>(grown);
            if (capacity != 0)
            {
                Buffer.MemoryCopy(undo, next, (long)grown * sizeof(UndoHeader), (long)capacity * sizeof(UndoHeader));
                Native.Free(undo);
            }

            undo = next;
            capacity = grown;
        }

        static void EnsurePageSpace(ref int* pages, ref int capacity, int neededPages)
        {
            if (neededPages <= capacity)
            {
                return;
            }

            var grown = Math.Max(neededPages, Math.Max(64, capacity * 2));
            var next = Native.Zeroed<int>((long)grown * Rows);
            if (capacity != 0)
            {
                Buffer.MemoryCopy(pages, next, (long)grown * Rows * sizeof(int), (long)capacity * Rows * sizeof(int));
                Native.Free(pages);
            }

            pages = next;
            capacity = grown;
        }

        static void AppendUndoLane(ref UndoHeader* undo, ref int undoCount, ref int undoCap, ref int* pages, ref int pageCount, ref int pageCap, int chunk, int lane, int* laneData)
        {
            EnsureUndoSpace(ref undo, ref undoCap, undoCount + 1);
            if (IsUniformLane(laneData, out var val))
            {
                undo[undoCount++] = new UndoHeader { Chunk = chunk, Lane = lane, PageOrValue = val, Uniform = 1 };
                return;
            }

            var pageIdx = pageCount;
            EnsurePageSpace(ref pages, ref pageCap, pageIdx + 1);
            CopyLane(laneData, pages + (long)pageIdx * Rows);
            pageCount = pageIdx + 1;
            undo[undoCount++] = new UndoHeader { Chunk = chunk, Lane = lane, PageOrValue = pageIdx, Uniform = 0 };
        }

        void RecordPendingLane(int chunk, int lane)
        {
            if (logs == null)
            {
                return;
            }

            var bit = 1ul << lane;
            var mask = pendingMask[chunk];
            if ((mask & bit) != 0)
            {
                return;
            }

            if (mask == 0)
            {
                pendingChunks[pendingChunkCount++] = chunk;
            }

            pendingMask[chunk] = mask | bit;
            AppendUndoLane(ref pendingUndo, ref pendingUndoCount, ref pendingUndoCapacity, ref pendingPages, ref pendingPageCount, ref pendingPageCapacity, chunk, lane, ChunkLanes(chunk) + (long)lane * Rows);
        }

        void RecordPendingChunk(int chunk)
        {
            if (logs == null)
            {
                return;
            }

            var mask = pendingMask[chunk];
            if (laneCount == 64 ? mask == ulong.MaxValue : mask == (1ul << laneCount) - 1ul)
            {
                return;
            }

            if (mask == 0)
            {
                pendingChunks[pendingChunkCount++] = chunk;
            }

            var chunkLanes = ChunkLanes(chunk);
            for (var l = 0; l < laneCount; l++)
            {
                var bit = 1ul << l;
                if ((mask & bit) != 0)
                {
                    continue;
                }

                mask |= bit;
                AppendUndoLane(ref pendingUndo, ref pendingUndoCount, ref pendingUndoCapacity, ref pendingPages, ref pendingPageCount, ref pendingPageCapacity, chunk, l, chunkLanes + (long)l * Rows);
            }

            pendingMask[chunk] = mask;
        }

        void PrepareCheckpoint(int at)
        {
            if (logs == null)
            {
                return;
            }

            var ck = CheckpointOf(at);
            var needed = UsedChunkLimit;
            if (needed > stageChunks)
            {
                var grownStage = Math.Min(chunkCount, Math.Max(needed, stageChunks * 2));
                Native.Free(stageLanes);
                Native.Free(stageChanged);
                Native.Free(stageUniform);
                Native.Free(stageUniformVal);
                stageLanes = dynamicCount > 0 ? Native.Zeroed<int>((long)grownStage * dynamicCount * Rows) : null;
                stageChanged = Native.Zeroed<ulong>(grownStage);
                stageUniform = Native.Zeroed<ulong>(grownStage);
                stageUniformVal = dynamicCount > 0 ? Native.Zeroed<int>((long)grownStage * dynamicCount) : null;
                stageChunks = grownStage;
            }

            if (needed > 0)
            {
                Native.Clear(stageChanged, (long)needed * sizeof(ulong));
            }

            if (needed <= ck->StoredChunks)
            {
                return;
            }

            var grown = Math.Min(chunkCount, Math.Max(needed, ck->StoredChunks * 2));
            var next = (byte*)Native.Zeroed((long)grown * (sizeof(ulong) + sizeof(int)));
            if (ck->StoredChunks != 0)
            {
                Buffer.MemoryCopy(ck->Alive, next, (long)grown * sizeof(ulong), (long)ck->StoredChunks * sizeof(ulong));
                Buffer.MemoryCopy(ck->Templates, next + (long)grown * sizeof(ulong), (long)grown * sizeof(int), (long)ck->StoredChunks * sizeof(int));
                Native.Free(ck->Alive);
            }

            ck->Alive = (ulong*)next;
            ck->Templates = (int*)(next + (long)grown * sizeof(ulong));
            ck->StoredChunks = grown;
        }

        static void AppendEntry(ref UndoHeader* undo, ref int undoCount, ref int undoCap, ref int* pages, ref int pageCount, ref int pageCap, UndoHeader entry, int* srcPages)
        {
            EnsureUndoSpace(ref undo, ref undoCap, undoCount + 1);
            if (entry.Uniform != 0)
            {
                undo[undoCount++] = entry;
                return;
            }

            var pageIdx = pageCount;
            EnsurePageSpace(ref pages, ref pageCap, pageIdx + 1);
            CopyLane(srcPages + (long)entry.PageOrValue * Rows, pages + (long)pageIdx * Rows);
            pageCount = pageIdx + 1;
            undo[undoCount++] = new UndoHeader { Chunk = entry.Chunk, Lane = entry.Lane, PageOrValue = pageIdx, Uniform = 0 };
        }

        void KeepFrame()
        {
            if (logs == null)
            {
                return;
            }

            var ck = CheckpointOf(frame);
            var used = UsedChunkLimit;
            ck->UsedChunks = used;
            if (used != 0)
            {
                Buffer.MemoryCopy(alive, ck->Alive, (long)used * 8, (long)used * 8);
                Buffer.MemoryCopy(chunkTemplates, ck->Templates, (long)used * 4, (long)used * 4);
            }

            if (resimulating && replayMask != null)
            {
                var mCount = 0;
                var mPages = 0;
                for (var i = 0; i < ck->UndoCount; i++)
                {
                    var entry = ck->Undo[i];
                    if (!Replays(entry.Chunk))
                    {
                        AppendEntry(ref mergeUndo, ref mCount, ref mergeUndoCapacity, ref mergePages, ref mPages, ref mergePageCapacity, entry, ck->UndoPages);
                    }
                }

                for (var i = 0; i < pendingUndoCount; i++)
                {
                    var entry = pendingUndo[i];
                    if (Replays(entry.Chunk))
                    {
                        AppendEntry(ref mergeUndo, ref mCount, ref mergeUndoCapacity, ref mergePages, ref mPages, ref mergePageCapacity, entry, pendingPages);
                    }
                }

                for (var c = 0; c < used; c++)
                {
                    var ch = stageChanged[c];
                    if (ch == 0 || !Replays(c))
                    {
                        continue;
                    }

                    var pMask = pendingMask[c];
                    var uni = stageUniform[c];
                    var stageBase = stageLanes + (long)c * dynamicCount * Rows;
                    var uniBase = stageUniformVal + (long)c * dynamicCount;
                    while (ch != 0)
                    {
                        var d = TrailingZeros(ch);
                        ch &= ch - 1ul;
                        var lane = dynamicLanes[d];
                        if ((pMask & (1ul << lane)) != 0)
                        {
                            continue;
                        }

                        EnsureUndoSpace(ref mergeUndo, ref mergeUndoCapacity, mCount + 1);
                        if (((uni >> d) & 1ul) != 0)
                        {
                            mergeUndo[mCount++] = new UndoHeader { Chunk = c, Lane = lane, PageOrValue = uniBase[d], Uniform = 1 };
                        }
                        else
                        {
                            var pageIdx = mPages;
                            EnsurePageSpace(ref mergePages, ref mergePageCapacity, pageIdx + 1);
                            CopyLane(stageBase + (long)d * Rows, mergePages + (long)pageIdx * Rows);
                            mPages = pageIdx + 1;
                            mergeUndo[mCount++] = new UndoHeader { Chunk = c, Lane = lane, PageOrValue = pageIdx, Uniform = 0 };
                        }
                    }
                }

                var tmpUndo = ck->Undo;
                var tmpUndoCap = ck->UndoCapacity;
                var tmpPages = ck->UndoPages;
                var tmpPageCap = ck->UndoPageCapacity;
                ck->Undo = mergeUndo;
                ck->UndoCount = mCount;
                ck->UndoCapacity = mergeUndoCapacity;
                ck->UndoPages = mergePages;
                ck->UndoPageCount = mPages;
                ck->UndoPageCapacity = mergePageCapacity;
                mergeUndo = tmpUndo;
                mergeUndoCapacity = tmpUndoCap;
                mergePages = tmpPages;
                mergePageCapacity = tmpPageCap;
                ClearReplayedPending();
            }
            else
            {
                ck->UndoCount = 0;
                ck->UndoPageCount = 0;
                for (var i = 0; i < pendingUndoCount; i++)
                {
                    AppendEntry(ref ck->Undo, ref ck->UndoCount, ref ck->UndoCapacity, ref ck->UndoPages, ref ck->UndoPageCount, ref ck->UndoPageCapacity, pendingUndo[i], pendingPages);
                }

                for (var c = 0; c < used; c++)
                {
                    var ch = stageChanged[c];
                    if (ch == 0)
                    {
                        continue;
                    }

                    var pMask = pendingMask[c];
                    var uni = stageUniform[c];
                    var stageBase = stageLanes + (long)c * dynamicCount * Rows;
                    var uniBase = stageUniformVal + (long)c * dynamicCount;
                    while (ch != 0)
                    {
                        var d = TrailingZeros(ch);
                        ch &= ch - 1ul;
                        var lane = dynamicLanes[d];
                        if ((pMask & (1ul << lane)) != 0)
                        {
                            continue;
                        }

                        EnsureUndoSpace(ref ck->Undo, ref ck->UndoCapacity, ck->UndoCount + 1);
                        if (((uni >> d) & 1ul) != 0)
                        {
                            ck->Undo[ck->UndoCount++] = new UndoHeader { Chunk = c, Lane = lane, PageOrValue = uniBase[d], Uniform = 1 };
                        }
                        else
                        {
                            var pageIdx = ck->UndoPageCount;
                            EnsurePageSpace(ref ck->UndoPages, ref ck->UndoPageCapacity, pageIdx + 1);
                            CopyLane(stageBase + (long)d * Rows, ck->UndoPages + (long)pageIdx * Rows);
                            ck->UndoPageCount = pageIdx + 1;
                            ck->Undo[ck->UndoCount++] = new UndoHeader { Chunk = c, Lane = lane, PageOrValue = pageIdx, Uniform = 0 };
                        }
                    }
                }

                ClearAllPending();
            }

            KeepOpenChunks(ck);
            var counters = DroppedOf(ck);
            for (var w = 0; w < writers.Length; w++)
            {
                counters[w] = dropped[w * 8];
            }

            ck->NextChunk = nextChunk;
            ck->Count = Count;
            if (!resimulating)
            {
                LogOf(frame)->RecordCount = 0;
                LogOf(frame)->ActionCount = 0;
                return;
            }

            if (frame == resimulateTo)
            {
                resimulating = false;
                replayMask = null;
                ApplyLoggedActions(LogOf(frame));
            }
        }

        void ClearAllPending()
        {
            for (var i = 0; i < pendingChunkCount; i++)
            {
                pendingMask[pendingChunks[i]] = 0;
            }

            pendingChunkCount = 0;
            pendingUndoCount = 0;
            pendingPageCount = 0;
        }

        void ClearReplayedPending()
        {
            if (pendingUndoCount == 0)
            {
                return;
            }

            var keptChunks = 0;
            for (var i = 0; i < pendingChunkCount; i++)
            {
                var c = pendingChunks[i];
                if (Replays(c))
                {
                    pendingMask[c] = 0;
                }
                else
                {
                    pendingChunks[keptChunks++] = c;
                }
            }

            pendingChunkCount = keptChunks;
            var keptUndo = 0;
            var keptPages = 0;
            for (var i = 0; i < pendingUndoCount; i++)
            {
                var entry = pendingUndo[i];
                if (Replays(entry.Chunk))
                {
                    continue;
                }

                if (entry.Uniform == 0)
                {
                    if (entry.PageOrValue != keptPages)
                    {
                        CopyLane(pendingPages + (long)entry.PageOrValue * Rows, pendingPages + (long)keptPages * Rows);
                    }

                    entry.PageOrValue = keptPages++;
                }

                pendingUndo[keptUndo++] = entry;
            }

            pendingUndoCount = keptUndo;
            pendingPageCount = keptPages;
        }

        void KeepOpenChunks(Checkpoint* ck)
        {
            var need = openChunks.Length;
            for (var t = 0; t < openChunks.Length; t++)
            {
                need += openChunks[t].Count;
            }

            if (need > ck->OpenCapacity)
            {
                Native.Free(ck->Open);
                ck->OpenCapacity = Math.Max(need, ck->OpenCapacity * 2);
                ck->Open = Native.Zeroed<int>(ck->OpenCapacity);
            }

            var at = openChunks.Length;
            for (var t = 0; t < openChunks.Length; t++)
            {
                var open = openChunks[t];
                ck->Open[t] = open.Count;
                for (var i = 0; i < open.Count; i++)
                {
                    ck->Open[at++] = open[i];
                }
            }
        }

        void ApplyUndoArray(UndoHeader* undo, int count, int* pages)
        {
            for (var i = 0; i < count; i++)
            {
                var entry = undo[i];
                var c = entry.Chunk;
                if (!Replays(c))
                {
                    continue;
                }

                dirtyGates[c >> 6] |= 1ul << (c & 63);
                var dst = ChunkLanes(c) + (long)entry.Lane * Rows;
                if (entry.Uniform != 0)
                {
                    FillLane(dst, entry.PageOrValue);
                }
                else
                {
                    CopyLane(pages + (long)entry.PageOrValue * Rows, dst);
                }
            }
        }

        void Restore(int at)
        {
            var ck = CheckpointOf(at);
            var bytes = (long)chunkInts * 4;
            var gateBytes = (long)Rows * sizeof(SlotGate);
            Native.Clear(dirtyGates, (long)MaskWords * 8);

            if (pendingUndoCount != 0)
            {
                ApplyUndoArray(pendingUndo, pendingUndoCount, pendingPages);
                if (replayMask == null)
                {
                    ClearAllPending();
                }
                else
                {
                    ClearReplayedPending();
                }
            }

            for (var f = frame; f > at; f--)
            {
                var stepCk = CheckpointOf(f);
                if (stepCk->UndoCount != 0)
                {
                    ApplyUndoArray(stepCk->Undo, stepCk->UndoCount, stepCk->UndoPages);
                }
            }

            var extent = Math.Max(UsedChunkLimit, ck->UsedChunks);
            for (var c = 0; c < extent; c++)
            {
                if (!Replays(c))
                {
                    continue;
                }

                var then = c < ck->UsedChunks ? ck->Alive[c] : 0ul;
                if (then != alive[c])
                {
                    dirtyGates[c >> 6] |= 1ul << (c & 63);
                }
            }

            var used = ck->UsedChunks;
            if (used != 0)
            {
                Buffer.MemoryCopy(ck->Alive, alive, (long)used * 8, (long)used * 8);
                Buffer.MemoryCopy(ck->Templates, chunkTemplates, (long)used * 4, (long)used * 4);
            }

            for (var c = used; c < extent; c++)
            {
                alive[c] = 0;
                chunkTemplates[c] = -1;
            }

            for (var w = 0; w < MaskWords; w++)
            {
                var dirty = dirtyGates[w];
                if (dirty == 0)
                {
                    continue;
                }

                var baseChunk = w << 6;
                while (dirty != 0)
                {
                    var bit = TrailingZeros(dirty);
                    dirty &= dirty - 1ul;
                    var c = baseChunk + bit;
                    if (c >= extent || !Replays(c))
                    {
                        continue;
                    }

                    var chunkAlive = alive[c];
                    var chunkGates = gates + (long)c * Rows;
                    if (chunkAlive == 0)
                    {
                        Native.Clear(ChunkLanes(c), bytes);
                        Native.Clear(chunkGates, gateBytes);
                    }
                    else
                    {
                        Native.Clear(chunkGates, gateBytes);
                        var chunkLanes = ChunkLanes(c);
                        var rem = chunkAlive;
                        while (rem != 0)
                        {
                            var row = TrailingZeros(rem);
                            rem &= rem - 1ul;
                            chunkGates[row] = Law.GateOf(tables, chunkLanes, row);
                        }
                    }
                }
            }

            Array.Clear(listed, 0, extent);
            var from = openChunks.Length;
            for (var t = 0; t < openChunks.Length; t++)
            {
                var open = openChunks[t];
                open.Clear();
                for (var i = 0; i < ck->Open[t]; i++)
                {
                    var chunk = ck->Open[from++];
                    open.Add(chunk);
                    listed[chunk] = true;
                }
            }

            var counters = DroppedOf(ck);
            for (var w = 0; w < writers.Length; w++)
            {
                dropped[w * 8] = counters[w];
                writers[w].Clear();
                writers[w].TakeRefused();
            }

            ForgetCuts();
            Native.Clear(stamps, (long)writers.Length * chunkCount * 4);
            nextChunk = ck->NextChunk;
            Count = ck->Count;
            frame = at;
        }

        void CheckHistory()
        {
            Live();
            if (logs == null)
            {
                throw new InvalidOperationException("this world keeps no history: open it with history > 0");
            }

            if (resimulating)
            {
                throw new InvalidOperationException("the world is resimulating: step it until Resimulating is false");
            }
        }

        void CheckWindow(int at, int end)
        {
            if (at < OldestFrame || at > end)
            {
                throw new ArgumentOutOfRangeException(nameof(at), "frame " + at + " is outside the history window " + OldestFrame + " to " + end);
            }
        }

        public void Rewind(int frame)
        {
            Editable();
            CheckHistory();
            CheckWindow(frame, this.frame);
            Restore(frame);
            LogOf(frame)->RecordCount = 0;
            LogOf(frame)->ActionCount = 0;
            LogOf(frame)->Refused = 0;
            if (editedFrom >= frame)
            {
                ForgetEdits();
            }
        }

        public FrameInputs Inputs(int frame)
        {
            CheckHistory();
            CheckWindow(frame, this.frame - 1);
            return new FrameInputs(this, frame);
        }

        public void BeginResimulate()
        {
            Editable();
            CheckHistory();
            for (var w = 0; w < writers.Length; w++)
            {
                if (writers[w].Count > 0 || writers[w].PendingRefusals != 0)
                {
                    throw new InvalidOperationException("records are waiting for this frame: resimulate before sending them");
                }
            }

            if (editedFrom == int.MaxValue)
            {
                return;
            }

            if (editedFrom < OldestFrame)
            {
                throw new InvalidOperationException("frame " + editedFrom + " was edited but has left the history window (oldest is " + OldestFrame + "): call DiscardLostEdits() to give up that edit and keep the edits still in the window");
            }

            var from = editedFrom;
            replayMask = ReplayMaskFrom(from);
            ForgetEdits();
            resimulateTo = frame;
            Restore(from);
            resimulating = true;
        }

        public int EditedFrame => editedFrom == int.MaxValue ? -1 : editedFrom;

        public int DiscardLostEdits()
        {
            Editable();
            CheckHistory();
            if (editedFrom == int.MaxValue || editedFrom >= OldestFrame)
            {
                return -1;
            }

            var lost = editedFrom;
            if (OldestFrame >= frame)
            {
                ForgetEdits();
                return lost;
            }

            editedFrom = OldestFrame;
            return lost;
        }

        public void Resimulate()
        {
            BeginResimulate();
            while (resimulating)
            {
                Step();
            }
        }

        internal FrameLog ReadLog(int at)
        {
            CheckHistory();
            CheckWindow(at, frame - 1);
            return *LogOf(at);
        }

        FrameLog* EditLog(int at)
        {
            Editable();
            CheckHistory();
            CheckWindow(at, frame - 1);
            return LogOf(at);
        }

        void Edited(int at) => editedFrom = Math.Min(editedFrom, at);

        internal ColumnAction ReadAction(int at, int index)
        {
            var log = ReadLog(at);
            CheckIndex(index, log.ActionCount);
            return log.Actions[index];
        }

        internal void InsertAction(int at, int index, ColumnAction action)
        {
            var log = EditLog(at);
            CheckIndex(index, log->ActionCount + 1);
            if (log->ActionCount == log->ActionCapacity)
            {
                GrowActions(log);
            }

            for (var i = log->ActionCount; i > index; i--)
            {
                log->Actions[i] = log->Actions[i - 1];
            }

            log->Actions[index] = action;
            log->ActionCount++;
            Edited(at);
            MarkEdited(action);
        }

        internal void ReplaceAction(int at, int index, ColumnAction action)
        {
            var log = EditLog(at);
            CheckIndex(index, log->ActionCount);
            Edited(at);
            MarkEdited(log->Actions[index]);
            log->Actions[index] = action;
            MarkEdited(action);
        }

        internal void RemoveAction(int at, int index)
        {
            var log = EditLog(at);
            CheckIndex(index, log->ActionCount);
            Edited(at);
            MarkEdited(log->Actions[index]);
            log->ActionCount--;
            for (var i = index; i < log->ActionCount; i++)
            {
                log->Actions[i] = log->Actions[i + 1];
            }
        }

        internal ulong ReadRecord(int at, int index)
        {
            var log = ReadLog(at);
            CheckIndex(index, log.RecordCount);
            return log.Records[index];
        }

        internal void InsertRecord(int at, ulong record)
        {
            var log = EditLog(at);
            if (log->RecordCount == int.MaxValue)
            {
                throw new InvalidOperationException("a frame holds at most " + int.MaxValue + " records");
            }

            EnsureRecords(log, log->RecordCount + 1);
            log->Records[log->RecordCount++] = record;
            Edited(at);
            MarkEdited(record);
        }

        internal void ReplaceRecord(int at, int index, ulong record)
        {
            var log = EditLog(at);
            CheckIndex(index, log->RecordCount);
            Edited(at);
            MarkEdited(log->Records[index]);
            log->Records[index] = record;
            MarkEdited(record);
        }

        internal void RemoveRecord(int at, int index)
        {
            var log = EditLog(at);
            CheckIndex(index, log->RecordCount);
            Edited(at);
            MarkEdited(log->Records[index]);
            log->RecordCount--;
            log->Records[index] = log->Records[log->RecordCount];
        }

        static void CheckIndex(int index, int count)
        {
            if ((uint)index >= (uint)count)
            {
                throw new ArgumentOutOfRangeException(nameof(index));
            }
        }

        void FreeHistory()
        {
            if (logs == null)
            {
                return;
            }

            for (var s = 0; s < ring; s++)
            {
                Native.Free(logs[s].Records);
                Native.Free(logs[s].Actions);
                var ck = checkpoints + s;
                Native.Free(ck->Undo);
                Native.Free(ck->UndoPages);
                Native.Free(ck->Alive);
                Native.Free(ck->Open);
            }

            Native.Free(pendingMask);
            Native.Free(pendingChunks);
            Native.Free(pendingUndo);
            Native.Free(pendingPages);
            Native.Free(mergeUndo);
            Native.Free(mergePages);
            Native.Free(stageLanes);
            Native.Free(stageChanged);
            Native.Free(stageUniform);
            Native.Free(stageUniformVal);
            Native.Free(dirtyGates);
            pendingMask = null;
            pendingChunks = null;
            pendingUndo = null;
            pendingPages = null;
            mergeUndo = null;
            mergePages = null;
            stageLanes = null;
            stageChanged = null;
            stageUniform = null;
            stageUniformVal = null;
            dirtyGates = null;
            pendingChunkCount = 0;
            pendingUndoCount = 0;
            pendingUndoCapacity = 0;
            pendingPageCount = 0;
            pendingPageCapacity = 0;
            mergeUndoCapacity = 0;
            mergePageCapacity = 0;
            stageChunks = 0;

            Native.Free(logs);
            Native.Free(checkpoints);
            Native.Free(checkpointDropped);
            Native.Free(writerOffsets);
            Native.Free(editedChunks);
            Native.Free(replayChunks);
            editedChunks = null;
            replayChunks = null;
            replayMask = null;
            logs = null;
            checkpoints = null;
            checkpointDropped = null;
            writerOffsets = null;
        }
    }
}
