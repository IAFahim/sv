using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sv.Columns.Entities.HudTests.Glue;
using Unity.Burst;
using Unity.Collections;
using Unity.Core;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

[assembly: RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudSystem<global::Sv.Columns.Entities.Tests.WrongSchemaHud>))]
[assembly: RegisterGenericSystemType(typeof(global::Sv.Columns.Entities.ColumnsHudRowsSystem<global::Sv.Columns.Entities.Tests.WrongSchemaRow>))]

namespace Sv.Columns.Entities.Tests
{
    public struct WrongSchemaHud : IComponentData, IColumnsHud
    {
        public string Lanes => "Health,MaxHealth,Shield";
        public string Events => "Dead,LowHealth";
        public string Anchors => "";
        public void Read(in ColumnView view, int slot, in FixedList128Bytes<int> lanes, in FixedList64Bytes<int> events, in FixedList32Bytes<int> anchors)
        {
        }
    }

    public struct WrongSchemaRow : IBufferElementData, IColumnsHudRow
    {
        public string Lanes => "Health,MaxHealth,Shield";
        public string Events => "Dead,LowHealth";
        public string Owner => "Owner";
        public void Read(in ColumnView view, int slot, in FixedList128Bytes<int> lanes, in FixedList64Bytes<int> events)
        {
        }
    }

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

        static string HudPack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json"));

        static string PlainPack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns/Packs~/arena.json"));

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

        [Test]
        public void OnlyTheMatchingGeneratedTypesAttachAndOwnedTypesLeaveOnPackSwap()
        {
            var json = HudPack();
            using var source = ColumnsPacks.Create(json);
            using var replacement = ColumnsPacks.Create(PlainPack());
            using var world = new World("sv HUD schema ownership");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(ColumnsStepSystem),
                typeof(ColumnsHudSystem<WrongSchemaHud>),
                typeof(ColumnsHudRowsSystem<WrongSchemaRow>),
                typeof(ColumnsHudSystem<Hud>),
                typeof(ColumnsHudSystem<WeaveHud>),
                typeof(ColumnsHudRowsSystem<BackpackRow>),
            });
            var manager = world.EntityManager;
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = source, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            var pack = PackJson.Read(json);
            var registration = ColumnsHudSchemaAttribute.Find(pack, out var ambiguous);
            Assert.IsFalse(ambiguous);
            Assert.IsNotNull(registration);
            var family = registration!.Family;
            var player = manager.CreateEntity(typeof(ColumnsHudShown), typeof(ColumnsHudRowsShown));
            manager.SetComponentData(player, new ColumnsHudShown { Family = family });
            manager.SetComponentData(player, new ColumnsHudRowsShown { Family = family });
            var anotherFamily = manager.CreateEntity(typeof(ColumnsHudShown), typeof(ColumnsHudRowsShown));
            var wrongFamily = TypeManager.GetTypeInfo(TypeManager.GetTypeIndex<WrongSchemaHud>()).StableTypeHash;
            manager.SetComponentData(anotherFamily, new ColumnsHudShown { Family = wrongFamily });
            manager.SetComponentData(anotherFamily, new ColumnsHudRowsShown { Family = wrongFamily });
            var manual = manager.CreateEntity(typeof(Hud));
            Frames(world, 2);

            Assert.IsTrue(manager.HasComponent<Hud>(player));
            Assert.IsTrue(manager.HasComponent<WeaveHud>(player));
            Assert.IsTrue(manager.HasBuffer<BackpackRow>(player));
            Assert.IsFalse(manager.HasComponent<WrongSchemaHud>(player));
            Assert.IsFalse(manager.HasBuffer<WrongSchemaRow>(player));
            Assert.IsFalse(manager.HasComponent<Hud>(anotherFamily));
            Assert.IsFalse(manager.HasBuffer<BackpackRow>(anotherFamily));

            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = replacement, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            Frames(world, 2);
            Assert.IsFalse(manager.HasComponent<Hud>(player));
            Assert.IsFalse(manager.HasComponent<WeaveHud>(player));
            Assert.IsFalse(manager.HasBuffer<BackpackRow>(player));
            Assert.IsTrue(manager.HasComponent<Hud>(manual));
        }

        [Test]
        public void BakingRefusesAnOldGeneratedSchemaAfterTheOwnersLaneChanges()
        {
            using var store = new BlobAssetStore(128);
            using var world = new World("sv HUD missing regenerated schema");
            var root = new GameObject("columns");
            var unit = new GameObject("unit");
            var json = HudPack();
            var changed = json.Replace("\"owner\": \"Owner\"", "\"owner\": \"HandSlot\"");
            var pack = new TextAsset(changed);
            try
            {
                Assert.AreNotEqual(json, changed, "test changes the owner lane in the source pack");
                var authoring = root.AddComponent<ColumnsWorldAuthoring>();
                authoring.Pack = pack;
                var entity = unit.AddComponent<ColumnsEntityAuthoring>();
                entity.World = authoring;
                entity.Template = "dummy";
                entity.Hud = true;
                entity.HudRows = true;
                LogAssert.Expect(LogType.Error, new Regex("cannot bind its HUD.*No generated HUD matches this pack"));

                Bake(world, store, root, unit);
                using var tags = world.EntityManager.CreateEntityQuery(new EntityQueryDesc
                {
                    Any = new[] { ComponentType.ReadOnly<ColumnsHudShown>(), ComponentType.ReadOnly<ColumnsHudRowsShown>() }
                });
                Assert.IsTrue(tags.IsEmptyIgnoreFilter);
            }
            finally
            {
                Object.DestroyImmediate(unit);
                Object.DestroyImmediate(root);
                Object.DestroyImmediate(pack);
            }
        }
    }
}
