using System;
using System.Runtime.CompilerServices;
using System.Text;
using Unity.Collections;
using Unity.Entities;

[assembly: InternalsVisibleTo("Sv.Columns.Entities.Authoring")]
[assembly: InternalsVisibleTo("Sv.Columns.Entities.Tests")]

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
        internal ColumnsName Name;
    }

    [InternalBufferCapacity(4)]
    public struct ColumnsLaneValue : IBufferElementData
    {
        public int Lane;
        public int Value;
        internal ColumnsName Name;
    }

    public struct ColumnsNamedLane
    {
        public string Name;
        public int Value;
    }

    public static class ColumnsBindings
    {
        public static void SetNamed(EntityManager manager, Entity entity, string template, ReadOnlySpan<ColumnsNamedLane> overrides)
        {
            manager.AddComponent(entity, new ComponentTypeSet(typeof(ColumnsTemplate), typeof(ColumnsLaneValue), typeof(ColumnsNameChar)));
            var names = manager.GetBuffer<ColumnsNameChar>(entity);
            var lanes = manager.GetBuffer<ColumnsLaneValue>(entity);
            manager.SetComponentData(entity, WriteNamed(names, lanes, template, overrides));
        }

        internal static ColumnsTemplate WriteNamed(DynamicBuffer<ColumnsNameChar> names, DynamicBuffer<ColumnsLaneValue> lanes,
            string template, ReadOnlySpan<ColumnsNamedLane> overrides, CompiledPack? pack = null)
        {
            var previousNameLength = names.Length;
            var previousLaneCount = lanes.Length;
            names.Clear();
            lanes.ResizeUninitialized(overrides.Length);
            var binding = new ColumnsTemplate { Value = pack?.FindTemplate(template.AsSpan()) ?? -1, Name = ColumnsName.Append(names, template) };
            for (var i = 0; i < overrides.Length; i++)
            {
                var lane = overrides[i];
                lanes[i] = new ColumnsLaneValue
                {
                    Lane = pack?.FindLane(lane.Name.AsSpan()) ?? -1,
                    Value = lane.Value,
                    Name = ColumnsName.Append(names, lane.Name),
                };
            }

            if (names.Length < previousNameLength)
            {
                names.TrimExcess();
            }

            if (lanes.Length < previousLaneCount)
            {
                lanes.TrimExcess();
            }

            return binding;
        }
    }

    internal struct ColumnsName
    {
        int start;
        int lengthPlusOne;

        internal bool IsSet => lengthPlusOne != 0;

        internal static ColumnsName Append(DynamicBuffer<ColumnsNameChar> names, string? name)
        {
            var text = name.AsSpan();
            var start = names.Length;
            names.ResizeUninitialized(start + text.Length);
            for (var i = 0; i < text.Length; i++)
            {
                names[start + i] = new ColumnsNameChar { Value = text[i] };
            }

            return new ColumnsName { start = start, lengthPlusOne = text.Length + 1 };
        }

        internal unsafe ReadOnlySpan<char> Read(DynamicBuffer<ColumnsNameChar> names)
        {
            var length = lengthPlusOne - 1;
            return !names.IsCreated || length <= 0 || start > names.Length - length
                ? default
                : new ReadOnlySpan<char>((char*)names.GetUnsafeReadOnlyPtr() + start, length);
        }
    }

    [InternalBufferCapacity(32)]
    internal struct ColumnsNameChar : IBufferElementData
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
        public bool FromAuthoredStart;
    }

    [InternalBufferCapacity(4)]
    public struct ColumnsTimelineStart : IBufferElementData
    {
        public int Event;
        public FixedString64Bytes Timeline;
        public ushort Resolved;
        public bool Ambiguous;
    }

    public interface IColumnsHudRequest : IComponentData
    {
        ulong Family { get; }
    }

    public struct ColumnsHudShown : IColumnsHudRequest
    {
        public ulong Family { get; set; }
    }

    public struct ColumnsHudRowsShown : IColumnsHudRequest
    {
        public ulong Family { get; set; }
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
