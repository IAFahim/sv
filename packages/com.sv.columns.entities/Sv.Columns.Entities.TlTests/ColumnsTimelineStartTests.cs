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

        static ColumnsBurstHost RebindTick(World world, SystemHandle step, SystemHandle requests, ColumnsBurstHost expected = null)
        {
            int before = expected?.World.Frame ?? 0;
            step.Update(world.Unmanaged);
            var manager = world.EntityManager;
            var host = ColumnsStepSystem.HostOf(manager, RebindHostEntity(manager));
            host.Complete();
            manager.CompleteAllTrackedJobs();
            requests.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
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
