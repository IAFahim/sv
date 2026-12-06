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
        public bool CanRetry;
    }

    [InternalBufferCapacity(4)]
    internal struct ColumnsSpawnFailureLane : IBufferElementData
    {
        public ColumnsLaneValue Value;
    }

    [InternalBufferCapacity(32)]
    internal struct ColumnsSpawnFailureName : IBufferElementData
    {
        public char Value;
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
        NativeList<ArchetypeChunk> spawnChunks;
        NativeList<Entity> spawnEntities;
        EntityQuery configs;
        EntityQuery spawns;
        EntityQuery despawns;
        EntityQuery orphans;
        EntityQuery bindings;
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
            unbound = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsSpawnFailure>().WithAbsent<ColumnsTemplate>().WithOptions(includeDisabled).Build(ref state);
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
                manager.RemoveComponent<ColumnsSpawnFailureName>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailureLane>(unbound);
                manager.RemoveComponent<ColumnsSpawnFailure>(unbound);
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
            var failureComponents = new ComponentTypeSet(typeof(ColumnsSpawnFailure), typeof(ColumnsSpawnFailureLane), typeof(ColumnsSpawnFailureName));
            var pack = world.Pack;
            foreach (var entity in spawnEntities)
            {
                var names = manager.HasBuffer<ColumnsNameChar>(entity)
                    ? manager.GetBuffer<ColumnsNameChar>(entity)
                    : manager.AddBuffer<ColumnsNameChar>(entity);
                var template = manager.GetComponentData<ColumnsTemplate>(entity);
                var values = LaneValues(manager, entity);
                var knownFailure = FailureMatches(manager, entity, template, values, names, out var canRetry);
                if (knownFailure && !canRetry)
                {
                    continue;
                }

                var templateFits = true;
                var badLane = -1;
                if (!knownFailure)
                {
                    templateFits = ResolveBinding(names, pack, false, ref template.Value, ref template.Pack, ref template.Name, out var changed);
                    if (changed)
                    {
                        manager.SetComponentData(entity, template);
                    }

                    badLane = ResolveLanes(names, values, pack);
                }

                if (!templateFits || badLane >= 0 || !world.TrySpawn(template.Value, out var slot))
                {
                    if (!knownFailure)
                    {
                        ReportSpawnFailure(manager, entity, template, values, names, templateFits, badLane, failureComponents);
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
                    manager.RemoveComponent(entity, failureComponents);
                }
            }
        }

        static DynamicBuffer<ColumnsLaneValue> LaneValues(EntityManager manager, Entity entity) =>
            manager.HasBuffer<ColumnsLaneValue>(entity) ? manager.GetBuffer<ColumnsLaneValue>(entity) : default;

        bool ResolveBinding(DynamicBuffer<ColumnsNameChar> names, CompiledPack pack, bool lane,
            ref int id, ref Hash128 stamp, ref ColumnsName name, out bool changed)
        {
            var candidates = lane ? pack.LaneNames : pack.TemplateNames;
            var count = lane ? candidates.Count - 2 : candidates.Count;
            changed = false;
            if (name.IsSet)
            {
                var text = name.Read(names);
                var resolved = lane ? pack.FindLane(text, id) : pack.FindTemplate(text, id);
                changed = id != resolved || stamp != hostPack;
                id = resolved;
                stamp = hostPack;
            }
            else if (BelongsTo(stamp, hostPack) && (uint)id < (uint)count)
            {
                name = ColumnsName.Append(names, candidates[id]);
                stamp = hostPack;
                changed = true;
            }

            return BelongsTo(stamp, hostPack) && (uint)id < (uint)count;
        }

        int ResolveLanes(DynamicBuffer<ColumnsNameChar> names, DynamicBuffer<ColumnsLaneValue> values, CompiledPack pack)
        {
            var badLane = -1;
            if (values.IsCreated)
            {
                for (var i = 0; i < values.Length; i++)
                {
                    var value = values[i];
                    if (!ResolveBinding(names, pack, true, ref value.Lane, ref value.Pack, ref value.Name, out var changed) && badLane < 0)
                    {
                        badLane = i;
                    }

                    if (changed)
                    {
                        values[i] = value;
                    }
                }
            }

            return badLane;
        }

        bool FailureMatches(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values,
            DynamicBuffer<ColumnsNameChar> names, out bool canRetry)
        {
            canRetry = false;
            if (!manager.HasComponent<ColumnsSpawnFailure>(entity))
            {
                return false;
            }

            var failure = manager.GetComponentData<ColumnsSpawnFailure>(entity);
            var previous = failure.Template;
            var lanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity, true);
            if (failure.Pack != hostPack || template.Value != previous.Value || template.Pack != previous.Pack || !template.Name.SameRange(previous.Name) ||
                lanes.Length != (values.IsCreated ? values.Length : 0))
            {
                return false;
            }

            for (var i = 0; i < lanes.Length; i++)
            {
                var before = lanes[i].Value;
                var now = values[i];
                if (now.Lane != before.Lane || now.Value != before.Value || now.Pack != before.Pack || !now.Name.SameRange(before.Name))
                {
                    return false;
                }
            }

            var savedNames = manager.GetBuffer<ColumnsSpawnFailureName>(entity, true);
            if (savedNames.Length != names.Length)
            {
                return false;
            }

            for (var i = 0; i < savedNames.Length; i++)
            {
                if (savedNames[i].Value != names[i].Value)
                {
                    return false;
                }
            }

            canRetry = failure.CanRetry;
            return true;
        }

        void ReportSpawnFailure(EntityManager manager, Entity entity, ColumnsTemplate template, DynamicBuffer<ColumnsLaneValue> values,
            DynamicBuffer<ColumnsNameChar> names, bool templateFits, int badLane, ComponentTypeSet failureComponents)
        {
            string reason;
            if (!templateFits)
            {
                reason = BindingProblem("template", template.Value, template.Name, names, template.Pack);
            }
            else if (badLane >= 0)
            {
                var value = values[badLane];
                reason = BindingProblem("lane override", value.Lane, value.Name, names, value.Pack);
            }
            else
            {
                reason = "no slot available for template ID " + template.Value;
            }

            if (!manager.HasComponent<ColumnsSpawnFailure>(entity))
            {
                manager.AddComponent(entity, failureComponents);
                values = LaneValues(manager, entity);
                names = manager.GetBuffer<ColumnsNameChar>(entity, true);
            }

            RememberFailure(manager, entity, new ColumnsSpawnFailure { Template = template, Pack = hostPack, CanRetry = templateFits && badLane < 0 }, values, names);
            UnityEngine.Debug.LogError($"sv columns: {entity} could not spawn: {reason}");
        }

        static bool BelongsTo(Hash128 stamp, Hash128 active) => stamp == default || stamp == active;

        string BindingProblem(string kind, int id, ColumnsName name, DynamicBuffer<ColumnsNameChar> names, Hash128 source)
        {
            if (!BelongsTo(source, hostPack))
            {
                return kind + " ID " + id + " belongs to a different pack";
            }

            return name.IsSet
                ? kind + " '" + name.Read(names).ToString() + "' is absent from the pack"
                : kind + " ID " + id + " is out of range";
        }

        static void RememberFailure(EntityManager manager, Entity entity, ColumnsSpawnFailure failure, DynamicBuffer<ColumnsLaneValue> values,
            DynamicBuffer<ColumnsNameChar> names)
        {
            manager.SetComponentData(entity, failure);
            var lanes = manager.GetBuffer<ColumnsSpawnFailureLane>(entity);
            lanes.ResizeUninitialized(values.IsCreated ? values.Length : 0);
            for (var i = 0; i < lanes.Length; i++)
            {
                lanes[i] = new ColumnsSpawnFailureLane { Value = values[i] };
            }

            manager.GetBuffer<ColumnsSpawnFailureName>(entity).Reinterpret<ColumnsNameChar>().CopyFrom(names);
        }
    }
}
