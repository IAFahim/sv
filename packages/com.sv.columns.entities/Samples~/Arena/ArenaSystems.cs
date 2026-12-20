using Unity.Burst;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities.Samples.Arena
{
    public struct ArenaAttack : IComponentData
    {
        public Entity Target;
        public int Channel;
        public int Amount;
        public float HitInterval;
        public float FirstHitDelay;
        internal double NextHit;
        internal bool Started;
    }

    public struct ArenaHealth : IComponentData
    {
        public int Lane;
        public int Value;
        public int DeadEvent;
        public bool Dead;
    }

    [BurstCompile]
    [UpdateInGroup(typeof(SimulationSystemGroup))]
    [UpdateBefore(typeof(ColumnsStepSystem))]
    public partial struct ArenaAttackSystem : ISystem
    {
        ComponentLookup<ColumnsSlot> slots;
        ComponentLookup<ArenaHealth> health;

        public void OnCreate(ref SystemState state)
        {
            slots = state.GetComponentLookup<ColumnsSlot>(true);
            health = state.GetComponentLookup<ArenaHealth>(true);
            state.RequireForUpdate<ColumnsState>();
        }

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            slots.Update(ref state);
            health.Update(ref state);
            state.Dependency = new AttackJob
            {
                Sender = SystemAPI.GetSingleton<ColumnsState>().Sender,
                Slots = slots,
                Health = health,
                Time = SystemAPI.Time.ElapsedTime,
            }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct AttackJob : IJobEntity
        {
            public ColumnsRecords.ParallelWriter Sender;

            [ReadOnly]
            public ComponentLookup<ColumnsSlot> Slots;

            [ReadOnly]
            public ComponentLookup<ArenaHealth> Health;

            public double Time;

            void Execute(ref ArenaAttack attack, in ColumnsSlot slot)
            {
                if (!Slots.TryGetComponent(attack.Target, out var target)) return;
                if (attack.HitInterval > 0f)
                {
                    if (Health.TryGetComponent(attack.Target, out var targetHealth) && targetHealth.Dead) return;
                    if (!attack.Started)
                    {
                        attack.Started = true;
                        attack.NextHit = Time + attack.FirstHitDelay;
                    }

                    if (Time < attack.NextHit) return;
                    attack.NextHit = Time + attack.HitInterval;
                }

                Sender.SendFrom(slot.Value, target.Value, attack.Channel, attack.Amount);
            }
        }
    }

    [BurstCompile]
    [UpdateInGroup(typeof(PresentationSystemGroup))]
    public partial struct ArenaHealthSystem : ISystem
    {
        public void OnCreate(ref SystemState state) => state.RequireForUpdate<ColumnsState>();

        [BurstCompile]
        public void OnUpdate(ref SystemState state)
        {
            state.Dependency = new ReadJob { View = SystemAPI.GetSingleton<ColumnsState>().View }.ScheduleParallel(state.Dependency);
        }

        [BurstCompile]
        partial struct ReadJob : IJobEntity
        {
            public ColumnView View;

            void Execute(ref ArenaHealth health, in ColumnsSlot slot)
            {
                health.Value = View.Get(slot.Value, health.Lane);
                health.Dead = View.Event(slot.Value, health.DeadEvent);
            }
        }
    }
}
