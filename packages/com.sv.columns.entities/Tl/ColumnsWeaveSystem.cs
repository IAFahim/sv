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

        public static ColumnsWeave? Create(CompiledPack pack, int capacity, global::Tl.Unity.KindIndex library, List<string> problems)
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

            ParamResolver resolver;
            try
            {
                resolver = new ParamResolver(pack, kinds, capacity);
            }
            catch (PackException error)
            {
                problems.AddRange(error.Problems);
                return null;
            }

            if (resolver.ViewPacks.Count != 0)
            {
                problems.Add("sv weave in Unity reads anchors inside its own pack only; anchors into '" + string.Join("', '", resolver.ViewPacks) + "' are not supported");
                resolver.Dispose();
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

            return new ColumnsWeave(resolver, table, layouts, (capacity + Law.Rows - 1) / Law.Rows, pack, kinds);
        }

        public string? Explain(ColumnView view, string param, int limit)
        {
            var index = pack.Params.IndexOf(param);
            if (index < 0)
            {
                return null;
            }

            reference ??= new ReferenceParams(pack, kinds);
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

                    text.Append(shown == 0 ? string.Empty : "\n").Append("entity ").Append(slot).Append(' ').Append(pack.TemplateNames[view.TemplateOf(slot)]).Append(": ").Append(reference.Explain(view, null, slot, index));
                    shown++;
                }
            }

            if (more > 0)
            {
                text.Append("\nand ").Append(more).Append(" more");
            }

            return shown == 0 ? "no live sv entity" : text.ToString();
        }

        public ColumnsWeaveJob Job(ColumnView view) => new ColumnsWeaveJob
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

            var view = View;
            Run.Resolve(&view, chunk);
        }
    }

    internal struct ColumnsWeaveRow : IComponentData
    {
    }

    [UpdateInGroup(typeof(ColumnsEventGroup))]
    public partial struct ColumnsWeaveSystem : ISystem
    {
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
            if (hostEntity != sourceHost || library.Generation != generation)
            {
                Release(manager);
                sourceHost = hostEntity;
                generation = library.Generation;
                failed = false;
            }

            if (!manager.Exists(publication) || manager.HasComponent<Disabled>(publication) ||
                !manager.HasComponent<ColumnsWeaveHandle>(publication) ||
                !manager.HasComponent<global::Tl.Unity.TimelineParams>(publication))
            {
                Release(manager);
                if (failed || !Create(manager, hostEntity, library.Kinds))
                {
                    return;
                }
            }

            RemoveRows(manager, staleRows);
            BindRows(manager);

            var weave = (ColumnsWeave)weaveHandle.Target!;
            var view = hosts.GetSingleton<ColumnsState>().View;
            state.Dependency = weave.Job(view).Schedule(weave.Chunks, 1, state.Dependency);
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

        public void OnDestroy(ref SystemState state) => Release(state.EntityManager);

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

        bool Create(EntityManager manager, Entity hostEntity, global::Tl.Unity.KindIndex library)
        {
            manager.CompleteAllTrackedJobs();
            var host = ColumnsStepSystem.HostOf(manager, hostEntity);
            var problems = new List<string>();
            var weave = ColumnsWeave.Create(host.World.Pack, host.World.Capacity, library, problems);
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
