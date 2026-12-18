using System;
using System.Collections.Generic;
using System.Text;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace Sv.Columns.Entities
{
    internal struct ColumnsHudPackNames : IComponentData, IDisposable
    {
        public BlobAssetReference<ColumnsHudNames> Value;

        public static ColumnsHudPackNames Create(CompiledPack pack) => new ColumnsHudPackNames
        {
            Value = ColumnsHudNames.Create(pack.LaneNames, pack.EventNames, Array.Empty<string>()),
        };

        public void Dispose()
        {
            if (Value.IsCreated)
            {
                Value.Dispose();
            }
        }
    }

    internal unsafe struct ColumnsHudNames
    {
        public BlobArray<BlobArray<byte>> Lanes;
        public BlobArray<BlobArray<byte>> Events;
        public BlobArray<BlobArray<byte>> Anchors;

        public static BlobAssetReference<ColumnsHudNames> ForShape(string lanes, string events, IReadOnlyList<string> anchors) => Create(
            lanes.Split(',', StringSplitOptions.RemoveEmptyEntries),
            events.Split(',', StringSplitOptions.RemoveEmptyEntries),
            anchors);

        public static BlobAssetReference<ColumnsHudNames> Create(IReadOnlyList<string> lanes, IReadOnlyList<string> events, IReadOnlyList<string> anchors)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<ColumnsHudNames>();
                CopyNames(ref builder, ref root.Lanes, lanes);
                CopyNames(ref builder, ref root.Events, events);
                CopyNames(ref builder, ref root.Anchors, anchors);
                return builder.CreateBlobAssetReference<ColumnsHudNames>(Allocator.Persistent);
            }
            finally
            {
                builder.Dispose();
            }
        }

        static void CopyNames(ref BlobBuilder builder, ref BlobArray<BlobArray<byte>> destination, IReadOnlyList<string> names)
        {
            var entries = builder.Allocate(ref destination, names.Count);
            for (var i = 0; i < names.Count; i++)
            {
                builder.Construct(ref entries[i], Encoding.UTF8.GetBytes(names[i]));
            }
        }

        public static int Find(ref BlobArray<BlobArray<byte>> names, ref BlobArray<byte> name)
        {
            for (var i = 0; i < names.Length; i++)
            {
                ref var candidate = ref names[i];
                if (candidate.Length == name.Length && UnsafeUtility.MemCmp(candidate.GetUnsafePtr(), name.GetUnsafePtr(), name.Length) == 0)
                {
                    return i;
                }
            }

            return -1;
        }

        public static void Resolve<TList>(ref TList indices, ref BlobArray<BlobArray<byte>> packNames, ref BlobArray<BlobArray<byte>> shapeNames)
            where TList : unmanaged, INativeList<int>
        {
            indices.Length = shapeNames.Length;
            for (var i = 0; i < shapeNames.Length; i++)
            {
                indices[i] = Find(ref packNames, ref shapeNames[i]);
            }
        }
    }

    public interface IColumnsHud
    {
        string Lanes { get; }

        string Events { get; }

        string Anchors { get; }

        void Read(in ColumnView view, int slot, in FixedList128Bytes<int> lanes, in FixedList64Bytes<int> events, in FixedList32Bytes<int> anchors);
    }

    [BurstCompile]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct ColumnsHudSystem<THud> : ISystem, ISystemStartStop
        where THud : unmanaged, IComponentData, IColumnsHud
    {
        EntityQuery huds;
        EntityQuery shown;
        EntityQuery states;
        ComponentTypeHandle<THud> hudHandle;
        ComponentTypeHandle<ColumnsSlot> slotHandle;
        BlobAssetReference<ColumnsHudNames> names;
        Entity boundHost;
        FixedList128Bytes<int> lanes;
        FixedList64Bytes<int> events;
        FixedList32Bytes<int> anchors;

        public int Probe;

        public long Shown;

        public void OnCreate(ref SystemState state)
        {
            huds = new EntityQueryBuilder(Allocator.Temp).WithAllRW<THud>().WithAll<ColumnsSlot>().Build(ref state);
            shown = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsHudShown>().WithAbsent<THud>().Build(ref state);
            states = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState, ColumnsHudPackNames>().Build(ref state);
            hudHandle = state.GetComponentTypeHandle<THud>(false);
            slotHandle = state.GetComponentTypeHandle<ColumnsSlot>(true);
            state.RequireForUpdate(states);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var shape = default(THud);
            names = ColumnsHudNames.ForShape(shape.Lanes, shape.Events, shape.Anchors.Split(',', StringSplitOptions.RemoveEmptyEntries));
        }

        public void OnStopRunning(ref SystemState state)
        {
            if (names.IsCreated)
            {
                names.Dispose();
            }

            boundHost = Entity.Null;
        }

        public void OnDestroy(ref SystemState state) => OnStopRunning(ref state);

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!shown.IsEmptyIgnoreFilter)
            {
                state.EntityManager.AddComponent(shown, ComponentType.ReadWrite<THud>());
            }

            if (huds.IsEmptyIgnoreFilter)
            {
                return;
            }

            ColumnsCells.Witness(ref Probe);
            states.CompleteDependency();
            huds.CompleteDependency();
            var host = states.GetSingletonEntity();
            if (host != boundHost)
            {
                var pack = states.GetSingleton<ColumnsHudPackNames>().Value;
                ref var packNames = ref pack.Value;
                ref var shapeNames = ref names.Value;
                ColumnsHudNames.Resolve(ref lanes, ref packNames.Lanes, ref shapeNames.Lanes);
                ColumnsHudNames.Resolve(ref events, ref packNames.Events, ref shapeNames.Events);
                ColumnsHudNames.Resolve(ref anchors, ref packNames.Lanes, ref shapeNames.Anchors);
                boundHost = host;
            }

            var view = states.GetSingleton<ColumnsState>().View;
            hudHandle.Update(ref state);
            slotHandle.Update(ref state);
            var chunks = huds.ToArchetypeChunkArray(Allocator.Temp);
            for (var c = 0; c < chunks.Length; c++)
            {
                var values = chunks[c].GetNativeArray(ref hudHandle);
                var slots = chunks[c].GetNativeArray(ref slotHandle);
                for (var row = 0; row < values.Length; row++)
                {
                    var slot = slots[row].Value;
                    if (!view.IsAlive(slot))
                    {
                        continue;
                    }

                    var hud = values[row];
                    hud.Read(view, slot, lanes, events, anchors);
                    values[row] = hud;
                    Shown++;
                }
            }
        }
    }

    public interface IColumnsHudRow
    {
        string Lanes { get; }

        string Events { get; }

        string Owner { get; }

        void Read(in ColumnView view, int slot, in FixedList128Bytes<int> lanes, in FixedList64Bytes<int> events);
    }

    [BurstCompile]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public unsafe partial struct ColumnsHudRowsSystem<TRow> : ISystem, ISystemStartStop
        where TRow : unmanaged, IBufferElementData, IColumnsHudRow
    {
        EntityQuery owners;
        EntityQuery shown;
        EntityQuery states;
        BufferTypeHandle<TRow> rowsHandle;
        ComponentTypeHandle<ColumnsSlot> slotHandle;
        BlobAssetReference<ColumnsHudNames> names;
        Entity boundHost;
        FixedList128Bytes<int> lanes;
        FixedList64Bytes<int> events;
        int ownerLane;

        public int Probe;

        public long Shown;

        public void OnCreate(ref SystemState state)
        {
            owners = new EntityQueryBuilder(Allocator.Temp).WithAllRW<TRow>().WithAll<ColumnsSlot>().Build(ref state);
            shown = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsHudRowsShown>().WithAbsent<TRow>().Build(ref state);
            states = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState, ColumnsHudPackNames>().Build(ref state);
            rowsHandle = state.GetBufferTypeHandle<TRow>(false);
            slotHandle = state.GetComponentTypeHandle<ColumnsSlot>(true);
            state.RequireForUpdate(states);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var shape = default(TRow);
            names = ColumnsHudNames.ForShape(shape.Lanes, shape.Events, new[] { shape.Owner });
        }

        public void OnStopRunning(ref SystemState state)
        {
            if (names.IsCreated)
            {
                names.Dispose();
            }

            boundHost = Entity.Null;
        }

        public void OnDestroy(ref SystemState state) => OnStopRunning(ref state);

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            if (!shown.IsEmptyIgnoreFilter)
            {
                state.EntityManager.AddComponent(shown, ComponentType.ReadWrite<TRow>());
            }

            if (owners.IsEmptyIgnoreFilter)
            {
                return;
            }

            ColumnsCells.Witness(ref Probe);
            states.CompleteDependency();
            owners.CompleteDependency();
            var host = states.GetSingletonEntity();
            if (host != boundHost)
            {
                var pack = states.GetSingleton<ColumnsHudPackNames>().Value;
                ref var packNames = ref pack.Value;
                ref var shapeNames = ref names.Value;
                ColumnsHudNames.Resolve(ref lanes, ref packNames.Lanes, ref shapeNames.Lanes);
                ColumnsHudNames.Resolve(ref events, ref packNames.Events, ref shapeNames.Events);
                ownerLane = ColumnsHudNames.Find(ref packNames.Lanes, ref shapeNames.Anchors[0]);
                boundHost = host;
            }

            var view = states.GetSingleton<ColumnsState>().View;
            rowsHandle.Update(ref state);
            slotHandle.Update(ref state);
            var chunks = owners.ToArchetypeChunkArray(Allocator.Temp);
            for (var c = 0; c < chunks.Length; c++)
            {
                var buffers = chunks[c].GetBufferAccessor(ref rowsHandle);
                var slots = chunks[c].GetNativeArray(ref slotHandle);
                for (var row = 0; row < buffers.Length; row++)
                {
                    var rows = buffers[row];
                    rows.Clear();
                    var slot = slots[row].Value;
                    if (ownerLane < 0 || !view.IsAlive(slot))
                    {
                        continue;
                    }

                    var key = slot + 1;
                    for (var chunk = 0; chunk < view.ChunkCount; chunk++)
                    {
                        var alive = view.ChunkAlive(chunk);
                        if (alive == 0)
                        {
                            continue;
                        }

                        var owner = view.ChunkLane(chunk, ownerLane);
                        for (var at = 0; at < Law.Rows; at++)
                        {
                            if (((alive >> at) & 1ul) == 0 || owner[at] != key)
                            {
                                continue;
                            }

                            var item = default(TRow);
                            item.Read(view, chunk * Law.Rows + at, lanes, events);
                            rows.Add(item);
                            Shown++;
                        }
                    }
                }
            }
        }
    }
}
