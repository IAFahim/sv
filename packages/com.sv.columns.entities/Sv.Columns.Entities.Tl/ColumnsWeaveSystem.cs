using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;

namespace Sv.Columns.Entities.Timelines
{
    public struct ColumnsWeaveHandle : IComponentData
    {
        public IntPtr Value;
    }

    public sealed unsafe class ColumnsWeave : IDisposable
    {
        readonly ParamResolver resolver;
        readonly global::Tl.ParamTable table;
        readonly CompiledPack pack;
        readonly ParamKind[] kinds;
        ReferenceParams? reference;
        IReadOnlyDictionary<string, CompiledPack>? anchorPacks;
        ColumnsBurstHost[]? sources;
        ColumnView* views;
        int* layoutOfTemplate;
        ulong* seenAlive;
        int* seenTemplate;

        ColumnsWeave(ParamResolver resolver, global::Tl.ParamTable table, int[] layouts, int chunks, CompiledPack pack, ParamKind[] kinds)
        {
            this.resolver = resolver;
            this.table = table;
            this.pack = pack;
            this.kinds = kinds;
            Chunks = chunks;
            layoutOfTemplate = (int*)UnsafeUtility.Malloc(Math.Max(1, layouts.Length) * sizeof(int), 16, Allocator.Persistent);
            for (var t = 0; t < layouts.Length; t++)
            {
                layoutOfTemplate[t] = layouts[t];
            }

            seenAlive = (ulong*)UnsafeUtility.Malloc(Math.Max(1, chunks) * sizeof(ulong), 16, Allocator.Persistent);
            seenTemplate = (int*)UnsafeUtility.Malloc(Math.Max(1, chunks) * sizeof(int), 16, Allocator.Persistent);
            UnsafeUtility.MemClear(seenAlive, Math.Max(1, chunks) * sizeof(ulong));
            UnsafeUtility.MemSet(seenTemplate, 0xFF, Math.Max(1, chunks) * sizeof(int));
            resolver.Bind(table.ValuesOf(0), resolver.Stride);
        }

        public int Chunks { get; }

        public global::Tl.ParamRows Rows => table.Rows;

        public ParamResolver Resolver => resolver;

        public static ColumnsWeave? Create(CompiledPack pack, int capacity, global::Tl.Unity.KindIndex library, List<string> problems) =>
            Create(pack, capacity, library, problems, null);

        internal static ColumnsWeave? Create(CompiledPack pack, int capacity, global::Tl.Unity.KindIndex library, List<string> problems,
            Dictionary<string, ColumnsBurstHost>? targets)
        {
            var names = pack.Params.Names;
            if (names.Count == 0)
            {
                return null;
            }

            var kinds = new ParamKind[names.Count];
            var ids = new int[names.Count];
            for (var p = 0; p < names.Count; p++)
            {
                ids[p] = library.ParamOf(names[p]);
                if (ids[p] < 0)
                {
                    problems.Add("sv param '" + names[p] + "' is not declared in the tl library (Project Settings > Tl > Params)");
                    continue;
                }

                var type = library.ParamTypeOf(ids[p]);
                kinds[p] = type == global::Tl.ParamType.Bool ? ParamKind.Bool : type == global::Tl.ParamType.Int ? ParamKind.Int : ParamKind.Float;
            }

            if (problems.Count != 0)
            {
                return null;
            }

            Dictionary<string, CompiledPack>? anchorPacks = null;
            if (targets != null)
            {
                anchorPacks = new Dictionary<string, CompiledPack>(StringComparer.Ordinal);
                foreach (var anchor in pack.Params.Anchors)
                {
                    if (anchor.Pack != null && targets.TryGetValue(anchor.Pack, out var source))
                    {
                        anchorPacks[anchor.Pack] = source.World.Pack;
                    }
                }
            }

            ParamResolver resolver;
            try
            {
                resolver = new ParamResolver(pack, kinds, capacity, anchorPacks);
            }
            catch (PackException error)
            {
                problems.AddRange(error.Problems);
                return null;
            }

            var table = new global::Tl.ParamTable(library.ParamCount, Math.Max(1, resolver.Stride), capacity);
            var layouts = new int[pack.TemplateNames.Count];
            for (var t = 0; t < layouts.Length; t++)
            {
                var slots = resolver.LayoutOf(t);
                if (slots.Count == 0)
                {
                    continue;
                }

                var paramOfSlot = new ushort[slots.Count];
                for (var s = 0; s < slots.Count; s++)
                {
                    paramOfSlot[s] = (ushort)ids[slots[s]];
                }

                layouts[t] = table.AddLayout(paramOfSlot);
            }

            var weave = new ColumnsWeave(resolver, table, layouts, (capacity + Law.Rows - 1) / Law.Rows, pack, kinds);
            if (resolver.ViewPacks.Count != 0)
            {
                weave.anchorPacks = anchorPacks;
                weave.sources = new ColumnsBurstHost[resolver.ViewPacks.Count];
                for (var i = 0; i < weave.sources.Length; i++)
                {
                    weave.sources[i] = targets![resolver.ViewPacks[i]];
                }

                weave.views = (ColumnView*)UnsafeUtility.Malloc((long)(weave.sources.Length + 1) * sizeof(ColumnView), 16, Allocator.Persistent);
            }

            return weave;
        }

