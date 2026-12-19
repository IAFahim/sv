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

        static string Pack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Tests/Glue/Pack~/arena-tl.json"));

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
