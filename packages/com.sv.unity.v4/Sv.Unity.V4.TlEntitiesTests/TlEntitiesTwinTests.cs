using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using NUnit.Framework;
using Sv.Host;
using Sv.Kernels.NorthStar3;
using Sv.Kernels.NorthStar3.Glue;
using Sv.Unity.Timelines;
using Tl.Generated;
using Tl.Testing;
using Tl.Unity;
using Unity.Burst;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEditor.PackageManager;
using EcsWorld = Unity.Entities.World;

namespace Sv.Unity.TlEntitiesTests
{
    static class NorthStarOutboxGoesBack
    {
        static void SeedOutboxes(Stage stage)
        {
            stage.Entities.AddComponentData(stage.Player, new BleedingOut { Value = 17 });
            stage.Entities.AddComponentData(stage.Player, new PoisonOut { Value = 29 });
            stage.Keep(buffer => buffer.Keep<BleedingOut>().Keep<PoisonOut>());
        }

        [GoesBack(typeof(BleedingClip), typeof(BleedingOut))]
        static void Bleeding(Stage stage)
        {
            SeedOutboxes(stage);
            stage.Play(new BleedingClip { Amount = 3 });
        }

        [GoesBack(typeof(PoisonClip), typeof(PoisonOut))]
        static void Poison(Stage stage)
        {
            SeedOutboxes(stage);
            stage.Play(new PoisonClip { Amount = 5 });
        }
    }

    public sealed class JournalFrame
    {
        public readonly List<int[]> Spawns = new List<int[]>();
        public readonly List<string[]> DirectSends = new List<string[]>();
        public readonly List<string> TimelineSends = new List<string>();
        public long Number = -1;
        public ulong Digest;
    }

    public sealed class Replay
    {
        public readonly List<JournalFrame> Frames = new List<JournalFrame>();
        public readonly List<string> Failures = new List<string>();
        public readonly List<int> Spawned = new List<int>();
        public readonly Dictionary<int, Entity> PlayerOf = new Dictionary<int, Entity>();
        public ISvWorld Sv = null!;
        public int PoisonStartFrame;
        public int StatusSpawn;
        public ushort Poison;
        public bool MakePlayers = true;
        public int Next;
        public int TicksThisRender;
        public int TimelineCells;
        public ulong Final;

        public bool Done => Next >= Frames.Count;

        public JournalFrame Current => Frames[Next];
    }

