using Unity.Collections;
using Unity.Entities;

namespace Sv.Columns.Entities.Timelines
{
    internal struct ColumnsTimelineStartsResolved : IComponentData
    {
    }

    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(global::Tl.Unity.TlTimelineRegisterSystem))]
    public partial struct ColumnsTimelineStartSystem : ISystem
    {
        EntityQuery configs;
        EntityQuery pendingConfigs;
        EntityQuery changedStarts;
        EntityQuery removedStarts;
        EntityQuery timelines;
        EntityQuery changedTimelines;
        int timelineOrderVersion;

        public long Resolved;

        public void OnCreate(ref SystemState state)
        {
            configs = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsTimelineStart>().Build(ref state);
            pendingConfigs = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsTimelineStart>().WithAbsent<ColumnsTimelineStartsResolved>().Build(ref state);
            changedStarts = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsTimelineStart>().WithOptions(EntityQueryOptions.IgnoreComponentEnabledState).Build(ref state);
            changedStarts.SetChangedVersionFilter(ComponentType.ReadOnly<ColumnsTimelineStart>());
            removedStarts = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsTimelineStartsResolved>().WithAbsent<ColumnsTimelineStart>().Build(ref state);
            timelines = new EntityQueryBuilder(Allocator.Temp).WithAll<global::Tl.Unity.TlTimelineSet>().Build(ref state);
            changedTimelines = new EntityQueryBuilder(Allocator.Temp).WithAll<global::Tl.Unity.TlTimelineSet>().WithOptions(EntityQueryOptions.IgnoreComponentEnabledState).Build(ref state);
            changedTimelines.SetChangedVersionFilter(ComponentType.ReadOnly<global::Tl.Unity.TlTimelineSet>());
            state.RequireForUpdate(new EntityQueryBuilder(Allocator.Temp).WithAny<ColumnsTimelineStart, ColumnsTimelineStartsResolved>().Build(ref state));
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            if (!removedStarts.IsEmptyIgnoreFilter)
            {
                foreach (var config in removedStarts.ToEntityArray(Allocator.Temp))
                {
                    if (manager.HasBuffer<ColumnsTimelineRule>(config))
                    {
                        RemoveAuthoredRules(manager.GetBuffer<ColumnsTimelineRule>(config));
                    }
                }

                manager.RemoveComponent<ColumnsTimelineStartsResolved>(removedStarts);
            }

            var currentTimelineOrder = manager.GetComponentOrderVersion(ComponentType.ReadOnly<global::Tl.Unity.TlTimelineSet>());
            var timelinesChanged = currentTimelineOrder != timelineOrderVersion || !changedTimelines.IsEmpty;
            timelineOrderVersion = currentTimelineOrder;
            if (!timelinesChanged && pendingConfigs.IsEmptyIgnoreFilter && changedStarts.IsEmpty)
            {
                return;
            }

            var holders = timelines.ToEntityArray(Allocator.Temp);
            var entities = configs.ToEntityArray(Allocator.Temp);
            for (var at = 0; at < entities.Length; at++)
            {
                var config = entities[at];
                if (!manager.HasBuffer<ColumnsTimelineRule>(config))
                {
                    manager.AddBuffer<ColumnsTimelineRule>(config);
                }

                if (!manager.HasComponent<ColumnsTimelineStartsResolved>(config))
                {
                    manager.AddComponent<ColumnsTimelineStartsResolved>(config);
                }

                ResolveStarts(manager, config, holders);
            }
        }

        void ResolveStarts(EntityManager manager, Entity config, NativeArray<Entity> holders)
        {
            var starts = manager.GetBuffer<ColumnsTimelineStart>(config, true);
            using var desired = new NativeList<ColumnsTimelineRule>(starts.Length, Allocator.Temp);
            for (var index = 0; index < starts.Length; index++)
            {
                var start = starts[index];
                var id = FindUniqueId(manager, holders, start.Timeline, out var ambiguous);
                if (ambiguous && !start.Ambiguous)
                {
                    UnityEngine.Debug.LogWarning($"sv columns: more than one registered timeline is named '{start.Timeline}'. Give the timelines unique names to use this pack's start rule.");
                }

                if (id != start.Resolved || ambiguous != start.Ambiguous)
                {
                    if (id != 0)
                    {
                        Resolved++;
                    }

                    start.Resolved = id;
                    start.Ambiguous = ambiguous;
                    var updated = manager.GetBuffer<ColumnsTimelineStart>(config);
                    updated[index] = start;
                }

                if (id != 0)
                {
                    desired.Add(new ColumnsTimelineRule { Event = start.Event, Timeline = id, FromAuthoredStart = true });
                }
            }

            var existing = manager.GetBuffer<ColumnsTimelineRule>(config, true);
            if (!MatchesAuthoredRules(existing, desired))
            {
                var rules = manager.GetBuffer<ColumnsTimelineRule>(config);
                RemoveAuthoredRules(rules);
                rules.AddRange(desired.AsArray());
            }
        }

        static bool MatchesAuthoredRules(DynamicBuffer<ColumnsTimelineRule> rules, NativeList<ColumnsTimelineRule> desired)
        {
            var next = 0;
            foreach (var rule in rules)
            {
                if (!rule.FromAuthoredStart)
                {
                    continue;
                }

                if (next >= desired.Length || rule.Event != desired[next].Event || rule.Timeline != desired[next].Timeline)
                {
                    return false;
                }

                next++;
            }

            return next == desired.Length;
        }

        static void RemoveAuthoredRules(DynamicBuffer<ColumnsTimelineRule> rules)
        {
            for (var index = rules.Length - 1; index >= 0; index--)
            {
                if (rules[index].FromAuthoredStart)
                {
                    rules.RemoveAt(index);
                }
            }
        }

        static ushort FindUniqueId(EntityManager manager, NativeArray<Entity> holders, FixedString64Bytes name, out bool ambiguous)
        {
            ushort found = 0;
            ambiguous = false;
            for (var h = 0; h < holders.Length; h++)
            {
                var set = manager.GetBuffer<global::Tl.Unity.TlTimelineSet>(holders[h], true);
                for (var i = 0; i < set.Length; i++)
                {
                    var entry = set[i];
                    if (entry.Id == 0 || !entry.Blob.IsCreated || !HasName(ref entry.Blob.Value.Name, name))
                    {
                        continue;
                    }

                    if (found != 0 && found != entry.Id)
                    {
                        ambiguous = true;
                        return 0;
                    }

                    found = entry.Id;
                }
            }

            return found;
        }

        static bool HasName(ref BlobArray<byte> bytes, FixedString64Bytes name)
        {
            if (bytes.Length != name.Length)
            {
                return false;
            }

            for (var index = 0; index < bytes.Length; index++)
            {
                if (bytes[index] != name[index])
                {
                    return false;
                }
            }

            return true;
        }
    }

    [UpdateInGroup(typeof(InitializationSystemGroup))]
    [UpdateAfter(typeof(global::Tl.Unity.TlTimelineRegisterSystem))]
    public partial struct ColumnsTimelineClockSystem : ISystem
    {
        EntityQuery renderFrameWorldsWithStarts;
        bool warned;

        public void OnCreate(ref SystemState state)
        {
            renderFrameWorldsWithStarts = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWorldConfig, ColumnsTimelineStart>().WithAbsent<ColumnsFixedStep>().Build(ref state);
            state.RequireForUpdate(renderFrameWorldsWithStarts);
            state.RequireForUpdate<global::Tl.Unity.TimelineLibrary>();
        }

        public void OnUpdate(ref SystemState state)
        {
            if (warned)
            {
                return;
            }

            warned = true;
            UnityEngine.Debug.LogWarning("sv columns: this pack starts tl timelines, but its world steps on the render frame, so the timeline cards, outbox and starts never run. Tick Fixed Step on ColumnsWorldAuthoring.");
        }
    }
}
