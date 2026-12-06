using System;
using System.Text;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities
{
    public struct ColumnsPackBlob
    {
        public BlobArray<byte> Json;
    }

    public struct ColumnsWorldConfig : IComponentData
    {
        public BlobAssetReference<ColumnsPackBlob> Pack;
        public int Capacity;
        public int Writers;
        public int ResolveParts;
        public FrameKernel Kernel;
        public int History;
    }

    public struct ColumnsFixedStep : IComponentData
    {
    }

    public struct ColumnsTemplate : IComponentData
    {
        public int Value;
        public UnityEngine.Hash128 Pack;
        public ColumnsName Name;
    }

    [InternalBufferCapacity(4)]
    public struct ColumnsLaneValue : IBufferElementData
    {
        public int Lane;
        public int Value;
        public UnityEngine.Hash128 Pack;
        public ColumnsName Name;
    }

    public struct ColumnsName
    {
        int start;
        int lengthPlusOne;

        internal bool IsSet => lengthPlusOne != 0;

        public static ColumnsName Append(DynamicBuffer<ColumnsNameChar> names, string name)
        {
            var start = names.Length;
            names.ResizeUninitialized(start + name.Length);
            for (var i = 0; i < name.Length; i++)
            {
                names[start + i] = new ColumnsNameChar { Value = name[i] };
            }

            return new ColumnsName { start = start, lengthPlusOne = name.Length + 1 };
        }

        internal bool SameRange(ColumnsName other) => start == other.start && lengthPlusOne == other.lengthPlusOne;

        internal unsafe ReadOnlySpan<char> Read(DynamicBuffer<ColumnsNameChar> names)
        {
            var length = lengthPlusOne - 1;
            return !names.IsCreated || length <= 0 || start > names.Length - length
                ? default
                : new ReadOnlySpan<char>((char*)names.GetUnsafeReadOnlyPtr() + start, length);
        }
    }

    [InternalBufferCapacity(32)]
    public struct ColumnsNameChar : IBufferElementData
    {
        public char Value;
    }

    public struct ColumnsSlot : IComponentData
    {
        public int Value;
    }

    public struct ColumnsSlotCleanup : ICleanupComponentData
    {
        public int Value;
    }

    public struct ColumnsState : IComponentData
    {
        public ColumnView View;
        public ColumnsRecords.ParallelWriter Sender;
        public ColumnsLaneSets.ParallelWriter Sets;
        public int Frame;
        public long Dropped;
        public bool BurstBucket;
        public bool BurstResolve;
    }

    [InternalBufferCapacity(4)]
    public struct ColumnsTimelineRule : IBufferElementData
    {
        public int Event;
        public ushort Timeline;
    }

    public struct ColumnsTimelineHeld : IComponentData
    {
        public int Events;
    }

    public static class ColumnsTimelines
    {
        public static DynamicBuffer<ColumnsTimelineRule> Rules(EntityManager manager, Entity config) =>
            manager.HasBuffer<ColumnsTimelineRule>(config) ? manager.GetBuffer<ColumnsTimelineRule>(config) : manager.AddBuffer<ColumnsTimelineRule>(config);
    }

    public struct ColumnsHostHandle : IComponentData
    {
        public IntPtr Value;
    }

    public static unsafe class ColumnsPacks
    {
        public static BlobAssetReference<ColumnsPackBlob> Create(string json)
        {
            if (json == null)
            {
                throw new ArgumentNullException(nameof(json));
            }

            var bytes = Encoding.UTF8.GetBytes(json);
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<ColumnsPackBlob>();
            var array = builder.Allocate(ref root.Json, bytes.Length);
            for (var i = 0; i < bytes.Length; i++)
            {
                array[i] = bytes[i];
            }

            return builder.CreateBlobAssetReference<ColumnsPackBlob>(Allocator.Persistent);
        }

        public static string JsonOf(ref ColumnsPackBlob blob) =>
            blob.Json.Length == 0 ? string.Empty : Encoding.UTF8.GetString((byte*)blob.Json.GetUnsafePtr(), blob.Json.Length);
    }
}
