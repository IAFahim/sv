using System;
using System.Runtime.ExceptionServices;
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
        SystemHandle lifecycle;

        public void OnCreate(ref SystemState state) => lifecycle = ColumnsStepper.Attach(ref state);

        public void OnUpdate(ref SystemState state) =>
            state.WorldUnmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle).Step(ref state, ColumnsClock.RenderFrame);

        public void OnDestroy(ref SystemState state) => ColumnsStepper.Detach(ref state, ColumnsClock.RenderFrame);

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
            var lifecycle = unmanaged.GetExistingUnmanagedSystem<ColumnsStepper>();
            if (lifecycle != SystemHandle.Null)
            {
                unmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle).RetireStaleHost(EntityManager);
            }

            base.OnUpdate();
        }
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    [UpdateAfter(typeof(ColumnsSendGroup))]
    public partial struct ColumnsFixedStepSystem : ISystem
    {
        SystemHandle lifecycle;

        public void OnCreate(ref SystemState state) => lifecycle = ColumnsStepper.Attach(ref state);

        public void OnUpdate(ref SystemState state) =>
            state.WorldUnmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle).Step(ref state, ColumnsClock.FixedStep);

        public void OnDestroy(ref SystemState state) => ColumnsStepper.Detach(ref state, ColumnsClock.FixedStep);
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    [UpdateAfter(typeof(ColumnsFixedStepSystem))]
    public partial class ColumnsEventGroup : ComponentSystemGroup
    {
    }

    [DisableAutoCreation]
    internal partial struct ColumnsStepper : ISystem
    {
        Entity hostEntity;
        Entity configEntity;
        ColumnsWorldConfig hostConfig;
        ColumnsClock hostClock;
        GCHandle hostHandle;
        ColumnsHudPackNames hudNames;
        GCHandle retiredPack;
        NativeArray<Entity> retiredBindings;
        EntityQuery configs;
        EntityQuery spawns;
        EntityQuery despawns;
        EntityQuery orphans;
        EntityQuery bindings;
        EntityQuery survivors;

        public static SystemHandle Attach(ref SystemState state)
        {
            state.GetComponentTypeHandle<ColumnsState>(false);
            return state.World.GetOrCreateSystem<ColumnsStepper>();
        }

        public static void Detach(ref SystemState state, ColumnsClock clock)
        {
            var unmanaged = state.WorldUnmanaged;
            var lifecycle = unmanaged.GetExistingUnmanagedSystem<ColumnsStepper>();
            if (lifecycle != SystemHandle.Null)
            {
                ref var stepper = ref unmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle);
                if (stepper.hostClock == clock)
                {
                    stepper.RetireIfChanged(state.EntityManager, Entity.Null, default, default);
                }
            }
        }

        public static EntityQuery Configs(ref SystemState state, ColumnsClock clock) => clock == ColumnsClock.FixedStep
            ? new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsFixedStep>().Build(ref state)
            : new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig>().WithAbsent<ColumnsFixedStep>().Build(ref state);

        public void OnCreate(ref SystemState state)
        {
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig>().Build(ref state);
            spawns = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTemplate>().WithNone<ColumnsSlotCleanup>().Build(ref state);
            var includeDisabled = EntityQueryOptions.IncludeDisabledEntities;
            despawns = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlotCleanup>().WithAbsent<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
            orphans = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlot>().WithNone<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
            bindings = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlotCleanup>().WithOptions(includeDisabled).Build(ref state);
            survivors = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSlotCleanup, ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
        }

        public void Step(ref SystemState state, ColumnsClock clock)
        {
            var manager = state.EntityManager;
            var entity = ReadConfig(manager, out var config, out var requestedClock);
            RetireIfChanged(manager, entity, config, requestedClock);
            if (entity == Entity.Null || requestedClock != clock)
            {
                return;
            }

            if (hostEntity == Entity.Null)
            {
                CreateHost(manager, entity, config, clock);
            }

            manager.CompleteDependencyBeforeRW<ColumnsState>();
            var host = (ColumnsBurstHost)hostHandle.Target!;
            host.PrepareInputs(state.Dependency);
            var world = host.World;
            if (!despawns.IsEmpty)
            {
                Despawn(manager, world);
            }

            if (!spawns.IsEmpty)
            {
                Spawn(manager, world);
            }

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
            state.Dependency = host.SchedulePrepared();
        }

        public void RetireStaleHost(EntityManager manager)
        {
            if (hostEntity != Entity.Null)
            {
                var entity = ReadConfig(manager, out var config, out var clock);
                RetireIfChanged(manager, entity, config, clock);
            }
        }

        Entity ReadConfig(EntityManager manager, out ColumnsWorldConfig config, out ColumnsClock clock)
        {
            if (configs.IsEmpty)
            {
                config = default;
                clock = default;
                return Entity.Null;
            }

            var entity = configs.GetSingletonEntity();
            config = manager.GetComponentData<ColumnsWorldConfig>(entity);
            clock = manager.HasComponent<ColumnsFixedStep>(entity) ? ColumnsClock.FixedStep : ColumnsClock.RenderFrame;
            return entity;
        }

        void RetireIfChanged(EntityManager manager, Entity nextConfig, ColumnsWorldConfig config, ColumnsClock clock)
        {
            if (hostEntity == Entity.Null || (nextConfig == configEntity && clock == hostClock && MatchesHost(config) && manager.Exists(hostEntity)))
            {
                return;
            }

            manager.CompleteAllTrackedJobs();
            var host = (ColumnsBurstHost)hostHandle.Target!;
            host.PrepareInputs();
            if (!survivors.IsEmpty)
            {
                retiredBindings = survivors.ToEntityArray(Allocator.Persistent);
                retiredBindings.Sort();
                retiredPack = GCHandle.Alloc(host.World.Pack);
            }

            ReleaseHost(manager);
            manager.RemoveComponent<ColumnsTimelineHeld>(bindings);
            manager.RemoveComponent<ColumnsSlot>(bindings);
            manager.RemoveComponent<ColumnsSlotCleanup>(bindings);
        }

        bool MatchesHost(ColumnsWorldConfig config) => config.Pack == hostConfig.Pack && config.Capacity == hostConfig.Capacity &&
            config.Writers == hostConfig.Writers && config.ResolveParts == hostConfig.ResolveParts && config.Kernel == hostConfig.Kernel && config.History == hostConfig.History;

        public void OnDestroy(ref SystemState state)
        {
            if (hostHandle.IsAllocated)
            {
                state.EntityManager.CompleteAllTrackedJobs();
                ReleaseHost(state.EntityManager);
            }

            ForgetRetiredBindings();
        }

        void ReleaseHost(EntityManager manager)
        {
            if (manager.Exists(hostEntity))
            {
                manager.DestroyEntity(hostEntity);
            }

            hostEntity = Entity.Null;
            ((ColumnsBurstHost)hostHandle.Target!).Dispose();
            hostHandle.Free();
            hudNames.Dispose();
        }

        void CreateHost(EntityManager manager, Entity entity, ColumnsWorldConfig config, ColumnsClock clock)
        {
            var pack = PackJson.Read(ColumnsPacks.JsonOf(ref config.Pack.Value)).Compile();
            ColumnsBurstHost? host = null;
            try
            {
                hudNames = ColumnsHudPackNames.Create(pack);
                host = new ColumnsBurstHost(pack, config.Capacity, config.Writers < 1 ? 1 : config.Writers, config.ResolveParts, config.Kernel, true, config.History);
                Rebind(manager, pack);
            }
            catch
            {
                host?.Dispose();
                hudNames.Dispose();
                pack.Dispose();
                throw;
            }

            hostHandle = GCHandle.Alloc(host);
            hostEntity = manager.CreateEntity(typeof(ColumnsState), typeof(ColumnsHostHandle), typeof(ColumnsOutboxQueue), typeof(ColumnsHudPackNames));
            manager.SetName(hostEntity, "sv columns");
            manager.SetComponentData(hostEntity, new ColumnsHostHandle { Value = GCHandle.ToIntPtr(hostHandle) });
            manager.SetComponentData(hostEntity, new ColumnsState { View = host.View, Sender = host.Sender, Sets = host.Sets });
            manager.SetComponentData(hostEntity, host.Outbox);
            manager.SetComponentData(hostEntity, hudNames);
            configEntity = entity;
            hostConfig = config;
            hostClock = clock;
        }

        void Rebind(EntityManager manager, CompiledPack pack)
        {
            if (!retiredPack.IsAllocated)
            {
                return;
            }

            var remap = new ColumnsPackRemap((CompiledPack)retiredPack.Target!, pack);
            for (var i = 0; i < retiredBindings.Length; i++)
            {
                var entity = retiredBindings[i];
                if (!manager.Exists(entity) || !manager.HasComponent<ColumnsTemplate>(entity))
                {
                    continue;
                }

                var template = manager.GetComponentData<ColumnsTemplate>(entity);
                template.Value = remap.Template(template.Value);
                manager.SetComponentData(entity, template);
                if (manager.HasBuffer<ColumnsLaneValue>(entity))
                {
                    var values = manager.GetBuffer<ColumnsLaneValue>(entity);
                    for (var v = 0; v < values.Length; v++)
                    {
                        var value = values[v];
                        value.Lane = remap.Lane(value.Lane);
                        values[v] = value;
                    }
                }
            }

            ForgetRetiredBindings();
        }

        void ForgetRetiredBindings()
        {
            if (retiredPack.IsAllocated)
            {
                retiredPack.Free();
                retiredBindings.Dispose();
            }
        }

        void Despawn(EntityManager manager, ColumnWorld world)
        {
            using var gone = despawns.ToComponentDataArray<ColumnsSlotCleanup>(Allocator.Temp);
            var slots = new NativeArray<int>(gone.Length, Allocator.Temp);
            try
            {
                for (var i = 0; i < gone.Length; i++)
                {
                    slots[i] = gone[i].Value;
                }

                slots.Sort();
                for (var i = 0; i < slots.Length; i++)
                {
                    world.Despawn(slots[i]);
                }
            }
            finally
            {
                slots.Dispose();
            }

            manager.RemoveComponent<ColumnsTimelineHeld>(despawns);
            manager.RemoveComponent<ColumnsSlot>(orphans);
            manager.RemoveComponent<ColumnsSlotCleanup>(despawns);
        }

        void Spawn(EntityManager manager, ColumnWorld world)
        {
            using var entities = spawns.ToEntityArray(Allocator.Temp);
            entities.Sort();
            var components = new ComponentTypeSet(ComponentType.ReadWrite<ColumnsSlot>(), ComponentType.ReadWrite<ColumnsSlotCleanup>());
            var packLanes = world.View.Lanes - 2;
            var templates = world.Pack.TemplateNames.Count;
            ExceptionDispatchInfo? failure = null;
            for (var i = 0; i < entities.Length; i++)
            {
                var entity = entities[i];
                var template = manager.GetComponentData<ColumnsTemplate>(entity).Value;
                if ((uint)template >= (uint)templates)
                {
                    failure ??= ExceptionDispatchInfo.Capture(new ArgumentOutOfRangeException(nameof(template)));
                    continue;
                }

                var values = manager.HasBuffer<ColumnsLaneValue>(entity) ? manager.GetBuffer<ColumnsLaneValue>(entity, true) : default;
                if (values.IsCreated && !LanesFit(values, packLanes))
                {
                    failure ??= ExceptionDispatchInfo.Capture(new ArgumentOutOfRangeException("lane", "only pack lanes can be set"));
                    continue;
                }

                int slot;
                try
                {
                    slot = world.Spawn(template);
                }
                catch (InvalidOperationException e)
                {
                    failure ??= ExceptionDispatchInfo.Capture(e);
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
