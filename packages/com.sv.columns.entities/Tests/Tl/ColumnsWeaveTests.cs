using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using Sv.Columns.Entities.Timelines;
using Sv.Columns.Entities.TlTests.Glue;
using Tl.Generated;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Playables;
using UnityEngine.Timeline;
using Object = UnityEngine.Object;

namespace Sv.Columns.Entities.TlTests
{
    public sealed class ColumnsWeaveTests
    {
        const float FixedStep = 1f / 60f;
        const double TicksPerSecond = 60.0;
        const int Capacity = 256;
        const int BurnTicks = 4;
        const int BakedAmount = 20;
        const string Param = "burn";

        readonly List<Object> made = new List<Object>();
        bool synchronousBefore;
        bool addedParam;
        double elapsed;

        static string Pack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Tests/Tl/Pack~/arena-weave.json"));

        [SetUp]
        public void SetUp()
        {
            synchronousBefore = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
            if (!TlProjectSettings.instance.TryParamType(Param, out _))
            {
                Assert.IsTrue(TlProjectSettings.instance.TryAddParam(Param, global::Tl.ParamType.Int, out var error), error);
                addedParam = true;
            }
        }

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
            BurstCompiler.Options.EnableBurstCompileSynchronously = synchronousBefore;
            if (addedParam)
            {
                TlProjectSettings.instance.RemoveParam(Param);
                addedParam = false;
            }
        }

        GameObject[] Objects(string json, params (string name, int dexterity)[] units)
        {
            var burn = ScriptableObject.CreateInstance<TimelineAsset>();
            burn.name = "burn";
            made.Add(burn);
            var track = burn.CreateTrack<TlTrack>(null, "burn");
            track.Template = new Sv_Columns_Entities_TlTests_Glue_FireClip_TlData();
            var clip = track.CreateClip<TlClip>();
            clip.start = 0.0;
            clip.duration = BurnTicks / TicksPerSecond;
            var data = (Sv_Columns_Entities_TlTests_Glue_FireClip_TlData)((TlClip)clip.asset).Data;
            data.Amount = BakedAmount;
            data.Amount_Param = Param;
            var packAsset = new TextAsset(json) { name = "arena-weave" };
            made.Add(packAsset);
            var worldObject = new GameObject("columns world");
            made.Add(worldObject);
            var world = worldObject.AddComponent<ColumnsWorldAuthoring>();
            world.Pack = packAsset;
            world.Capacity = Capacity;
            world.Writers = 1;
            world.ResolveParts = 1;
            world.FixedStep = true;
            var roots = new List<GameObject> { worldObject };
            foreach (var (name, dexterity) in units)
            {
                var unit = new GameObject(name);
                made.Add(unit);
                var entity = unit.AddComponent<ColumnsEntityAuthoring>();
                entity.World = world;
                entity.Template = "dummy";
                entity.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Dexterity", Value = dexterity } };
                var director = unit.AddComponent<PlayableDirector>();
                director.playableAsset = burn;
                director.playOnAwake = false;
                roots.Add(unit);
            }

            return roots.ToArray();
        }

