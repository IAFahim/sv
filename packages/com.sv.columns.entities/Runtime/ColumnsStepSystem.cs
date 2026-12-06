using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Entities;
using Hash128 = UnityEngine.Hash128;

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

        public void OnDestroy(ref SystemState state) => ColumnsStepper.Detach(ref state, lifecycle, ColumnsClock.RenderFrame);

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

        public void OnDestroy(ref SystemState state) => ColumnsStepper.Detach(ref state, lifecycle, ColumnsClock.FixedStep);
    }

    [UpdateInGroup(typeof(ColumnsFixedStepGroup))]
    [UpdateAfter(typeof(ColumnsFixedStepSystem))]
    public partial class ColumnsEventGroup : ComponentSystemGroup
    {
    }

    internal struct ColumnsTrackedBinding : IComponentData
    {
    }

    internal struct ColumnsSpawnFailure : IComponentData
    {
        public ColumnsTemplate Template;
    }

    [InternalBufferCapacity(4)]
    internal struct ColumnsSpawnFailureLane : IBufferElementData
    {
        public ColumnsLaneValue Value;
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
        Hash128 hostPack;
        GCHandle bindingNames;
        NativeList<ArchetypeChunk> spawnChunks;
        NativeList<Entity> spawnEntities;
        EntityQuery configs;
        EntityQuery spawns;
        EntityQuery despawns;
        EntityQuery orphans;
        EntityQuery bindings;
        EntityQuery templates;
        EntityQuery untracked;
        EntityQuery unbound;

        public static SystemHandle Attach(ref SystemState state)
        {
            state.GetComponentTypeHandle<ColumnsState>(false);
            return state.World.GetOrCreateSystem<ColumnsStepper>();
        }

        public static void Detach(ref SystemState state, SystemHandle lifecycle, ColumnsClock clock)
        {
            var world = state.WorldUnmanaged;
            if (world.IsSystemValid(lifecycle))
            {
                ref var stepper = ref world.GetUnsafeSystemRef<ColumnsStepper>(lifecycle);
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
            templates = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
            untracked = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTemplate>().WithAbsent<ColumnsTrackedBinding>().WithOptions(includeDisabled).Build(ref state);
            unbound = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTrackedBinding>().WithAbsent<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
            bindingNames = GCHandle.Alloc(new ColumnsBindingNames());
            spawnChunks = new NativeList<ArchetypeChunk>(Allocator.Persistent);
            spawnEntities = new NativeList<Entity>(Allocator.Persistent);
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

            if (!unbound.IsEmpty)
            {
                manager.RemoveComponent<ColumnsSpawnFailureLane>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailure>(unbound);
                manager.RemoveComponent<ColumnsTrackedBinding>(unbound);
            }

            if (!untracked.IsEmpty)
            {
                manager.AddComponent<ColumnsTrackedBinding>(untracked);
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
            ((ColumnsBindingNames)bindingNames.Target!).Previous = host.World.Pack;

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

            ((ColumnsBindingNames)bindingNames.Target!).Dispose();
            bindingNames.Free();
            spawnEntities.Dispose();
            spawnChunks.Dispose();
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
            var json = ColumnsPacks.JsonOf(ref config.Pack.Value);
            var packId = Hash128.Compute(json);
            var pack = PackJson.Read(json).Compile();
            ColumnsBurstHost? host = null;
            try
            {
                hudNames = ColumnsHudPackNames.Create(pack);
                host = new ColumnsBurstHost(pack, config.Capacity, config.Writers < 1 ? 1 : config.Writers, config.ResolveParts, config.Kernel, true, config.History);
                Rebind(manager, pack, packId);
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
            hostPack = packId;
        }

        void Rebind(EntityManager manager, CompiledPack pack, Hash128 nextPack)
        {
            var names = (ColumnsBindingNames)bindingNames.Target!;
            if (names.Previous is CompiledPack previous && hostPack != nextPack)
            {
                var remap = new ColumnsPackRemap(previous, pack);
                using var entities = templates.ToEntityArray(Allocator.Temp);
                entities.Sort();
                foreach (var entity in entities)
                {
                    var template = manager.GetComponentData<ColumnsTemplate>(entity);
                    var tracked = manager.HasComponent<ColumnsTrackedBinding>(entity);
                    var values = LaneValues(manager, entity);
                    var reported = FailureMatches(manager, entity, template, values);
                    var originalPack = template.Pack;
                    if (originalPack == hostPack || (originalPack == default && tracked))
                    {
                        names.Remap(remap.Templates, ref template.Value, ref template.MissingName);
                        if (originalPack != default)
                        {
                            template.Pack = nextPack;
                        }

                        manager.SetComponentData(entity, template);
                    }

                    if (values.IsCreated)
                    {
                        var writable = manager.GetBuffer<ColumnsLaneValue>(entity);
                        for (var i = 0; i < values.Length; i++)
                        {
                            var value = values[i];
                            var sourcePack = value.Pack == default ? originalPack : value.Pack;
                            if (sourcePack == hostPack || (sourcePack == default && tracked))
                            {
                                names.Remap(remap.Lanes, ref value.Lane, ref value.MissingName);
                                if (value.Pack != default)
                                {
                                    value.Pack = nextPack;
                                }

                                writable[i] = value;
                            }
                        }
                    }

                    if (reported)
                    {
                        RememberFailure(manager, entity, template, values);
                    }
                }
            }

            names.Previous = null;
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
            spawnChunks.Clear();
            spawns.ToArchetypeChunkList(spawnChunks);
            spawnEntities.Clear();
            var entityType = manager.GetEntityTypeHandle();
            foreach (var chunk in spawnChunks)
            {
                spawnEntities.AddRange(chunk.GetNativeArray(entityType));
            }

            spawnEntities.Sort();
            var components = new ComponentTypeSet(typeof(ColumnsSlot), typeof(ColumnsSlotCleanup));
            var packLanes = world.View.Lanes - 2;
            var templates = world.Pack.TemplateNames.Count;
            foreach (var entity in spawnEntities)
            {
                var template = manager.GetComponentData<ColumnsTemplate>(entity);
                var values = LaneValues(manager, entity);
                var badLane = InvalidLane(values, packLanes, hostPack);
                var templateFits = (uint)template.Value < (uint)templates && BelongsTo(template.Pack, hostPack);
                if (!templateFits || badLane >= 0 || !world.TrySpawn(template.Value, out var slot))
                {
                    if (!FailureMatches(manager, entity, template, values))
                    {
                        ReportSpawnFailure(manager, entity, template, values, templateFits, badLane);
                    }

                    continue;
                }

                if (values.IsCreated)
                {
                    for (var i = 0; i < values.Length; i++)
                    {
                        world.Set(slot, values[i].Lane, values[i].Value);
                    }
                }

                manager.AddComponent(entity, components);
                manager.SetComponentData(entity, new ColumnsSlot { Value = slot });
                manager.SetComponentData(entity, new ColumnsSlotCleanup { Value = slot });
                if (manager.HasComponent<ColumnsSpawnFailure>(entity))
                {
                    manager.RemoveComponent(entity, new ComponentTypeSet(typeof(ColumnsSpawnFailure), typeof(ColumnsSpawnFailureLane)));
                }
            }
        }

        static DynamicBuffer<ColumnsLaneValue> LaneValues(EntityManager manager, Entity entity) =>
            manager.HasBuffer<ColumnsLaneValue>(entity) ? manager.GetBuffer<ColumnsLaneValue>(entity, true) : default;

        static int InvalidLane(DynamicBuffer<ColumnsLaneValue> values, int packLanes, Hash128 pack)
        {
            if (values.IsCreated)
            {
                for (var i = 0; i < values.Length; i++)
                {
                    var value = values[i];
                    if ((uint)value.Lane >= (uint)packLanes || !BelongsTo(value.Pack, pack))
                    {
                        return i;
                    }
                }
            }

            return -1;
        }

        static bool FailureMatches(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values)
        {
            if (!manager.HasComponent<ColumnsSpawnFailure>(entity))
            {
                return false;
            }

            var previous = manager.GetComponentData<ColumnsSpawnFailure>(entity).Template;
            var lanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity, true);
            if (template.Value != previous.Value || template.Pack != previous.Pack || template.MissingName != previous.MissingName ||
                lanes.Length != (values.IsCreated ? values.Length : 0))
            {
                return false;
            }

            for (var i = 0; i < lanes.Length; i++)
            {
                var before = lanes[i].Value;
                var now = values[i];
                if (now.Lane != before.Lane || now.Value != before.Value || now.Pack != before.Pack || now.MissingName != before.MissingName)
                {
                    return false;
                }
            }

            return true;
        }

        void ReportSpawnFailure(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values, bool templateFits, int badLane)
        {
            string reason;
            if (!templateFits)
            {
                reason = BindingProblem("template", template.Value, template.MissingName, template.Pack);
            }
            else if (badLane >= 0)
            {
                var value = values[badLane];
                reason = BindingProblem("lane override", value.Lane, value.MissingName, value.Pack);
            }
            else
            {
                reason = "no slot available for template ID " + template.Value;
            }

            if (!manager.HasComponent<ColumnsSpawnFailure>(entity))
            {
                manager.AddComponent(entity, new ComponentTypeSet(typeof(ColumnsSpawnFailure), typeof(ColumnsSpawnFailureLane)));
                values = LaneValues(manager, entity);
            }

            RememberFailure(manager, entity, template, values);
            UnityEngine.Debug.LogError($"sv columns: {entity} could not spawn: {reason}");
        }

        static bool BelongsTo(Hash128 stamp, Hash128 active) => stamp == default || stamp == active;

        string BindingProblem(string kind, int id, BlobAssetReference<BlobString> missing, Hash128 source)
        {
            if (!BelongsTo(source, hostPack))
            {
                return kind + " ID " + id + " belongs to a different pack";
            }

            return id == -1 && missing.IsCreated
                ? kind + " '" + missing.Value.ToString() + "' is absent from the pack"
                : kind + " ID " + id + " is out of range";
        }

        static void RememberFailure(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values)
        {
            manager.SetComponentData(entity, new ColumnsSpawnFailure { Template = template });
            var lanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity);
            lanes.ResizeUninitialized(values.IsCreated ? values.Length : 0);
            for (var i = 0; i < lanes.Length; i++)
            {
                lanes[i] = new ColumnsSpawnFailureLane { Value = values[i] };
            }
        }
    }
}