        public string? Explain(ColumnView view, string param, int limit)
        {
            var index = pack.Params.IndexOf(param);
            if (index < 0)
            {
                return null;
            }

            reference ??= new ReferenceParams(pack, kinds, anchorPacks);
            Dictionary<string, ColumnView>? others = null;
            if (sources != null)
            {
                if (views == null || !ReadAnchors()) return "anchor pack unavailable";
                others = new Dictionary<string, ColumnView>(StringComparer.Ordinal);
                for (var i = 0; i < sources.Length; i++) others.Add(resolver.ViewPacks[i], views[i + 1]);
            }
            var text = new System.Text.StringBuilder();
            var shown = 0;
            var more = 0;
            for (var chunk = 0; chunk < view.ChunkCount; chunk++)
            {
                var alive = view.ChunkAlive(chunk);
                for (var row = 0; row < Law.Rows && alive != 0; row++)
                {
                    if ((alive >> row & 1ul) == 0)
                    {
                        continue;
                    }

                    var slot = chunk * Law.Rows + row;
                    if (shown == limit)
                    {
                        more++;
                        continue;
                    }

                    text.Append(shown == 0 ? string.Empty : "\n").Append("entity ").Append(slot).Append(' ').Append(pack.TemplateNames[view.TemplateOf(slot)]).Append(": ").Append(reference.Explain(view, others, slot, index));
                    shown++;
                }
            }

            if (more > 0)
            {
                text.Append("\nand ").Append(more).Append(" more");
            }

            return shown == 0 ? "no live sv entity" : text.ToString();
        }

        internal bool ReadAnchors()
        {
            if (sources == null)
            {
                return true;
            }

            for (var i = 0; i < sources.Length; i++)
            {
                var source = sources[i];
                try
                {
                    if (source.Running) source.Complete();
                    views[i + 1] = source.View;
                }
                catch (ObjectDisposedException)
                {
                    return false;
                }
            }

            return true;
        }

        internal JobHandle Schedule(ColumnView view, JobHandle dependency)
        {
            var job = MakeJob(view);
            if (views == null)
            {
                return job.Schedule(Chunks, 1, dependency);
            }

            views[0] = view;
            new ColumnsAnchoredWeaveJob { Rows = job, Views = views }.Schedule(Chunks, 1, dependency).Complete();
            return default;
        }

        public ColumnsWeaveJob Job(ColumnView view)
        {
            if (sources != null) throw new InvalidOperationException("Use ColumnsWeaveSystem for a weave with external anchors.");
            return MakeJob(view);
        }

        ColumnsWeaveJob MakeJob(ColumnView view) => new ColumnsWeaveJob
        {
            Run = resolver.Run,
            View = view,
            Header = table.Rows.Header,
            LayoutOfTemplate = layoutOfTemplate,
            SeenAlive = seenAlive,
            SeenTemplate = seenTemplate,
            Chunks = Chunks,
        };

        public void Dispose()
        {
            if (layoutOfTemplate == null)
            {
                return;
            }

            UnsafeUtility.Free(layoutOfTemplate, Allocator.Persistent);
            UnsafeUtility.Free(seenAlive, Allocator.Persistent);
            UnsafeUtility.Free(seenTemplate, Allocator.Persistent);
            layoutOfTemplate = null;
            if (views != null) UnsafeUtility.Free(views, Allocator.Persistent);
            views = null;
            resolver.Dispose();
            table.Dispose();
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
    public unsafe struct ColumnsWeaveJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public ParamRun Run;
        [NativeDisableUnsafePtrRestriction] public ColumnView View;
        [NativeDisableUnsafePtrRestriction] public global::Tl.ParamHeader* Header;
        [NativeDisableUnsafePtrRestriction] public int* LayoutOfTemplate;
        [NativeDisableUnsafePtrRestriction] public ulong* SeenAlive;
        [NativeDisableUnsafePtrRestriction] public int* SeenTemplate;
        public int Chunks;

        public void Execute(int chunk)
        {
            if (chunk >= Chunks)
            {
                return;
            }

            Layout(chunk);
            var view = View;
            Run.Resolve(&view, chunk);
        }

        internal void Layout(int chunk)
        {
            var alive = View.ChunkAlive(chunk);
            var template = View.ChunkTemplate(chunk);
            if (alive != SeenAlive[chunk] || template != SeenTemplate[chunk])
            {
                SeenAlive[chunk] = alive;
                SeenTemplate[chunk] = template;
                var layout = template < 0 ? 0 : LayoutOfTemplate[template];
                var first = chunk * Law.Rows;
                for (var row = 0; row < Law.Rows && first + row < Header->Count; row++)
                {
                    Header->Layouts[first + row] = (alive >> row & 1ul) != 0 ? layout : 0;
                }
            }
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard)]
    internal unsafe struct ColumnsAnchoredWeaveJob : IJobParallelFor
    {
        public ColumnsWeaveJob Rows;
        [NativeDisableUnsafePtrRestriction] public ColumnView* Views;

