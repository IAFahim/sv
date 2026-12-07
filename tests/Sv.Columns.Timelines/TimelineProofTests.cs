using Sv.Columns.Timelines.Glue;
using Sv.Pack;
using Tl;
using Xunit;

namespace Sv.Columns.Timelines
{
    public sealed class TimelineProofTests
    {
        const int Frames = 20;
        const int BurnStart = 1;
        const int MendStart = 12;
        const int LowHealthEntered = 4;

        sealed record Run(int Target, int Caster, List<ulong> Digests, List<Cell> Cells, int Health, int PoisonTicks, long Started, long Stopped);

        static List<Cell> Design(int target, int caster)
        {
            var cells = new List<Cell>();
            for (var frame = BurnStart; frame < BurnStart + 4; frame++)
            {
                cells.Add(new Cell(frame, caster, Rig.Fire, TimelineCells.BurnAmount));
            }

            cells.Add(new Cell(LowHealthEntered + 1, target, Rig.Card, TimelineCells.PoisonLevel));
            for (var frame = MendStart; frame < MendStart + 3; frame++)
            {
                cells.Add(new Cell(frame, target, Rig.Healing, TimelineCells.MendAmount));
            }

            return cells;
        }

        static Run Play(Func<CompiledPack, ICellSource> source)
        {
            using var rig = new Rig(source);
            var target = rig.Spawn("dummy");
            var caster = rig.Spawn("sniper");
            var timelines = rig.Source as TimelineCells;
            var digests = new List<ulong>();
            for (var frame = 0; frame < Frames; frame++)
            {
                if (frame == 0)
                {
                    rig.Set(caster, Rig.Aim, target + 1);
                }

                if (frame == BurnStart)
                {
                    timelines?.Start(caster, TimelineCells.Burn);
                }

                if (frame == MendStart)
                {
                    timelines?.Start(target, TimelineCells.Mend);
                }

                digests.Add(rig.Step());
            }

            return new Run(target, caster, digests, rig.Cells, rig.Get(target, "Health"), rig.Get(target, "PoisonTicks"), timelines?.Requests.Started ?? 0, timelines?.Requests.Stopped ?? 0);
        }

        static Run ThroughTl(int workers) => Play(pack => new TimelineCells(pack, workers));

        static Run ByHand(int target, int caster) => Play(pack => new HandCells(pack, Design(target, caster)));

        [Fact]
        public void The_committed_glue_equals_the_emitter_output()
        {
            var committed = File.ReadAllText(Path.Combine(Rig.Root, "tests", "Sv.Columns.Timelines", "Glue.g.cs")).Replace("\r\n", "\n");
            Assert.Equal(committed, ColumnsGlue.Emit(PackJson.Read(Rig.PackText()), "Sv.Columns.Timelines", false));
        }

        [Fact]
        public void The_generated_tracks_write_the_designed_cells_and_the_low_health_event_starts_the_poison_card()
        {
            var run = ThroughTl(1);
            Assert.Equal(Design(run.Target, run.Caster), run.Cells);
            Assert.Equal(1, run.Started);
            Assert.Equal(1, run.Stopped);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public unsafe void The_bridge_preserves_queue_order_and_clears_reused_latches(bool sparse)
        {
            const int capacity = 192;
            int[] edgeSlots = [1, 63, 64, 129];
            using var pack = PackJson.Read(Rig.PackText()).Compile();
            using var world = new ColumnWorld(pack, capacity, history: 8);
            using var timelines = new TimelineWorld(TimelineCells.Library());
            using var players = new PlaybackTable(capacity);
            var requests = new TimelineRequests(timelines, pack);
            var template = pack.Template("dummy");
            var health = pack.Lane("Health");
            for (var i = 0; i < capacity; i++) Assert.Equal(i, world.Spawn(template));
            if (sparse)
                for (var i = 0; i < capacity; i++)
                    if (!edgeSlots.Contains(i)) world.Despawn(i);

            void ReadQueue(RequestOp op, int[] slots)
            {
                var queue = players.Pending;
                Assert.Equal(slots.Length, queue->Count);
                for (var i = 0; i < slots.Length; i++)
                {
                    Assert.Equal(slots[i], queue->Item(i).Entity);
                    Assert.Equal(op, queue->Item(i).Op);
                    Assert.Equal(timelines.Find("poison"), queue->Item(i).Timeline);
                }

                RequestQueue.Clear(queue);
            }

            foreach (var slot in edgeSlots) world.Set(slot, health, 12);
            world.Step();
            requests.Apply(players, world);
            ReadQueue(RequestOp.Start, edgeSlots);
            var before = world.Frame;

            foreach (var slot in edgeSlots.Skip(1)) world.Despawn(slot);
            world.Step();
            requests.Apply(players, world);
            ReadQueue(RequestOp.Stop, []);
            while (world.Count < capacity) world.Spawn(template);
            world.Step();
            requests.Apply(players, world);
            ReadQueue(RequestOp.Stop, []);

            world.Rewind(before);
            requests.RestoreEventState(world);
            ReadQueue(RequestOp.Start, []);
            Assert.Equal(4L, requests.Started);
            Assert.Equal(0L, requests.Stopped);
            foreach (var slot in edgeSlots) world.Set(slot, health, 100);
            world.Step();
            requests.Apply(players, world);
            ReadQueue(RequestOp.Stop, edgeSlots);
        }

        [Fact]
        public void The_burn_poison_and_mend_timelines_move_health_as_the_pack_rules_say()
        {
            var run = ThroughTl(1);
            var health = 100 - 4 * TimelineCells.BurnAmount - TimelineCells.PoisonLevel * 4 + 3 * TimelineCells.MendAmount;
            Assert.Equal(health, run.Health);
            Assert.Equal(0, run.PoisonTicks);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(4)]
        public void Every_frame_digest_through_tl_equals_the_same_cells_written_by_hand(int workers)
        {
            var tl = ThroughTl(workers);
            var hand = ByHand(tl.Target, tl.Caster);
            Assert.Equal(hand.Cells, tl.Cells);
            Assert.Equal(hand.Digests, tl.Digests);
            Assert.Equal(hand.Health, tl.Health);
        }
    }
}
