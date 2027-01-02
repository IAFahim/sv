using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

namespace Sv.Columns.Entities
{
    public sealed unsafe class ColumnsBurstHost : IDisposable
    {
        readonly ColumnWorld world;
        readonly CompiledPack? ownedPack;
        readonly FrameKernel kernel;
        readonly int bucketCount;
        readonly int startsLength;
        ColumnsRecords records;
        ColumnsLaneSets sets;
        readonly UnsafeList<ColumnsOutboxIntent>* outbox;
        ColumnFrame* frame;
        RecordBucket* buckets;
        RecordBucket* dense;
        UnsafeList<ulong>* sorted;
        UnsafeList<ulong>* spare;
        int* starts;
        long* outside;
        long* frameRefused;
        int* probes;
        int** sentCounts;
        JobHandle pending;
        bool open;
        bool disposed;

        public ColumnsBurstHost(CompiledPack pack, int capacity, int writers = 1, int resolveParts = 0, FrameKernel kernel = FrameKernel.Rows, bool ownsPack = false, int history = 0)
        {
            if (pack == null)
            {
                throw new ArgumentNullException(nameof(pack));
            }

            var chunks = (capacity + 63) / 64;
            var parts = resolveParts > 0 ? resolveParts : Math.Max(1, Math.Min(chunks, (JobsUtility.JobWorkerCount + 1) * 4));
            world = new ColumnWorld(pack, capacity, writers, parts, KernelChoice.Best, history);
            ownedPack = ownsPack ? pack : null;
            this.kernel = kernel;
            records = ColumnsRecords.Create(world.View, 64 + capacity / Math.Max(1, JobsUtility.ThreadIndexCount));
            sets = ColumnsLaneSets.Create(16);
            outbox = Alloc<UnsafeList<ColumnsOutboxIntent>>(1);
            *outbox = new UnsafeList<ColumnsOutboxIntent>(16, Allocator.Persistent);
            var threads = records.ThreadCount;
            bucketCount = world.FrameRecordSets + threads;
            startsLength = world.Chunks + 2;
            frame = Alloc<ColumnFrame>(1);
            buckets = Alloc<RecordBucket>(bucketCount);
            dense = Alloc<RecordBucket>((long)bucketCount * world.ResolveParts);
            sorted = Alloc<UnsafeList<ulong>>(threads);
            spare = Alloc<UnsafeList<ulong>>(threads);
            starts = Alloc<int>((long)threads * startsLength);
            outside = Alloc<long>(threads * 8L);
            frameRefused = Alloc<long>(threads * 8L);
            probes = Alloc<int>(16);
            sentCounts = (int**)Alloc<IntPtr>(threads);
            for (var t = 0; t < threads; t++)
            {
                sentCounts[t] = &records.Lists[t].m_length;
                sorted[t] = new UnsafeList<ulong>(64, Allocator.Persistent);
                spare[t] = new UnsafeList<ulong>(64, Allocator.Persistent);
            }

            world.WatchHostSends(sentCounts, threads);
        }

        public ColumnWorld World => world;

        public ColumnView View => world.View;

        public FrameKernel Kernel => kernel;

        public ColumnsRecords Records => records;

        public ColumnsRecords.ParallelWriter Sender => records.AsParallelWriter();

        public ColumnsLaneSets.ParallelWriter Sets => sets.AsParallelWriter();

        internal ColumnsOutboxQueue Outbox => new ColumnsOutboxQueue { Intents = outbox };

        public int PendingSets => sets.Pending;

        public long RefusedSets { get; private set; }

        public bool Running => open;

        public bool BucketRanBurst => probes[0] == 1;

        public bool ResolveRanBurst => probes[1] == 1;

        public JobHandle Schedule(JobHandle dependsOn = default)
        {
            PrepareInputs(dependsOn);
            return SchedulePrepared();
        }

        internal void PrepareInputs(JobHandle dependsOn = default)
        {
            Live();
            Complete();
            dependsOn.Complete();
            RefusedSets += sets.Apply(world);
            SendOutbox();
        }

        internal JobHandle SchedulePrepared()
        {
            DropSendsToTheDead();
            *frame = world.OpenFrame(kernel);
            open = true;
            var bucketed = new BucketJob
            {
                Frame = frame,
                Buckets = buckets,
                Lists = records.Lists,
                Sorted = sorted,
                Spare = spare,
                Starts = starts,
                Outside = outside,
                Refused = records.Refused,
                FrameRefused = frameRefused,
                Probe = probes,
                Sets = world.FrameRecordSets,
                StartsLength = startsLength,
            }.Schedule(bucketCount, 1);
            pending = new ResolveJob
            {
                Frame = frame,
                Buckets = buckets,
                Dense = dense,
                Probe = probes + 1,
                BucketCount = bucketCount,
            }.Schedule(world.ResolveParts, 1, bucketed);
            return pending;
        }

        void DropSendsToTheDead()
        {
            for (var t = 0; t < records.ThreadCount; t++)
            {
                var list = records.Lists + t;
                var dropped = world.DropEarlierSends(world.Writers + t, list->Ptr, list->Length);
                list->Length -= dropped;
                records.Refused[t * 8] += dropped;
            }
        }

        void SendOutbox()
        {
            var view = world.View;
            var sender = Sender;
            for (var i = 0; i < outbox->Length; i++)
            {
                var intent = (*outbox)[i];
                sender.SendFrom(intent.Source, ColumnsCells.Target(view, intent.Source, intent.TargetLane), intent.Channel, intent.Amount);
            }

            outbox->Clear();
        }

