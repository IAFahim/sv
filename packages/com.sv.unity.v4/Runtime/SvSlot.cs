using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Entities;

namespace Sv.Unity
{
    public struct SvSlot : IComponentData
    {
        public int Value;
    }

    public struct SvSlotCleanup : ICleanupComponentData
    {
        public int Value;
    }

    public struct SvWorldHandle : IComponentData
    {
        public IntPtr Value;
    }

    public struct SvWorldConfig : IComponentData
    {
        public FixedString128Bytes Pack;
        public int Capacity;
        public int Workers;
        public int Parts;
    }

    public static class SvEntities
    {
        public static Entity Publish(EntityManager manager, ISvWorld world)
        {
            RequireEmptyWorld(manager);
            var entity = manager.CreateEntity(typeof(SvWorldHandle), typeof(SvFrame));
            manager.SetComponentData(entity, new SvWorldHandle { Value = GCHandle.ToIntPtr(GCHandle.Alloc(world)) });
            return entity;
        }

        public static Entity Publish(EntityManager manager, ISvWorld world, SvClock clock)
        {
            var entity = Publish(manager, world);
            if (clock == SvClock.FixedStep)
            {
                manager.AddComponent<SvFixedStep>(entity);
            }
            else if (clock == SvClock.RenderFrame)
            {
                manager.AddComponent<SvRenderFrame>(entity);
            }

            return entity;
        }

        public static Entity Publish(EntityManager manager, ISvWorld world, Entity config)
        {
            RequireEmptyWorld(manager);
            manager.AddComponentData(config, new SvWorldHandle { Value = GCHandle.ToIntPtr(GCHandle.Alloc(world)) });
            manager.AddComponent<SvFrame>(config);
            return config;
        }

        public static SvClock ClockOf(EntityManager manager, Entity config) => manager.HasComponent<SvFixedStep>(config) ? SvClock.FixedStep : SvClock.RenderFrame;

        public static void Unpublish(EntityManager manager, Entity handleEntity)
        {
            var handle = manager.GetComponentData<SvWorldHandle>(handleEntity);
            manager.CompleteDependencyBeforeRW<SvFrame>();
            // Bindings contain world-local slot IDs. Never let them survive publication.
            SvHandles.ClearBindings(manager);
            if (manager.HasComponent<SvWorldOwned>(handleEntity))
            {
                SvPackWorlds.Release(manager.GetComponentData<SvWorldOwned>(handleEntity).Value);
                manager.RemoveComponent<SvWorldOwned>(handleEntity);
            }
            else if (handle.Value != IntPtr.Zero)
            {
                GCHandle.FromIntPtr(handle.Value).Free();
            }

            manager.DestroyEntity(handleEntity);
        }

        public static ISvWorld? WorldOf(in SvWorldHandle handle) =>
            handle.Value == IntPtr.Zero ? null : GCHandle.FromIntPtr(handle.Value).Target as ISvWorld;

        public static int Attach(EntityManager manager, Entity entity, ISvWorld world, int template)
        {
            manager.CompleteDependencyBeforeRW<SvFrame>();
            return AttachAfterFrameDependency(manager, entity, world, template);
        }

        internal static int AttachAfterFrameDependency(EntityManager manager, Entity entity, ISvWorld world, int template)
        {
            var slot = world.Spawn(template);
            manager.AddComponentData(entity, new SvSlot { Value = slot });
            manager.AddComponentData(entity, new SvSlotCleanup { Value = slot });
            return slot;
        }

        static void RequireEmptyWorld(EntityManager manager)
        {
            using var occupied = SvPackWorlds.OccupiedQuery().Build(manager);
            if (!occupied.IsEmptyIgnoreFilter)
            {
                throw new InvalidOperationException("sv: this ECS world already has an sv world. Keep one sv world per ECS world.");
            }
        }
    }

    public static class SvHandles
    {
        public static EntityQuery ReleasedQuery(ref SystemState state) =>
            new EntityQueryBuilder(Allocator.Temp).WithAll<SvSlotCleanup>().WithAbsent<SvSlot>().WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);

        internal static void ClearBindings(EntityManager manager)
        {
            using var bindings = new EntityQueryBuilder(Allocator.Temp).WithAll<SvSlotCleanup>().WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(manager);
            manager.RemoveComponent<SvSlot>(bindings);
            manager.RemoveComponent<SvSlotCleanup>(bindings);
        }

        public static void KillReleased(EntityManager manager, EntityQuery released, ISvWorld world)
        {
            if (released.IsEmpty)
            {
                return;
            }

            var gone = released.ToComponentDataArray<SvSlotCleanup>(Allocator.Temp);
            for (var at = 0; at < gone.Length; at++)
            {
                world.Kill(gone[at].Value);
            }

            manager.RemoveComponent<SvSlotCleanup>(released);
        }

        public static void FreeAll(EntityManager manager, EntityQuery handles)
        {
            var entities = handles.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < entities.Length; at++)
            {
                if (!manager.Exists(entities[at]) || !manager.HasComponent<SvWorldHandle>(entities[at]) || manager.HasComponent<SvWorldOwned>(entities[at]))
                {
                    continue;
                }

                var handle = manager.GetComponentData<SvWorldHandle>(entities[at]);
                if (handle.Value != IntPtr.Zero)
                {
                    GCHandle.FromIntPtr(handle.Value).Free();
                    manager.SetComponentData(entities[at], new SvWorldHandle { Value = IntPtr.Zero });
                }
            }
        }
    }

    [UpdateInGroup(typeof(SimulationSystemGroup), OrderFirst = true)]
    public partial struct SvStepSystem : ISystem
    {
        EntityQuery handles;
        EntityQuery all;
        EntityQuery released;

        public void OnCreate(ref SystemState state)
        {
            handles = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldHandle>().WithAbsent<SvFixedStep>().Build(ref state);
            all = new EntityQueryBuilder(Allocator.Temp).WithAll<SvWorldHandle>().Build(ref state);
            released = SvHandles.ReleasedQuery(ref state);
            state.RequireForUpdate(handles);
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var entity = handles.GetSingletonEntity();
            var world = SvEntities.WorldOf(manager.GetComponentData<SvWorldHandle>(entity));
            var publishes = manager.HasComponent<SvFrame>(entity);
            if (publishes)
            {
                manager.CompleteDependencyBeforeRW<SvFrame>();
            }

            if (world == null || world.IsDisposed)
            {
                if (publishes)
                {
                    manager.SetComponentData(entity, default(SvFrame));
                }

                return;
            }

            SvHandles.KillReleased(manager, released, world);
            world.Step();
            if (publishes)
            {
                manager.SetComponentData(entity, world.View());
            }
        }

        public void OnDestroy(ref SystemState state) => SvHandles.FreeAll(state.EntityManager, all);
    }
}
