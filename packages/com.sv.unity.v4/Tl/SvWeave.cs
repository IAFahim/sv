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
    [global::Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class SvWeave : ScriptableObject
    {
        public TextAsset? Values;
        public TextAsset? Timelines;
        [SerializeField, HideInInspector] byte[] program = Array.Empty<byte>();

#if UNITY_EDITOR
        internal static Action<SvWeave, SvTimelineRows>? Published;
#endif

        public SvTimelineRows Open(EntityManager manager, HostPack pack, global::Sv.World state, global::Tl.Unity.KindIndex library)
        {
            var rows = new SvTimelineRows(manager, state, library, HostParamRows.Load(program, pack));
#if UNITY_EDITOR
            Published?.Invoke(this, rows);
#endif
            return rows;
        }
    }

    internal struct SvTimelineOwner : IComponentData
    {
        public Entity Publisher;
    }

    public sealed unsafe class SvTimelineRows : IDisposable
    {
        readonly EntityManager manager;
        readonly global::Sv.World state;
        readonly HostParamRows program;
        readonly global::Tl.ParamTable table;
        readonly int[] layouts;
        readonly global::Unity.Entities.World ecs;
        readonly global::Sv.World.SlotTracker occupants;
        readonly List<Binding> players = new List<Binding>();
        readonly Dictionary<Entity, int> indices = new Dictionary<Entity, int>();
        readonly uint stamp;

        struct Binding
        {
            public Entity Player;
            public int Slot;
            public ulong Lifetime;
            public bool Attached;
        }

        readonly Entity publication;
        bool closed;

        public SvTimelineRows(EntityManager manager, global::Sv.World state, global::Tl.Unity.KindIndex library, HostParamRows program)
        {
            this.manager = manager;
            ecs = manager.World;
            stamp = library.Stamp;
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
                occupants = state.TrackSlots();
                publication = manager.CreateEntity(typeof(TimelineParams));
                manager.SetComponentData(publication, TimelineParams.For(library, table.Rows));
            }
            catch
            {
                if (manager.Exists(publication)) manager.DestroyEntity(publication);
                occupants?.Dispose();
                table.Dispose();
                throw;
            }
        }

        public int Count => players.Count;

        bool OwnsTable()
        {
            return manager.Exists(publication) && manager.HasComponent<TimelineParams>(publication) &&
                manager.GetComponentData<TimelineParams>(publication).Rows.Header == table.Rows.Header;
        }

        bool Attached(Entity player) => manager.HasComponent<SvTimelineOwner>(player) &&
            manager.GetComponentData<SvTimelineOwner>(player).Publisher == publication;

        bool Current(in Binding binding)
        {
            var player = binding.Player;
            if (!manager.Exists(player) || manager.HasComponent<Disabled>(player) || !Attached(player) ||
                !manager.HasComponent<TimelineParamRow>(player) ||
                manager.GetComponentData<TimelineParamRow>(player).Value != binding.Slot ||
                occupants.LifetimeOf(binding.Slot) != binding.Lifetime) return false;
            if (manager.HasComponent<SvSlot>(player)) return manager.GetComponentData<SvSlot>(player).Value == binding.Slot;
            return !binding.Attached;
        }

#if UNITY_EDITOR
        internal event Action<SvTimelineRows>? Retired;

        internal bool Inspect(string name, Action<int, int, global::Tl.ParamType, int> show)
        {
            if (closed || !ecs.IsCreated || !occupants.IsCreated || !OwnsTable() ||
                manager.HasComponent<Disabled>(publication) || manager.GetComponentData<TimelineParams>(publication).Stamp != stamp)
                return false;
            int param = 0;
            while (param < program.Names.Count && program.Names[param] != name) param++;
            if (param == program.Names.Count) return true;
            for (int i = 0, shown = 0; i < players.Count && shown < 8; i++)
            {
                var binding = players[i];
                if (!Current(binding) || table.Rows.Header->Layouts[binding.Slot] == 0) continue;
                int template = state.TemplateOf(global::Sv.Slot.Chunk(binding.Slot));
                var layout = program.LayoutOf(template);
                for (int k = 0; k < layout.Count; k++)
                {
                    if (layout[k] != param) continue;
                    show(binding.Slot, template, (global::Tl.ParamType)program.KindOf(param), table.ValuesOf(binding.Slot)[k]);
                    shown++;
                    break;
                }
            }
            return true;
        }
#endif

        bool Open()
        {
            if (closed) return false;
            if (ecs.IsCreated && occupants.IsCreated && OwnsTable() && !manager.HasComponent<Disabled>(publication) && manager.GetComponentData<TimelineParams>(publication).Stamp == stamp)
                return true;
            Dispose();
            return false;
        }

        public void Bind(Entity player, int slot)
        {
            if (!Open()) throw new ObjectDisposedException(nameof(SvTimelineRows));
            if (!manager.Exists(player) || manager.HasComponent<Disabled>(player))
                throw new ArgumentException("sv: bind an active Timeline player", nameof(player));
            ulong lifetime = occupants.LifetimeOf(slot);
            if (lifetime == 0) throw new ArgumentOutOfRangeException(nameof(slot), "sv: bind a live actor");
            bool attached = manager.HasComponent<SvSlot>(player);
            if (attached && manager.GetComponentData<SvSlot>(player).Value != slot)
                throw new ArgumentException("sv: the slot differs from the player's SvSlot", nameof(slot));
            bool rebind = indices.TryGetValue(player, out int index);
            if (manager.HasComponent<TimelineParamRow>(player) && (!rebind || !Attached(player) ||
                manager.GetComponentData<TimelineParamRow>(player).Value != players[index].Slot))
                throw new InvalidOperationException("sv: the player already has a Timeline parameter row");
            manager.CompleteDependencyBeforeRW<TimelineParamRow>();
            table.SetLayout(slot, 0);
            var row = new TimelineParamRow { Value = slot };
            if (manager.HasComponent<TimelineParamRow>(player)) manager.SetComponentData(player, row);
            else manager.AddComponentData(player, row);
            if (!Attached(player)) manager.AddComponentData(player, new SvTimelineOwner { Publisher = publication });
            var binding = new Binding { Player = player, Slot = slot, Lifetime = lifetime, Attached = attached };
            if (rebind) players[index] = binding;
            else
            {
                indices.Add(player, players.Count);
                players.Add(binding);
            }
        }

        public void Sample()
        {
            if (closed || players.Count == 0 || !Open()) return;
            manager.CompleteDependencyBeforeRW<TimelineParamRow>();
            for (int i = players.Count - 1; i >= 0; i--)
                if (!Current(players[i])) Remove(i);
            for (int i = 0; i < players.Count; i++)
            {
                int slot = players[i].Slot;
                int template = program.Sample(state, slot, new Span<int>(table.ValuesOf(slot), program.Stride));
                table.SetLayout(slot, template < 0 ? 0 : layouts[template]);
            }
        }

        void Remove(int index)
        {
            var binding = players[index];
            var player = binding.Player;
            table.SetLayout(binding.Slot, 0);
            if (manager.Exists(player) && Attached(player))
            {
                if (manager.HasComponent<TimelineParamRow>(player) && manager.GetComponentData<TimelineParamRow>(player).Value == binding.Slot)
                    manager.RemoveComponent(player, new ComponentTypeSet(typeof(TimelineParamRow), typeof(SvTimelineOwner)));
                else manager.RemoveComponent<SvTimelineOwner>(player);
            }
            int last = players.Count - 1;
            indices.Remove(player);
            if (index != last)
            {
                players[index] = players[last];
                indices[players[index].Player] = index;
            }
            players.RemoveAt(last);
        }

        public void Unbind(Entity player)
        {
            if (!indices.TryGetValue(player, out int index) || !Open()) return;
            manager.CompleteDependencyBeforeRW<TimelineParamRow>();
            Remove(index);
        }

        public void Dispose()
        {
            if (closed) return;
            if (ecs.IsCreated)
            {
                manager.CompleteDependencyBeforeRW<TimelineParamRow>();
                while (players.Count != 0) Remove(players.Count - 1);
                if (OwnsTable()) manager.DestroyEntity(publication);
            }
            players.Clear();
            indices.Clear();
            occupants.Dispose();
            table.Dispose();
            closed = true;
#if UNITY_EDITOR
            Retired?.Invoke(this);
            Retired = null;
#endif
        }
    }
}
