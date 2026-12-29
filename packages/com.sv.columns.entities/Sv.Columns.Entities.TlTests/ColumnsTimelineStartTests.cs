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