        public void Execute(int chunk)
        {
            Rows.Layout(chunk);
            Rows.Run.Resolve(Views, chunk);
        }
    }

    internal struct ColumnsWeaveRow : IComponentData
    {
    }

    [UpdateInGroup(typeof(ColumnsEventGroup))]
    public partial struct ColumnsWeaveSystem : ISystem
    {
        sealed class AnchorBindings
        {
            internal readonly Dictionary<string, ColumnsBurstHost> Targets = new Dictionary<string, ColumnsBurstHost>(StringComparer.Ordinal);
            internal bool Changed;

            internal sealed class Lease : IDisposable
            {
                readonly AnchorBindings bindings;
                readonly string name;
                bool disposed;

                internal Lease(AnchorBindings bindings, string name)
                {
                    this.bindings = bindings;
                    this.name = name;
                }

                public void Dispose()
                {
                    if (disposed) return;
                    disposed = true;
                    if (bindings.Targets.Remove(name)) bindings.Changed = true;
                }
            }
        }

        GCHandle anchorHandle;

        public static IDisposable BindAnchor(global::Unity.Entities.World owner, string name, ColumnsBurstHost source)
        {
            if (owner == null || !owner.IsCreated) throw new ArgumentException("Give the live consumer ECS world.", nameof(owner));
            if (string.IsNullOrWhiteSpace(name)) throw new ArgumentException("Give the external pack name.", nameof(name));
            if (source == null) throw new ArgumentNullException(nameof(source));
            _ = source.View;
            var handle = owner.GetExistingSystem<ColumnsWeaveSystem>();
            if (handle == SystemHandle.Null) throw new InvalidOperationException("Create ColumnsWeaveSystem in the consumer world before binding anchor packs.");
            ref var system = ref owner.Unmanaged.GetUnsafeSystemRef<ColumnsWeaveSystem>(handle);
            if (!system.anchorHandle.IsAllocated) system.anchorHandle = GCHandle.Alloc(new AnchorBindings());
            var bindings = (AnchorBindings)system.anchorHandle.Target!;
            if (!bindings.Targets.TryAdd(name, source)) throw new InvalidOperationException("An anchor pack named '" + name + "' is already bound in this world.");
            bindings.Changed = true;
            return new AnchorBindings.Lease(bindings, name);
        }

        EntityQuery hosts;
        EntityQuery libraries;
        EntityQuery boundRows;
        EntityQuery newRows;
        EntityQuery staleRows;
        Entity sourceHost;
        Entity publication;
        GCHandle weaveHandle;
        uint generation;
        bool failed;

        public void OnCreate(ref SystemState state)
        {
            hosts = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsState, ColumnsHostHandle>().Build(ref state);
            libraries = new EntityQueryBuilder(Allocator.Temp).WithAll<global::Tl.Unity.TimelineLibrary>().Build(ref state);
            boundRows = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWeaveRow>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
            newRows = new EntityQueryBuilder(Allocator.Temp)
                .WithAll<ColumnsSlot, global::Tl.Unity.Playback>().WithAbsent<ColumnsWeaveRow>()
                .AddAdditionalQuery().WithAll<ColumnsSlot, global::Tl.Unity.Playback>().WithAbsent<global::Tl.Unity.TimelineParamRow>()
                .Build(ref state);
            staleRows = new EntityQueryBuilder(Allocator.Temp).WithAll<ColumnsWeaveRow>().WithAbsent<ColumnsSlot>()
                .WithOptions(EntityQueryOptions.IncludeDisabledEntities).Build(ref state);
            state.GetComponentTypeHandle<ColumnsState>(true);
            state.GetComponentTypeHandle<global::Tl.Unity.TimelineParams>(false);
        }

