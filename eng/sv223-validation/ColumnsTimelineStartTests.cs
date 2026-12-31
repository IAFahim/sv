using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sv.Columns.Entities.Timelines;
using Sv.Columns.Entities.TlTests.Glue;
using Tl.Generated;
using Tl.Unity;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.TestTools;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace Sv.Columns.Entities.TlTests
{
    public sealed class ColumnsTimelineStartTests
    {
        const double TicksPerSecond = 60.0;

        readonly List<Object> made = new List<Object>();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in made)
            {
                if (item != null)
                {
                    Object.DestroyImmediate(item);
                }
            }

            made.Clear();
        }

        static string Pack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestGlue/Pack~/arena-tl.json"));

        GameObject[] Objects(string json)
        {
            var poison = ScriptableObject.CreateInstance<TimelineAsset>();
            poison.name = "poison";
            made.Add(poison);
            var track = poison.CreateTrack<TlTrack>(null, "poison");
            track.Template = new Sv_Columns_Entities_TlTests_Glue_PoisonCardClip_TlData();
            var clip = track.CreateClip<TlClip>();
            clip.start = 0.0;
            clip.duration = 4 / TicksPerSecond;
            var packAsset = new TextAsset(json) { name = "arena-tl" };
            made.Add(packAsset);
            var worldObject = new GameObject("columns world");
            made.Add(worldObject);
            var world = worldObject.AddComponent<ColumnsWorldAuthoring>();
            world.Pack = packAsset;
            world.Capacity = 256;
            var unit = new GameObject("unit");
            made.Add(unit);
            var entity = unit.AddComponent<ColumnsEntityAuthoring>();
            entity.World = world;
            entity.Template = "dummy";
            var director = unit.AddComponent<PlayableDirector>();
            director.playableAsset = poison;
            director.playOnAwake = false;
            return new[] { worldObject, unit };
        }

        static World StartWorld()
        {
            var world = new World("sv columns timeline starts");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(TlLibrarySystem),
                typeof(TlTimelineRegisterSystem),
                typeof(ColumnsTimelineStartSystem),
                typeof(ColumnsTimelineClockSystem),
            });
            return world;
        }

        static Entity Single<T>(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<T>());
            Assert.AreEqual(1, query.CalculateEntityCount(), typeof(T).Name + " entities after baking");
            return query.GetSingletonEntity();
        }

        static ushort Find(EntityManager manager, Entity unit, string timeline)
        {
            var set = manager.GetBuffer<TlTimelineSet>(unit);
            for (var i = 0; i < set.Length; i++)
            {
                var blob = set[i].Blob;
                if (TlTimelineBlobs.NameOf(ref blob.Value) == timeline)
                {
                    return set[i].Id;
                }
            }

            return 0;
        }

        [Test]
        public void A_baked_world_starts_the_packs_timelines_by_name_without_code_and_warns_once_on_the_render_frame()
        {
            var json = Pack();
            using var pack = PackJson.Read(json).Compile();
            using var baked = new Baked(Objects(json));
            var world = StartWorld();
            try
            {
                var manager = world.EntityManager;
                manager.MoveEntitiesFrom(baked.World.EntityManager);
                var config = Single<ColumnsWorldConfig>(manager);
                var unit = Single<TlTimelineSet>(manager);
                Assert.IsTrue(manager.HasBuffer<ColumnsTimelineStart>(config), "the world authoring did not bake the pack's starts");
                Assert.IsFalse(manager.HasComponent<ColumnsFixedStep>(config), "the authoring asked for the render frame");

                LogAssert.Expect(LogType.Warning, new Regex("steps on the render frame.*Tick Fixed Step"));
                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                Assert.IsFalse(manager.IsComponentEnabled<TlUnregistered>(unit), "tl did not register the baked timeline");
                var poison = Find(manager, unit, "poison");
                Assert.AreNotEqual(0, poison, "the baked director has no poison timeline");
                Assert.IsFalse(manager.HasComponent<ColumnsFixedStep>(config), "the clock is the designer's choice; the glue only warns");
                var rules = manager.GetBuffer<ColumnsTimelineRule>(config);
                Assert.AreEqual(1, rules.Length, "one start in the pack, one rule");
                Assert.AreEqual(pack.Event("LowHealth"), rules[0].Event);
                Assert.AreEqual(poison, rules[0].Timeline);

                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                Assert.AreEqual(1, manager.GetBuffer<ColumnsTimelineRule>(config).Length, "a second update added the rule again");
                var starts = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineStartSystem>(world.GetExistingSystem<ColumnsTimelineStartSystem>());
                Assert.AreEqual(1, starts.Resolved);
                LogAssert.NoUnexpectedReceived();
            }
            finally
            {
                world.EntityManager.CompleteAllTrackedJobs();
                world.Dispose();
            }
        }

        [Test]
        public void ALateConfigWithManualRulesResolvesAgainstAnUnchangedTimelineSet()
        {
            using var world = new World("sv columns late starts");
            using var poison = TimelineBlob("poison", 1);
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<ColumnsTimelineStartSystem>();
            TimelineHolder(manager, poison, 7);
            var early = ConfigWithStart(manager, 1, "poison");
            system.Update(world.Unmanaged);
            Assert.AreEqual(7, manager.GetBuffer<ColumnsTimelineRule>(early)[0].Timeline);

            var late = ConfigWithStart(manager, 2, "poison");
            manager.AddBuffer<ColumnsTimelineRule>(late).Add(new ColumnsTimelineRule { Event = 3, Timeline = 20 });
            system.Update(world.Unmanaged);
            var rules = manager.GetBuffer<ColumnsTimelineRule>(late);
            Assert.AreEqual(2, rules.Length);
            Assert.AreEqual(20, rules[0].Timeline);
            Assert.AreEqual(7, rules[1].Timeline);
            Assert.AreEqual(2, rules[1].Event);
        }

        [Test]
        public void SameNameAssetsInvalidateTheAuthoredRuleUntilOnlyOneIsLoaded()
        {
            using var world = new World("sv columns ambiguous timeline names");
            using var first = TimelineBlob("poison", 1);
            using var second = TimelineBlob("poison", 2);
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<ColumnsTimelineStartSystem>();
            var config = ConfigWithStart(manager, 1, "poison");
            manager.AddBuffer<ColumnsTimelineRule>(config).Add(new ColumnsTimelineRule { Event = 2, Timeline = 20 });
            var firstHolder = TimelineHolder(manager, first, 7);
            TimelineHolder(manager, first, 7);
            system.Update(world.Unmanaged);
            Assert.AreEqual(7, manager.GetBuffer<ColumnsTimelineRule>(config)[1].Timeline);

            var secondHolder = TimelineHolder(manager, second, 8);
            LogAssert.Expect(LogType.Warning, new Regex("more than one registered timeline is named 'poison'"));
            system.Update(world.Unmanaged);
            system.Update(world.Unmanaged);
            var manual = manager.GetBuffer<ColumnsTimelineRule>(config);
            Assert.AreEqual(1, manual.Length);
            Assert.AreEqual(20, manual[0].Timeline);

            manager.DestroyEntity(secondHolder);
            manager.DestroyEntity(firstHolder);
            system.Update(world.Unmanaged);
            Assert.AreEqual(7, manager.GetBuffer<ColumnsTimelineRule>(config)[1].Timeline);
            LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void ChangingOrRemovingTheStartOrTimelineRemovesItsOldRule()
        {
            using var world = new World("sv columns stale starts");
            using var poison = TimelineBlob("poison", 1);
            using var antidote = TimelineBlob("antidote", 2);
            var manager = world.EntityManager;
            var system = world.GetOrCreateSystem<ColumnsTimelineStartSystem>();
            var first = TimelineHolder(manager, poison, 7);
            var second = TimelineHolder(manager, antidote, 8);
            var config = ConfigWithStart(manager, 1, "poison");
            system.Update(world.Unmanaged);
            var rules = manager.GetBuffer<ColumnsTimelineRule>(config);
            rules.Add(new ColumnsTimelineRule { Event = 1, Timeline = 7 });
            var start = manager.GetBuffer<ColumnsTimelineStart>(config);
            start[0] = new ColumnsTimelineStart { Event = 4, Timeline = new FixedString64Bytes("antidote") };

            system.Update(world.Unmanaged);
            rules = manager.GetBuffer<ColumnsTimelineRule>(config);
            Assert.AreEqual(2, rules.Length);
            Assert.AreEqual(7, rules[0].Timeline);
            Assert.AreEqual(8, rules[1].Timeline);
            Assert.AreEqual(4, rules[1].Event);

            manager.DestroyEntity(second);
            system.Update(world.Unmanaged);
            rules = manager.GetBuffer<ColumnsTimelineRule>(config);
            Assert.AreEqual(1, rules.Length);
            Assert.AreEqual(7, rules[0].Timeline);

            var set = manager.GetBuffer<TlTimelineSet>(first);
            set[0] = new TlTimelineSet { Id = 9, Blob = antidote };
            system.Update(world.Unmanaged);
            Assert.AreEqual(9, manager.GetBuffer<ColumnsTimelineRule>(config)[1].Timeline);

            manager.RemoveComponent<ColumnsTimelineStart>(config);
            system.Update(world.Unmanaged);
            rules = manager.GetBuffer<ColumnsTimelineRule>(config);
            Assert.AreEqual(1, rules.Length);
            Assert.AreEqual(7, rules[0].Timeline);
        }

        const string NormalRebindJson = @"{
            ""lanes"":[{""name"":""Flag"",""default"":1}],
            ""channels"":[""Input""],
            ""templates"":[{""name"":""unit""}],
            ""rules"":[{""event"":{""name"":""Visible"",""enter"":""Flag > 0"",""stay"":""Flag > 0""}}],
            ""timelines"":{""starts"":[{""event"":""Visible"",""timeline"":""notice""}]}
        }";

        byte[] NoticeTimelineTlb()
        {
            var timeline = ScriptableObject.CreateInstance<TimelineAsset>();
            timeline.name = "notice";
            timeline.durationMode = TimelineAsset.DurationMode.FixedLength;
            timeline.fixedDuration = 4 / TicksPerSecond;
            var track = timeline.CreateTrack<TlTrack>(null, "notice");
            made.Add(timeline);
            var actor = new GameObject("notice");
            made.Add(actor);
            var director = actor.AddComponent<PlayableDirector>();
            director.playableAsset = timeline;
            director.playOnAwake = false;
            director.SetGenericBinding(track, actor);
            using var baked = new Baked(new[] { actor });
            var manager = baked.World.EntityManager;
            var set = manager.GetBuffer<TlTimelineSet>(Single<TlTimelineSet>(manager), true);
            Assert.That(set.Length, Is.EqualTo(1));
            var blob = set[0].Blob;
            Assert.That(blob.IsCreated, Is.True);
            Assert.That(TlTimelineBlobs.NameOf(ref blob.Value), Is.EqualTo("notice"));
            Assert.That(blob.Value.TickRate, Is.EqualTo(60u));
            var bytes = TlTimelineBlobs.ToArray(ref blob.Value.Tlb);
            Assert.That(bytes.Length, Is.GreaterThan(0));
            return bytes;
        }

        static Entity RebindUnit(EntityManager manager, int template)
        {
            var unit = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.SetComponentData(unit, new ColumnsTemplate { Value = template });
            manager.AddBuffer<TimelineRequest>(unit);
            return unit;
        }

        static Entity RebindHostEntity(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            Assert.That(query.CalculateEntityCount(), Is.EqualTo(1));
            return query.GetSingletonEntity();
        }

        sealed class RebindBurstScope : IDisposable
        {
            readonly bool synchronousBefore;

            public RebindBurstScope()
            {
                Assert.That(BurstCompiler.IsEnabled, Is.True, "the authored rebind tests require Burst");
                synchronousBefore = BurstCompiler.Options.EnableBurstCompileSynchronously;
                BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            }

            public void Dispose() => BurstCompiler.Options.EnableBurstCompileSynchronously = synchronousBefore;
        }

        static void ResetRebindProbe(World world, SystemHandle requests) =>
            world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Probe = 0;

        static void RequireRebindBurst(World world, SystemHandle requests) =>
            Assert.That(world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Probe, Is.EqualTo(1),
                "the actual timeline request update ran managed or did not run");

        static void RequireRebindHostBurst(ColumnsBurstHost host)
        {
            Assert.That(host.BucketRanBurst, Is.True, "the actual bucket job ran managed");
            Assert.That(host.ResolveRanBurst, Is.True, "the actual resolve job ran managed");
        }

        static ColumnsBurstHost RebindTick(World world, SystemHandle step, SystemHandle requests, ColumnsBurstHost? expected = null)
        {
            int before = expected?.World.Frame ?? 0;
            step.Update(world.Unmanaged);
            var manager = world.EntityManager;
            var host = ColumnsStepSystem.HostOf(manager, RebindHostEntity(manager));
            host.Complete();
            manager.CompleteAllTrackedJobs();
            RequireRebindHostBurst(host);
            ResetRebindProbe(world, requests);
            requests.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RequireRebindBurst(world, requests);
            if (expected != null)
            {
                Assert.That(host, Is.SameAs(expected), "the host must not be replaced");
                Assert.That(host.World.Frame, Is.EqualTo(before + 1));
            }
            return host;
        }

        static string RebindDrain(EntityManager manager, Entity unit)
        {
            var buffer = manager.GetBuffer<TimelineRequest>(unit);
            var rows = new string[buffer.Length];
            for (int i = 0; i < rows.Length; i++) rows[i] = buffer[i].Op + ":" + buffer[i].Timeline;
            buffer.Clear();
            return string.Join(",", rows);
        }

        static void RebindBinding(EntityManager manager, Entity config, int evt, ushort expected)
        {
            var authored = manager.GetBuffer<ColumnsTimelineStart>(config, true);
            Assert.That(authored.Length, Is.EqualTo(1));
            Assert.That(authored[0].Event, Is.EqualTo(evt));
            Assert.That(authored[0].Timeline.ToString(), Is.EqualTo("notice"));
            Assert.That(authored[0].Ambiguous, Is.False);
            Assert.That(authored[0].Resolved, Is.EqualTo(expected));
            var table = manager.GetBuffer<ColumnsTimelineRule>(config, true);
            Assert.That(table.Length, Is.EqualTo(expected == 0 ? 0 : 1));
            if (expected != 0)
            {
                Assert.That(table[0].Event, Is.EqualTo(evt));
                Assert.That(table[0].Timeline, Is.EqualTo(expected));
                Assert.That(table[0].FromAuthoredStart, Is.True);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void An_event_that_leaves_while_unbound_does_not_stop_the_rebound_timeline(bool reverseOrder) => RunNormalRebind(reverseOrder, 0);

        [Test]
        public void A_live_event_that_leaves_on_the_rebind_tick_keeps_its_leaving_edge() => RunNormalRebind(false, 1);

        [Test]
        public void A_stable_authored_binding_has_one_start_and_one_stop_without_repeat() => RunNormalRebind(false, 2);

        void RunNormalRebind(bool reverseOrder, int variant)
        {
            using var burst = new RebindBurstScope();
            var source = PackJson.Read(NormalRebindJson);
            using var pack = source.Compile();
            using var packBlob = ColumnsPacks.Create(NormalRebindJson);
            byte[] tlb = NoticeTimelineTlb();
            using var first = TlTimelineBlobs.Create(new Unity.Entities.Hash128(1, 0, 0, 0), 60, "notice", tlb, null, null);
            using var second = TlTimelineBlobs.Create(new Unity.Entities.Hash128(2, 0, 0, 0), 60, "notice", tlb, null, null);
            using var world = new World("same world authored Visible notice");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            int evt = pack.Event("Visible"), lane = pack.Lane("Flag"), template = pack.Template("unit");
            int bit = 1 << evt;
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = packBlob, Capacity = 64, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            foreach (var authored in source.Timelines.Starts)
            {
                manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            }
            var oldHolder = TimelineHolder(manager, first, 7);
            Entity a, b;
            if (reverseOrder) { b = RebindUnit(manager, template); a = RebindUnit(manager, template); }
            else { a = RebindUnit(manager, template); b = RebindUnit(manager, template); }
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 7);
            var host = RebindTick(world, step, requests);
            var hostEntity = RebindHostEntity(manager);
            int slotA = manager.GetComponentData<ColumnsSlot>(a).Value;
            int slotB = manager.GetComponentData<ColumnsSlot>(b).Value;
            Assert.That(slotA, Is.Not.EqualTo(slotB));
            Assert.That(host.World.Count, Is.EqualTo(2));
            Assert.That(host.View.Event(slotA, evt) && host.View.Event(slotB, evt), Is.True);
            Assert.That(host.View.Entered(slotA, evt) && host.View.Entered(slotB, evt), Is.True);
            Assert.That(RebindDrain(manager, a), Is.EqualTo("Start:7"));
            Assert.That(RebindDrain(manager, b), Is.EqualTo("Start:7"));
            Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(a).Events, Is.EqualTo(bit));
            Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(b).Events, Is.EqualTo(bit));

            void SameHost()
            {
                Assert.That(RebindHostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
                Assert.That(manager.GetComponentData<ColumnsSlot>(a).Value, Is.EqualTo(slotA));
                Assert.That(manager.GetComponentData<ColumnsSlot>(b).Value, Is.EqualTo(slotB));
                Assert.That(host.World.Count, Is.EqualTo(2));
            }

            void NoRequests()
            {
                Assert.That(RebindDrain(manager, a), Is.Empty);
                Assert.That(RebindDrain(manager, b), Is.Empty);
                SameHost();
            }

            if (variant == 2)
            {
                RebindTick(world, step, requests, host);
                NoRequests();
                host.Sets.Set(slotA, lane, 0);
                RebindTick(world, step, requests, host);
                Assert.That(host.View.Event(slotA, evt), Is.False);
                Assert.That(host.View.Event(slotB, evt), Is.True);
                Assert.That(RebindDrain(manager, a), Is.EqualTo("Stop:7"));
                Assert.That(RebindDrain(manager, b), Is.Empty);
                RebindTick(world, step, requests, host);
                NoRequests();
                var final = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
                Assert.That(final.Started, Is.EqualTo(2L));
                Assert.That(final.Stopped, Is.EqualTo(1L));
                return;
            }

            manager.DestroyEntity(oldHolder);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 0);
            if (variant == 0) host.Sets.Set(slotA, lane, 0);
            RebindTick(world, step, requests, host);
            Assert.That(host.View.Event(slotA, evt), Is.EqualTo(variant == 1));
            Assert.That(host.View.Event(slotB, evt), Is.True);
            Assert.That(host.View.Entered(slotA, evt) || host.View.Entered(slotB, evt), Is.False);
            NoRequests();
            int maskA = manager.GetComponentData<ColumnsTimelineHeld>(a).Events;
            int maskB = manager.GetComponentData<ColumnsTimelineHeld>(b).Events;

            TimelineHolder(manager, second, 8);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 8);
            if (variant == 1) host.Sets.Set(slotA, lane, 0);
            RebindTick(world, step, requests, host);
            SameHost();
            Assert.That(host.View.Event(slotA, evt), Is.False);
            Assert.That(host.View.Event(slotB, evt), Is.True);
            Assert.That(host.View.Entered(slotA, evt) || host.View.Entered(slotB, evt), Is.False);
            string aRebound = RebindDrain(manager, a), bRebound = RebindDrain(manager, b);
            var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            TestContext.WriteLine($"variant={variant} reverse={reverseOrder} slots={slotA}/{slotB} unboundMasks={maskA}/{maskB} reboundRequests='{aRebound}'/'{bRebound}' started={counters.Started} stopped={counters.Stopped}");
            Assert.That(aRebound, Is.EqualTo(variant == 1 ? "Stop:8" : ""), "only a real leave at the rebind tick may stop the rebound timeline");
            Assert.That(bRebound, Is.Empty, "the still-active neighbor must not restart");
            Assert.That(counters.Started, Is.EqualTo(2L));
            Assert.That(counters.Stopped, Is.EqualTo(variant == 1 ? 1L : 0L));
            if (variant == 0) Assert.That(maskA, Is.EqualTo(0));
            Assert.That(maskB, Is.EqualTo(bit));

            host.Sets.Set(slotB, lane, 0);
            RebindTick(world, step, requests, host);
            Assert.That(RebindDrain(manager, a), Is.Empty);
            Assert.That(RebindDrain(manager, b), Is.EqualTo("Stop:8"), "the neighbor's real leaving edge is preserved");
            host.Sets.Set(slotA, lane, 1);
            RebindTick(world, step, requests, host);
            Assert.That(host.View.Entered(slotA, evt), Is.True);
            Assert.That(RebindDrain(manager, a), Is.EqualTo("Start:8"));
            Assert.That(RebindDrain(manager, b), Is.Empty);
            RebindTick(world, step, requests, host);
            NoRequests();
            host.Sets.Set(slotA, lane, 0);
            RebindTick(world, step, requests, host);
            Assert.That(RebindDrain(manager, a), Is.EqualTo("Stop:8"));
            Assert.That(RebindDrain(manager, b), Is.Empty);
            SameHost();
            var finalCounters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(finalCounters.Started, Is.EqualTo(3L));
            Assert.That(finalCounters.Stopped, Is.EqualTo(variant == 1 ? 3L : 2L));
        }

        public struct ZeroGroup : IComponentData { }
        public struct ActiveGroup : IComponentData { }
        public struct RetireGroup : IComponentData { }

        static Entity[] ChunkGroup<T>(EntityManager manager, int template, int count) where T : unmanaged, IComponentData
        {
            var group = new Entity[count];
            for (int i = 0; i < group.Length; i++)
            {
                group[i] = RebindUnit(manager, template);
                manager.AddComponent<T>(group[i]);
            }
            return group;
        }

        static uint[] HeldVersions<T>(EntityManager manager) where T : unmanaged, IComponentData
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<T>(), ComponentType.ReadOnly<ColumnsTimelineHeld>(),
                ComponentType.ReadOnly<ColumnsSlot>(), ComponentType.ReadOnly<TimelineRequest>());
            var handle = manager.GetComponentTypeHandle<ColumnsTimelineHeld>(true);
            using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            var versions = new uint[chunks.Length];
            for (int c = 0; c < chunks.Length; c++)
                versions[c] = chunks[c].GetChangeVersion(ref handle);
            Assert.That(versions.Length, Is.GreaterThan(0));
            return versions;
        }

        static Dictionary<Entity, (Entity Anchor, uint Version, bool Retires)> RetireChunkVersions(EntityManager manager, HashSet<Entity> retiring)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<RetireGroup>(), ComponentType.ReadOnly<ColumnsTimelineHeld>(),
                ComponentType.ReadOnly<ColumnsSlot>(), ComponentType.ReadOnly<TimelineRequest>());
            var held = manager.GetComponentTypeHandle<ColumnsTimelineHeld>(true);
            var entityType = manager.GetEntityTypeHandle();
            using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            var found = new Dictionary<Entity, (Entity Anchor, uint Version, bool Retires)>();
            for (int c = 0; c < chunks.Length; c++)
            {
                var chunk = chunks[c];
                var rows = chunk.GetNativeArray(entityType);
                Assert.That(rows.Length, Is.GreaterThan(0));
                bool retires = false;
                for (int i = 0; i < rows.Length; i++)
                    retires |= retiring.Contains(rows[i]);
                uint version = chunk.GetChangeVersion(ref held);
                for (int i = 0; i < rows.Length; i++)
                    found.Add(rows[i], (rows[0], version, retires));
            }
            return found;
        }

        static int DescriptorCount(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTimelineHeld>(),
                ComponentType.ReadOnly<ColumnsSlot>(), ComponentType.ReadOnly<TimelineRequest>());
            using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            return chunks.Length;
        }

        [TestCase(3, false)]
        [TestCase(3, true)]
        [TestCase(132, false)]
        [TestCase(132, true)]
        public void DirectChunksRetireOnlyRealLeavesAndPreserveOtherGroups(int count, bool reverseOrder)
        {
            using var burst = new RebindBurstScope();
            var source = PackJson.Read(NormalRebindJson);
            using var pack = source.Compile();
            using var packBlob = ColumnsPacks.Create(NormalRebindJson);
            var tlb = NoticeTimelineTlb();
            using var first = TlTimelineBlobs.Create(new Unity.Entities.Hash128(1, 0, 0, 0), 60, "notice", tlb, null, null);
            using var second = TlTimelineBlobs.Create(new Unity.Entities.Hash128(2, 0, 0, 0), 60, "notice", tlb, null, null);
            using var world = new World("ordinary held chunk controls");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            int evt = pack.Event("Visible"), lane = pack.Lane("Flag"), template = pack.Template("unit");
            int bit = 1 << evt;
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = packBlob, Capacity = 512, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            foreach (var authored in source.Timelines.Starts)
                manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            var holder = TimelineHolder(manager, first, 7);
            Entity[] zero, active, retire;
            if (reverseOrder)
            {
                retire = ChunkGroup<RetireGroup>(manager, template, count);
                active = ChunkGroup<ActiveGroup>(manager, template, count);
                zero = ChunkGroup<ZeroGroup>(manager, template, count);
            }
            else
            {
                zero = ChunkGroup<ZeroGroup>(manager, template, count);
                active = ChunkGroup<ActiveGroup>(manager, template, count);
                retire = ChunkGroup<RetireGroup>(manager, template, count);
            }
            var groups = new[] { zero, active, retire };
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 7);
            var host = RebindTick(world, step, requests);
            var hostEntity = RebindHostEntity(manager);
            int[][] slots = new[] { new int[count], new int[count], new int[count] };
            var uniqueSlots = new System.Collections.Generic.HashSet<int>();
            for (int g = 0; g < groups.Length; g++)
                for (int i = 0; i < count; i++)
                {
                    slots[g][i] = manager.GetComponentData<ColumnsSlot>(groups[g][i]).Value;
                    Assert.That(uniqueSlots.Add(slots[g][i]), Is.True);
                    Assert.That(host.View.Event(slots[g][i], evt), Is.True);
                    Assert.That(RebindDrain(manager, groups[g][i]), Is.EqualTo("Start:7"));
                    Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(groups[g][i]).Events, Is.EqualTo(bit));
                }

            void SameHost()
            {
                Assert.That(RebindHostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
                Assert.That(host.World.Count, Is.EqualTo(3 * count));
                for (int g = 0; g < groups.Length; g++)
                    for (int i = 0; i < count; i++)
                        Assert.That(manager.GetComponentData<ColumnsSlot>(groups[g][i]).Value, Is.EqualTo(slots[g][i]));
            }

            void NoRequests()
            {
                for (int g = 0; g < groups.Length; g++)
                    for (int i = 0; i < count; i++)
                        Assert.That(RebindDrain(manager, groups[g][i]), Is.Empty);
                SameHost();
            }

            for (int i = 0; i < count; i++) host.Sets.Set(slots[0][i], lane, 0);
            RebindTick(world, step, requests, host);
            for (int i = 0; i < count; i++)
            {
                Assert.That(RebindDrain(manager, zero[i]), Is.EqualTo("Stop:7"));
                Assert.That(RebindDrain(manager, active[i]), Is.Empty);
                Assert.That(RebindDrain(manager, retire[i]), Is.Empty);
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(zero[i]).Events, Is.Zero);
            }
            int descriptorCount = DescriptorCount(manager);
            Assert.That(descriptorCount, Is.GreaterThanOrEqualTo(3));
            manager.DestroyEntity(holder);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 0);
            int retiredCount = count < 128 ? 1 : count - 1;
            var retiring = new HashSet<Entity>();
            for (int i = 0; i < retiredCount; i++)
            {
                retiring.Add(retire[i]);
                host.Sets.Set(slots[2][i], lane, 0);
            }

            uint[] zeroBefore = HeldVersions<ZeroGroup>(manager);
            uint[] activeBefore = HeldVersions<ActiveGroup>(manager);
            var retireBefore = RetireChunkVersions(manager, retiring);
            Assert.That(retireBefore.Count, Is.EqualTo(count));
            RebindTick(world, step, requests, host);
            NoRequests();
            CollectionAssert.AreEqual(zeroBefore, HeldVersions<ZeroGroup>(manager), "zero chunks never acquire a held write view");
            CollectionAssert.AreEqual(activeBefore, HeldVersions<ActiveGroup>(manager), "active-only chunks never acquire a held write view");
            var retireAfter = RetireChunkVersions(manager, retiring);
            Assert.That(retireAfter.Count, Is.EqualTo(retireBefore.Count));
            var changedChunks = new HashSet<Entity>();
            var originalChunks = new HashSet<Entity>();
            foreach (var pair in retireBefore)
            {
                var previous = pair.Value;
                var current = retireAfter[pair.Key];
                Assert.That(current.Anchor, Is.EqualTo(previous.Anchor), "the chunk membership must not move");
                Assert.That(current.Retires, Is.EqualTo(previous.Retires));
                bool changed = current.Version != previous.Version;
                Assert.That(changed, Is.EqualTo(previous.Retires), "only chunks containing an event that actually left may stamp held data");
                originalChunks.Add(previous.Anchor);
                if (changed) changedChunks.Add(current.Anchor);
            }

            Assert.That(changedChunks.Count, Is.GreaterThan(0), "actual held writes stamp a physical changed chunk");

            for (int i = 0; i < count; i++)
            {
                Assert.That(host.View.Event(slots[0][i], evt), Is.False);
                Assert.That(host.View.Event(slots[1][i], evt), Is.True);
                Assert.That(host.View.Event(slots[2][i], evt), Is.EqualTo(i >= retiredCount));
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(zero[i]).Events, Is.Zero);
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(active[i]).Events, Is.EqualTo(bit));
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(retire[i]).Events, Is.EqualTo(i < retiredCount ? 0 : bit));
            }

            var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(counters.Started, Is.EqualTo(3L * count));
            Assert.That(counters.Stopped, Is.EqualTo((long)count));
            TestContext.WriteLine($"actors={3 * count} chunks={descriptorCount} descriptorSize={Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<ArchetypeChunk>()} changedRetireVersions={changedChunks.Count}/{originalChunks.Count} retired={retiredCount} reverse={reverseOrder}");
            TimelineHolder(manager, second, 8);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 8);
            RebindTick(world, step, requests, host);
            NoRequests();
            host.Sets.Set(slots[1][0], lane, 0);
            host.Sets.Set(slots[2][count - 1], lane, 0);
            RebindTick(world, step, requests, host);
            Assert.That(RebindDrain(manager, active[0]), Is.EqualTo("Stop:8"));
            Assert.That(RebindDrain(manager, retire[count - 1]), Is.EqualTo("Stop:8"));
            NoRequests();
            host.Sets.Set(slots[0][0], lane, 1);
            RebindTick(world, step, requests, host);
            Assert.That(RebindDrain(manager, zero[0]), Is.EqualTo("Start:8"));
            NoRequests();
            host.Sets.Set(slots[0][0], lane, 0);
            RebindTick(world, step, requests, host);
            Assert.That(RebindDrain(manager, zero[0]), Is.EqualTo("Stop:8"));
            NoRequests();
            counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(counters.Started, Is.EqualTo(3L * count + 1));
            Assert.That(counters.Stopped, Is.EqualTo((long)count + 3));
        }

        [Test]
        public void WarmAllZeroUnboundChunksHaveNoChangedVersionOrManagedAllocation()
        {
            using var burst = new RebindBurstScope();
            var source = PackJson.Read(NormalRebindJson);
            using var pack = source.Compile();
            using var packBlob = ColumnsPacks.Create(NormalRebindJson);
            using var blob = TlTimelineBlobs.Create(new Unity.Entities.Hash128(1, 0, 0, 0), 60, "notice", NoticeTimelineTlb(), null, null);
            using var world = new World("valid all-zero unbound host");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            int evt = pack.Event("Visible"), lane = pack.Lane("Flag"), template = pack.Template("unit");
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = packBlob, Capacity = 128, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            foreach (var authored in source.Timelines.Starts)
                manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            var holder = TimelineHolder(manager, blob, 7);
            var units = ChunkGroup<ZeroGroup>(manager, template, 96);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 7);
            var host = RebindTick(world, step, requests);
            foreach (var unit in units)
            {
                Assert.That(RebindDrain(manager, unit), Is.EqualTo("Start:7"));
                host.Sets.Set(manager.GetComponentData<ColumnsSlot>(unit).Value, lane, 0);
            }
            RebindTick(world, step, requests, host);
            foreach (var unit in units)
                Assert.That(RebindDrain(manager, unit), Is.EqualTo("Stop:7"));
            manager.DestroyEntity(holder);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 0);
            for (int frame = 0; frame < 16; frame++) RebindTick(world, step, requests, host);
            uint[] before = HeldVersions<ZeroGroup>(manager);
            int descriptors = DescriptorCount(manager);
            var hostEntity = RebindHostEntity(manager);
            int beforeFrame = host.World.Frame;
            long managed = 0;
            for (int frame = 0; frame < 64; frame++)
            {
                step.Update(world.Unmanaged);
                host.Complete();
                manager.CompleteAllTrackedJobs();
                RequireRebindHostBurst(host);
                ResetRebindProbe(world, requests);
                long bytes = GC.GetAllocatedBytesForCurrentThread();
                requests.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                managed += GC.GetAllocatedBytesForCurrentThread() - bytes;
                RequireRebindBurst(world, requests);
            }
            Assert.That(RebindHostEntity(manager), Is.EqualTo(hostEntity));
            Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
            Assert.That(host.World.Frame, Is.EqualTo(beforeFrame + 64));
            CollectionAssert.AreEqual(before, HeldVersions<ZeroGroup>(manager));
            for (int i = 0; i < units.Length; i++)
            {
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events, Is.Zero);
                Assert.That(manager.GetBuffer<TimelineRequest>(units[i], true).Length, Is.Zero);
            }
            var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(counters.Started, Is.EqualTo((long)units.Length));
            Assert.That(counters.Stopped, Is.EqualTo((long)units.Length));
            int descriptorSize = Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<ArchetypeChunk>();
            TestContext.WriteLine($"actors={units.Length} descriptors={descriptors} descriptorSize={descriptorSize} descriptorPayload={descriptors * descriptorSize} priorHeldSnapshotPayload={4 * units.Length} calls=64 managed={managed}");
            Assert.That(managed, Is.Zero);
        }

        static string RequestCostDigest(string phase)
        {
            switch (phase)
            {
                case "bound-steady-96": return "a062d8c7ab3e18329f5039b8c81868c6525e700a0b8c8027ca94daf162beee9e";
                case "bound-leave-96": return "611ffc4faa6c5ac704cb14c339e7b61777376b1a3a9e7725bb073a316168b85f";
                case "bound-enter-96": return "d6d04240c5a10dd3ffed14a838235f179148f812b4bbedf75c82ce21602109e6";
                case "unbound-zero-96": return "76971da6e845addf17eea394ba4e37721e3c263bb6a5a65514d1a7d3707d60fa";
                case "unbound-active-96": return "45bec318a7b1f782c61ab93973043772c6f145cc6d205333a0d758e22d4c55ef";
                case "unbound-zero-3": return "a36172ebce08bfe11648d557aaf86406809188a7c1f880650b47279cfa6b2f97";
                case "unbound-retire-6/1": return "d6c5087f0c9d8daf54d59e0e9ff662b9d0835b910b527e7657d77c1694ecbf58";
                case "rebind-quiet-6/1": return "93bce8df885902d1929c07ba340fbce1bde6fe6cdf057d190beeebb88108b0ce";
                case "rebind-leave-6/1": return "b299bf1123c6da851dff249f512cfcaea75b416bc68dab3aa81a3da5bad3f702";
                case "rebind-enter-6/1": return "d3b4011634e7d8e6c03ad14a17393f493d52f83cdc1faf3569f2f6f0fa0600a1";
                case "rebind-final-leave-6/1": return "396e87cfd53fd512081d24adcf4f5dd8a36c861112f6076f1c5be5079e261ef6";
                case "unbound-retire-9/1": return "b3780096e68e9b2ecc251c6f7143ad950a1010ac29c52822084c8104aabd76ce";
                case "rebind-quiet-9/1": return "ec356e87dfe46c7deddbe130e3329fd08022eea566414724919e360a6b18b87f";
                case "rebind-leave-9/1": return "71ba717549b357fb45030c35a9aacf1969b79406be5c5837c865a45cb35625cf";
                case "rebind-enter-9/1": return "7e58a90ff507ae8233ea6aad7c2e3cb7ec2c2004c1f9a3d5fbc25a934c8e4812";
                case "rebind-final-leave-9/1": return "95d42963b6c729e0f9892bf122b665cc65d3a691bee8ba764d9716f3c5c3e118";
                case "unbound-retire-396/131": return "7658c18c019e521a4a42c993fbacda1371af5ed58e5143f230c5541163abc354";
                case "rebind-quiet-396/131": return "5bce5252b247ff9786d2264168c17f8cd25d02099bafc70d1447c18bb7640481";
                case "rebind-leave-396/131": return "5882abb0310e853868444edfa72296ad292e7359b02d6a1ce3f24cba17643c2a";
                case "rebind-enter-396/131": return "02756a58a9f18b329df9d7aa8bf7bc7769c2c54014c4eb0d32ed8199e253de49";
                case "rebind-final-leave-396/131": return "942c70affecabb4a6e17a02402a1c9cdbd9661eeb9cd239beb0384017a4e6677";
                default: throw new ArgumentOutOfRangeException(nameof(phase), phase, "unknown request cost phase");
            }
        }

        static int[] RequestCostOccupancy(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTimelineHeld>(),
                ComponentType.ReadOnly<ColumnsSlot>(), ComponentType.ReadOnly<TimelineRequest>());
            using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
            var entityType = manager.GetEntityTypeHandle();
            var occupancy = new int[chunks.Length];
            for (int c = 0; c < chunks.Length; c++)
                occupancy[c] = chunks[c].GetNativeArray(entityType).Length;
            Array.Sort(occupancy);
            return occupancy;
        }

        [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
        struct RequestCostTimespec
        {
            public long Seconds;
            public long Nanoseconds;
            public RequestCostTimespec(long seconds, long nanoseconds) { Seconds = seconds; Nanoseconds = nanoseconds; }
        }

        [System.Runtime.InteropServices.DllImport("libc.so.6", EntryPoint = "clock_gettime", ExactSpelling = true,
            CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
        static extern int RequestCostGetTime(int clock, ref RequestCostTimespec value);

        [System.Runtime.InteropServices.DllImport("libc.so.6", EntryPoint = "clock_getres", ExactSpelling = true,
            CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
        static extern int RequestCostGetResolution(int clock, ref RequestCostTimespec value);

        const int RequestCostProcessClock = 2;
        const int RequestCostThreadClock = 3;

        static long RequestCostClock(int clock, bool resolution = false)
        {
            var stamp = new RequestCostTimespec(0, 0);
            int result = resolution ? RequestCostGetResolution(clock, ref stamp) : RequestCostGetTime(clock, ref stamp);
            if (result != 0 || stamp.Seconds < 0 || stamp.Nanoseconds < 0 || stamp.Nanoseconds >= 1_000_000_000)
                throw new InvalidOperationException("Native CPU clock unavailable or invalid");
            return checked(stamp.Seconds * 1_000_000_000L + stamp.Nanoseconds);
        }

        static string RequestCostAssemblySha(Type type)
        {
            using var file = System.IO.File.OpenRead(type.Assembly.Location);
            using var sha = System.Security.Cryptography.SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "").ToLowerInvariant();
        }

        [UnityTest]
        public System.Collections.IEnumerator PrivateMatchedRequestCost()
        {
            string variant = Environment.GetEnvironmentVariable("SV_REQUEST_COST_VARIANT") ?? "";
            Assert.That(variant == "stock" || variant == "snapshot" || variant == "direct", Is.True);
            Assert.That(Environment.GetEnvironmentVariable("SV_REQUEST_COST_CASE"), Is.EqualTo("representative"));
            Assert.That(Environment.GetEnvironmentVariable("SV_REQUEST_COST_MODE"), Is.EqualTo("timing"));
            Assert.That(System.Runtime.InteropServices.RuntimeInformation.IsOSPlatform(System.Runtime.InteropServices.OSPlatform.Linux), Is.True);
            Assert.That(System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture,
                Is.EqualTo(System.Runtime.InteropServices.Architecture.X64));
            Assert.That(IntPtr.Size, Is.EqualTo(8));
            Assert.That(System.Runtime.InteropServices.Marshal.SizeOf<RequestCostTimespec>(), Is.EqualTo(16));
            string[] cases = variant == "stock"
                ? new[] { "bound96", "zero3", "zero96", "active96" }
                : new[] { "bound96", "zero3", "zero96", "active96", "mixed6-forward", "mixed6-reverse",
                    "mixed9-forward", "mixed9-reverse", "mixed396-forward", "mixed396-reverse" };
            foreach (string scenario in cases)
            {
                var run = PrivateMatchedRequestCostCase(scenario);
                try
                {
                    while (run.MoveNext()) yield return run.Current;
                }
                finally
                {
                    (run as IDisposable)?.Dispose();
                }
            }
        }

        System.Collections.IEnumerator PrivateMatchedRequestCostCase(string scenario)
        {
            const int warm = 64;
            const int window = 32;
            const int cycles = warm + 3 * window;
            string variant = Environment.GetEnvironmentVariable("SV_REQUEST_COST_VARIANT") ?? "";
            string mode = Environment.GetEnvironmentVariable("SV_REQUEST_COST_MODE") ?? "";
            Assert.That(variant == "stock" || variant == "snapshot" || variant == "direct", Is.True);
            Assert.That(mode == "timing" || mode == "profile", Is.True);
            bool reverse = scenario.EndsWith("-reverse", StringComparison.Ordinal);
            bool mixed = scenario.StartsWith("mixed", StringComparison.Ordinal);
            int count;
            switch (scenario)
            {
                case "bound96": case "zero96": case "active96": count = 96; break;
                case "zero3": count = 3; break;
                case "mixed6-forward": case "mixed6-reverse": count = 2; break;
                case "mixed9-forward": case "mixed9-reverse": count = 3; break;
                case "mixed396-forward": case "mixed396-reverse": count = 132; break;
                default: throw new ArgumentOutOfRangeException(nameof(scenario), scenario, "unknown request cost case");
            }
            Assert.That(variant == "stock" && mixed, Is.False, "stock is not a retirement-correct comparison");
            int n = mixed ? 3 * count : count;
            int retired = mixed ? (count < 128 ? 1 : count - 1) : 0;
            string shape = FormattableString.Invariant($"{n}/{retired}");
            string[] phases = mixed
                ? new[] { "unbound-retire-" + shape, "rebind-quiet-" + shape, "rebind-leave-" + shape,
                    "rebind-enter-" + shape, "rebind-final-leave-" + shape }
                : scenario == "bound96"
                    ? new[] { "bound-steady-96", "bound-leave-96", "bound-enter-96" }
                    : new[] { (scenario == "active96" ? "unbound-active-" : "unbound-zero-") + n.ToString(System.Globalization.CultureInfo.InvariantCulture) };
            var elapsed = new long[phases.Length, cycles];
            var allocated = new long[phases.Length, cycles];
            var beforeTicks = new long[phases.Length, cycles];
            var afterTicks = new long[phases.Length, cycles];
            var threadBeforeNs = new long[phases.Length, cycles];
            var threadAfterNs = new long[phases.Length, cycles];
            var processBeforeNs = new long[phases.Length, cycles];
            var processAfterNs = new long[phases.Length, cycles];
            int requestThread = Environment.CurrentManagedThreadId;
            long threadResolutionNs = RequestCostClock(RequestCostThreadClock, true);
            long processResolutionNs = RequestCostClock(RequestCostProcessClock, true);
            Assert.That(threadResolutionNs, Is.GreaterThan(0));
            Assert.That(processResolutionNs, Is.GreaterThan(0));
            var actualDigests = new string[phases.Length];
            using var burst = new RebindBurstScope();
            var source = PackJson.Read(NormalRebindJson);
            using var pack = source.Compile();
            using var packBlob = ColumnsPacks.Create(NormalRebindJson);
            byte[] tlb = NoticeTimelineTlb();
            using var first = TlTimelineBlobs.Create(new Unity.Entities.Hash128(1, 0, 0, 0), 60, "notice", tlb, null, null);
            using var second = TlTimelineBlobs.Create(new Unity.Entities.Hash128(2, 0, 0, 0), 60, "notice", tlb, null, null);
            using var world = new World("private matched request cost");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            int evt = pack.Event("Visible"), lane = pack.Lane("Flag"), template = pack.Template("unit");
            int bit = 1 << evt;
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = packBlob, Capacity = 512, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            foreach (var authored in source.Timelines.Starts)
                manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            var holder = TimelineHolder(manager, first, 7);
            var units = new Entity[n];
            if (mixed)
            {
                Entity[] zero, active, retire;
                if (reverse)
                {
                    retire = ChunkGroup<RetireGroup>(manager, template, count);
                    active = ChunkGroup<ActiveGroup>(manager, template, count);
                    zero = ChunkGroup<ZeroGroup>(manager, template, count);
                }
                else
                {
                    zero = ChunkGroup<ZeroGroup>(manager, template, count);
                    active = ChunkGroup<ActiveGroup>(manager, template, count);
                    retire = ChunkGroup<RetireGroup>(manager, template, count);
                }
                Array.Copy(zero, 0, units, 0, count);
                Array.Copy(active, 0, units, count, count);
                Array.Copy(retire, 0, units, 2 * count, count);
            }
            else if (scenario == "zero3")
            {
                units[0] = ChunkGroup<ZeroGroup>(manager, template, 1)[0];
                units[1] = ChunkGroup<ActiveGroup>(manager, template, 1)[0];
                units[2] = ChunkGroup<RetireGroup>(manager, template, 1)[0];
            }
            else
            {
                units = ChunkGroup<ZeroGroup>(manager, template, n);
            }
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 7);
            var host = RebindTick(world, step, requests);
            var hostEntity = RebindHostEntity(manager);
            var slots = new int[n];
            var on = new bool[n];
            var expectedRequests = new string[n];
            var uniqueSlots = new HashSet<int>();
            for (int i = 0; i < n; i++)
            {
                slots[i] = manager.GetComponentData<ColumnsSlot>(units[i]).Value;
                Assert.That(uniqueSlots.Add(slots[i]), Is.True);
                Assert.That(host.View.Event(slots[i], evt), Is.True);
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events, Is.EqualTo(bit));
                Assert.That(RebindDrain(manager, units[i]), Is.EqualTo("Start:7"));
                on[i] = true;
                expectedRequests[i] = "-";
            }
            Assert.That(host.World.Count, Is.EqualTo(n));
            var initCounters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(initCounters.Started, Is.EqualTo((long)n));
            Assert.That(initCounters.Stopped, Is.Zero);
            yield return null;
            int[] occupancy = RequestCostOccupancy(manager);
            Assert.That(occupancy.Length, Is.GreaterThan(0));
            int occupied = 0;
            foreach (int rows in occupancy) occupied += rows;
            Assert.That(occupied, Is.EqualTo(n));
            if (scenario == "zero3") CollectionAssert.AreEqual(new[] { 1, 1, 1 }, occupancy);
            int descriptorSize = Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<ArchetypeChunk>();
            int slotSize = Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<ColumnsSlot>();
            int heldSize = Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<ColumnsTimelineHeld>();
            int entitySize = Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<Entity>();
            TestContext.WriteLine(FormattableString.Invariant($"SV-REQUEST-COST SETUP variant={variant} case={scenario} mode={mode} actors={n} chunks={occupancy.Length} occupancy={string.Join(",", occupancy)} descriptorSize={descriptorSize} heldSize={heldSize} slotSize={slotSize} entitySize={entitySize} frequency={System.Diagnostics.Stopwatch.Frequency} jobWorkers={Unity.Jobs.LowLevel.Unsafe.JobsUtility.JobWorkerCount} processors={SystemInfo.processorCount} unity={Application.unityVersion} runtime={System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription.Replace(' ', '_')} cpu={SystemInfo.processorType.Replace(' ', '_')} threadId={requestThread} threadResolutionNs={threadResolutionNs} processResolutionNs={processResolutionNs} productSha={RequestCostAssemblySha(typeof(ColumnsTimelineRequestSystem))} fixtureSha={RequestCostAssemblySha(typeof(ColumnsTimelineStartTests))} tl=fb42b4e9394d131dad67713746e15cb743c6725f"));
            yield return null;

            void Change(int i, bool value, bool bound, ushort timeline)
            {
                Assert.That(on[i], Is.Not.EqualTo(value), "every requested edit must be a genuine transition");
                host.Sets.Set(slots[i], lane, value ? 1 : 0);
                on[i] = value;
                expectedRequests[i] = bound ? (value ? "Start:" : "Stop:") + timeline.ToString(System.Globalization.CultureInfo.InvariantCulture) : "-";
            }

            void SetBinding(ushort timeline)
            {
                if (holder != Entity.Null) manager.DestroyEntity(holder);
                holder = timeline == 0 ? Entity.Null : TimelineHolder(manager, timeline == 7 ? first : second, timeline);
                start.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                RebindBinding(manager, config, evt, timeline);
            }

            void Tick(ushort binding, int phase, int cycle)
            {
                RebindBinding(manager, config, evt, binding);
                int frame = host.World.Frame;
                var before = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
                long startsBefore = before.Started, stopsBefore = before.Stopped;
                step.Update(world.Unmanaged);
                host.Complete();
                manager.CompleteAllTrackedJobs();
                RequireRebindHostBurst(host);
                ResetRebindProbe(world, requests);
                Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(requestThread));
                long cpuProcessBefore = RequestCostClock(RequestCostProcessClock);
                long cpuThreadBefore = RequestCostClock(RequestCostThreadClock);
                long memoryBefore = GC.GetAllocatedBytesForCurrentThread();
                long timeBefore = System.Diagnostics.Stopwatch.GetTimestamp();
                requests.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                long timeAfter = System.Diagnostics.Stopwatch.GetTimestamp();
                long memoryAfter = GC.GetAllocatedBytesForCurrentThread();
                long cpuThreadAfter = RequestCostClock(RequestCostThreadClock);
                long cpuProcessAfter = RequestCostClock(RequestCostProcessClock);
                Assert.That(Environment.CurrentManagedThreadId, Is.EqualTo(requestThread));
                Assert.That(cpuThreadAfter, Is.GreaterThanOrEqualTo(cpuThreadBefore));
                Assert.That(cpuProcessAfter, Is.GreaterThanOrEqualTo(cpuProcessBefore));
                long used = memoryAfter - memoryBefore;
                RequireRebindBurst(world, requests);
                Assert.That(RebindHostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
                Assert.That(host.World.Frame, Is.EqualTo(frame + 1));
                Assert.That(host.World.Count, Is.EqualTo(n));
                var now = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
                long starts = now.Started - startsBefore, stops = now.Stopped - stopsBefore;
                long expectedStarts = 0, expectedStops = 0;
                var canonical = new System.Text.StringBuilder();
                canonical.Append(FormattableString.Invariant($"binding={binding};n={n};step=1;starts={starts};stops={stops}\n"));
                for (int i = 0; i < n; i++)
                {
                    Assert.That(manager.GetComponentData<ColumnsSlot>(units[i]).Value, Is.EqualTo(slots[i]));
                    bool actualOn = host.View.Event(slots[i], evt);
                    int actualHeld = manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events;
                    string actualRequest = RebindDrain(manager, units[i]);
                    if (actualRequest.Length == 0) actualRequest = "-";
                    Assert.That(actualOn, Is.EqualTo(on[i]));
                    Assert.That(actualHeld, Is.EqualTo(on[i] ? bit : 0));
                    Assert.That(actualRequest, Is.EqualTo(expectedRequests[i]));
                    if (expectedRequests[i].StartsWith("Start:", StringComparison.Ordinal)) expectedStarts++;
                    if (expectedRequests[i].StartsWith("Stop:", StringComparison.Ordinal)) expectedStops++;
                    canonical.Append(FormattableString.Invariant($"{i}|{(actualOn ? 1 : 0)}|{(actualHeld == bit ? 1 : 0)}|{actualRequest}\n"));
                    expectedRequests[i] = "-";
                }
                Assert.That(starts, Is.EqualTo(expectedStarts));
                Assert.That(stops, Is.EqualTo(expectedStops));
                if (phase >= 0)
                {
                    using var sha = System.Security.Cryptography.SHA256.Create();
                    string digest = BitConverter.ToString(sha.ComputeHash(System.Text.Encoding.ASCII.GetBytes(canonical.ToString()))).Replace("-", "").ToLowerInvariant();
                    Assert.That(digest, Is.EqualTo(RequestCostDigest(phases[phase])));
                    actualDigests[phase] = digest;
                    elapsed[phase, cycle] = timeAfter - timeBefore;
                    allocated[phase, cycle] = used;
                    beforeTicks[phase, cycle] = timeBefore;
                    afterTicks[phase, cycle] = timeAfter;
                    threadBeforeNs[phase, cycle] = cpuThreadBefore;
                    threadAfterNs[phase, cycle] = cpuThreadAfter;
                    processBeforeNs[phase, cycle] = cpuProcessBefore;
                    processAfterNs[phase, cycle] = cpuProcessAfter;
                    if (cycle >= warm)
                    {
                        if (used != 0)
                            TestContext.WriteLine(FormattableString.Invariant($"SV-REQUEST-COST ALLOCATION-FAIL variant={variant} case={scenario} phase={phases[phase]} cycle={cycle} beforeTicks={timeBefore} afterTicks={timeAfter} managed={used} digest={digest}"));
                        Assert.That(used, Is.Zero, "strict managed allocation, no subtraction");
                        Assert.That(timeAfter, Is.GreaterThanOrEqualTo(timeBefore));
                    }
                }
            }

            if (scenario == "zero3" || scenario == "zero96")
            {
                for (int i = 0; i < n; i++) Change(i, false, true, 7);
                Tick(7, -1, 0);
                yield return null;
                SetBinding(0);
            }
            else if (scenario == "active96")
            {
                SetBinding(0);
            }
            yield return null;
            for (int cycle = 0; cycle < cycles; cycle++)
            {
                if (mixed)
                {
                    if (cycle != 0)
                    {
                        for (int i = 0; i < n; i++)
                            if (on[i]) Change(i, false, true, 8);
                        Tick(8, -1, cycle);
                        yield return null;
                        SetBinding(7);
                        for (int i = 0; i < n; i++) Change(i, true, true, 7);
                        Tick(7, -1, cycle);
                        yield return null;
                    }
                    for (int i = 0; i < count; i++) Change(i, false, true, 7);
                    Tick(7, -1, cycle);
                    yield return null;
                    SetBinding(0);
                    var retiring = new HashSet<Entity>();
                    for (int i = 0; i < retired; i++)
                    {
                        retiring.Add(units[2 * count + i]);
                        Change(2 * count + i, false, false, 0);
                    }
                    uint[] zeroBefore = HeldVersions<ZeroGroup>(manager);
                    uint[] activeBefore = HeldVersions<ActiveGroup>(manager);
                    var retireBefore = RetireChunkVersions(manager, retiring);
                    yield return null;
                    Tick(0, 0, cycle);
                    yield return null;
                    uint[] zeroAfter = HeldVersions<ZeroGroup>(manager);
                    uint[] activeAfter = HeldVersions<ActiveGroup>(manager);
                    var retireAfter = RetireChunkVersions(manager, retiring);
                    Assert.That(retireAfter.Count, Is.EqualTo(retireBefore.Count));
                    var changedChunks = new HashSet<Entity>();
                    var changedExpected = new HashSet<Entity>();
                    var allRetireChunks = new HashSet<Entity>();
                    foreach (var pair in retireBefore)
                    {
                        var prior = pair.Value;
                        var after = retireAfter[pair.Key];
                        Assert.That(after.Anchor, Is.EqualTo(prior.Anchor));
                        Assert.That(after.Retires, Is.EqualTo(prior.Retires));
                        allRetireChunks.Add(prior.Anchor);
                        if (prior.Retires) changedExpected.Add(prior.Anchor);
                        if (prior.Version != after.Version) changedChunks.Add(prior.Anchor);
                    }
                    Assert.That(changedExpected.Count, Is.GreaterThan(0));
                    if (variant == "direct")
                    {
                        CollectionAssert.AreEqual(zeroBefore, zeroAfter);
                        CollectionAssert.AreEqual(activeBefore, activeAfter);
                        Assert.That(changedChunks.SetEquals(changedExpected), Is.True);
                    }
                    if (cycle == 0 || cycle == warm || cycle == cycles - 1)
                    {
                        int zeroChanges = 0, activeChanges = 0;
                        Assert.That(zeroAfter.Length, Is.EqualTo(zeroBefore.Length));
                        Assert.That(activeAfter.Length, Is.EqualTo(activeBefore.Length));
                        for (int i = 0; i < zeroBefore.Length; i++) if (zeroBefore[i] != zeroAfter[i]) zeroChanges++;
                        for (int i = 0; i < activeBefore.Length; i++) if (activeBefore[i] != activeAfter[i]) activeChanges++;
                        TestContext.WriteLine(FormattableString.Invariant($"SV-REQUEST-COST STAMPS variant={variant} case={scenario} cycle={cycle} zeroChanged={zeroChanges}/{zeroBefore.Length} activeChanged={activeChanges}/{activeBefore.Length} retireChanged={changedChunks.Count}/{allRetireChunks.Count} expectedRetire={changedExpected.Count}"));
                    }
                    SetBinding(8);
                    yield return null;
                    Tick(8, 1, cycle);
                    yield return null;
                    Change(count, false, true, 8);
                    Change(n - 1, false, true, 8);
                    Tick(8, 2, cycle);
                    yield return null;
                    Change(0, true, true, 8);
                    Tick(8, 3, cycle);
                    yield return null;
                    Change(0, false, true, 8);
                    Tick(8, 4, cycle);
                    yield return null;
                }
                else if (scenario == "bound96")
                {
                    Tick(7, 0, cycle);
                    yield return null;
                    Change(0, false, true, 7);
                    Tick(7, 1, cycle);
                    yield return null;
                    Change(0, true, true, 7);
                    Tick(7, 2, cycle);
                    yield return null;
                }
                else
                {
                    Tick(0, 0, cycle);
                    yield return null;
                }
            }
            CollectionAssert.AreEqual(occupancy, RequestCostOccupancy(manager));
            for (int p = 0; p < phases.Length; p++)
            {
                long total = 0;
                var measuredTicks = new long[cycles - warm];
                for (int c = 0; c < cycles; c++)
                {
                    TestContext.WriteLine(FormattableString.Invariant($"SV-REQUEST-COST SAMPLE variant={variant} case={scenario} mode={mode} phase={phases[p]} cycle={c} warm={(c < warm ? 1 : 0)} window={(c < warm ? -1 : (c - warm) / window)} beforeTicks={beforeTicks[p, c]} afterTicks={afterTicks[p, c]} ticks={elapsed[p, c]} managed={allocated[p, c]} threadBeforeNs={threadBeforeNs[p, c]} threadAfterNs={threadAfterNs[p, c]} threadCpuNs={threadAfterNs[p, c] - threadBeforeNs[p, c]} processBeforeNs={processBeforeNs[p, c]} processAfterNs={processAfterNs[p, c]} processCpuNs={processAfterNs[p, c] - processBeforeNs[p, c]} digest={actualDigests[p]}"));
                    if (c >= warm)
                    {
                        total += allocated[p, c];
                        measuredTicks[c - warm] = elapsed[p, c];
                    }
                }
                Assert.That(total, Is.Zero);
                Array.Sort(measuredTicks);
                double median = (measuredTicks[measuredTicks.Length / 2 - 1] + measuredTicks[measuredTicks.Length / 2]) / 2.0;
                int p90 = (int)Math.Ceiling(measuredTicks.Length * 0.90) - 1;
                bool unbound = phases[p].StartsWith("unbound-", StringComparison.Ordinal);
                long explicitPayload = !unbound ? (long)n * (entitySize + slotSize + heldSize)
                    : variant == "stock" ? 0 : variant == "direct" ? (long)occupancy.Length * descriptorSize
                    : (long)n * (heldSize + (phases[p].StartsWith("unbound-zero-", StringComparison.Ordinal) ? 0 : slotSize));
                TestContext.WriteLine(FormattableString.Invariant($"SV-REQUEST-COST RESULT variant={variant} case={scenario} mode={mode} phase={phases[p]} warm={warm} windows=3 window={window} calls={measuredTicks.Length} minTicks={measuredTicks[0]} medianTicks={median} p90Ticks={measuredTicks[p90]} managed={total} explicitPayloadBytes={explicitPayload} digest={actualDigests[p]}"));
            }
        }

        static BlobAssetReference<TlTimelineBlob> TimelineBlob(string name, uint asset) =>
            TlTimelineBlobs.Create(new global::Unity.Entities.Hash128(asset, 0, 0, 0), 60, name, new byte[] { 1 }, null, null);

        static Entity TimelineHolder(EntityManager manager, BlobAssetReference<TlTimelineBlob> blob, ushort id)
        {
            var holder = manager.CreateEntity();
            manager.AddBuffer<TlTimelineSet>(holder).Add(new TlTimelineSet { Blob = blob, Id = id });
            return holder;
        }

        static Entity ConfigWithStart(EntityManager manager, int raised, string timeline)
        {
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = raised, Timeline = new FixedString64Bytes(timeline) });
            return config;
        }

        sealed class Baked : IDisposable
        {
            public readonly World World;
            readonly BlobAssetStore blobs;

            public Baked(GameObject[] roots)
            {
                var hybrid = typeof(Baker<>).Assembly;
                var utility = hybrid.GetType("Unity.Entities.BakingUtility", true)!;
                var flags = Enum.Parse(utility.GetNestedType("BakingFlags", BindingFlags.Public | BindingFlags.NonPublic)!, "AssignName");
                World = new World("sv columns timeline starts baking");
                blobs = new BlobAssetStore(128);
                var settings = Activator.CreateInstance(hybrid.GetType("Unity.Entities.BakingSettings", true)!, flags, blobs);
                utility.GetMethod("BakeGameObjects", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { World, roots, settings! });
            }

            public void Dispose()
            {
                World.Dispose();
                blobs.Dispose();
            }
        }
    }
}
