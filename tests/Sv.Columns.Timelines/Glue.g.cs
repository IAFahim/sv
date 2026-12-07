using Tl;

namespace Sv.Columns.Timelines.Glue
{
    [TlState]
    public partial struct PoisonCard { public int Value; }

    [TlKind]
    public struct PoisonCardFeed
    {
        public static void Combine(ref int total, in int next) => total = next > total ? next : total;

        public static void Apply(in int total, ref PoisonCard card) => card.Value = total > card.Value ? total : card.Value;
    }

    [TlClip("Sv.Columns.Timelines/poison card")]
    public struct PoisonCardClip { public int Level; }

    public struct PoisonCardTrack : ITlTrack<PoisonCardClip>
    {
        [Feeds(typeof(PoisonCardFeed))]
        public static int Tick(in TlFrame<PoisonCardClip> frame) => frame.Has(FrameFlags.ClipStart) && !frame.IsBackward ? frame.Clip.Level : 0;
    }

    [TlState]
    public partial struct FireOut { public int Value; }

    [TlKind]
    public struct FireFeed
    {
        public static void Combine(ref int total, in int next) => total += next;

        public static void Apply(in int total, ref FireOut outbox) => outbox.Value += total;
    }

    [TlClip("Sv.Columns.Timelines/Fire")]
    public struct FireClip { public int Amount; }

    public struct FireTrack : ITlTrack<FireClip>
    {
        [Feeds(typeof(FireFeed))]
        public static int Tick(in TlFrame<FireClip> frame) => frame.Direction * frame.Clip.Amount;
    }

    [TlState]
    public partial struct HealingOut { public int Value; }

    [TlKind]
    public struct HealingFeed
    {
        public static void Combine(ref int total, in int next) => total += next;

        public static void Apply(in int total, ref HealingOut outbox) => outbox.Value += total;
    }

    [TlClip("Sv.Columns.Timelines/Healing")]
    public struct HealingClip { public int Amount; }

    public struct HealingTrack : ITlTrack<HealingClip>
    {
        [Feeds(typeof(HealingFeed))]
        public static int Tick(in TlFrame<HealingClip> frame) => frame.Direction * frame.Clip.Amount;
    }

    public sealed class TimelineRequests
    {
        static readonly string[] Events =
        {
            "LowHealth",
        };

        static readonly string[] Timelines =
        {
            "poison",
        };

        readonly int[] events = new int[Events.Length];

        readonly ushort[] resolved = new ushort[Events.Length];

        int[] held = global::System.Array.Empty<int>();
        ulong[] tracked = global::System.Array.Empty<ulong>();
        readonly int watched;
        readonly int lastEvent;

        public long Started;

        public long Stopped;

        public TimelineRequests(TimelineWorld world, global::Sv.Columns.CompiledPack pack)
        {
            for (var i = 0; i < Events.Length; i++)
            {
                events[i] = pack.Event(Events[i]);
                resolved[i] = world.Find(Timelines[i]);
                watched |= 1 << events[i];
                lastEvent = global::System.Math.Max(lastEvent, events[i]);
            }
        }

        public void RestoreEventState(global::Sv.Columns.ColumnWorld world) => Visit(null!, world, false);

        public void Apply(PlaybackTable players, global::Sv.Columns.ColumnWorld world) => Visit(players, world, true);

        void Visit(PlaybackTable players, global::Sv.Columns.ColumnWorld world, bool emit)
        {
            if (held.Length < world.Capacity)
            {
                global::System.Array.Resize(ref held, world.Capacity);
                global::System.Array.Resize(ref tracked, world.Chunks);
            }

            var view = world.View;
            var pack = world.Pack;
            var levels = pack.Lane(global::Sv.Columns.PackLimits.EventsLane);
            var edges = pack.Lane(global::Sv.Columns.PackLimits.EnteredLane);
            var validate = lastEvent >= pack.EventNames.Count;
            for (var chunk = 0; chunk < view.ChunkCount; chunk++)
            {
                var start = chunk * global::Sv.Columns.Law.Rows;
                var live = view.ChunkAlive(chunk);
                for (var dead = tracked[chunk] & ~live; dead != 0; dead &= dead - 1)
                {
                    held[start + KindStore.TrailingZeros(dead)] = 0;
                }
                var stillHeld = 0ul;
                for (var bits = live; bits != 0; bits &= bits - 1)
                {
                    var row = KindStore.TrailingZeros(bits);
                    var slot = start + row;
                    var now = view.Get(slot, levels) & watched;
                    var entered = emit ? view.Get(slot, edges) & watched : 0;
                    var stopped = emit ? held[slot] & ~now : 0;
                    if (validate || (entered | stopped) != 0)
                    {
                        for (var i = 0; i < events.Length; i++)
                        {
                            if (validate) _ = world.Event(slot, events[i]);
                            if (!emit || resolved[i] == 0) continue;
                            var bit = 1 << events[i];
                            if ((entered & bit) != 0)
                            {
                                players.Start(slot, resolved[i]);
                                Started++;
                            }
                            else if ((stopped & bit) != 0)
                            {
                                players.Stop(slot, resolved[i]);
                                Stopped++;
                            }
                        }
                    }
                    held[slot] = now;
                    if (now != 0) stillHeld |= 1ul << row;
                }
                tracked[chunk] = stillHeld;
            }
        }
    }
}
