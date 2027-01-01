using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities.Timelines
{
    [BurstCompile]
    [UpdateInGroup(typeof(ColumnsEventGroup))]
    public partial struct ColumnsTimelineRequestSystem : ISystem
    {
        EntityQuery configs;
        EntityQuery states;
        EntityQuery players;
        EntityQuery newPlayers;
        BufferLookup<global::Tl.Unity.TimelineRequest> requests;
        ComponentTypeHandle<ColumnsTimelineHeld> heldRO;
        ComponentTypeHandle<ColumnsTimelineHeld> heldRW;
        ComponentTypeHandle<ColumnsSlot> slotRO;

        public int Probe;

        public long Started;

        public long Stopped;

        [BurstCompile]
        public void OnCreate(ref SystemState state)
        {
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsFixedStep, ColumnsTimelineRule>().Build(ref state);
            states = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState>().Build(ref state);
            players = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlot, global::Tl.Unity.TimelineRequest>().WithAllRW<ColumnsTimelineHeld>().Build(ref state);
            newPlayers = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlot, global::Tl.Unity.TimelineRequest>().WithAbsent<ColumnsTimelineHeld>().Build(ref state);
            requests = state.GetBufferLookup<global::Tl.Unity.TimelineRequest>(false);
            heldRO = state.GetComponentTypeHandle<ColumnsTimelineHeld>(true);
            heldRW = state.GetComponentTypeHandle<ColumnsTimelineHeld>(false);
            slotRO = state.GetComponentTypeHandle<ColumnsSlot>(true);
            state.RequireForUpdate(configs);
            state.RequireForUpdate(states);
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            ColumnsCells.Witness(ref Probe);
            var manager = state.EntityManager;
            if (!newPlayers.IsEmpty)
            {
                manager.AddComponent<ColumnsTimelineHeld>(newPlayers);
            }

            var table = manager.GetBuffer<ColumnsTimelineRule>(configs.GetSingletonEntity(), true);
            if (players.IsEmpty)
            {
                return;
            }

            if (table.Length == 0)
            {
                RetireUnboundEvents(ref state);
                return;
            }

            states.CompleteDependency();
            players.CompleteDependency();
            var view = states.GetSingleton<ColumnsState>().View;
            NativeArray<Entity> entities = default;
            var slots = players.ToComponentDataArray<ColumnsSlot>(Allocator.Temp);
            var held = players.ToComponentDataArray<ColumnsTimelineHeld>(Allocator.Temp);
            requests.Update(ref state);
            for (var i = 0; i < held.Length; i++)
            {
                var slot = slots[i].Value;
                if (!view.IsAlive(slot))
                {
                    continue;
                }

                var before = held[i].Events;
                var now = 0;
                for (var r = 0; r < table.Length; r++)
                {
                    var rule = table[r];
                    var bit = 1 << (rule.Event & 31);
                    var on = view.Event(slot, rule.Event);
                    if (on)
                    {
                        now |= bit;
                    }

                    if (rule.Timeline == 0 || RepeatsEarlierRule(table, r))
                    {
                        continue;
                    }

                    if (view.Entered(slot, rule.Event))
                    {
                        if (!entities.IsCreated)
                        {
                            entities = players.ToEntityArray(Allocator.Temp);
                        }

                        global::Tl.TlRequests.Start(requests[entities[i]], rule.Timeline);
                        Started++;
                    }
                    else if (!on && (before & bit) != 0)
                    {
                        if (!entities.IsCreated)
                        {
                            entities = players.ToEntityArray(Allocator.Temp);
                        }

                        global::Tl.TlRequests.Stop(requests[entities[i]], rule.Timeline);
                        Stopped++;
                    }
                }

                held[i] = new ColumnsTimelineHeld { Events = now };
            }

            players.CopyFromComponentDataArray(held);
        }

        void RetireUnboundEvents(ref SystemState state)
        {
            var manager = state.EntityManager;
            manager.CompleteDependencyBeforeRO<ColumnsTimelineHeld>();
            heldRO.Update(ref state);
            using var chunks = players.ToArchetypeChunkArray(Allocator.Temp);
            ColumnView view = default;
            bool haveView = false;
            bool canWrite = false;
            for (var c = 0; c < chunks.Length; c++)
            {
                var chunk = chunks[c];
                var held = chunk.GetNativeArray(ref heldRO);
                NativeArray<ColumnsSlot> slots = default;
                bool chunkWrites = false;
                for (var i = 0; i < held.Length; i++)
                {
                    var before = held[i].Events;
                    if (before == 0)
                    {
                        continue;
                    }

                    if (!haveView)
                    {
                        states.CompleteDependency();
                        manager.CompleteDependencyBeforeRO<ColumnsSlot>();
                        slotRO.Update(ref state);
                        view = states.GetSingleton<ColumnsState>().View;
                        haveView = true;
                    }

                    if (!slots.IsCreated)
                    {
                        slots = chunk.GetNativeArray(ref slotRO);
                    }

                    var slot = slots[i].Value;
                    if (!view.IsAlive(slot))
                    {
                        continue;
                    }

                    var now = before;
                    for (var e = 0; e < 32; e++)
                    {
                        var bit = 1 << e;
                        if ((before & bit) != 0 && !view.Event(slot, e))
                        {
                            now &= ~bit;
                        }
                    }

                    if (now == before)
                    {
                        continue;
                    }

                    if (!canWrite)
                    {
                        manager.CompleteDependencyBeforeRW<ColumnsTimelineHeld>();
                        heldRO.Update(ref state);
                        heldRW.Update(ref state);
                        canWrite = true;
                    }

                    if (!chunkWrites)
                    {
                        held = chunk.GetNativeArray(ref heldRW);
                        chunkWrites = true;
                    }

                    held[i] = new ColumnsTimelineHeld { Events = now };
                }
            }
        }

        static bool RepeatsEarlierRule(DynamicBuffer<ColumnsTimelineRule> table, int rule)
        {
            for (var earlier = 0; earlier < rule; earlier++)
            {
                if (table[earlier].Event == table[rule].Event && table[earlier].Timeline == table[rule].Timeline)
                {
                    return true;
                }
            }

            return false;
        }
    }
}
