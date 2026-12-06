using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities
{
    public enum ColumnsClock
    {
        RenderFrame,
        FixedStep,
    }

    [UpdateInGroup(typeof(SimulationSystemGroup), OrderLast = true)]
    public partial struct ColumnsStepSystem : ISystem
    {
        ColumnsStepper stepper;

        public void OnCreate(ref SystemState state) => stepper.Create(ref state, ColumnsClock.RenderFrame);

        public void OnUpdate(ref SystemState state) => stepper.Update(ref state);

        public void OnDestroy(ref SystemState state) => stepper.Destroy(ref state);

        public static ColumnsBurstHost HostOf(EntityManager manager, Entity entity) =>
            (ColumnsBurstHost)GCHandle.FromIntPtr(manager.GetComponentData<ColumnsHostHandle>(entity).Value).Target!;
    }

    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup), OrderLast = true)]
    public partial class ColumnsFixedStepGroup : ComponentSystemGroup
    {
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    public partial class ColumnsSendGroup : ComponentSystemGroup
    {
        protected override void OnUpdate()
        {
            var unmanaged = World.Unmanaged;
            var step = unmanaged.GetExistingUnmanagedSystem<ColumnsFixedStepSystem>();
            if (step != SystemHandle.Null)
            {
                ref var state = ref unmanaged.ResolveSystemStateRef(step);
                unmanaged.GetUnsafeSystemRef<ColumnsFixedStepSystem>(step).DropStaleHost(ref state);
            }

            base.OnUpdate();
        }
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    [UpdateAfter(typeof(ColumnsSendGroup))]
    public partial struct ColumnsFixedStepSystem : ISystem
    {
        ColumnsStepper stepper;

        public void OnCreate(ref SystemState state) => stepper.Create(ref state, ColumnsClock.FixedStep);

        public void OnUpdate(ref SystemState state) => stepper.Update(ref state);

        public void OnDestroy(ref SystemState state) => stepper.Destroy(ref state);

        internal void DropStaleHost(ref SystemState state) => stepper.DropStaleHost(ref state);
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    [UpdateAfter(typeof(ColumnsFixedStepSystem))]
    public partial class ColumnsEventGroup : ComponentSystemGroup
    {
    }

    internal struct ColumnsStepper
    {
        Entity hostEntity;
        Entity configEntity;
        ColumnsWorldConfig hostConfig;
        EntityQuery configs;
        EntityQuery spawns;
        EntityQuery despawns;
        EntityQuery orphans;
        EntityQuery bindings;

        public static EntityQuery Configs(ref SystemState state, ColumnsClock clock) => clock == ColumnsClock.FixedStep
            ? new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsFixedStep>().Build(ref state)
            : new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig>().WithAbsent<ColumnsFixedStep>().Build(ref state);

        public void Create(ref SystemState state, ColumnsClock clock)
        {
            configs = Configs(ref state, clock);
            spawns = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTemplate>().WithNone<ColumnsSlotCleanup>().Build(ref state);
            despawns = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlotCleanup>().WithNone<ColumnsTemplate>().Build(ref state);
            orphans = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlot>().WithNone<ColumnsTemplate>().Build(ref state);
            bindings = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlotCleanup>().Build(ref state);
            state.GetComponentTypeHandle<ColumnsState>(false);
        }

        public void Update(ref SystemState state)
        {
            var manager = state.EntityManager;
            DropStaleHost(ref state);
            if (hostEntity == Entity.Null)
            {
                if (configs.IsEmpty)
                {
                    return;
                }

                var entity = configs.GetSingletonEntity();
                CreateHost(manager, entity, manager.GetComponentData<ColumnsWorldConfig>(entity));
            }

            manager.CompleteDependencyBeforeRW<ColumnsState>();
            var host = ColumnsStepSystem.HostOf(manager, hostEntity);
            host.Complete();
            if (!despawns.IsEmpty)
            {
                Despawn(manager, host.World);
            }

            if (!spawns.IsEmpty)
            {
                Spawn(manager, host.World);
            }

            var world = host.World;
            manager.SetComponentData(hostEntity, new ColumnsState
            {
                View = host.View,
                Sender = host.Sender,
                Sets = host.Sets,
                Frame = world.Frame,
                Dropped = world.Dropped,
                BurstBucket = host.BucketRanBurst,
                BurstResolve = host.ResolveRanBurst,
            });
            state.Dependency = host.Schedule(state.Dependency);
        }

        public void DropStaleHost(ref SystemState state)
        {
            if (hostEntity == Entity.Null)
            {
                return;
            }

            var manager = state.EntityManager;
            if (!configs.IsEmpty && configs.GetSingletonEntity() == configEntity && MatchesHost(manager.GetComponentData<ColumnsWorldConfig>(configEntity)))
            {
                return;
            }

            Destroy(ref state);
            manager.RemoveComponent<ColumnsSlot>(bindings);
            manager.RemoveComponent<ColumnsSlotCleanup>(bindings);
        }

        bool MatchesHost(ColumnsWorldConfig config) => config.Pack == hostConfig.Pack && config.Capacity == hostConfig.Capacity &&
            config.Writers == hostConfig.Writers && config.ResolveParts == hostConfig.ResolveParts && config.Kernel == hostConfig.Kernel && config.History == hostConfig.History;

        public void Destroy(ref SystemState state)
        {
            if (hostEntity == Entity.Null)
            {
                return;
            }

            var manager = state.EntityManager;
            var entity = hostEntity;
            hostEntity = Entity.Null;
            if (!manager.Exists(entity) || !manager.HasComponent<ColumnsHostHandle>(entity))
            {
                return;
            }

            manager.CompleteDependencyBeforeRW<ColumnsState>();
            var pointer = manager.GetComponentData<ColumnsHostHandle>(entity).Value;
            manager.DestroyEntity(entity);
            if (pointer == System.IntPtr.Zero)
            {
                return;
            }

            var handle = GCHandle.FromIntPtr(pointer);
            (handle.Target as ColumnsBurstHost)?.Dispose();
            handle.Free();
        }

        void CreateHost(EntityManager manager, Entity entity, ColumnsWorldConfig config)
        {
            var pack = PackJson.Read(ColumnsPacks.JsonOf(ref config.Pack.Value)).Compile();
            ColumnsBurstHost host;
            try
            {
                host = new ColumnsBurstHost(pack, config.Capacity, config.Writers < 1 ? 1 : config.Writers, config.ResolveParts, config.Kernel, true, config.History);
            }
            catch
            {
                pack.Dispose();
                throw;
            }

            hostEntity = manager.CreateEntity(typeof(ColumnsState), typeof(ColumnsHostHandle), typeof(ColumnsOutboxQueue));
            manager.SetName(hostEntity, "sv columns");
            manager.SetComponentData(hostEntity, new ColumnsHostHandle { Value = GCHandle.ToIntPtr(GCHandle.Alloc(host)) });
            manager.SetComponentData(hostEntity, new ColumnsState { View = host.View, Sender = host.Sender, Sets = host.Sets });
            manager.SetComponentData(hostEntity, host.Outbox);
            configEntity = entity;
            hostConfig = config;
        }

        void Despawn(EntityManager manager, ColumnWorld world)
        {
            var gone = despawns.ToComponentDataArray<ColumnsSlotCleanup>(Allocator.Temp);
            var slots = new NativeArray<int>(gone.Length, Allocator.Temp);
            for (var i = 0; i < gone.Length; i++)
            {
                slots[i] = gone[i].Value;
            }

            slots.Sort();
            for (var i = 0; i < slots.Length; i++)
            {
                world.Despawn(slots[i]);
            }

            manager.RemoveComponent<ColumnsSlot>(orphans);
            manager.RemoveComponent<ColumnsSlotCleanup>(despawns);
        }

        void Spawn(EntityManager manager, ColumnWorld world)
        {
            using var entities = spawns.ToEntityArray(Allocator.Temp);
            entities.Sort();
            var components = new ComponentTypeSet(ComponentType.ReadWrite<ColumnsSlot>(), ComponentType.ReadWrite<ColumnsSlotCleanup>());
            var packLanes = world.View.Lanes - 2;
            System.Runtime.ExceptionServices.ExceptionDispatchInfo? failure = null;
            for (var i = 0; i < entities.Length; i++)
            {
                var entity = entities[i];
                var values = manager.HasBuffer<ColumnsLaneValue>(entity) ? manager.GetBuffer<ColumnsLaneValue>(entity, true) : default;
                if (values.IsCreated && !LanesFit(values, packLanes))
                {
                    failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(new System.ArgumentOutOfRangeException("lane", "only pack lanes can be set"));
                    continue;
                }

                int slot;
                try
                {
                    slot = world.Spawn(manager.GetComponentData<ColumnsTemplate>(entity).Value);
                }
                catch (System.InvalidOperationException e)
                {
                    failure ??= System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e);
                    continue;
                }

                if (values.IsCreated)
                {
                    for (var v = 0; v < values.Length; v++)
                    {
                        world.Set(slot, values[v].Lane, values[v].Value);
                    }
                }

                manager.AddComponent(entity, components);
                manager.SetComponentData(entity, new ColumnsSlot { Value = slot });
                manager.SetComponentData(entity, new ColumnsSlotCleanup { Value = slot });
            }

            failure?.Throw();
        }

        static bool LanesFit(DynamicBuffer<ColumnsLaneValue> values, int packLanes)
        {
            for (var v = 0; v < values.Length; v++)
            {
                if ((uint)values[v].Lane >= (uint)packLanes)
                {
                    return false;
                }
            }

            return true;
        }
    }
}
