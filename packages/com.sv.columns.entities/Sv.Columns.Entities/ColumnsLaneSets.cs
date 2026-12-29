using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs.LowLevel.Unsafe;

namespace Sv.Columns.Entities
{
    public struct ColumnsLaneSet
    {
        public int Slot;
        public int Lane;
        public int Value;
    }

    public unsafe struct ColumnsLaneSets : IDisposable
    {
        [NativeDisableUnsafePtrRestriction]
        internal UnsafeList<ColumnsLaneSet>* Lists;

        internal int ThreadCount;

        public static ColumnsLaneSets Create(int initialCapacity)
        {
            var count = JobsUtility.ThreadIndexCount;
            var sets = new ColumnsLaneSets
            {
                Lists = (UnsafeList<ColumnsLaneSet>*)UnsafeUtility.Malloc((long)sizeof(UnsafeList<ColumnsLaneSet>) * count, UnsafeUtility.AlignOf<UnsafeList<ColumnsLaneSet>>(), Allocator.Persistent),
                ThreadCount = count,
            };
            for (var t = 0; t < count; t++)
            {
                sets.Lists[t] = new UnsafeList<ColumnsLaneSet>(Math.Max(initialCapacity, 4), Allocator.Persistent);
            }

            return sets;
        }

        public bool IsCreated => Lists != null;

        public int Pending
        {
            get
            {
                var sum = 0;
                for (var t = 0; t < ThreadCount; t++)
                {
                    sum += Lists[t].Length;
                }

                return sum;
            }
        }

        public ParallelWriter AsParallelWriter() => new ParallelWriter { Lists = Lists };

        public void Clear()
        {
            for (var t = 0; t < ThreadCount; t++)
            {
                Lists[t].Clear();
            }
        }

        internal long Apply(ColumnWorld world)
        {
            var pending = Pending;
            if (pending == 0)
            {
                return 0;
            }

            var all = new NativeArray<ColumnLaneSet>(pending, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            try
            {
                var at = 0;
                for (var t = 0; t < ThreadCount; t++)
                {
                    var list = Lists + t;
                    for (var i = 0; i < list->Length; i++)
                    {
                        var set = (*list)[i];
                        all[at++] = new ColumnLaneSet(set.Slot, set.Lane, set.Value);
                    }

                    list->Clear();
                }

                all.Sort();
                return world.ApplySortedLaneSets(new ReadOnlySpan<ColumnLaneSet>(all.GetUnsafeReadOnlyPtr(), all.Length));
            }
            finally
            {
                all.Dispose();
            }
        }

        public void Dispose()
        {
            if (Lists == null)
            {
                return;
            }

            for (var t = 0; t < ThreadCount; t++)
            {
                Lists[t].Dispose();
            }

            UnsafeUtility.Free(Lists, Allocator.Persistent);
            Lists = null;
        }

        public struct ParallelWriter
        {
            [NativeDisableUnsafePtrRestriction]
            internal UnsafeList<ColumnsLaneSet>* Lists;

            [NativeSetThreadIndex]
            internal int ThreadIndex;

            public bool IsCreated => Lists != null;

            public void Set(int slot, int lane, int value) => Lists[ThreadIndex].Add(new ColumnsLaneSet { Slot = slot, Lane = lane, Value = value });
        }
    }
}
