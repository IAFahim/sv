using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities
{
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
        EntityQuery states;
        ComponentTypeHandle<THud> hudHandle;
        ComponentTypeHandle<ColumnsSlot> slotHandle;
        FixedList128Bytes<int> lanes;
        FixedList64Bytes<int> events;
        FixedList32Bytes<int> anchors;

        public int Probe;

        public long Shown;

        public void OnCreate(ref SystemState state)
        {
            huds = new EntityQueryBuilder(Allocator.Temp).WithAllRW<THud>().WithAll<ColumnsSlot>().Build(ref state);
            states = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState, ColumnsHostHandle>().Build(ref state);
            hudHandle = state.GetComponentTypeHandle<THud>(false);
            slotHandle = state.GetComponentTypeHandle<ColumnsSlot>(true);
            state.RequireForUpdate(states);
            state.RequireForUpdate(huds);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var pack = ColumnsCells.Host(state.EntityManager, states)!.World.Pack;
            var shape = default(THud);
            lanes.Clear();
            foreach (var name in shape.Lanes.Split(','))
            {
                if (name.Length != 0)
                {
                    lanes.Add(pack.Lane(name));
                }
            }

            events.Clear();
            foreach (var name in shape.Events.Split(','))
            {
                if (name.Length != 0)
                {
                    events.Add(pack.Event(name));
                }
            }

            anchors.Clear();
            foreach (var name in shape.Anchors.Split(','))
            {
                if (name.Length != 0)
                {
                    anchors.Add(pack.Lane(name));
                }
            }
        }

        public void OnStopRunning(ref SystemState state)
        {
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ColumnsCells.Witness(ref Probe);
            states.CompleteDependency();
            huds.CompleteDependency();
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
        EntityQuery states;
        BufferTypeHandle<TRow> rowsHandle;
        ComponentTypeHandle<ColumnsSlot> slotHandle;
        FixedList128Bytes<int> lanes;
        FixedList64Bytes<int> events;
        int ownerLane;

        public int Probe;

        public long Shown;

        public void OnCreate(ref SystemState state)
        {
            owners = new EntityQueryBuilder(Allocator.Temp).WithAllRW<TRow>().WithAll<ColumnsSlot>().Build(ref state);
            states = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState, ColumnsHostHandle>().Build(ref state);
            rowsHandle = state.GetBufferTypeHandle<TRow>(false);
            slotHandle = state.GetComponentTypeHandle<ColumnsSlot>(true);
            state.RequireForUpdate(states);
            state.RequireForUpdate(owners);
        }

        public void OnStartRunning(ref SystemState state)
        {
            var pack = ColumnsCells.Host(state.EntityManager, states)!.World.Pack;
            var shape = default(TRow);
            lanes.Clear();
            foreach (var name in shape.Lanes.Split(','))
            {
                if (name.Length != 0)
                {
                    lanes.Add(pack.Lane(name));
                }
            }

            events.Clear();
            foreach (var name in shape.Events.Split(','))
            {
                if (name.Length != 0)
                {
                    events.Add(pack.Event(name));
                }
            }

            ownerLane = pack.Lane(shape.Owner);
        }

        public void OnStopRunning(ref SystemState state)
        {
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ColumnsCells.Witness(ref Probe);
            states.CompleteDependency();
            owners.CompleteDependency();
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
                    if (!view.IsAlive(slot))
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
