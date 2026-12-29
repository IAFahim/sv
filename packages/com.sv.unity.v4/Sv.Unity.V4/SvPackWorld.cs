using System;
using System.Runtime.InteropServices;
using Sv.Host;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Unity
{
    public interface ISvPackSource
    {
        string Pack { get; }

        string Templates { get; }

        int Template(string name);

        ISvWorld Create(HostOptions options);
    }

    public struct SvTemplate : IComponentData
    {
        public FixedString64Bytes Name;
        public FixedString128Bytes Pack;
    }

    public struct SvWorldOwned : ICleanupComponentData
    {
        public IntPtr Value;
    }

    public static class SvPackWorlds
    {
        public static Entity Own(EntityManager manager, ISvWorld world, Entity config)
        {
            SvEntities.Publish(manager, world, config);
            manager.AddComponentData(config, new SvWorldOwned { Value = manager.GetComponentData<SvWorldHandle>(config).Value });
            return config;
        }

        public static void Release(IntPtr owned)
        {
            if (owned == IntPtr.Zero)
            {
                return;
            }

            var handle = GCHandle.FromIntPtr(owned);
            (handle.Target as ISvWorld)?.Dispose();
            handle.Free();
        }

        public static HostOptions OptionsOf(in SvWorldConfig config) =>
            new HostOptions { EntityCapacity = config.Capacity, Workers = config.Workers, Parts = config.Parts };

        internal static EntityQueryBuilder OccupiedQuery() =>
            new EntityQueryBuilder(Allocator.Temp).WithAny<SvWorldHandle, SvWorldOwned>().WithOptions(EntityQueryOptions.IncludeDisabledEntities);

        internal static Entity SelectConfig(EntityManager manager, EntityQuery configs, out bool duplicates)
        {
            duplicates = false;
            var count = configs.CalculateEntityCount();
            if (count == 0)
            {
                return Entity.Null;
            }

            if (count == 1)
            {
                var config = configs.GetSingletonEntity();
                return manager.GetComponentData<SvWorldConfig>(config).Pack.IsEmpty ? Entity.Null : config;
            }

            var selected = Entity.Null;
            var candidates = configs.ToEntityArray(Allocator.Temp);
            foreach (var config in candidates)
            {
                if (manager.GetComponentData<SvWorldConfig>(config).Pack.IsEmpty)
                {
                    continue;
                }

                if (selected != Entity.Null)
                {
                    duplicates = true;
                    return Entity.Null;
                }

                selected = config;
            }

            return selected;
        }
    }

    [UpdateInGroup(typeof(InitializationSystemGroup), OrderLast = true)]
    [UpdateAfter(typeof(SvWorldReleaseSystem))]
    public partial struct SvPackWorldSystem<TSource> : ISystem
        where TSource : struct, ISvPackSource
    {
        EntityQuery configs;
        EntityQuery occupied;
        EntityQuery pending;
        FixedString128Bytes pack;

        public long Created;

        public long Spawned;

        public long Refused;

        public void OnCreate(ref SystemState state)
        {
            pack = new FixedString128Bytes(default(TSource).Pack);
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldConfig>().Build(ref state);
            occupied = SvPackWorlds.OccupiedQuery().Build(ref state);
            pending = new EntityQueryBuilder(Allocator.Temp).WithAll<SvTemplate>().WithAbsent<SvSlot>().Build(ref state);
            state.RequireForUpdate(configs);
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var configEntity = SvPackWorlds.SelectConfig(manager, configs, out _);
            if (configEntity == Entity.Null)
            {
                return;
            }

            var config = manager.GetComponentData<SvWorldConfig>(configEntity);
            if (config.Pack != pack)
            {
                return;
            }

            if (!manager.HasComponent<SvWorldHandle>(configEntity))
            {
                if (!occupied.IsEmptyIgnoreFilter)
                {
                    return;
                }

                SvHandles.ClearBindings(manager);
                SvPackWorlds.Own(manager, default(TSource).Create(SvPackWorlds.OptionsOf(config)), configEntity);
                Created++;
            }

            if (pending.IsEmptyIgnoreFilter || !manager.HasComponent<SvWorldOwned>(configEntity))
            {
                return;
            }

            var world = SvEntities.WorldOf(manager.GetComponentData<SvWorldHandle>(configEntity));
            if (world != null && !world.IsDisposed)
            {
                SpawnPending(manager, world);
            }
        }

        void SpawnPending(EntityManager manager, ISvWorld world)
        {
            var source = default(TSource);
            var entities = pending.ToEntityArray(Allocator.Temp);
            entities.Sort();
            var frameReadersCompleted = false;
            for (var at = 0; at < entities.Length; at++)
            {
                var binding = manager.GetComponentData<SvTemplate>(entities[at]);
                if (!binding.Pack.IsEmpty && binding.Pack != pack)
                {
                    continue;
                }

                var name = binding.Name.ToString();
                var template = source.Template(name);
                if (template < 0)
                {
                    manager.RemoveComponent<SvTemplate>(entities[at]);
                    Refused++;
                    UnityEngine.Debug.LogError($"sv: {manager.GetName(entities[at])} {entities[at]} asks for template '{name}', which pack {source.Pack} does not have. Its templates: {source.Templates}. Fix the Template on its SvSlotAuthoring.");
                    continue;
                }

                if (!frameReadersCompleted)
                {
                    manager.CompleteDependencyBeforeRW<SvFrame>();
                    frameReadersCompleted = true;
                }

                SvEntities.AttachAfterFrameDependency(manager, entities[at], world, template);
                Spawned++;
            }
        }
    }

    [UpdateInGroup(typeof(InitializationSystemGroup), OrderLast = true)]
    public partial struct SvWorldReleaseSystem : ISystem, ISystemStartStop
    {
        EntityQuery orphans;
        EntityQuery owned;
        EntityQuery configs;
        EntityQuery occupied;
        bool reportedConflict;

        public long Released;

        public void OnCreate(ref SystemState state)
        {
            orphans = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldOwned>().WithAbsent<SvWorldConfig>().WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
            owned = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldOwned>().WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldConfig>().Build(ref state);
            occupied = SvPackWorlds.OccupiedQuery().Build(ref state);
            state.RequireForUpdate(new EntityQueryBuilder(Allocator.Temp).WithAny<SvWorldConfig, SvWorldOwned>().WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state));
        }

        public void OnStartRunning(ref SystemState state)
        {
        }

        public void OnStopRunning(ref SystemState state) => reportedConflict = false;

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            if (!orphans.IsEmptyIgnoreFilter)
            {
                manager.CompleteDependencyBeforeRW<SvFrame>();
                SvHandles.ClearBindings(manager);
                ReleaseAll(manager, orphans);
                manager.RemoveComponent<SvFrame>(orphans);
                manager.RemoveComponent<SvWorldHandle>(orphans);
                manager.RemoveComponent<SvWorldOwned>(orphans);
            }

            var config = SvPackWorlds.SelectConfig(manager, configs, out var duplicates);
            var conflict = duplicates || (config != Entity.Null && !manager.HasComponent<SvWorldHandle>(config) && !occupied.IsEmptyIgnoreFilter);
            if (conflict && !reportedConflict)
            {
                UnityEngine.Debug.LogError("More than one authored sv world, or an authored world and a world published from code, is configured in this ECS world. Keep one sv world per ECS world.");
            }

            reportedConflict = conflict;
        }

        public void OnDestroy(ref SystemState state)
        {
            if (!owned.IsEmptyIgnoreFilter)
            {
                var manager = state.EntityManager;
                manager.CompleteDependencyBeforeRW<SvFrame>();
                ReleaseAll(manager, owned);
            }
        }

        void ReleaseAll(EntityManager manager, EntityQuery query)
        {
            var entities = query.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < entities.Length; at++)
            {
                var world = manager.GetComponentData<SvWorldOwned>(entities[at]);
                SvPackWorlds.Release(world.Value);
                manager.SetComponentData(entities[at], new SvWorldOwned { Value = IntPtr.Zero });
                if (manager.HasComponent<SvWorldHandle>(entities[at]))
                {
                    manager.SetComponentData(entities[at], new SvWorldHandle { Value = IntPtr.Zero });
                }

                Released++;
            }
        }
    }
}
