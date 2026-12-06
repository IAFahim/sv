using System;
using System.Collections.Generic;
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
        public BlobAssetReference<BlobString> MissingName;
    }

    [InternalBufferCapacity(4)]
    public struct ColumnsLaneValue : IBufferElementData
    {
        public int Lane;
        public int Value;
        public UnityEngine.Hash128 Pack;
        public BlobAssetReference<BlobString> MissingName;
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

    internal sealed class ColumnsBindingNames : IDisposable
    {
        readonly Dictionary<string, BlobAssetReference<BlobString>> missingNames =
            new Dictionary<string, BlobAssetReference<BlobString>>(StringComparer.Ordinal);

        public CompiledPack? Previous { get; set; }

        public void Remap(ColumnsPackRemap.NameMap map, ref int id, ref BlobAssetReference<BlobString> missing)
        {
            var wasMissing = id == -1 && missing.IsCreated;
            var name = wasMissing ? missing.Value.ToString() : map.Name(id);
            id = name == null ? -1 : map.Resolve(name);
            if (id >= 0 || name == null)
            {
                missing = default;
            }
            else if (!wasMissing)
            {
                if (!missingNames.TryGetValue(name, out missing))
                {
                    missing = ColumnsPacks.CreateName(name);
                    missingNames.Add(name, missing);
                }
            }
        }

        public void Dispose()
        {
            foreach (var blob in missingNames.Values)
            {
                blob.Dispose();
            }
        }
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

        public static BlobAssetReference<BlobString> CreateName(string name)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                builder.AllocateString(ref builder.ConstructRoot<BlobString>(), name);
                return builder.CreateBlobAssetReference<BlobString>(Allocator.Persistent);
            }
            finally
            {
                builder.Dispose();
            }
        }

        public static string JsonOf(ref ColumnsPackBlob blob) =>
            blob.Json.Length == 0 ? string.Empty : Encoding.UTF8.GetString((byte*)blob.Json.GetUnsafePtr(), blob.Json.Length);
    }
}
