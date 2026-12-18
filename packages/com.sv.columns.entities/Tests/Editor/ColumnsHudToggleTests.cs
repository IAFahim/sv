using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sv.Columns.Entities.HudTests.Glue;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace Sv.Columns.Entities.Tests
{
    public sealed class ColumnsHudToggleTests
    {
        bool synchronousBefore;

        [SetUp]
        public void SetUp()
        {
            synchronousBefore = BurstCompiler.Options.EnableBurstCompileSynchronously;
            BurstCompiler.Options.EnableBurstCompileSynchronously = true;
        }

        [TearDown]
        public void TearDown() => BurstCompiler.Options.EnableBurstCompileSynchronously = synchronousBefore;

        static string HudPack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Tests/Hud/Pack~/arena-hud.json"));

        static string PlainPack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns/Tests/Packs~/arena.json"));

        static void Frames(World world, int count)
        {
            for (var frame = 0; frame < count; frame++)
            {
                world.SetTime(new TimeData(frame / 60.0, 1f / 60f));
                world.GetExistingSystemManaged<SimulationSystemGroup>().Update();
                world.GetExistingSystemManaged<PresentationSystemGroup>().Update();
            }

            world.EntityManager.CompleteAllTrackedJobs();
        }

        static void Bake(World world, BlobAssetStore store, params GameObject[] roots)
        {
            var hybrid = typeof(Baker<>).Assembly;
            var utility = hybrid.GetType("Unity.Entities.BakingUtility", true)!;
            var flags = Enum.Parse(utility.GetNestedType("BakingFlags", BindingFlags.Public | BindingFlags.NonPublic)!, "AssignName");
            var settings = Activator.CreateInstance(hybrid.GetType("Unity.Entities.BakingSettings", true)!, flags, store);
            utility.GetMethod("BakeGameObjects", BindingFlags.Static | BindingFlags.NonPublic)!.Invoke(null, new object[] { world, roots, settings! });
        }

        [Test]
        public void TheHudTogglesBakeTagsAndAPackWithoutAHudSaysSo()
        {
            using var store = new BlobAssetStore(128);
            using var world = new World("sv hud toggles baking");
            var made = new List<Object>();
            try
            {
                GameObject Unit(ColumnsWorldAuthoring authoring, string name, bool hud, bool rows)
                {
                    var unit = new GameObject(name);
                    made.Add(unit);
                    var entity = unit.AddComponent<ColumnsEntityAuthoring>();
                    entity.World = authoring;
                    entity.Template = "dummy";
                    entity.Hud = hud;
                    entity.HudRows = rows;
                    return unit;
                }

                ColumnsWorldAuthoring Columns(string json)
                {
                    var text = new TextAsset(json);
                    made.Add(text);
                    var root = new GameObject("columns");
                    made.Add(root);
                    var authoring = root.AddComponent<ColumnsWorldAuthoring>();
                    authoring.Pack = text;
                    return authoring;
                }

                var withHud = Columns(HudPack());
                var player = Unit(withHud, "player", true, true);
                var crowd = Unit(withHud, "crowd", false, false);
                Bake(world, store, withHud.gameObject, player, crowd);
                var manager = world.EntityManager;
                using var shown = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHudShown>(), ComponentType.ReadOnly<ColumnsHudRowsShown>());
                Assert.AreEqual(1, shown.CalculateEntityCount(), "only the ticked unit is on the HUD");

                using var plainStore = new BlobAssetStore(128);
                using var plainWorld = new World("sv hud toggles without a hud");
                var plain = Columns(PlainPack());
                var lonely = Unit(plain, "lonely", true, false);
                LogAssert.Expect(LogType.Error, new Regex("asks for the HUD, but the pack .* has no timelines.hud"));
                Bake(plainWorld, plainStore, plain.gameObject, lonely);
                using var none = plainWorld.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHudShown>());
                Assert.AreEqual(0, none.CalculateEntityCount());
            }
            finally
            {
                foreach (var item in made)
                {
                    Object.DestroyImmediate(item);
                }
            }
        }

        [Test]
        public void TaggedEntitiesGetTheGeneratedHudComponentsAndShowTheirLanes()
        {
            var json = HudPack();
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv hud toggles");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
                {
                    typeof(ColumnsStepSystem),
                    typeof(ColumnsHudSystem<Hud>),
                    typeof(ColumnsHudSystem<WeaveHud>),
                    typeof(ColumnsHudRowsSystem<BackpackRow>),
                });
                var manager = world.EntityManager;
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
                var player = manager.CreateEntity(typeof(ColumnsTemplate), typeof(ColumnsHudShown), typeof(ColumnsHudRowsShown));
                manager.SetComponentData(player, new ColumnsTemplate { Value = pack.Template("dummy") });
                var crowd = manager.CreateEntity(typeof(ColumnsTemplate));
                manager.SetComponentData(crowd, new ColumnsTemplate { Value = pack.Template("dummy") });
                Frames(world, 3);

                Assert.IsTrue(manager.HasComponent<Hud>(player), "the HUD tag did not add the generated Hud");
                Assert.IsTrue(manager.HasComponent<WeaveHud>(player), "the HUD tag did not add the generated WeaveHud");
                Assert.IsTrue(manager.HasBuffer<BackpackRow>(player), "the rows tag did not add the generated rows");
                Assert.AreEqual(100, manager.GetComponentData<Hud>(player).Health, "the added Hud shows no lanes");
                Assert.AreEqual(100, manager.GetComponentData<WeaveHud>(player).Self.Health, "the added WeaveHud shows no lanes");
                Assert.IsFalse(manager.HasComponent<Hud>(crowd) || manager.HasComponent<WeaveHud>(crowd) || manager.HasBuffer<BackpackRow>(crowd), "an untagged entity was put on the HUD");
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }
    }
}
