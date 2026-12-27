#nullable enable
using System;
using System.Collections.Generic;
using Sv.Host;
using Unity.Entities;
using UnityEngine;
using TimelineParams = global::Tl.Unity.TimelineParams;
using TimelineParamRow = global::Tl.Unity.TimelineParamRow;

namespace Sv.Unity.Timelines
{
    [CreateAssetMenu(menuName = "sv/Timeline sources")]
    public sealed class SvWeave : ScriptableObject
    {
        public TextAsset? Values;
        public TextAsset? Timelines;
        [SerializeField, HideInInspector] byte[] program = Array.Empty<byte>();

        public SvTimelineRows Open(EntityManager manager, HostPack pack, global::Sv.World state, global::Tl.Unity.KindIndex library) =>
            new SvTimelineRows(manager, state, library, HostParamRows.Load(program, pack));
    }

    public sealed unsafe class SvTimelineRows : IDisposable
    {
        readonly EntityManager manager;
        readonly global::Sv.World state;
        readonly HostParamRows program;
        readonly global::Tl.ParamTable table;
        readonly int[] layouts;
        readonly Dictionary<Entity, int> slots = new Dictionary<Entity, int>();
        readonly Entity publication;
        bool closed;

        public SvTimelineRows(EntityManager manager, global::Sv.World state, global::Tl.Unity.KindIndex library, HostParamRows program)
        {
            this.manager = manager;
            this.state = state;
            this.program = program;
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            if (!query.IsEmptyIgnoreFilter) throw new InvalidOperationException("sv: this world already has a Timeline parameter publisher");
            if (program.Templates != state.TemplateCount || program.Stride > 255)
                throw new ArgumentException("sv: check the world templates and the 255 Timeline source limit");
            var ids = new ushort[program.Names.Count];
            for (int p = 0; p < ids.Length; p++)
            {
                int id = library.ParamOf(program.Names[p]);
                if ((uint)id >= (uint)library.ParamCount || (byte)library.ParamTypeOf(id) != program.KindOf(p))
                    throw new ArgumentException("sv: missing or mistyped Timeline parameter '" + program.Names[p] + "'");
                ids[p] = checked((ushort)id);
            }
            layouts = new int[program.Templates];
            table = new global::Tl.ParamTable(library.ParamCount, program.Stride, state.ChunkCapacity * Slot.Rows);
            try
            {
                for (int t = 0; t < layouts.Length; t++)
                {
                    var source = program.LayoutOf(t);
                    if (source.Count == 0) continue;
                    var layout = new ushort[source.Count];
                    for (int i = 0; i < layout.Length; i++) layout[i] = ids[source[i]];
                    layouts[t] = table.AddLayout(layout);
                }
                publication = manager.CreateEntity(typeof(TimelineParams));
                manager.SetComponentData(publication, TimelineParams.For(library, table.Rows));
            }
            catch
            {
                if (manager.Exists(publication)) manager.DestroyEntity(publication);
                table.Dispose();
                throw;
            }
        }

        public void Bind(Entity player, int slot)
        {
            if (closed) throw new ObjectDisposedException(nameof(SvTimelineRows));
            if ((uint)slot >= (uint)table.Rows.Header->Count) throw new ArgumentOutOfRangeException(nameof(slot));
            if (manager.HasComponent<TimelineParamRow>(player) && !slots.ContainsKey(player))
                throw new InvalidOperationException("sv: the player already has a Timeline parameter row");
            manager.CompleteAllTrackedJobs();
            table.SetLayout(slot, 0);
            var row = new TimelineParamRow { Value = slot };
            if (manager.HasComponent<TimelineParamRow>(player)) manager.SetComponentData(player, row);
            else manager.AddComponentData(player, row);
            slots[player] = slot;
        }

        public void Sample()
        {
            if (closed) throw new ObjectDisposedException(nameof(SvTimelineRows));
            if (slots.Count == 0) return;
            manager.CompleteAllTrackedJobs();
            foreach (var pair in slots)
            {
                int slot = pair.Value;
                int template = program.Sample(state, slot, new Span<int>(table.ValuesOf(slot), program.Stride));
                table.SetLayout(slot, template < 0 ? 0 : layouts[template]);
            }
        }

        public void Unbind(Entity player)
        {
            if (!slots.TryGetValue(player, out int slot)) return;
            manager.CompleteAllTrackedJobs();
            if (manager.Exists(player) && manager.HasComponent<TimelineParamRow>(player) && manager.GetComponentData<TimelineParamRow>(player).Value == slot)
                manager.RemoveComponent<TimelineParamRow>(player);
            slots.Remove(player);
        }

        public void Dispose()
        {
            if (closed) return;
            manager.CompleteAllTrackedJobs();
            foreach (var player in new List<Entity>(slots.Keys)) Unbind(player);
            if (manager.Exists(publication)) manager.DestroyEntity(publication);
            table.Dispose();
            closed = true;
        }
    }
}
