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
    }

    [UpdateInGroup(typeof(InitializationSystemGroup), OrderLast = true)]
    public partial struct SvPackWorldSystem<TSource> : ISystem
        where TSource : struct, ISvPackSource
    {
        EntityQuery waiting;
        EntityQuery running;
        EntityQuery pending;
        FixedString128Bytes pack;

        public long Created;

        public long Spawned;

        public long Refused;

        public void OnCreate(ref SystemState state)
        {
            pack = new FixedString128Bytes(default(TSource).Pack);
            waiting = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldConfig>().WithAbsent<SvWorldHandle>().Build(ref state);
            running = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldConfig, SvWorldHandle, SvWorldOwned>().Build(ref state);
            pending = new EntityQueryBuilder(Allocator.Temp).WithAll<SvTemplate>().WithAbsent<SvSlot>().Build(ref state);
            state.RequireForUpdate<SvWorldConfig>();
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            CreateWaitingWorlds(manager);
            if (pending.IsEmptyIgnoreFilter)
            {
                return;
            }

            var world = RunningWorld(manager);
            if (world != null)
            {
                SpawnPending(manager, world);
            }
        }

        void CreateWaitingWorlds(EntityManager manager)
        {
            if (waiting.IsEmptyIgnoreFilter)
            {
                return;
            }

            var configs = waiting.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < configs.Length; at++)
            {
                var config = manager.GetComponentData<SvWorldConfig>(configs[at]);
                if (config.Pack != pack)
                {
                    continue;
                }

                SvPackWorlds.Own(manager, default(TSource).Create(SvPackWorlds.OptionsOf(config)), configs[at]);
                Created++;
            }
        }

        ISvWorld? RunningWorld(EntityManager manager)
        {
            var configs = running.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < configs.Length; at++)
            {
                if (manager.GetComponentData<SvWorldConfig>(configs[at]).Pack == pack)
                {
                    var world = SvEntities.WorldOf(manager.GetComponentData<SvWorldHandle>(configs[at]));
                    return world == null || world.IsDisposed ? null : world;
                }
            }

            return null;
        }

        void SpawnPending(EntityManager manager, ISvWorld world)
        {
            var source = default(TSource);
            var entities = pending.ToEntityArray(Allocator.Temp);
            entities.Sort();
            for (var at = 0; at < entities.Length; at++)
            {
                var name = manager.GetComponentData<SvTemplate>(entities[at]).Name.ToString();
                var template = source.Template(name);
                if (template < 0)
                {
                    manager.RemoveComponent<SvTemplate>(entities[at]);
                    Refused++;
                    UnityEngine.Debug.LogError($"sv: {manager.GetName(entities[at])} {entities[at]} asks for template '{name}', which pack {source.Pack} does not have. Its templates: {source.Templates}. Fix the Template on its SvSlotAuthoring.");
                    continue;
                }

                SvEntities.Attach(manager, entities[at], world, template);
                Spawned++;
            }
        }
    }

    [UpdateInGroup(typeof(InitializationSystemGroup), OrderLast = true)]
    public partial struct SvWorldReleaseSystem : ISystem
    {
        EntityQuery orphans;
        EntityQuery owned;
        EntityQuery handles;
        EntityQuery released;

        public long Released;

        public void OnCreate(ref SystemState state)
        {
            orphans = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldOwned>().WithAbsent<SvWorldConfig>().Build(ref state);
            owned = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldOwned>().Build(ref state);
            handles = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldHandle>().Build(ref state);
            released = SvHandles.ReleasedQuery(ref state);
            state.RequireForUpdate(orphans);
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            ReleaseAll(manager, orphans);
            manager.RemoveComponent<SvWorldOwned>(orphans);
            if (handles.IsEmptyIgnoreFilter)
            {
                manager.RemoveComponent<SvSlotCleanup>(released);
            }
        }

        public void OnDestroy(ref SystemState state) => ReleaseAll(state.EntityManager, owned);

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
