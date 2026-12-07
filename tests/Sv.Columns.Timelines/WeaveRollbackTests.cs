using System.Runtime.InteropServices;
using Sv.Columns.Timelines.Glue;
using Tl;
using Tl.Gen.Tlb;
using Xunit;

namespace Sv.Columns.Timelines
{
    public readonly record struct Command(int Frame, int Who, string What, int Value);

    public sealed unsafe class Weave : IDisposable
    {
        public const int Capacity = 1024;
        public const int Ring = 64;
        public const int BurnDefault = 20;
        public const int MendDefault = 15;

        static byte[]? library;

        readonly TimelineWorld timelines;
        readonly PlaybackTable players;
        readonly KindStore kinds;
        readonly ParamTable table;
        readonly int[] layoutOfTemplate;
        readonly PlaybackImage[] images = new PlaybackImage[Ring];
        readonly PoisonCard[] cards;
        readonly FireOut[] fire;
        readonly HealingOut[] healing;
        readonly List<Command> script;

        public Weave(List<Command> script)
        {
            this.script = script;
            var spec = PackJson.Read(Rig.PackText());
            var burn = new ParamSource("burn", "*") { Add = "2", Min = "0", Max = "40" };
            burn.Terms.Add(new ParamTerm("self.Health", "0.05"));
            var mend = new ParamSource("mend", "*") { Add = "5" };
            mend.Terms.Add(new ParamTerm("self.RegenRate", "1.5"));
            spec.Timelines.Params.Add(burn);
            spec.Timelines.Params.Add(mend);
            Pack = spec.Compile();
            World = new ColumnWorld(Pack, Capacity, 1, 1, KernelChoice.Best, Ring);
            timelines = new TimelineWorld(Library());
            players = new PlaybackTable(Capacity);
            kinds = new KindStore(timelines, players);
            Requests = new TimelineRequests(timelines, Pack);
            var paramKinds = Pack.Params.Names.Select(n => (ParamKind)(byte)timelines.ParamTypeOf(timelines.ParamOf(n))).ToArray();
            Resolver = new ParamResolver(Pack, paramKinds, Capacity);
            table = new ParamTable(timelines.ParamCount, Resolver.Stride, Capacity);
            players.Params = table.Rows;
            layoutOfTemplate = new int[Pack.TemplateNames.Count];
            for (var t = 0; t < layoutOfTemplate.Length; t++)
            {
                var ids = Resolver.LayoutOf(t).Select(p => (ushort)timelines.ParamOf(Pack.Params.Names[p])).ToArray();
                layoutOfTemplate[t] = table.AddLayout(ids);
            }

            Resolver.Bind(table.ValuesOf(0), Resolver.Stride);
            for (var i = 0; i < Ring; i++)
            {
                images[i] = new PlaybackImage();
            }

            cards = GC.AllocateArray<PoisonCard>(Capacity, true);
            fire = GC.AllocateArray<FireOut>(Capacity, true);
            healing = GC.AllocateArray<HealingOut>(Capacity, true);
        }

        public CompiledPack Pack { get; }

        public ColumnWorld World { get; }

        public ParamResolver Resolver { get; }

        public TimelineRequests Requests { get; }

        public List<Cell> Cells { get; } = new List<Cell>();

        public List<ulong> Digests { get; } = new List<ulong>();

        public List<int> Playing { get; } = new List<int>();

        public int Frame { get; private set; }

        public int Spawn(string template)
        {
            var slot = World.Spawn(Pack.Template(template));
            table.SetLayout(slot, layoutOfTemplate[Pack.Template(template)]);
            return slot;
        }

        public int ValueOf(int slot, string param) => table.ValuesOf(slot)[Resolver.LayoutOf(World.View.TemplateOf(slot)).ToList().IndexOf(Pack.Params.IndexOf(param))];

        public void Step()
        {
            players.Save(images[Frame % Ring]);
            foreach (var command in script.Where(c => c.Frame == Frame))
            {
                if (command.What.StartsWith("start ", StringComparison.Ordinal))
                {
                    players.Start(command.Who, timelines.Find(command.What.Substring(6)));
                }
                else if (command.What.StartsWith("spawn ", StringComparison.Ordinal))
                {
                    Spawn(command.What.Substring(6));
                }
                else if (command.What == "despawn")
                {
                    World.Despawn(command.Who);
                    table.SetLayout(command.Who, 0);
                }
                else
                {
                    World.Set(command.Who, Pack.Lane(command.What), command.Value);
                }
            }

            Resolver.Resolve(World.View, default);
            timelines.Tick(players, true);
            new Tl.Generated.TlAuto_Sv_Columns_Timelines { C0_PoisonCard = cards, C1_FireOut = fire, C2_HealingOut = healing }.Run(timelines, players, true);
            Drain(MemoryMarshal.Cast<PoisonCard, int>(cards.AsSpan()), Rig.Card);
            Drain(MemoryMarshal.Cast<FireOut, int>(fire.AsSpan()), Rig.Fire);
            Drain(MemoryMarshal.Cast<HealingOut, int>(healing.AsSpan()), Rig.Healing);
            World.Step();
            Requests.Apply(players, World);
            Digests.Add(World.Digest());
            Playing.Add(Live());
            Frame++;
        }

