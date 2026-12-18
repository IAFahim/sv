using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities.Timelines
{
    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(global::Tl.Unity.TlTimelineRegisterSystem))]
    public partial struct ColumnsTimelineStartSystem : ISystem
    {
        EntityQuery configs;
        EntityQuery timelines;
        EntityQuery changedTimelines;

        public long Resolved;

        public void OnCreate(ref SystemState state)
        {
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsTimelineStart>().Build(ref state);
            timelines = new EntityQueryBuilder(Allocator.Temp).WithAll<global::Tl.Unity.TlTimelineSet>().WithOptions(EntityQueryOptions.IgnoreComponentEnabledState).Build(ref state);
            changedTimelines = new EntityQueryBuilder(Allocator.Temp).WithAll<global::Tl.Unity.TlTimelineSet>().WithOptions(EntityQueryOptions.IgnoreComponentEnabledState).Build(ref state);
            changedTimelines.SetChangedVersionFilter(ComponentType.ReadOnly<global::Tl.Unity.TlTimelineSet>());
            state.RequireForUpdate(configs);
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            var timelinesChanged = !changedTimelines.IsEmpty;
            var entities = configs.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < entities.Length; at++)
            {
                var config = entities[at];
                var fresh = !manager.HasBuffer<ColumnsTimelineRule>(config);
                if (fresh)
                {
                    manager.AddBuffer<ColumnsTimelineRule>(config);
                }

                if (fresh || timelinesChanged)
                {
                    ResolveStarts(manager, config);
                }
            }
        }

        void ResolveStarts(EntityManager manager, Entity config)
        {
            var starts = manager.GetBuffer<ColumnsTimelineStart>(config);
            var holders = timelines.ToEntityArray(Allocator.Temp);
            for (var i = 0; i < starts.Length; i++)
            {
                var start = starts[i];
                if (start.Resolved != 0)
                {
                    continue;
                }

                var id = IdOf(manager, holders, start.Timeline.ToString());
                if (id == 0)
                {
                    continue;
                }

                start.Resolved = id;
                starts[i] = start;
                manager.GetBuffer<ColumnsTimelineRule>(config).Add(new ColumnsTimelineRule { Event = start.Event, Timeline = id });
                Resolved++;
            }
        }

        static ushort IdOf(EntityManager manager, NativeArray<Entity> holders, string name)
        {
            for (var h = 0; h < holders.Length; h++)
            {
                var set = manager.GetBuffer<global::Tl.Unity.TlTimelineSet>(holders[h], true);
                for (var i = 0; i < set.Length; i++)
                {
                    var entry = set[i];
                    if (entry.Id != 0 && entry.Blob.IsCreated && global::Tl.Unity.TlTimelineBlobs.NameOf(ref entry.Blob.Value) == name)
                    {
                        return entry.Id;
                    }
                }
            }

            return 0;
        }
    }

    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(global::Tl.Unity.TlTimelineRegisterSystem))]
    public partial struct ColumnsTimelineClockSystem : ISystem
    {
        EntityQuery renderFrameWorlds;
        EntityQuery running;
        bool warned;

        public void OnCreate(ref SystemState state)
        {
            renderFrameWorlds = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig>().WithAbsent<ColumnsFixedStep>().Build(ref state);
            running = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState>().Build(ref state);
            state.RequireForUpdate(renderFrameWorlds);
            state.RequireForUpdate<global::Tl.Unity.TimelineLibrary>();
        }

        public void OnUpdate(ref SystemState state)
        {
            if (running.IsEmptyIgnoreFilter)
            {
                state.EntityManager.AddComponent<ColumnsFixedStep>(renderFrameWorlds);
                return;
            }

            if (!warned)
            {
                warned = true;
                UnityEngine.Debug.LogWarning("sv columns: the world started stepping on the render frame before tl's timelines loaded, so the pack's timeline cards, outbox and starts are skipped. Tick Fixed Step on ColumnsWorldAuthoring.");
            }
        }
    }
}
