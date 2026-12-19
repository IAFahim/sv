using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using UnityEngine.Assemblies;

namespace Sv.Columns.Entities
{
    [AttributeUsage(AttributeTargets.Assembly, AllowMultiple = true)]
    public sealed class ColumnsHudSchemaAttribute : Attribute
    {
        public string Schema { get; }
        public Type Hud { get; }
        public Type WeaveHud { get; }
        public IReadOnlyList<Type> Rows { get; }

        public ColumnsHudSchemaAttribute(string schema, Type hud, Type weaveHud, params Type[] rows)
        {
            Schema = schema;
            Hud = hud;
            WeaveHud = weaveHud;
            Rows = rows;
        }

        public ulong Family => TypeManager.GetTypeInfo(TypeManager.GetTypeIndex(Hud)).StableTypeHash;

        public static ColumnsHudSchemaAttribute? Find(ColumnPack pack, out bool ambiguous)
        {
            ambiguous = false;
            var schema = HudSpec.SchemaOf(pack);
            if (schema.Length == 0)
            {
                return null;
            }

            ColumnsHudSchemaAttribute? found = null;
            foreach (var assembly in CurrentAssemblies.GetLoadedAssemblies())
            {
                foreach (var registration in assembly.GetCustomAttributes<ColumnsHudSchemaAttribute>())
                {
                    if (!string.Equals(schema, registration.Schema, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    if (found != null)
                    {
                        ambiguous = true;
                        return null;
                    }

                    found = registration;
                }
            }

            return found;
        }
    }

    internal struct ColumnsHudPackNames : IComponentData, IDisposable
    {
        public BlobAssetReference<ColumnsHudNames> Value;
        public ulong Family;
        public TypeIndex Hud;
        public TypeIndex WeaveHud;

        public static ColumnsHudPackNames Create(CompiledPack pack)
        {
            var schema = ColumnsHudSchemaAttribute.Find(pack.Source, out _);
            return new ColumnsHudPackNames
            {
                Family = schema?.Family ?? 0,
                Hud = schema == null ? default : TypeManager.GetTypeIndex(schema.Hud),
                WeaveHud = schema == null ? default : TypeManager.GetTypeIndex(schema.WeaveHud),
                Value = ColumnsHudNames.Create(pack.LaneNames, pack.EventNames, Array.Empty<string>(), schema?.Rows),
            };
        }

        public bool HasRow(TypeIndex type)
        {
            ref var rows = ref Value.Value.Rows;
            for (var index = 0; index < rows.Length; index++)
            {
                if (rows[index] == type)
                {
                    return true;
                }
            }

            return false;
        }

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
        public BlobArray<TypeIndex> Rows;

        public static BlobAssetReference<ColumnsHudNames> ForShape(string lanes, string events, IReadOnlyList<string> anchors) => Create(
            lanes.Split(',', StringSplitOptions.RemoveEmptyEntries),
            events.Split(',', StringSplitOptions.RemoveEmptyEntries),
            anchors);

        public static BlobAssetReference<ColumnsHudNames> Create(IReadOnlyList<string> lanes, IReadOnlyList<string> events, IReadOnlyList<string> anchors, IReadOnlyList<Type>? rowTypes = null)
        {
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var root = ref builder.ConstructRoot<ColumnsHudNames>();
                CopyNames(ref builder, ref root.Lanes, lanes);
                CopyNames(ref builder, ref root.Events, events);
                CopyNames(ref builder, ref root.Anchors, anchors);
                if (rowTypes != null)
                {
                    var rows = builder.Allocate(ref root.Rows, rowTypes.Count);
                    for (var index = 0; index < rows.Length; index++)
                    {
                        rows[index] = TypeManager.GetTypeIndex(rowTypes[index]);
                    }
                }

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

    internal struct ColumnsHudAttachments<TRequest>
        where TRequest : unmanaged, IColumnsHudRequest
    {
        NativeList<Entity> attached;

        public bool HasAttached => attached.IsCreated && attached.Length != 0;

        public void Update(EntityManager manager, EntityQuery requested, ComponentType output, ulong family)
        {
            if (attached.IsCreated)
            {
                for (var index = attached.Length - 1; index >= 0; index--)
                {
                    var entity = attached[index];
                    if (!manager.Exists(entity) || !manager.HasComponent(entity, output))
                    {
                        attached.RemoveAtSwapBack(index);
                    }
                    else if (family == 0 || !manager.HasComponent<TRequest>(entity) || !Matches(manager, entity, family))
                    {
                        manager.RemoveComponent(entity, output);
                        attached.RemoveAtSwapBack(index);
                    }
                }
            }

            if (family == 0 || requested.IsEmptyIgnoreFilter)
            {
                return;
            }

            using var entities = requested.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                if (!Matches(manager, entity, family))
                {
                    continue;
                }

                if (!attached.IsCreated)
                {
                    attached = new NativeList<Entity>(Allocator.Persistent);
                }

                manager.AddComponent(entity, output);
                attached.Add(entity);
            }
        }

        public void Clear(EntityManager manager, ComponentType output)
        {
            if (!attached.IsCreated)
            {
                return;
            }

            foreach (var entity in attached)
            {
                if (manager.Exists(entity) && manager.HasComponent(entity, output))
                {
                    manager.RemoveComponent(entity, output);
                }
            }

            attached.Dispose();
        }

        static bool Matches(EntityManager manager, Entity entity, ulong family)
        {
            var requested = manager.GetComponentData<TRequest>(entity).Family;
            return requested == 0 || requested == family;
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
        ColumnsHudAttachments<ColumnsHudShown> attached;
        ComponentType output;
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
            output = ComponentType.ReadWrite<THud>();
            state.RequireForUpdate(states);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var shape = default(THud);
            names = ColumnsHudNames.ForShape(shape.Lanes, shape.Events, shape.Anchors.Split(',', StringSplitOptions.RemoveEmptyEntries));
        }

        public void OnStopRunning(ref SystemState state)
        {
            attached.Clear(state.EntityManager, output);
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
            if (huds.IsEmptyIgnoreFilter && shown.IsEmptyIgnoreFilter && !attached.HasAttached)
            {
                return;
            }

            states.CompleteDependency();
            var pack = states.GetSingleton<ColumnsHudPackNames>();
            var allowed = output.TypeIndex == pack.Hud || output.TypeIndex == pack.WeaveHud;
            attached.Update(state.EntityManager, shown, output, allowed ? pack.Family : 0);
            if (huds.IsEmptyIgnoreFilter)
            {
                return;
            }

            ColumnsCells.Witness(ref Probe);
            huds.CompleteDependency();
            var host = states.GetSingletonEntity();
            if (host != boundHost)
            {
                ref var packNames = ref pack.Value.Value;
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
        ColumnsHudAttachments<ColumnsHudRowsShown> attached;
        ComponentType output;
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
            output = ComponentType.ReadWrite<TRow>();
            state.RequireForUpdate(states);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var shape = default(TRow);
            names = ColumnsHudNames.ForShape(shape.Lanes, shape.Events, new[] { shape.Owner });
        }

        public void OnStopRunning(ref SystemState state)
        {
            attached.Clear(state.EntityManager, output);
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
            if (owners.IsEmptyIgnoreFilter && shown.IsEmptyIgnoreFilter && !attached.HasAttached)
            {
                return;
            }

            states.CompleteDependency();
            var pack = states.GetSingleton<ColumnsHudPackNames>();
            attached.Update(state.EntityManager, shown, output, pack.HasRow(output.TypeIndex) ? pack.Family : 0);
            if (owners.IsEmptyIgnoreFilter)
            {
                return;
            }

            ColumnsCells.Witness(ref Probe);
            owners.CompleteDependency();
            var host = states.GetSingletonEntity();
            if (host != boundHost)
            {
                ref var packNames = ref pack.Value.Value;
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