        int Live()
        {
            var view = players.View;
            var live = 0;
            for (var entity = 0; entity < Capacity; entity++)
            {
                var run = view.RunOf(entity);
                for (var slot = 0; slot < view.CountOf(entity); slot++)
                {
                    if (run[slot].Timeline != 0 && (run[slot].Flags & PlaybackFlags.Stopping) == 0)
                    {
                        live++;
                    }
                }
            }

            return live;
        }

        public int Bound => table.Rows.Bound;

        public int[] Layouts => Enumerable.Range(0, 8).Select(slot => table.Rows.Header->Layouts[slot]).ToArray();

        public void SyncLayouts()
        {
            var view = World.View;
            for (var slot = 0; slot < Capacity; slot++)
            {
                table.SetLayout(slot, view.IsAlive(slot) ? layoutOfTemplate[view.TemplateOf(slot)] : 0);
            }
        }

        public void Grow(int entities)
        {
            table.Resize(entities);
            Resolver.Bind(table.ValuesOf(0), Resolver.Stride);
        }

        public void RollBack(int frame, List<Command> corrected)
        {
            World.Rewind(frame);
            players.Restore(images[frame % Ring]);
            Requests.RestoreEventState(World);
            SyncLayouts();
            Cells.RemoveAll(c => c.Frame >= frame);
            Digests.RemoveRange(frame, Digests.Count - frame);
            Playing.RemoveRange(frame, Playing.Count - frame);
            script.Clear();
            script.AddRange(corrected);
            Frame = frame;
        }

        void Drain(Span<int> values, string column)
        {
            for (var slot = 0; slot < values.Length; slot++)
            {
                if (values[slot] == 0)
                {
                    continue;
                }

                var cell = new Cell(Frame, slot, column, values[slot]);
                Cells.Add(cell);
                Rig.Apply(World, Pack, cell);
                values[slot] = 0;
            }
        }

        static byte[] Bytes<T>(T value) where T : unmanaged => MemoryMarshal.AsBytes(new Span<T>(ref value)).ToArray();

        static TypedTrack Track<T>(uint start, uint end, T clip) where T : unmanaged
        {
            var track = new TypedTrack { Type = typeof(TlNoSettings<T>) };
            track.Clips.Add(new TypedClip { Type = typeof(T), Start = start, End = end, Data = Bytes(clip) });
            return track;
        }

        public static byte[] Library()
        {
            if (library != null)
            {
                return library;
            }

            var made = new List<(TypedTimeline Timeline, string? Param)>
            {
                (new TypedTimeline { Name = TimelineCells.Burn, Duration = 4, Tracks = { Track(0u, 4u, new FireClip { Amount = BurnDefault }) } }, "burn"),
                (new TypedTimeline { Name = TimelineCells.Mend, Duration = 3, Tracks = { Track(0u, 3u, new HealingClip { Amount = MendDefault }) } }, "mend"),
                (new TypedTimeline { Name = TimelineCells.Poison, Duration = 4, Tracks = { Track(0u, 4u, new PoisonCardClip { Level = TimelineCells.PoisonLevel }) } }, null),
            };
            var manifest = LibraryBake.Manifest(made.Select(static t => t.Timeline.Name!).ToList(), new List<string>(), 60);
            var kindInputs = LibraryBake.Kinds(new[] { typeof(PoisonCardClip).Assembly });
            var parts = new List<LibraryPart>();
            foreach (var (timeline, param) in made)
            {
                var tlb = LibraryBake.BakeTyped(timeline, manifest);
                parts.Add(new LibraryPart
                {
                    Name = timeline.Name!,
                    Tlb = tlb,
                    Kinds = LibraryBake.KindPayload(timeline.Name!, tlb, kindInputs),
                    Next = (ushort)LibraryAssembler.NextOf(tlb),
                    Params = param == null ? null : new[] { new LibraryParam { Name = param, Track = 0, ClipStart = 0, FieldOffset = 0, Width = 4 } },
                });
            }

            var settings = LibrarySettings.Default;
            settings.Params = new[] { new LibraryParamDecl { Name = "burn", Type = ParamType.Int }, new LibraryParamDecl { Name = "mend", Type = ParamType.Int } };
            library = LibraryAssembler.Assemble(parts, 60, settings);
            return library;
        }