        public void OnUpdate(ref SystemState state)
        {
            var manager = state.EntityManager;
            if (hosts.IsEmpty || libraries.IsEmpty)
            {
                if (sourceHost != Entity.Null)
                {
                    Release(manager);
                    sourceHost = Entity.Null;
                }

                return;
            }

            var hostEntity = hosts.GetSingletonEntity();
            var library = libraries.GetSingleton<global::Tl.Unity.TimelineLibrary>();
            var anchors = anchorHandle.IsAllocated ? (AnchorBindings)anchorHandle.Target! : null;
            if (hostEntity != sourceHost || library.Generation != generation || anchors?.Changed == true)
            {
                Release(manager);
                sourceHost = hostEntity;
                generation = library.Generation;
                failed = false;
                if (anchors != null) anchors.Changed = false;
            }

            if (!manager.Exists(publication) || manager.HasComponent<Disabled>(publication) ||
                !manager.HasComponent<ColumnsWeaveHandle>(publication) ||
                !manager.HasComponent<global::Tl.Unity.TimelineParams>(publication))
            {
                Release(manager);
                if (failed || !Create(manager, hostEntity, library.Kinds, anchors?.Targets))
                {
                    return;
                }
            }

            var weave = (ColumnsWeave)weaveHandle.Target!;
            if (!weave.ReadAnchors())
            {
                Release(manager);
                failed = true;
                UnityEngine.Debug.LogError("sv weave: an anchor world was disposed. Remove its binding and bind a live host.");
                return;
            }

            RemoveRows(manager, staleRows);
            BindRows(manager);

            var view = hosts.GetSingleton<ColumnsState>().View;
            state.Dependency = weave.Schedule(view, state.Dependency);
        }

        void BindRows(EntityManager manager)
        {
            if (!newRows.IsEmpty)
            {
                using var entities = newRows.ToEntityArray(Allocator.Temp);
                using var slots = newRows.ToComponentDataArray<ColumnsSlot>(Allocator.Temp);
                manager.AddComponent(newRows, RowComponents());
                for (var i = 0; i < entities.Length; i++)
                {
                    manager.SetComponentData(entities[i], new global::Tl.Unity.TimelineParamRow { Value = slots[i].Value });
                }
            }
        }

        static ComponentTypeSet RowComponents() => new ComponentTypeSet(typeof(ColumnsWeaveRow), typeof(global::Tl.Unity.TimelineParamRow));

        static void RemoveRows(EntityManager manager, EntityQuery rows)
        {
            if (!rows.IsEmpty)
            {
                manager.RemoveComponent(rows, RowComponents());
            }
        }

        public void OnDestroy(ref SystemState state)
        {
            Release(state.EntityManager);
            if (anchorHandle.IsAllocated)
            {
                ((AnchorBindings)anchorHandle.Target!).Targets.Clear();
                anchorHandle.Free();
            }
        }

        void Release(EntityManager manager)
        {
            RemoveRows(manager, boundRows);
            if (!weaveHandle.IsAllocated)
            {
                return;
            }

            manager.CompleteAllTrackedJobs();
            if (manager.Exists(publication))
            {
                manager.DestroyEntity(publication);
            }

            publication = Entity.Null;
            ((ColumnsWeave)weaveHandle.Target!).Dispose();
            weaveHandle.Free();
        }

        bool Create(EntityManager manager, Entity hostEntity, global::Tl.Unity.KindIndex library, Dictionary<string, ColumnsBurstHost>? targets)
        {
            manager.CompleteAllTrackedJobs();
            var host = ColumnsStepSystem.HostOf(manager, hostEntity);
            var problems = new List<string>();
            var weave = ColumnsWeave.Create(host.World.Pack, host.World.Capacity, library, problems, targets);
            if (weave == null)
            {
                failed = true;
                foreach (var problem in problems)
                {
                    UnityEngine.Debug.LogError("sv weave: " + problem);
                }

                return false;
            }

            foreach (var warning in weave.Resolver.Warnings)
            {
                UnityEngine.Debug.LogWarning("sv weave: " + warning);
            }

            var unfed = library.ParamCount - host.World.Pack.Params.Names.Count;
            if (unfed > 0)
            {
                UnityEngine.Debug.LogWarning("sv weave: " + unfed + " of the tl library's " + library.ParamCount + " params have no source in this sv pack, so every entity plays their baked values");
            }

            weaveHandle = GCHandle.Alloc(weave);
            publication = manager.CreateEntity(typeof(ColumnsWeaveHandle), typeof(global::Tl.Unity.TimelineParams));
            manager.SetName(publication, "sv weave params");
            manager.SetComponentData(publication, new ColumnsWeaveHandle { Value = GCHandle.ToIntPtr(weaveHandle) });
            manager.SetComponentData(publication, global::Tl.Unity.TimelineParams.For(library, weave.Rows));
            return true;
        }
    }
}
