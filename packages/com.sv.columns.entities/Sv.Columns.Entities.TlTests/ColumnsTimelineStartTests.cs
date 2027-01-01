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

        [TestCase(false)]
        [TestCase(true)]
        public void BoundSingleEdgesKeepOriginalRequestBuffersAndStampEveryChunk(bool reverseOrder)
        {
            using var burst = new RebindBurstScope();
            var source = PackJson.Read(NormalRebindJson);
            using var pack = source.Compile();
            using var packBlob = ColumnsPacks.Create(NormalRebindJson);
            using var blob = TlTimelineBlobs.Create(new Unity.Entities.Hash128(1, 0, 0, 0), 60, "notice", NoticeTimelineTlb(), null, null);
            using var world = new World("bound single edges across ordinary chunks");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            int evt = pack.Event("Visible"), lane = pack.Lane("Flag"), template = pack.Template("unit");
            int bit = 1 << evt;
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = packBlob, Capacity = 64, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            foreach (var authored in source.Timelines.Starts)
                manager.AddBuffer<ColumnsTimelineStart>(config).Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            TimelineHolder(manager, blob, 7);
            var groups = reverseOrder
                ? new[] { ChunkGroup<RetireGroup>(manager, template, 3), ChunkGroup<ActiveGroup>(manager, template, 3), ChunkGroup<ZeroGroup>(manager, template, 3) }
                : new[] { ChunkGroup<ZeroGroup>(manager, template, 3), ChunkGroup<ActiveGroup>(manager, template, 3), ChunkGroup<RetireGroup>(manager, template, 3) };
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            RebindBinding(manager, config, evt, 7);
            var host = RebindTick(world, step, requests);
            var hostEntity = RebindHostEntity(manager);
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsSlot>(),
                ComponentType.ReadOnly<TimelineRequest>(), ComponentType.ReadWrite<ColumnsTimelineHeld>());

            Dictionary<Entity, (Entity Anchor, uint Version)> Snapshot(out Entity[] order)
            {
                using var matched = query.ToEntityArray(Allocator.Temp);
                order = matched.ToArray();
                Assert.That(order.Length, Is.EqualTo(9));
                var result = new Dictionary<Entity, (Entity Anchor, uint Version)>();
                var entityType = manager.GetEntityTypeHandle();
                var heldType = manager.GetComponentTypeHandle<ColumnsTimelineHeld>(true);
                using var chunks = query.ToArchetypeChunkArray(Allocator.Temp);
                Assert.That(chunks.Length, Is.GreaterThanOrEqualTo(3));
                var flattened = new List<Entity>();
                for (int c = 0; c < chunks.Length; c++)
                {
                    var chunk = chunks[c];
                    var entities = chunk.GetNativeArray(entityType);
                    Assert.That(entities.Length, Is.GreaterThan(0));
                    uint version = chunk.GetChangeVersion(ref heldType);
                    for (int i = 0; i < entities.Length; i++)
                    {
                        flattened.Add(entities[i]);
                        result.Add(entities[i], (entities[0], version));
                    }
                }
                CollectionAssert.AreEquivalent(order, flattened);
                Assert.That(result.Count, Is.EqualTo(order.Length));
                return result;
            }

            Snapshot(out var originalOrder);
            var created = new HashSet<Entity>();
            foreach (var group in groups)
                foreach (var actor in group)
                    Assert.That(created.Add(actor), Is.True);
            Assert.That(created.SetEquals(originalOrder), Is.True);
            var expected = new Dictionary<Entity, List<TimelineRequest>>();
            var slotOf = new Dictionary<Entity, int>();
            var active = new HashSet<Entity>(originalOrder);
            var originalSlots = new HashSet<int>();
            for (int i = 0; i < originalOrder.Length; i++)
            {
                var actor = originalOrder[i];
                int slot = manager.GetComponentData<ColumnsSlot>(actor).Value;
                Assert.That(originalSlots.Add(slot), Is.True);
                slotOf.Add(actor, slot);
                Assert.That(host.View.IsAlive(slot) && host.View.Event(slot, evt), Is.True);
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(actor).Events, Is.EqualTo(bit));
                var buffer = manager.GetBuffer<TimelineRequest>(actor);
                Assert.That(buffer.Length, Is.EqualTo(1));
                var initial = TimelineRequest.Start(-1, 7);
                AssertBoundRequest(buffer[0], initial);
                var prefix = new List<TimelineRequest> { initial };
                Assert.That(buffer.Capacity, Is.InRange(1, 64));
                var manual = TimelineRequest.Start(-1, 7, (ushort)(i % 3 + 1), (uint)(1000 + i * 64));
                buffer.Add(manual);
                prefix.Add(manual);
                Assert.That(buffer.Capacity, Is.InRange(prefix.Count, 64));
                while (buffer.Length < buffer.Capacity)
                {
                    manual = TimelineRequest.Start(-1, 7, (ushort)(i % 3 + 1), (uint)(1000 + i * 64 + prefix.Count));
                    buffer.Add(manual);
                    prefix.Add(manual);
                }
                Assert.That(buffer.Length, Is.EqualTo(buffer.Capacity));
                expected.Add(actor, prefix);
            }

            long started = originalOrder.Length, stopped = 0;
            void Tick(Entity actor, bool on)
            {
                if (actor != Entity.Null)
                    host.Sets.Set(slotOf[actor], lane, on ? 1 : 0);
                int frame = host.World.Frame;
                step.Update(world.Unmanaged);
                host.Complete();
                manager.CompleteAllTrackedJobs();
                RequireRebindHostBurst(host);
                Assert.That(RebindHostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
                Assert.That(host.World.Frame, Is.EqualTo(frame + 1));
                Assert.That(host.World.Count, Is.EqualTo(originalOrder.Length));
                var before = Snapshot(out var beforeOrder);
                CollectionAssert.AreEqual(originalOrder, beforeOrder);
                ResetRebindProbe(world, requests);
                requests.Update(world.Unmanaged);
                manager.CompleteAllTrackedJobs();
                RequireRebindBurst(world, requests);
                if (actor != Entity.Null)
                {
                    if (on)
                    {
                        Assert.That(active.Add(actor), Is.True);
                        expected[actor].Add(TimelineRequest.Start(-1, 7));
                        started++;
                    }
                    else
                    {
                        Assert.That(active.Remove(actor), Is.True);
                        expected[actor].Add(TimelineRequest.Stop(-1, 7));
                        stopped++;
                    }
                }
                var after = Snapshot(out var afterOrder);
                CollectionAssert.AreEqual(originalOrder, afterOrder);
                Assert.That(after.Count, Is.EqualTo(before.Count));
                foreach (var unit in originalOrder)
                {
                    Assert.That(after[unit].Anchor, Is.EqualTo(before[unit].Anchor));
                    Assert.That(after[unit].Version, Is.Not.EqualTo(before[unit].Version), "bound copyback must stamp every matched chunk");
                    Assert.That(manager.GetComponentData<ColumnsSlot>(unit).Value, Is.EqualTo(slotOf[unit]));
                    Assert.That(host.View.IsAlive(slotOf[unit]), Is.True);
                    Assert.That(host.View.Event(slotOf[unit], evt), Is.EqualTo(active.Contains(unit)));
                    Assert.That(host.View.Entered(slotOf[unit], evt), Is.EqualTo(unit == actor && on));
                    Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(unit).Events, Is.EqualTo(active.Contains(unit) ? bit : 0));
                    var buffer = manager.GetBuffer<TimelineRequest>(unit, true);
                    var rows = expected[unit];
                    Assert.That(buffer.Length, Is.EqualTo(rows.Count), "only the actor with a real edge may append");
                    for (int i = 0; i < rows.Count; i++)
                        AssertBoundRequest(buffer[i], rows[i]);
                }
                var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
                Assert.That(counters.Started, Is.EqualTo(started));
                Assert.That(counters.Stopped, Is.EqualTo(stopped));
            }

            Tick(Entity.Null, false);
            for (int i = originalOrder.Length - 1; i >= 0; i--)
            {
                var actor = originalOrder[i];
                var buffer = manager.GetBuffer<TimelineRequest>(actor, true);
                int capacity = buffer.Capacity;
                Assert.That(buffer.Length, Is.EqualTo(capacity));
                Tick(actor, false);
                Assert.That(manager.GetBuffer<TimelineRequest>(actor, true).Capacity, Is.GreaterThan(capacity));
                Tick(actor, true);
                Tick(Entity.Null, false);
            }
            Assert.That(started, Is.EqualTo(18L));
            Assert.That(stopped, Is.EqualTo(9L));
            Assert.That(active.Count, Is.EqualTo(9));
        }

        static void AssertBoundRequest(TimelineRequest actual, TimelineRequest expected)
        {
            Assert.That(actual.Op, Is.EqualTo(expected.Op));
            Assert.That(actual.Timeline, Is.EqualTo(expected.Timeline));
            Assert.That(actual.Slot, Is.EqualTo(expected.Slot));
            Assert.That(actual.At, Is.EqualTo(expected.At));
            Assert.That(actual.InstanceKey, Is.EqualTo(expected.InstanceKey));
            Assert.That(actual.Asset, Is.EqualTo(expected.Asset));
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