        public void Dispose()
        {
            foreach (var image in images)
            {
                image.Dispose();
            }

            players.Dispose();
            table.Dispose();
            Resolver.Dispose();
            World.Dispose();
            Pack.Dispose();
        }
    }

    public sealed class WeaveRollbackTests
    {
        const int Frames = 26;
        const int Late = 16;
        const int Back = 4;

        static List<Command> Script(bool corrected)
        {
            var script = new List<Command>
            {
                new Command(0, 0, "Aim", 2),
                new Command(0, 1, "Aim", 1),
                new Command(1, 0, "start burn", 0),
                new Command(2, 1, "start burn", 0),
                new Command(6, 1, "RegenRate", corrected ? 9 : 3),
                new Command(8, 1, "start mend", 0),
                new Command(9, 0, "start burn", 0),
                new Command(13, 1, "start burn", 0),
                new Command(18, 0, "start burn", 0),
                new Command(19, 1, "start mend", 0),
            };
            if (corrected)
            {
                script.Add(new Command(5, 0, "Health", 60));
                script.Add(new Command(12, 2, "start burn", 0));
            }
            else
            {
                script.Add(new Command(7, 0, "spawn dummy", 0));
                script.Add(new Command(8, 3, "start burn", 0));
                script.Add(new Command(10, 2, "despawn", 0));
            }

            return script;
        }

        static Weave Fresh(bool corrected, int frames)
        {
            var weave = new Weave(Script(corrected));
            Assert.Equal(0, weave.Spawn("dummy"));
            Assert.Equal(1, weave.Spawn("dummy"));
            Assert.Equal(2, weave.Spawn("dummy"));
            while (weave.Frame < frames)
            {
                weave.Step();
            }

            return weave;
        }

        [Fact]
        public void Params_reach_the_clip_and_follow_the_entity()
        {
            using var weave = Fresh(true, 3);
            Assert.Equal(7, weave.ValueOf(0, "burn"));
            Assert.Equal(5, weave.ValueOf(1, "mend"));
            Assert.Contains(new Cell(1, 0, Rig.Fire, 7), weave.Cells);
            Assert.Contains(new Cell(2, 1, Rig.Fire, 7), weave.Cells);
            Assert.Contains(new Cell(2, 0, Rig.Fire, 7), weave.Cells);
        }

        [Fact]
        public void A_coupled_rollback_equals_a_fresh_coupled_run()
        {
            using var fresh = Fresh(true, Frames);
            using var rolled = Fresh(false, Late);
            Assert.NotEqual(fresh.Digests.Take(Late), rolled.Digests);
            rolled.RollBack(Back, Script(true));
            while (rolled.Frame < Frames)
            {
                rolled.Step();
            }

            Assert.Equal(fresh.Cells, rolled.Cells);
            Assert.Equal(fresh.Digests, rolled.Digests);
            Assert.Equal(fresh.Bound, rolled.Bound);
            Assert.Equal(fresh.Layouts, rolled.Layouts);
            Assert.Contains(fresh.Cells, c => c.Slot == 2 && c.Column == Rig.Fire);
            Assert.Equal(3, rolled.Bound);
        }

        [Fact]
        public void Growing_the_param_table_and_binding_again_keeps_every_value()
        {
            using var fresh = Fresh(true, Frames);
            var grown = new Weave(Script(true));
            using (grown)
            {
                Assert.Equal(0, grown.Spawn("dummy"));
                Assert.Equal(1, grown.Spawn("dummy"));
                Assert.Equal(2, grown.Spawn("dummy"));
                while (grown.Frame < Frames)
                {
                    if (grown.Frame == 7)
                    {
                        grown.Grow(Weave.Capacity * 2);
                    }

                    grown.Step();
                }

                Assert.Equal(fresh.Cells, grown.Cells);
                Assert.Equal(fresh.Digests, grown.Digests);
            }
        }