        public void Complete()
        {
            pending.Complete();
            pending = default;
            if (!open)
            {
                return;
            }

            var lost = 0L;
            var refused = 0L;
            for (var t = 0; t < records.ThreadCount; t++)
            {
                world.KeepFrameRecords(spare[t].Ptr, spare[t].Length);
                spare[t].Clear();
                lost += outside[t * 8];
                refused += frameRefused[t * 8];
            }

            open = false;
            world.CloseFrame(refused, lost);
        }

        public void Step()
        {
            Schedule();
            Complete();
        }

        public FrameInputs Inputs(int frame)
        {
            Live();
            Complete();
            return world.Inputs(frame);
        }

        public void Rewind(int frame)
        {
            Live();
            Complete();
            world.Rewind(frame);
            records.Clear();
            sets.Clear();
            outbox->Clear();
        }

        public void Resimulate()
        {
            Live();
            Complete();
            if (records.Pending > 0 || records.HasPendingRefusals || outbox->Length > 0)
            {
                throw new InvalidOperationException("records are waiting for this frame: resimulate before sending them");
            }

            if (sets.Pending > 0)
            {
                throw new InvalidOperationException("lane edits are waiting for this frame: resimulate before queueing them");
            }

            world.BeginResimulate();
            while (world.Resimulating)
            {
                Step();
            }
        }

        void Live()
        {
            if (disposed)
            {
                throw new ObjectDisposedException(nameof(ColumnsBurstHost));
            }
        }

        public void Dispose()
        {
            if (disposed)
            {
                return;
            }

            pending.Complete();
            if (open)
            {
                open = false;
                world.CloseFrame();
            }

            disposed = true;
            for (var t = 0; t < records.ThreadCount; t++)
            {
                sorted[t].Dispose();
                spare[t].Dispose();
            }

            records.Dispose();
            sets.Dispose();
            outbox->Dispose();
            Free(outbox);
            Free(frame);
            Free(buckets);
            Free(dense);
            Free(sorted);
            Free(spare);
            Free(starts);
            Free(outside);
            Free(frameRefused);
            Free(probes);
            Free(sentCounts);
            world.Dispose();
            ownedPack?.Dispose();
        }

        static T* Alloc<T>(long count) where T : unmanaged
        {
            var bytes = Math.Max(1L, count) * sizeof(T);
            var memory = UnsafeUtility.Malloc(bytes, 64, Allocator.Persistent);
            UnsafeUtility.MemClear(memory, bytes);
            return (T*)memory;
        }

        static void Free(void* memory) => UnsafeUtility.Free(memory, Allocator.Persistent);

        [BurstDiscard]
        static void Managed(ref int burst) => burst = 0;

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
        struct BucketJob : IJobParallelFor
        {
            [NativeDisableUnsafePtrRestriction]
            public ColumnFrame* Frame;

            [NativeDisableUnsafePtrRestriction]
            public RecordBucket* Buckets;

            [NativeDisableUnsafePtrRestriction]
            public UnsafeList<ulong>* Lists;

            [NativeDisableUnsafePtrRestriction]
            public UnsafeList<ulong>* Sorted;

            [NativeDisableUnsafePtrRestriction]
            public UnsafeList<ulong>* Spare;

            [NativeDisableUnsafePtrRestriction]
            public int* Starts;

            [NativeDisableUnsafePtrRestriction]
            public long* Outside;

            [NativeDisableUnsafePtrRestriction]
            public long* Refused;

            [NativeDisableUnsafePtrRestriction]
            public long* FrameRefused;

            [NativeDisableUnsafePtrRestriction]
            public int* Probe;

            public int Sets;

            public int StartsLength;

            public void Execute(int index)
            {
                if (index == 0)
                {
                    var burst = 1;
                    Managed(ref burst);
                    *Probe = burst;
                }

                if (index < Sets)
                {
                    Frame->BucketWriter(index);
                    Buckets[index] = Frame->WriterBucket(index);
                    return;
                }

                var thread = index - Sets;
                var list = Lists + thread;
                var sent = Spare + thread;
                var swapped = *list;
                *list = *sent;
                *sent = swapped;
                FrameRefused[thread * 8] = Refused[thread * 8];
                Refused[thread * 8] = 0;
                var into = Sorted + thread;
                if (into->Capacity < sent->Length)
                {
                    into->SetCapacity(Math.Max(sent->Length, into->Capacity * 2));
                }

                into->Length = sent->Length;
                var at = Starts + (long)thread * StartsLength;
                Buckets[index] = Frame->Bucket(sent->Ptr, sent->Length, into->Ptr, at, out var lost);
                Outside[thread * 8] = lost;
            }
        }

        [BurstCompile(CompileSynchronously = true, FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
        struct ResolveJob : IJobParallelFor
        {
            [NativeDisableUnsafePtrRestriction]
            public ColumnFrame* Frame;

            [NativeDisableUnsafePtrRestriction]
            public RecordBucket* Buckets;

            [NativeDisableUnsafePtrRestriction]
            public RecordBucket* Dense;

            [NativeDisableUnsafePtrRestriction]
            public int* Probe;

            public int BucketCount;

            public void Execute(int part)
            {
                if (part == 0)
                {
                    var burst = 1;
                    Managed(ref burst);
                    *Probe = burst;
                }

                var chunks = Frame->Chunks;
                var mine = Dense + (long)part * BucketCount;
                var count = 0;
                for (var b = 0; b < BucketCount; b++)
                {
                    if (Buckets[b].Starts[chunks] > 0)
                    {
                        mine[count++] = Buckets[b];
                    }
                }

                Frame->Resolve(part, mine, count);
            }
        }
    }
}