    [DisableAutoCreation]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup), OrderFirst = true)]
    public partial class JournalFeedSystem : SystemBase
    {
        public Replay Replay = null!;

        protected override void OnUpdate()
        {
            var replay = Replay;
            if (replay.Done)
            {
                World.GetExistingSystemManaged<SvFixedStepGroup>().Enabled = false;
                return;
            }

            replay.TicksThisRender++;
            var frame = replay.Current;
            if (replay.Sv.Frame != frame.Number)
            {
                replay.Failures.Add($"frame {frame.Number}: the sv world is on frame {replay.Sv.Frame}");
            }

            foreach (var spawn in frame.Spawns)
            {
                var slot = replay.Sv.Spawn(spawn[0]);
                replay.Spawned.Add(slot);
                if (slot != spawn[1])
                {
                    replay.Failures.Add($"frame {frame.Number}: spawn got slot {slot}, the journal says {spawn[1]}");
                }

                if (replay.MakePlayers && !replay.PlayerOf.ContainsKey(slot))
                {
                    replay.PlayerOf[slot] = TlEntitiesTwinTests.Player(EntityManager, slot);
                }
            }

            foreach (var send in frame.DirectSends)
            {
                if (!replay.Sv.Send(TlEntitiesTwinTests.Int(send[1]), TlEntitiesTwinTests.Int(send[2]), TlEntitiesTwinTests.Int(send[3]), TlEntitiesTwinTests.Int(send[4]), TlEntitiesTwinTests.Int(send[5]), TlEntitiesTwinTests.Int(send[6]), Origin.Direct))
                {
                    replay.Failures.Add($"frame {frame.Number}: direct send refused");
                }
            }

            if (frame.Number == replay.PoisonStartFrame)
            {
                var status = replay.PlayerOf[replay.Spawned[replay.StatusSpawn]];
                global::Tl.TlRequests.Start(EntityManager.GetBuffer<TimelineRequest>(status), replay.Poison);
            }
        }
    }

    [DisableAutoCreation]
    [UpdateInGroup(typeof(SvSendGroup), OrderFirst = true)]
    public partial class OutboxCellRecordSystem : SystemBase
    {
        public Replay Replay = null!;

        protected override void OnUpdate()
        {
            var replay = Replay;
            if (replay.Done)
            {
                return;
            }

            EntityManager.CompleteAllTrackedJobs();
            var wrote = new List<string>();
            Cells<PoisonOut>(wrote, (int)Channel.Poison);
            Cells<BleedingOut>(wrote, (int)Channel.Bleeding);
            var expected = new List<string>(replay.Current.TimelineSends);
            wrote.Sort(StringComparer.Ordinal);
            expected.Sort(StringComparer.Ordinal);
            if (string.Join(", ", wrote) != string.Join(", ", expected))
            {
                replay.Failures.Add($"frame {replay.Current.Number}: tl wrote outbox cells [{string.Join(", ", wrote)}], the .NET host collected [{string.Join(", ", expected)}]");
            }

            replay.TimelineCells += wrote.Count;
        }

        void Cells<T>(List<string> wrote, int channel)
            where T : unmanaged, IComponentData, ISvOutboxCell
        {
            using var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SvSlot>(), ComponentType.ReadOnly<T>());
            var slots = query.ToComponentDataArray<SvSlot>(Allocator.Temp);
            var cells = query.ToComponentDataArray<T>(Allocator.Temp);
            for (var row = 0; row < slots.Length; row++)
            {
                if (cells[row].Amount != 0)
                {
                    wrote.Add(TlEntitiesTwinTests.SourceChannelAmount(slots[row].Value, channel, cells[row].Amount));
                }
            }
        }
    }

    [DisableAutoCreation]
    [UpdateInGroup(typeof(SvEventGroup), OrderLast = true)]
    public partial class DigestRecordSystem : SystemBase
    {
        public Replay Replay = null!;

        protected override void OnUpdate()
        {
            var replay = Replay;
            if (replay.Done)
            {
                return;
            }

            var frame = replay.Current;
            using (var query = EntityManager.CreateEntityQuery(ComponentType.ReadOnly<SvFrame>(), ComponentType.ReadOnly<SvFixedStep>()))
            {
                var stepped = query.GetSingleton<SvFrame>();
                if (stepped.Frame != frame.Number + 1)
                {
                    replay.Failures.Add($"frame {frame.Number}: the published frame is {stepped.Frame}");
                }

                if (stepped.LastDigest != frame.Digest)
                {
                    replay.Failures.Add($"frame {frame.Number}: digest {stepped.LastDigest:X16} differs from the .NET host {frame.Digest:X16}");
                }
            }

            replay.Next++;
        }
    }

    public sealed unsafe class TlEntitiesTwinTests
    {
        internal const int StatusEntityIsTheSecondSpawn = 1;
        internal const int NoPoisonStartFromTheTest = -1;
        internal const int PoisonStartsOnFrameOne = 1;
        const float FixedStep = 1f / 60f;

        static string PackageFolder => PackageInfo.FindForAssembly(typeof(TlEntitiesTwinTests).Assembly)!.resolvedPath;

        internal static string JournalPath(string journal) => Path.Combine(PackageFolder, "Sv.Unity.V4.Tests", "Twin", "northstar3", journal + ".twin.txt");

        static byte[] BakedLibrary() => File.ReadAllBytes(Path.Combine(PackageFolder, "Sv.NorthStar3", "game.bytes"));

        static TestCaseData Journal(string journal, int poisonStartFrame, int renderFps, int jobWorkers) =>
            new TestCaseData(journal, poisonStartFrame, renderFps, jobWorkers).SetName("TlEntities(" + journal + ", " + renderFps + " fps, workers " + jobWorkers + ")");

        public static IEnumerable<TestCaseData> Journals()
        {
            foreach (var renderFps in new[] { 30, 60, 144 })
            {
                foreach (var jobWorkers in new[] { 1, 11 })
                {
                    yield return Journal("poison_status_on_player", PoisonStartsOnFrameOne, renderFps, jobWorkers);
                    yield return Journal("poison_status_on_warded_player", PoisonStartsOnFrameOne, renderFps, jobWorkers);
                    yield return Journal("rifle_status_on_warded_player", PoisonStartsOnFrameOne, renderFps, jobWorkers);
                    yield return Journal("low_health_requests_poison", NoPoisonStartFromTheTest, renderFps, jobWorkers);
                    yield return Journal("low_health_then_healed", NoPoisonStartFromTheTest, renderFps, jobWorkers);
                }
            }
        }

        int jobWorkersBefore;
        bool synchronousBefore;

        [SetUp]
        public void SetUp()
        {
            SvWorlds.DisposeAll();
            jobWorkersBefore = JobsUtility.JobWorkerCount;
            synchronousBefore = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
        }

        [TearDown]
        public void TearDown()
        {
            BurstCompiler.Options.EnableBurstCompileSynchronously = synchronousBefore;
            JobsUtility.JobWorkerCount = jobWorkersBefore;
            SvWorlds.DisposeAll();
        }

        static ulong Hex(string text) => ulong.Parse(text, NumberStyles.HexNumber, CultureInfo.InvariantCulture);

        public static int Int(string text) => int.Parse(text, CultureInfo.InvariantCulture);

        public static string SourceChannelAmount(int source, int channel, int amount) => source + " " + channel + " " + amount;

        public static Entity Player(EntityManager manager, int slot)
        {
            var types = new List<ComponentType>
            {
                typeof(SvSlot),
                typeof(Playback),
                typeof(TimelineRequest),
                typeof(TimelinePlaying),
                typeof(PoisonOut),
                typeof(BleedingOut),
            };
            types.AddRange(PoisonFeedKind.Types);
            types.AddRange(BleedingFeedKind.Types);
            var entity = manager.CreateEntity(types.ToArray());
            manager.SetComponentData(entity, new SvSlot { Value = slot });
            manager.SetComponentEnabled<TimelinePlaying>(entity, false);
            PoisonFeedKind.Init(manager, entity);
            BleedingFeedKind.Init(manager, entity);
            return entity;
        }

        internal static Replay Read(string journal)
        {
            var lines = File.ReadAllLines(JournalPath(journal));
            Assert.That(lines[0], Is.EqualTo("twin 1"));
            Assert.That(Hex(lines[1].Split(' ')[2]), Is.EqualTo(Layout.PackHash), "the journal was recorded against another pack layout, rerun SV_UPDATE_TWIN=1 dotnet test tests/Sv.NorthStar3");
            var replay = new Replay();
            var pending = new JournalFrame();
            for (var at = 5; at < lines.Length; at++)
            {
                var part = lines[at].Split(' ');
                switch (part[0])
                {
                    case "spawn":
                        pending.Spawns.Add(new[] { Int(part[1]), Int(part[2]) });
                        break;
                    case "send" when (Origin)Int(part[7]) == Origin.Direct:
                        pending.DirectSends.Add(part);
                        break;
                    case "send":
                        pending.TimelineSends.Add(SourceChannelAmount(Int(part[2]), Int(part[4]), Int(part[5])));
                        break;
                    case "frame":
                        pending.Number = Int(part[1]);
                        break;
                    case "digest":
                        pending.Digest = Hex(part[1]);
                        replay.Frames.Add(pending);
                        pending = new JournalFrame();
                        break;
                    case "final":
                        replay.Final = Hex(part[1]);
                        break;
                    default:
                        Assert.Fail("unknown journal line: " + lines[at]);
                        break;
                }
            }

            Assert.That(pending.Spawns.Count + pending.DirectSends.Count + pending.TimelineSends.Count, Is.Zero, "the journal ends with lines after its last digest");
            return replay;
        }

        static EcsWorld FixedStepWorld()
        {
            var world = new EcsWorld("sv-tl-entities");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(FixedStepSimulationSystemGroup),
                typeof(global::Tl.TlSimulationGroup),
                typeof(TimelineSimulationGroup),
                typeof(TlFeedGroup),
                typeof(SvFixedStepGroup),
                typeof(SvSendGroup),
                typeof(SvEventGroup),
                typeof(TimelineRequestSystem),
                typeof(TimelineAdvanceSystem),
                typeof(TimelineKindTickSystem),
                typeof(TlKindSystem<TlAuto_Sv_NorthStar3_Entities_Jobs>),
                typeof(SvOpenFrameSystem),
                typeof(SvOutboxSystem<PoisonOut>),
                typeof(SvOutboxSystem<BleedingOut>),
                typeof(SvFixedStepSystem),
                typeof(SvTimelineRequestSystem),
                typeof(JournalFeedSystem),
                typeof(OutboxCellRecordSystem),
                typeof(DigestRecordSystem),
            });
            world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>().Timestep = FixedStep;
            return world;
        }

        [TestCaseSource(nameof(Journals))]
        public void Sv_steps_in_the_fixed_step_group_after_tl_and_every_frame_digest_equals_the_dotnet_host(string journal, int poisonStartFrame, int renderFps, int jobWorkers)
        {
            JobsUtility.JobWorkerCount = Math.Min(jobWorkers, JobsUtility.JobWorkerMaximumCount);
            var replay = Read(journal);
            var capacity = Int(File.ReadAllLines(JournalPath(journal))[3].Split(' ')[1]);
            using var sv = PackWorld.Create(new HostOptions { Workers = jobWorkers, Parts = 64, EntityCapacity = capacity });
            using var library = TlLibrary.FromBytes(BakedLibrary());
            var world = FixedStepWorld();
            try
            {
                var manager = world.EntityManager;
                library.Publish(manager);
                var handle = SvEntities.Publish(manager, sv, SvClock.FixedStep);
                TimelineRules.AddTo(SvTimelines.Rules(manager, handle), library.Find);
                replay.Sv = sv;
                replay.PoisonStartFrame = poisonStartFrame;
                replay.StatusSpawn = StatusEntityIsTheSecondSpawn;
                replay.Poison = library.Find("poison");
                Assert.That(replay.Poison, Is.Not.Zero, "the baked library has no poison timeline");
                world.GetExistingSystemManaged<JournalFeedSystem>().Replay = replay;
                world.GetExistingSystemManaged<OutboxCellRecordSystem>().Replay = replay;
                world.GetExistingSystemManaged<DigestRecordSystem>().Replay = replay;

                var simulation = world.GetExistingSystemManaged<SimulationSystemGroup>();
                var renderDelta = 1.0 / renderFps;
                var elapsed = 0.0;
                var mostTicks = 0;
                var rendersWithoutATick = 0;
                var renders = 0;
                for (; !replay.Done && renders < replay.Frames.Count * 8 + 8; renders++)
                {
                    replay.TicksThisRender = 0;
                    world.SetTime(new TimeData(elapsed, (float)renderDelta));
                    simulation.Update();
                    elapsed += renderDelta;
                    mostTicks = Math.Max(mostTicks, replay.TicksThisRender);
                    rendersWithoutATick += replay.TicksThisRender == 0 ? 1 : 0;
                }

                manager.CompleteAllTrackedJobs();
                Assert.That(replay.Failures, Is.Empty);
                Assert.That(replay.Done, Is.True, $"{renders} render frames at {renderFps} fps stepped only {replay.Next} of {replay.Frames.Count} journal frames");
                Assert.That(sv.Digest(), Is.EqualTo(replay.Final), "final digest differs from the .NET host");
                Assert.That(sv.Frame, Is.EqualTo(replay.Frames.Count), "sv stepped more fixed ticks than the journal has frames");
                if (renderFps < 60)
                {
                    Assert.That(mostTicks, Is.GreaterThan(1), $"at {renderFps} fps no render frame ran more than one fixed step");
                }

                if (renderFps > 60)
                {
                    Assert.That(rendersWithoutATick, Is.GreaterThan(0), $"at {renderFps} fps every render frame ran a fixed step");
                }

                Assert.That(replay.TimelineCells, Is.GreaterThan(0), "no tl timeline wrote an outbox cell");
                var unmanaged = world.Unmanaged;
                var poisonOutbox = unmanaged.GetUnsafeSystemRef<SvOutboxSystem<PoisonOut>>(world.GetExistingSystem<SvOutboxSystem<PoisonOut>>());
                var bleedingOutbox = unmanaged.GetUnsafeSystemRef<SvOutboxSystem<BleedingOut>>(world.GetExistingSystem<SvOutboxSystem<BleedingOut>>());
                var requests = unmanaged.GetUnsafeSystemRef<SvTimelineRequestSystem>(world.GetExistingSystem<SvTimelineRequestSystem>());
                Assert.That(poisonOutbox.Sent + bleedingOutbox.Sent, Is.EqualTo(replay.TimelineCells), "the outbox systems sent another number of records than tl wrote cells");
                Assert.That(poisonOutbox.Refused + bleedingOutbox.Refused, Is.Zero, "sv refused a timeline record");
                Assert.That(poisonOutbox.Probe, Is.EqualTo(SvProbe.Burst), "the poison outbox system ran as managed code instead of Burst");
                Assert.That(bleedingOutbox.Probe, Is.EqualTo(SvProbe.Burst), "the bleeding outbox system ran as managed code instead of Burst");
                if (poisonStartFrame == NoPoisonStartFromTheTest)
                {
                    Assert.That(requests.Started, Is.GreaterThan(0), "no sv event started a tl timeline");
                    Assert.That(requests.Probe, Is.EqualTo(SvProbe.Burst), "the timeline request system ran as managed code instead of Burst");
                }

                Assert.That(requests.Unmatched, Is.Zero, "an sv event named a slot with no tl player");
                for (var phase = 0; phase < FramePhases.Count; phase++)
                {
                    Assert.That(sv.ProbeOf((FramePhase)phase), Is.Not.EqualTo(SvProbe.Managed), $"{(FramePhase)phase} ran as managed code instead of Burst");
                }

                Assert.That(SvProbe.ManagedRuns, Is.Zero, "a phase ran as managed code instead of Burst");
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                world.Dispose();
            }
        }

        [Test]
        public void The_burst_outbox_sends_every_cell_when_a_tick_has_more_than_the_raw_arena_holds()
        {
            const int players = ArenaCore.SegmentRecords + 5000;
            const int hit = 3;
            using var sv = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = players });
            using var world = new EcsWorld("sv-outbox-overflow");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(FixedStepSimulationSystemGroup),
                typeof(SvFixedStepGroup),
                typeof(SvSendGroup),
                typeof(SvEventGroup),
                typeof(SvOpenFrameSystem),
                typeof(SvOutboxSystem<PoisonOut>),
                typeof(SvFixedStepSystem),
            });
            var manager = world.EntityManager;
            SvEntities.Publish(manager, sv, SvClock.FixedStep);
            using var entities = manager.CreateEntity(manager.CreateArchetype(typeof(SvSlot), typeof(PoisonOut)), players, Allocator.Temp);
            var slots = new int[players];
            for (var at = 0; at < players; at++)
            {
                slots[at] = sv.Spawn((int)Template.player);
                manager.SetComponentData(entities[at], new SvSlot { Value = slots[at] });
            }

            var full = sv.Read(slots[0], (int)Intrinsic.Health);
            for (var tick = 1; tick <= 3; tick++)
            {
                for (var at = 0; at < players; at++)
                {
                    manager.SetComponentData(entities[at], new PoisonOut { Value = hit });
                }

                world.GetExistingSystemManaged<SvFixedStepGroup>().Update();
                var missed = 0;
                for (var at = 0; at < players; at++)
                {
                    missed += sv.Read(slots[at], (int)Intrinsic.Health) == full - tick * hit ? 0 : 1;
                }

                Assert.That(missed, Is.Zero, $"players that did not get their {hit} poison in tick {tick}");
            }

            var outbox = world.Unmanaged.GetUnsafeSystemRef<SvOutboxSystem<PoisonOut>>(world.GetExistingSystem<SvOutboxSystem<PoisonOut>>());
            Assert.That(outbox.Sent, Is.EqualTo(3L * players));
            Assert.That(outbox.Refused, Is.Zero);
            Assert.That(outbox.Probe, Is.EqualTo(SvProbe.Burst), "the poison outbox system ran as managed code instead of Burst");
            Assert.That(sv.Loop.ExternalDropped, Is.Zero);
        }

        [Test]
        public void A_published_tl_library_moves_a_render_frame_sv_world_onto_the_fixed_step_clock()
        {
            using var sv = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 });
            using var library = TlLibrary.FromBytes(BakedLibrary());
            var world = new EcsWorld("sv-tl-clock");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type> { typeof(FixedStepSimulationSystemGroup), typeof(SvFixedStepGroup), typeof(SvSendGroup), typeof(SvEventGroup), typeof(SvTimelineClockSystem), typeof(SvStepSystem), typeof(SvOpenFrameSystem), typeof(SvFixedStepSystem) });
                var manager = world.EntityManager;
                var handle = SvEntities.Publish(manager, sv);
                Assert.That(manager.HasComponent<SvFixedStep>(handle), Is.False, "per-frame stepping is the default");
                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                Assert.That(manager.HasComponent<SvFixedStep>(handle), Is.False, "the clock moved with no tl library published");
                library.Publish(manager);
                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                Assert.That(manager.HasComponent<SvFixedStep>(handle), Is.True, "a published tl library left sv on the render-frame clock");
            }
            finally
            {
                world.Dispose();
            }
        }

        [Test]
        public void An_explicit_render_frame_sv_world_keeps_its_clock_when_a_tl_library_is_published()
        {
            using var sv = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 });
            using var library = TlLibrary.FromBytes(BakedLibrary());
            using var world = new EcsWorld("sv-explicit-render-clock");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(SvTimelineClockSystem),
                typeof(SvStepSystem),
            });
            var manager = world.EntityManager;
            var handle = SvEntities.Publish(manager, sv, SvClock.RenderFrame);
            library.Publish(manager);
            world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
            Assert.That(SvEntities.ClockOf(manager, handle), Is.EqualTo(SvClock.RenderFrame));

            world.GetExistingSystemManaged<SimulationSystemGroup>().Update();
            Assert.That(sv.Frame, Is.EqualTo(1));
        }
    }

    public sealed unsafe class TimelineWeaveTests
    {
        static global::Sv.Rules.PackPlan Hello()
        {
            var path = Path.Combine(PackageInfo.FindForAssembly(typeof(TimelineWeaveTests).Assembly)!.resolvedPath, "Samples~", "Hello", "Pack");
            string Read(string name) => File.ReadAllText(Path.Combine(path, name));
            var files = new global::Sv.Rules.PackSource(Read("values.sv.json"), Read("rules.sv.json"), Read("cards.sv.json"), Read("templates.sv.json"));
            return global::Sv.Rules.PackCompiler.Compile(files).Value!;
        }

        [Test]
        public void Chain_compiles_a_separate_json_file_for_a_v3_template_only()
        {
            var plan = Hello();
            var kinds = new Dictionary<string, global::Tl.ParamType> { ["hp"] = global::Tl.ParamType.Int };
            string source = @"{""terms"":[[""self.Health"",""1""]]}";
            string json = SvWeaveChain.WithSource("{}", "hp", "hero", source);
            Assert.That(json, Does.Contain("self.Health"));
            var bytes = SvWeaveChain.Bake(plan, json, kinds);
            Assert.AreEqual(bytes, SvWeaveChain.Bake(plan, SvWeaveChain.WithSource(json, "hp", "hero", source), kinds));
            Assert.Catch<Exception>(() => SvWeaveChain.Bake(plan, json.Replace("self.Health", "self.NotInThisPack"), kinds));
            Assert.Catch<Exception>(() => SvWeaveChain.Bake(plan, json, new Dictionary<string, global::Tl.ParamType>()));
            Assert.NotNull(global::Tl.Unity.Editor.TlClipEditor.ChainToHost);
        }

        [Test]
        public void An_exported_pack_recompiles_its_own_latest_sources_and_protects_local_edits()
        {
            string folder = Path.Combine(PackageInfo.FindForAssembly(typeof(TimelineWeaveTests).Assembly)!.resolvedPath, "Samples~", "Hello", "Pack");
            var kinds = new Dictionary<string, global::Tl.ParamType> { ["hp"] = global::Tl.ParamType.Int };
            string source = SvWeaveChain.WithSource("{}", "hp", "hero", @"{""terms"":[[""self.Health"",""1""]]}");
            string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
            string json = Path.Combine(root, "timelines.sv.json");
            string extra = Path.Combine(root, "user.txt");
            try
            {
                File.WriteAllText(extra, "designer");
                SvWeaveChain.Export(folder, source, kinds, root);
                string Read(string name) => File.ReadAllText(Path.Combine(root, name));
                var files = new global::Sv.Rules.PackSource(Read("values.sv.json"), Read("rules.sv.json"), Read("cards.sv.json"), Read("templates.sv.json"));
                var imported = global::Sv.Rules.PackCompiler.Compile(files).Value!;
                Assert.AreEqual(Hello().Hash, imported.Hash);
                string first = Read("timelines.sv.json");
                Assert.AreEqual(source, first);
                Assert.AreEqual("{\"hp\":\"Int\"}\n", Read("timelines.types.json"));
                byte[] before = SvWeaveChain.Bake(imported, first, kinds);
                Assert.NotNull(HostParamRows.Load(before, Pack()));
                var changed = source.Replace("self.Health", "self.Shield");
                SvWeaveChain.Export(folder, changed, kinds, root);
                Assert.AreEqual(changed, File.ReadAllText(json));
                CollectionAssert.AreNotEqual(before, SvWeaveChain.Bake(imported, Read("timelines.sv.json"), kinds));
                Assert.Catch<Exception>(() => SvWeaveChain.Export(folder, source.Replace("self.Health", "self.Unknown"), kinds, root));
                Assert.AreEqual(changed, File.ReadAllText(json));
                SvWeaveChain.Export(folder, "{}", kinds, root);
                Assert.AreEqual("{}", File.ReadAllText(json));
                Assert.AreEqual("{}\n", Read("timelines.types.json"));
                File.WriteAllText(json, "local edit");
                Assert.Throws<IOException>(() => SvWeaveChain.Export(folder, source, kinds, root));
                Assert.AreEqual("local edit", File.ReadAllText(json));
                Assert.AreEqual("designer", File.ReadAllText(extra));
            }
            finally { Directory.Delete(root, true); }
        }

        [Test]
        public void V3_overview_lists_template_overrides_clip_defaults_and_broken_declarations()
        {
            var errors = new List<string>();
            var settings = new[]
            {
                new global::Tl.Unity.Editor.TlParamSetting { Name = "hp", Type = global::Tl.ParamType.Int },
                new global::Tl.Unity.Editor.TlParamSetting { Name = "plain", Type = global::Tl.ParamType.Float }
            };
            var source = SvWeaveChain.WithSource("{}", "hp", "*", @"{""terms"":[[""self.Health"",""1""]]}");
            source = SvWeaveChain.WithSource(source, "hp", "knight", @"{""terms"":[[""self.Shield"",""2""]]}");
            var result = SvWeaveChain.Overview(Hello(), source, settings, errors);
            Assert.AreEqual(1, errors.Count);
            StringAssert.Contains("can saturate", errors[0]);
            errors.Clear();
            CollectionAssert.AreEqual(new[] { "Parameter", "TL type", "hero", "knight", "goblin", "dragon" }, result[0]);
            StringAssert.Contains("self.Health", result[1][2]);
            StringAssert.Contains("self.Shield", result[1][3]);
            StringAssert.Contains("2", result[1][3]);
            Assert.AreEqual("clip default", result[2][2]);
            SvWeaveChain.Overview(Hello(), source, Array.Empty<global::Tl.Unity.Editor.TlParamSetting>(), errors);
            StringAssert.Contains("hp", string.Join(" ", errors));
            errors.Clear();
            SvWeaveChain.Overview(Hello(), source.Replace("self.Health", "self.Typo"), settings, errors);
            StringAssert.Contains("Typo", string.Join(" ", errors));
        }

        [Test]
        public void The_v3_live_explanation_reads_only_published_values_and_scrub_follows_one_director_until_reload()
        {
            string directory = "Assets/TestWeave" + Guid.NewGuid().ToString("N");
            string root = Path.Combine(PackageInfo.FindForAssembly(typeof(TimelineWeaveTests).Assembly)!.resolvedPath, "Samples~", "Hello", "Pack");
            var binding = global::UnityEngine.ScriptableObject.CreateInstance<SvWeave>();
            var json = SvWeaveChain.WithSource("{}", "hp", "*", @"{""terms"":[[""self.Health"",""1""]]}");
            var clip = TlPoisonScene.PoisonTimeline();
            var otherClip = global::UnityEngine.ScriptableObject.CreateInstance<global::UnityEngine.Timeline.TimelineAsset>();
            var track = System.Linq.Enumerable.Single(clip.GetOutputTracks());
            var authored = (global::Tl.Unity.TlClip)System.Linq.Enumerable.Single(track.GetClips()).asset;
            var clipData = (Sv_Kernels_NorthStar3_Glue_PoisonClip_TlData)authored.Data;
            var settings = global::Tl.Unity.Editor.TlProjectSettings.instance;
            bool added = false;
            var first = new global::UnityEngine.GameObject("sv first");
            var second = new global::UnityEngine.GameObject("sv second");
            var director = first.AddComponent<global::UnityEngine.Playables.PlayableDirector>();
            var neighbor = second.AddComponent<global::UnityEngine.Playables.PlayableDirector>();
            director.playableAsset = neighbor.playableAsset = clip;
            director.playOnAwake = neighbor.playOnAwake = true;
            SvWeaveChain.Unregister();
            var original = global::Tl.Unity.Editor.TlPreview.PreviewParams;
            var oldLive = global::Tl.Unity.Editor.TlClipEditor.LiveValue;
            var oldChain = global::Tl.Unity.Editor.TlClipEditor.ChainToHost;
            try
            {
                if (!settings.TryParamType("hp", out _))
                {
                    Assert.IsTrue(settings.TryAddParam("hp", global::Tl.ParamType.Int, out var error), error);
                    added = true;
                }
                clipData.Amount_Param = "hp";
                global::UnityEditor.AssetDatabase.CreateFolder("Assets", Path.GetFileName(directory));
                foreach (string file in new[] { "values.sv.json", "rules.sv.json", "cards.sv.json", "templates.sv.json" })
                    File.Copy(Path.Combine(root, file), directory + "/" + file);
                string filePath = directory + "/values.sv.json";
                global::UnityEditor.AssetDatabase.ImportAsset(filePath, global::UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                binding.Values = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.TextAsset>(filePath);
                string sourcesPath = directory + "/hero.timelines.json";
                File.WriteAllText(sourcesPath, json);
                global::UnityEditor.AssetDatabase.ImportAsset(sourcesPath, global::UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                binding.Timelines = global::UnityEditor.AssetDatabase.LoadAssetAtPath<global::UnityEngine.TextAsset>(sourcesPath);
                global::UnityEditor.AssetDatabase.CreateAsset(binding, directory + "/Health.asset");
                SvWeaveChain.Rebuild(binding);
                SvWeaveChain.Register();
                SvWeaveChain.Register();
                StringAssert.Contains("self.Health", global::Tl.Unity.Editor.TlExport.ParamSource("hp"));
                int Poison()
                {
                    int total = 0;
                    Assert.IsTrue(global::Tl.Unity.Editor.TlPreview.Record(director,
                        (entities, actor, tick) => total += entities.GetComponentData<PoisonOut>(actor).Value));
                    return total;
                }

                SvWeaveChain.ClearTarget();
                int baked = Poison();
                Assert.Greater(baked, 0);
                SvWeaveChain.SelectTarget(binding, director, "hero");
                global::Tl.Unity.Editor.TlPreview.Clear();
                int chained = Poison();
                Assert.AreEqual(100 * baked, TlPoisonScene.Amount * chained);
                SvWeaveChain.ClearTarget();
                global::Tl.Unity.Editor.TlPreview.Clear();
                Assert.AreEqual(baked, Poison());

                using var ecs = new EcsWorld("v3 editor");
                var manager = ecs.EntityManager;
                ulong key = global::Tl.TlText.Of("hp").Value;
                byte type = (byte)global::Tl.ParamType.Int;
                var library = new KindIndex { ParamCount = 1, ParamKeys = &key, ParamTypes = &type, Stamp = 19 };
                var published = manager.CreateEntity(typeof(TimelineLibrary));
                manager.SetComponentData(published, new TimelineLibrary { Kinds = library });
                using var publishers = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
                var player = manager.CreateEntity();
                var pack = Pack();
                using var state = Sim(pack);
                int slot = state.Acquire(0);
                using (var owner = binding.Open(manager, pack, state, library))
                {
                    owner.Bind(player, slot);
                    Assert.IsNull(SvWeaveChain.Live("hp"));
                    owner.Sample();
                    string shown = global::Tl.Unity.Editor.TlClipEditor.LiveValue("hp");
                    StringAssert.Contains("hp = 100", shown);
                    StringAssert.Contains("hero", shown);
                    StringAssert.Contains("self.Health", shown);
                    int health = Hello().Schema.FindByName(global::Sv.Rules.ValueClass.Intrinsic, "Health")!.Lane;
                    Assert.IsTrue(state.Write(slot, health, 32));
                    StringAssert.Contains("hp = 100", SvWeaveChain.Live("hp"));
                    owner.Sample();
                    StringAssert.Contains("hp = 32", SvWeaveChain.Live("hp"));
                    manager.AddComponent<Disabled>(player);
                    Assert.IsNull(SvWeaveChain.Live("hp"));
                    manager.RemoveComponent<Disabled>(player);
                    owner.Unbind(player);
                    Assert.IsNull(SvWeaveChain.Live("hp"));
                }

                Assert.AreEqual(oldLive, global::Tl.Unity.Editor.TlClipEditor.LiveValue);
                Func<string, string> prior = name => "v4: " + name;
                Func<string, string> replacement = name => "new host: " + name;
                try
                {
                    global::Tl.Unity.Editor.TlClipEditor.LiveValue = prior;
                    using (var owner = binding.Open(manager, pack, state, library))
                    {
                        owner.Bind(player, slot);
                        owner.Sample();
                        string both = global::Tl.Unity.Editor.TlClipEditor.LiveValue("hp");
                        StringAssert.Contains("v4: hp", both);
                        StringAssert.Contains("hp = 32", both);
                    }
                    Assert.AreSame(prior, global::Tl.Unity.Editor.TlClipEditor.LiveValue);
                    using (binding.Open(manager, pack, state, library))
                        global::Tl.Unity.Editor.TlClipEditor.LiveValue = replacement;
                    Assert.AreSame(replacement, global::Tl.Unity.Editor.TlClipEditor.LiveValue);
                }
                finally { global::Tl.Unity.Editor.TlClipEditor.LiveValue = oldLive; }

                var hook = global::Tl.Unity.Editor.TlPreview.PreviewParams;
                Assert.IsNotNull(hook);
                SvWeaveChain.SelectTarget(binding, director, "hero");
                using var preview = hook(ecs, player, director);
                Assert.NotNull(preview);
                Assert.AreEqual(100, publishers.GetSingleton<TimelineParams>().Rows.Header->Values[manager.GetComponentData<TimelineParamRow>(player).Value]);
                var other = manager.CreateEntity();
                Assert.IsNull(hook(ecs, other, neighbor));
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(other));
                Assert.IsTrue(manager.HasComponent<TimelineParamRow>(player));
                SvWeaveChain.SelectTarget(binding, neighbor, "knight");
                Assert.IsTrue(publishers.IsEmptyIgnoreFilter);
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(player));
                using var fresh = hook(ecs, other, neighbor);
                Assert.NotNull(fresh);
                preview.Dispose();
                Assert.IsTrue(manager.HasComponent<TimelineParamRow>(other));
                neighbor.playableAsset = otherClip;
                Assert.IsNull(hook(ecs, other, neighbor));
                Assert.IsTrue(publishers.IsEmptyIgnoreFilter);
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(other));
                SvWeaveChain.SelectTarget(binding, director, "hero");
                using var pending = hook(ecs, player, director);
                Assert.NotNull(pending);
                SvWeaveChain.Unregister();
                Assert.IsTrue(publishers.IsEmptyIgnoreFilter);
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(player));
                Assert.AreEqual(original, global::Tl.Unity.Editor.TlPreview.PreviewParams);
                Assert.AreEqual(oldChain, global::Tl.Unity.Editor.TlClipEditor.ChainToHost);
                SvWeaveChain.Register();
                Assert.IsNull(global::Tl.Unity.Editor.TlPreview.PreviewParams(ecs, player, director));
            }
            finally
            {
                SvWeaveChain.ClearTarget();
                SvWeaveChain.Register();
                global::Tl.Unity.Editor.TlPreview.Clear();
                if (added) settings.RemoveParam("hp");
                global::UnityEngine.Object.DestroyImmediate(first);
                global::UnityEngine.Object.DestroyImmediate(second);
                global::UnityEngine.Object.DestroyImmediate(clip);
                global::UnityEngine.Object.DestroyImmediate(otherClip);
                if (binding != null && !global::UnityEditor.AssetDatabase.Contains(binding)) global::UnityEngine.Object.DestroyImmediate(binding);
                global::UnityEditor.AssetDatabase.DeleteAsset(directory);
            }
        }

        static SvTimelineRows Open(EcsWorld ecs, global::Sv.World state, HostPack pack)
        {
            ulong key = global::Tl.TlText.Of("health").Value;
            byte type = (byte)global::Tl.ParamType.Int;
            var library = new KindIndex { ParamCount = 1, ParamKeys = &key, ParamTypes = &type, Stamp = 17 };
            const string source = @"{""params"":{""health"":{""*"":{""terms"":[[""self.Health"",""1""]]}}}}";
            var data = SvWeaveChain.Bake(Hello(), source, new Dictionary<string, global::Tl.ParamType> { ["health"] = global::Tl.ParamType.Int });
            return new SvTimelineRows(ecs.EntityManager, state, library, HostParamRows.Load(data, pack));
        }

        static HostPack Pack()
        {
            var t = global::Sv.Rules.PackTables.Of(Hello());
            return new HostPack(t.Classes, t.Channels, t.Stats, t.TemplateValues, t.Cards, t.Sources, t.CurveValues, t.PackHash, t.ChannelIds);
        }

        static global::Sv.World Sim(HostPack pack)
        {
            var state = global::Sv.World.Create(pack.Classes, pack.Channels, 256, ringEpochs: 4, framesPerEpoch: 1);
            foreach (var template in pack.TemplateValues) state.AddTemplate(Array.ConvertAll(template, x => unchecked((uint)x)));
            return state;
        }

        [Test]
        public void A_recycled_actor_cannot_control_a_player_bound_before_the_quarantine()
        {
            var pack = Pack();
            using var state = Sim(pack);
            using var ecs = new EcsWorld("sv lifetime");
            using var binding = Open(ecs, state, pack);
            var manager = ecs.EntityManager;
            int slot = state.Acquire(0);
            var old = manager.CreateEntity();
            binding.Bind(old, slot);
            binding.Sample();
            Assert.IsTrue(state.Release(slot));
            for (int i = 0; i < state.RingEpochs; i++) state.EndFrame();
            Assert.AreEqual(slot, state.Acquire(0));
            var fresh = manager.CreateEntity();
            binding.Bind(fresh, slot);
            binding.Sample();
            Assert.AreEqual(1, binding.Count);
            Assert.IsFalse(manager.HasComponent<TimelineParamRow>(old));
            Assert.AreEqual(slot, manager.GetComponentData<TimelineParamRow>(fresh).Value);
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            Assert.AreNotEqual(0, query.GetSingleton<TimelineParams>().Rows.Header->Layouts[slot]);
            manager.AddComponent<Disabled>(fresh);
            binding.Sample();
            Assert.IsFalse(manager.HasComponent<TimelineParamRow>(fresh));
            Assert.AreEqual(0, binding.Count);
            manager.RemoveComponent<Disabled>(fresh);
            binding.Bind(fresh, slot);
            manager.DestroyEntity(fresh);
            binding.Sample();
            Assert.AreEqual(0, binding.Count);
            binding.Sample();
        }

        [Test]
        public void Row_reassignment_and_publisher_replacement_leave_foreign_rows_alone()
        {
            var pack = Pack();
            using var state = Sim(pack);
            using var ecs = new EcsWorld("sv ownership");
            var manager = ecs.EntityManager;
            int a = state.Acquire(0);
            int b = state.Acquire(0);
            var actor = manager.CreateEntity();
            manager.AddComponentData(actor, new SvSlot { Value = a });
            using var binding = Open(ecs, state, pack);
            binding.Bind(actor, a);
            manager.SetComponentData(actor, new SvSlot { Value = b });
            binding.Sample();
            Assert.IsFalse(manager.HasComponent<TimelineParamRow>(actor));
            Assert.Throws<ArgumentException>(() => binding.Bind(actor, a));
            binding.Bind(actor, b);
            manager.SetComponentData(actor, new TimelineParamRow { Value = 19 });
            binding.Sample();
            Assert.AreEqual(0, binding.Count);
            Assert.AreEqual(19, manager.GetComponentData<TimelineParamRow>(actor).Value);
            manager.RemoveComponent<TimelineParamRow>(actor);
            binding.Bind(actor, b);
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            manager.DestroyEntity(query.GetSingletonEntity());
            binding.Sample();
            Assert.AreEqual(0, binding.Count);
            Assert.IsFalse(manager.HasComponent<TimelineParamRow>(actor));
            using var next = Open(ecs, state, pack);
            next.Bind(actor, b);
            next.Sample();
            binding.Dispose();
            Assert.IsTrue(manager.HasComponent<TimelineParamRow>(actor));
            var publication = query.GetSingletonEntity();
            manager.SetComponentData(publication, default(TimelineParams));
            next.Sample();
            Assert.IsTrue(manager.Exists(publication));
            Assert.AreEqual(0, next.Count);
        }

        [TestCase(true)]
        [TestCase(false)]
        public void Disposing_either_world_before_the_reader_is_safe(bool ecsFirst)
        {
            var pack = Pack();
            using var state = Sim(pack);
            var ecs = new EcsWorld("sv teardown");
            try
            {
                using var binding = Open(ecs, state, pack);
                var player = ecs.EntityManager.CreateEntity();
                binding.Bind(player, state.Acquire(0));
                binding.Sample();
                if (ecsFirst) ecs.Dispose();
                else state.Dispose();
                binding.Sample();
                binding.Unbind(player);
                binding.Dispose();
                binding.Dispose();
                Assert.AreEqual(0, binding.Count);
                if (ecs.IsCreated) Assert.IsFalse(ecs.EntityManager.HasComponent<TimelineParamRow>(player));
            }
            finally
            {
                if (ecs.IsCreated) ecs.Dispose();
            }
        }

        [Test]
        public void Health_hits_the_bound_tl_field_and_dispose_unpublishes_the_rows()
        {
            var plan = Hello();
            const string data = @"{""params"":{""health"":{""*"":{""terms"":[[""self.Health"",""1""]]}}}}";
            var types = new Dictionary<string, global::Tl.ParamType> { ["health"] = global::Tl.ParamType.Int };
            byte[] payload = SvWeaveChain.Bake(plan, data, types);
            var t = global::Sv.Rules.PackTables.Of(plan);
            var pack = new HostPack(t.Classes, t.Channels, t.Stats, t.TemplateValues, t.Cards, t.Sources, t.CurveValues, t.PackHash, t.ChannelIds);
            using var state = global::Sv.World.Create(t.Classes, t.Channels, 256);
            foreach (var values in t.TemplateValues) state.AddTemplate(Array.ConvertAll(values, x => unchecked((uint)x)));
            int slot = state.Acquire(0);
            int lane = plan.Schema.FindByName(global::Sv.Rules.ValueClass.Intrinsic, "Health")!.Lane;
            using var ecs = new EcsWorld("v3 health to TL");
            var manager = ecs.EntityManager;
            var player = manager.CreateEntity();
            ulong key = global::Tl.TlText.Of("health").Value;
            byte type = (byte)global::Tl.ParamType.Int;
            var library = new KindIndex { ParamCount = 1, ParamKeys = &key, ParamTypes = &type, Stamp = 17 };
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            Assert.IsTrue(query.IsEmptyIgnoreFilter);
            ushort* binds = stackalloc ushort[5] { 0, 1, 0, 0, 4 };
            for (int cycle = 0; cycle < 2; cycle++)
            {
                using (var binding = new SvTimelineRows(manager, state, library, HostParamRows.Load(payload, pack)))
                {
                    binding.Bind(player, slot);
                    Assert.AreEqual(slot, manager.GetComponentData<TimelineParamRow>(player).Value);
                    foreach (var health in new[] { 100, 17, 0, 100 })
                    {
                        Assert.IsTrue(state.Write(slot, lane, health));
                        var frame = state.Frame;
                        var digest = state.Digest();
                        binding.Sample();
                        Assert.AreEqual(frame, state.Frame);
                        Assert.AreEqual(digest, state.Digest());
                        var rows = TimelineParams.Of(query, library);
                        int fallback = 9;
                        int copy = 0;
                        byte* clip = rows.Copy((byte*)&fallback, (byte*)&copy, 4, binds, 1, slot);
                        Assert.AreEqual(health, *(int*)clip);
                        Assert.AreEqual(9, fallback);
                    }
                }
                Assert.IsTrue(query.IsEmptyIgnoreFilter);
                Assert.IsFalse(manager.HasComponent<TimelineParamRow>(player));
            }
        }
    }
}