        [Theory]
        [InlineData(0x5041)]
        [InlineData(0xB04D)]
        [InlineData(0x5347)]
        public void Oldest_retained_timeline_frame_replays_after_ring_wrap(int seed)
        {
            const int firstLate = 132;
            const int secondLate = 156;
            const int final = 188;

            static List<Command> Inputs(int seed, bool corrected)
            {
                var random = new Random(seed);
                var rows = new[] { 0, 1, 62, 64, 65, 69 };
                var verbs = new[] { "start burn", "start mend", "start poison" };
                var result = new List<Command>();
                for (var frame = 0; frame < final; frame++)
                {
                    var row = rows[random.Next(rows.Length)];
                    var aim = rows[random.Next(rows.Length)];
                    var verb = verbs[random.Next(verbs.Length)];
                    if (frame % 3 == 0) result.Add(new Command(frame, row, "Aim", aim));
                    if (frame % 2 == 0) result.Add(new Command(frame, row, verb, 0));
                    if (frame % 11 == 0) result.Add(new Command(frame, row, "RegenRate", 2 + frame % 7));
                    if (frame == 73)
                    {
                        result.Add(new Command(frame, 62, "Health", corrected ? 83 : 47));
                        result.Add(new Command(frame, 64, "RegenRate", corrected ? 9 : 3));
                        result.Add(new Command(frame, 64, "start mend", 0));
                    }
                    if (frame == 79) result.Add(new Command(frame, 63, "despawn", 0));
                    if (frame == 80) result.Add(new Command(frame, 0, "spawn dummy", 0));
                }
                return result;
            }

            static void Advance(Weave weave, int end)
            {
                while (weave.Frame < end) weave.Step();
            }

            using var authoritative = new Weave(Inputs(seed, true));
            using var predicted = new Weave(Inputs(seed, false));
            for (var i = 0; i < 70; ++i)
            {
                Assert.Equal(i, authoritative.Spawn("dummy"));
                Assert.Equal(i, predicted.Spawn("dummy"));
            }

            Advance(authoritative, final);
            Advance(predicted, firstLate);
            Assert.False(authoritative.Digests.Take(firstLate).SequenceEqual(predicted.Digests));

            Assert.Equal(firstLate - Weave.Ring, predicted.World.OldestFrame);
            predicted.RollBack(predicted.World.OldestFrame, Inputs(seed, true));
            Advance(predicted, secondLate);
            Assert.Equal(authoritative.Digests.Take(secondLate), predicted.Digests.AsEnumerable());

            Assert.Equal(secondLate - Weave.Ring, predicted.World.OldestFrame);
            predicted.RollBack(predicted.World.OldestFrame, Inputs(seed, true));
            Advance(predicted, final);
            Assert.Equal(authoritative.Digests, predicted.Digests);
            Assert.Equal(authoritative.Cells, predicted.Cells);
            Assert.Equal(authoritative.World.Count, predicted.World.Count);
            Assert.Equal(authoritative.Bound, predicted.Bound);
            Assert.Equal(authoritative.Layouts, predicted.Layouts);
            Assert.Contains(predicted.Cells, c => c.Slot >= 64);
        }

        [Fact]
        public void A_future_low_health_event_does_not_stop_an_earlier_timeline_after_rewind()
        {
            static List<Command> Commands() => new()
            {
                new Command(0, 0, "start poison", 0),
                new Command(2, 0, "start poison", 0),
                new Command(10, 0, "Health", 10),
            };

            using var expected = new Weave(Commands());
            using var restored = new Weave(Commands());
            Assert.Equal(0, expected.Spawn("dummy"));
            Assert.Equal(0, restored.Spawn("dummy"));
            while (expected.Frame < 11)
            {
                expected.Step();
                restored.Step();
            }

            Assert.True(restored.World.Event(0, restored.Pack.Event("LowHealth")));
            Assert.Single(expected.Cells, c => c.Frame == 2 && c.Column == Rig.Card);
            Assert.Equal(2, expected.Playing[2]);
            restored.RollBack(1, Commands());
            while (restored.Frame < 11)
            {
                restored.Step();
            }

            Assert.Equal(expected.Cells, restored.Cells);
            Assert.Equal(expected.Digests, restored.Digests);
            Assert.Equal(expected.Playing, restored.Playing);
        }

        [Fact]
        public void Resimulating_sv_alone_replays_stale_timeline_records()
        {
            using var fresh = Fresh(true, Late);
            using var naive = Fresh(false, Late);
            var inputs = naive.World.Inputs(6);
            for (var i = 0; i < inputs.ActionCount; i++)
            {
                if (inputs.Action(i).Kind == ColumnActionKind.Set && inputs.Action(i).Lane == naive.Pack.Lane("RegenRate"))
                {
                    inputs.ReplaceAction(i, ColumnAction.Set(1, naive.Pack.Lane("RegenRate"), 9));
                }
            }

            naive.World.Inputs(5).AddAction(ColumnAction.Set(0, naive.Pack.Lane("Health"), 60));
            naive.World.Resimulate();
            Assert.True(naive.World.Get(0, naive.Pack.Lane("Health")) > 0 && naive.World.Get(1, naive.Pack.Lane("Health")) > 0);
            Assert.NotEqual(fresh.World.Digest(), naive.World.Digest());
        }
    }
}