        static World WeaveWorld()
        {
            var world = new World("sv columns weave");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(FixedStepSimulationSystemGroup),
                typeof(global::Tl.TlSimulationGroup),
                typeof(TimelineSimulationGroup),
                typeof(TlFeedGroup),
                typeof(ColumnsFixedStepGroup),
                typeof(ColumnsSendGroup),
                typeof(ColumnsEventGroup),
                typeof(TlLibrarySystem),
                typeof(TlTimelineRegisterSystem),
                typeof(TimelineRequestSystem),
                typeof(TimelineAdvanceSystem),
                typeof(TimelineKindTickSystem),
                typeof(TlKindSystem<TlAuto_Sv_Columns_Entities_TlTestGlue_Jobs>),
                typeof(ColumnsFixedStepSystem),
                typeof(ColumnsOutboxSystem<FireOut>),
                typeof(ColumnsWeaveSystem),
            });
            world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>().Timestep = FixedStep;
            return world;
        }

        void Step(World world, int frames)
        {
            var simulation = world.GetExistingSystemManaged<SimulationSystemGroup>();
            for (var frame = 0; frame < frames; frame++)
            {
                world.SetTime(new TimeData(elapsed, FixedStep));
                simulation.Update();
                elapsed += FixedStep;
            }

            world.EntityManager.CompleteAllTrackedJobs();
        }

        static Entity Named(EntityManager manager, string name)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<TlTimelineSet>());
            using var entities = query.ToEntityArray(global::Unity.Collections.Allocator.Temp);
            foreach (var entity in entities)
            {
                if (manager.GetName(entity) == name)
                {
                    return entity;
                }
            }

            Assert.Fail("no baked entity named " + name);
            return Entity.Null;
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

        static ColumnsBurstHost Host(EntityManager manager)
        {
            using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            manager.CompleteAllTrackedJobs();
            var host = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
            host.Complete();
            return host;
        }

        static int Lane(EntityManager manager, Entity unit, string lane)
        {
            var host = Host(manager);
            return host.World.Get(manager.GetComponentData<ColumnsSlot>(unit).Value, host.World.Pack.Lane(lane));
        }

        [Test]
        public void The_tl_params_guide_shows_each_params_sv_source()
        {
            Assert.AreEqual("no sv pack in the open scenes", ColumnsWeaveGuide.Source(Param));
            var pack = new TextAsset(Pack()) { name = "arena-weave" };
            made.Add(pack);
            var world = new GameObject("World");
            made.Add(world);
            world.AddComponent<ColumnsWorldAuthoring>().Pack = pack;
            Assert.AreEqual("sv pack arena-weave: every template: number = 0 + 1 x self.Dexterity", ColumnsWeaveGuide.Source(Param));
            Assert.IsNull(ColumnsWeaveGuide.Source("missing"), "a param the pack does not source");
            Assert.IsNotNull(TlExport.ParamSource, "sv fills the guide's source column when the editor loads");
            StringAssert.Contains("| burn | int | no clip, so a source for it changes nothing | sv pack arena-weave: every template: number = 0 + 1 x self.Dexterity |", TlExport.ParamsGuide(Array.Empty<TimelineAsset>()));

            var problems = new List<string>();
            using var compiled = PackJson.Read(Pack()).Compile();
            var declared = new[]
            {
                new TlParamSetting { Name = Param, Type = global::Tl.ParamType.Bool },
                new TlParamSetting { Name = "jump", Type = global::Tl.ParamType.Float },
            };
            var rows = ColumnsWeaveGuide.Overview(compiled, declared, problems);
            Assert.AreEqual("param", rows[0][0]);
            Assert.AreEqual("tl type", rows[0][1]);
            Assert.AreEqual(compiled.TemplateNames[0], rows[0][2]);
            Assert.AreEqual(Param + " bool ! number = 0 + 1 x self.Dexterity", rows[1][0] + " " + rows[1][1] + " " + rows[1][2]);
            Assert.AreEqual("jump float default", rows[2][0] + " " + rows[2][1] + " " + rows[2][2]);
            CollectionAssert.Contains(problems, "'burn' on " + compiled.TemplateNames[0] + " is a number source but the tl param is bool");
            CollectionAssert.Contains(problems, "'jump' has no sv source in this pack, so every entity plays the clip's default");
        }

        [Test]
        public void A_fire_clip_chained_to_burn_hits_each_unit_by_its_own_Dexterity_and_follows_a_change()
        {
            using var baked = new Baked(Objects(Pack(), ("slow", 3), ("quick", 7)));
            var world = WeaveWorld();
            try
            {
                var manager = world.EntityManager;
                manager.MoveEntitiesFrom(baked.World.EntityManager);
                world.GetExistingSystemManaged<InitializationSystemGroup>().Update();
                var slow = Named(manager, "slow");
                var quick = Named(manager, "quick");
                var burn = Find(manager, slow, "burn");
                Assert.AreNotEqual(0, burn, "the baked director has no burn timeline");
                Step(world, 6);

                using (var libraries = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineLibrary>()))
                {
                    var kinds = libraries.GetSingleton<TimelineLibrary>().Kinds;
                    Assert.AreEqual(0, kinds.ParamOf(Param), "the clip's chain did not bake a burn param into the library");
                    Assert.AreEqual(global::Tl.ParamType.Int, kinds.ParamTypeOf(0));
                }

                using (var weaves = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>()))
                {
                    Assert.AreEqual(1, weaves.CalculateEntityCount(), "the weave system did not publish sv params to tl");
                }

                foreach (var unit in new[] { slow, quick })
                {
                    Assert.IsTrue(manager.HasComponent<TimelineParamRow>(unit), "the weave system did not give the unit its param row");
                    Assert.AreEqual(manager.GetComponentData<ColumnsSlot>(unit).Value, manager.GetComponentData<TimelineParamRow>(unit).Value, "the param row is not the unit's sv slot");
                    Assert.AreEqual(100, Lane(manager, unit, "Health"));
                }

                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(slow), burn);
                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(quick), burn);
                Step(world, BurnTicks + 6);
                Assert.AreEqual(100 - BurnTicks * 3, Lane(manager, slow, "Health"), "Dexterity 3 should burn 3 a tick, not the baked " + BakedAmount);
                Assert.AreEqual(100 - BurnTicks * 7, Lane(manager, quick, "Health"), "Dexterity 7 should burn 7 a tick");

                var host = Host(manager);
                host.World.Set(manager.GetComponentData<ColumnsSlot>(slow).Value, host.World.Pack.Lane("Dexterity"), 10);
                Step(world, 3);
                global::Tl.TlRequests.Start(manager.GetBuffer<TimelineRequest>(slow), burn);
                Step(world, BurnTicks + 6);
                Assert.AreEqual(100 - BurnTicks * 3 - BurnTicks * 10, Lane(manager, slow, "Health"), "after Dexterity became 10 the next burn should hit 10 a tick");
                Assert.AreEqual(100 - BurnTicks * 7, Lane(manager, quick, "Health"), "the other unit is untouched");
                var live = ColumnsWeaveGuide.Live(Param);
                StringAssert.Contains(": burn = 10 <- 0 + 1 x Dexterity 10", live, "the clip Inspector's live line for the slow unit");
                StringAssert.Contains(": burn = 7 <- 0 + 1 x Dexterity 7", live);
                Assert.IsNull(ColumnsWeaveGuide.Live("missing"));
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
                World = new World("sv columns weave baking");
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
