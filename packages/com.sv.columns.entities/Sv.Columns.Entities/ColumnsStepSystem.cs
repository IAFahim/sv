using System;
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

    internal struct ColumnsSpawnFailure : IComponentData
    {
        public ColumnsTemplate Template;
        public Hash128 Pack;
    }

    internal struct ColumnsSpawnWaitingForCapacity : IComponentData
    {
        public int Template;
    }

    [InternalBufferCapacity(4)]
    internal struct ColumnsSpawnFailureLane : IBufferElementData
    {
        public ColumnsLaneValue Binding;
        public int ResolvedLane;
    }

    [InternalBufferCapacity(0)]
    internal struct ColumnsSpawnFailureName : IBufferElementData
    {
        public char Value;
    }

    [DisableAutoCreation]
    internal partial struct ColumnsStepper : ISystem
    {
        struct SpawnCandidate : IComparable<SpawnCandidate>
        {
            public Entity Entity;
            public bool CheckBinding;

            public int CompareTo(SpawnCandidate other) => Entity.CompareTo(other.Entity);
        }

        Entity hostEntity;
        Entity configEntity;
        ColumnsWorldConfig hostConfig;
        ColumnsClock hostClock;
        GCHandle hostHandle;
        ColumnsHudPackNames hudNames;
        Hash128 hostPack;
        Hash128 lastSpawnPack;
        uint lastSpawnVersion;
        NativeList<ArchetypeChunk> spawnChunks;
        NativeList<SpawnCandidate> spawnEntities;
        NativeList<int> resolvedLanes;
        EntityQuery configs;
        EntityQuery spawns;
        EntityQuery despawns;
        EntityQuery orphans;
        EntityQuery bindings;
        EntityQuery unbound;
        EntityQuery unboundNames;

        internal long FailureBindingComparisons { get; private set; }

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
            unbound = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSpawnFailure>().WithAbsent<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
            unboundNames = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsNameChar>().WithAbsent<ColumnsTemplate>()
                .WithOptions(includeDisabled | EntityQueryOptions.IncludePrefab).Build(ref state);
            spawnChunks = new NativeList<ArchetypeChunk>(Allocator.Persistent);
            spawnEntities = new NativeList<SpawnCandidate>(Allocator.Persistent);
            resolvedLanes = new NativeList<int>(Allocator.Persistent);
        }

        public void Step(ref SystemState state, ColumnsClock clock)
        {
            var manager = state.EntityManager;
            var entity = ReadConfig(manager, out var config, out var requestedClock);
            RetireIfChanged(manager, entity, config, requestedClock);
            if (!unboundNames.IsEmpty)
            {
                DropNames(manager);
            }

            if (!unbound.IsEmpty)
            {
                manager.RemoveComponent<ColumnsSpawnWaitingForCapacity>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailureName>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailureLane>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailure>(unbound);
            }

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

            spawnEntities.Dispose();
            spawnChunks.Dispose();
            resolvedLanes.Dispose();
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

        void DropNames(EntityManager manager)
        {
            using var entities = unboundNames.ToEntityArray(Allocator.Temp);
            foreach (var entity in entities)
            {
                if (!manager.HasBuffer<ColumnsLaneValue>(entity))
                {
                    continue;
                }

                var lanes = manager.GetBuffer<ColumnsLaneValue>(entity);
                var kept = 0;
                for (var i = 0; i < lanes.Length; i++)
                {
                    if (!lanes[i].Name.IsSet)
                    {
                        lanes[kept++] = lanes[i];
                    }
                }

                if (kept == 0)
                {
                    manager.RemoveComponent<ColumnsLaneValue>(entity);
                }
                else
                {
                    lanes.ResizeUninitialized(kept);
                }
            }

            manager.RemoveComponent<ColumnsNameChar>(unboundNames);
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

        void CollectSpawns(EntityManager manager, bool hasCapacity)
        {
            spawnChunks.Clear();
            spawns.ToArchetypeChunkList(spawnChunks);
            spawnEntities.Clear();
            var entityType = manager.GetEntityTypeHandle();
            var templates = manager.GetComponentTypeHandle<ColumnsTemplate>(true);
            var lanes = manager.GetBufferTypeHandle<ColumnsLaneValue>(true);
            var names = manager.GetBufferTypeHandle<ColumnsNameChar>(true);
            var failures = manager.GetComponentTypeHandle<ColumnsSpawnFailure>(true);
            var waiting = manager.GetComponentTypeHandle<ColumnsSpawnWaitingForCapacity>(true);
            var packChanged = lastSpawnPack != hostPack;
            foreach (var chunk in spawnChunks)
            {
                var checkBinding = packChanged || !chunk.Has(ref failures) || chunk.DidOrderChange(lastSpawnVersion) ||
                    chunk.DidChange(ref templates, lastSpawnVersion) || chunk.DidChange(ref lanes, lastSpawnVersion) ||
                    chunk.DidChange(ref names, lastSpawnVersion);
                if (checkBinding || (hasCapacity && chunk.Has(ref waiting)))
                {
                    foreach (var entity in chunk.GetNativeArray(entityType))
                    {
                        spawnEntities.Add(new SpawnCandidate { Entity = entity, CheckBinding = checkBinding });
                    }
                }
            }

            lastSpawnPack = hostPack;
            lastSpawnVersion = manager.GlobalSystemVersion;
            spawnEntities.Sort();
        }

        void Spawn(EntityManager manager, ColumnWorld world)
        {
            manager.CompleteDependencyBeforeRO<ColumnsTemplate>();
            manager.CompleteDependencyBeforeRO<ColumnsLaneValue>();
            manager.CompleteDependencyBeforeRO<ColumnsNameChar>();
            CollectSpawns(manager, world.Count < world.Capacity);
            var ownership = new ComponentTypeSet(typeof(ColumnsSlot), typeof(ColumnsSlotCleanup));
            var failureComponents = new ComponentTypeSet(typeof(ColumnsSpawnFailure), typeof(ColumnsSpawnFailureLane), typeof(ColumnsSpawnFailureName));
            var pack = world.Pack;
            foreach (var candidate in spawnEntities)
            {
                var entity = candidate.Entity;
                var hasFailure = manager.HasComponent<ColumnsSpawnFailure>(entity);
                if (hasFailure)
                {
                    var failure = manager.GetComponentData<ColumnsSpawnFailure>(entity);
                    if (failure.Pack == hostPack && (!candidate.CheckBinding || BindingMatches(manager, entity, failure.Template)))
                    {
                        RetryCapacity(manager, world, entity, ownership, failureComponents);
                        continue;
                    }
                }

                var template = manager.GetComponentData<ColumnsTemplate>(entity);
                var names = Names(manager, entity);
                var values = LaneValues(manager, entity);
                var templateId = template.Name.IsSet ? pack.FindTemplate(template.Name.Read(names), template.Value) : template.Value;
                var templateFits = (uint)templateId < (uint)pack.TemplateNames.Count;
                var badLane = templateFits ? ResolveLanes(values, names, pack) : -1;
                if (!templateFits || badLane >= 0 || !world.TrySpawn(templateId, out var slot))
                {
                    ReportSpawnFailure(manager, entity, template, values, names, templateFits, badLane, templateId, hasFailure, failureComponents);
                    continue;
                }

                for (var i = 0; i < resolvedLanes.Length; i++)
                {
                    world.Set(slot, resolvedLanes[i], values[i].Value);
                }

                BindSlot(manager, entity, slot, ownership);
                if (hasFailure)
                {
                    ClearFailure(manager, entity, failureComponents);
                }
            }
        }

        static void RetryCapacity(EntityManager manager, ColumnWorld world, Entity entity, ComponentTypeSet ownership, ComponentTypeSet failureComponents)
        {
            if (world.Count == world.Capacity || !manager.HasComponent<ColumnsSpawnWaitingForCapacity>(entity) ||
                !world.TrySpawn(manager.GetComponentData<ColumnsSpawnWaitingForCapacity>(entity).Template, out var slot))
            {
                return;
            }

            foreach (var lane in manager.GetBuffer<ColumnsSpawnFailureLane>(entity, true))
            {
                world.Set(slot, lane.ResolvedLane, lane.Binding.Value);
            }

            BindSlot(manager, entity, slot, ownership);
            ClearFailure(manager, entity, failureComponents);
        }

        static void BindSlot(EntityManager manager, Entity entity, int slot, ComponentTypeSet ownership)
        {
            manager.AddComponent(entity, ownership);
            manager.SetComponentData(entity, new ColumnsSlot { Value = slot });
            manager.SetComponentData(entity, new ColumnsSlotCleanup { Value = slot });
        }

        static void ClearFailure(EntityManager manager, Entity entity, ComponentTypeSet failureComponents)
        {
            manager.RemoveComponent<ColumnsSpawnWaitingForCapacity>(entity);
            manager.RemoveComponent(entity, failureComponents);
        }

        static DynamicBuffer<ColumnsLaneValue> LaneValues(EntityManager manager, Entity entity) =>
            manager.HasBuffer<ColumnsLaneValue>(entity) ? manager.GetBuffer<ColumnsLaneValue>(entity, true) : default;

        static DynamicBuffer<ColumnsNameChar> Names(EntityManager manager, Entity entity) =>
            manager.HasBuffer<ColumnsNameChar>(entity) ? manager.GetBuffer<ColumnsNameChar>(entity, true) : default;

        int ResolveLanes(DynamicBuffer<ColumnsLaneValue> values, DynamicBuffer<ColumnsNameChar> names, CompiledPack pack)
        {
            resolvedLanes.Clear();
            var length = values.IsCreated ? values.Length : 0;
            for (var i = 0; i < length; i++)
            {
                var value = values[i];
                var lane = value.Name.IsSet ? pack.FindLane(value.Name.Read(names), value.Lane) : value.Lane;
                if ((uint)lane >= (uint)(pack.LaneNames.Count - 2))
                {
                    return i;
                }

                resolvedLanes.Add(lane);
            }

            return -1;
        }

        bool BindingMatches(EntityManager manager, Entity entity, ColumnsTemplate previous)
        {
            FailureBindingComparisons++;
            var template = manager.GetComponentData<ColumnsTemplate>(entity);
            var values = LaneValues(manager, entity);
            var names = Names(manager, entity);
            var savedLanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity, true);
            var savedNames = manager.GetBuffer<ColumnsSpawnFailureName>(entity, true).Reinterpret<ColumnsNameChar>();
            if (savedLanes.Length != (values.IsCreated ? values.Length : 0) ||
                !SameBinding(template.Value, template.Name, names, previous.Value, previous.Name, savedNames))
            {
                return false;
            }

            for (var i = 0; i < savedLanes.Length; i++)
            {
                var before = savedLanes[i].Binding;
                var now = values[i];
                if (now.Value != before.Value || !SameBinding(now.Lane, now.Name, names, before.Lane, before.Name, savedNames))
                {
                    return false;
                }
            }

            return true;
        }

        static bool SameBinding(int id, ColumnsName name, DynamicBuffer<ColumnsNameChar> names,
            int savedId, ColumnsName savedName, DynamicBuffer<ColumnsNameChar> savedNames) =>
            name.IsSet == savedName.IsSet && (name.IsSet ? name.Read(names).SequenceEqual(savedName.Read(savedNames)) : id == savedId);

        void ReportSpawnFailure(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values,
            DynamicBuffer<ColumnsNameChar> names, bool templateFits, int badLane, int templateId, bool hasFailure, ComponentTypeSet failureComponents)
        {
            var waitingForCapacity = templateFits && badLane < 0;
            string reason;
            if (!templateFits)
            {
                reason = BindingProblem("template", template.Value, template.Name, names);
            }
            else if (badLane >= 0)
            {
                var value = values[badLane];
                reason = BindingProblem("lane override", value.Lane, value.Name, names);
            }
            else
            {
                reason = "no slot available for template ID " + templateId;
            }

            if (!hasFailure)
            {
                manager.AddComponent(entity, failureComponents);
            }

            if (waitingForCapacity)
            {
                manager.AddComponent<ColumnsSpawnWaitingForCapacity>(entity);
                manager.SetComponentData(entity, new ColumnsSpawnWaitingForCapacity { Template = templateId });
            }
            else
            {
                manager.RemoveComponent<ColumnsSpawnWaitingForCapacity>(entity);
            }

            manager.SetComponentData(entity, new ColumnsSpawnFailure { Template = template, Pack = hostPack });
            values = LaneValues(manager, entity);
            names = Names(manager, entity);
            var savedLanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity);
            var previousLaneCount = savedLanes.Length;
            savedLanes.ResizeUninitialized(values.IsCreated ? values.Length : 0);
            for (var i = 0; i < savedLanes.Length; i++)
            {
                savedLanes[i] = new ColumnsSpawnFailureLane { Binding = values[i], ResolvedLane = waitingForCapacity ? resolvedLanes[i] : -1 };
            }

            if (savedLanes.Length < previousLaneCount)
            {
                savedLanes.TrimExcess();
            }

            var savedNames = manager.GetBuffer<ColumnsSpawnFailureName>(entity).Reinterpret<ColumnsNameChar>();
            var previousNameLength = savedNames.Length;
            if (names.IsCreated)
            {
                savedNames.CopyFrom(names);
            }
            else
            {
                savedNames.Clear();
            }

            if (savedNames.Length < previousNameLength)
            {
                savedNames.TrimExcess();
            }

            UnityEngine.Debug.LogError($"sv columns: {entity} could not spawn: {reason}");
        }

        static string BindingProblem(string kind, int id, ColumnsName name, DynamicBuffer<ColumnsNameChar> names) =>
            name.IsSet
                ? kind + " '" + name.Read(names).ToString() + "' is absent from the pack"
                : kind + " ID " + id + " is out of range";
    }
}
