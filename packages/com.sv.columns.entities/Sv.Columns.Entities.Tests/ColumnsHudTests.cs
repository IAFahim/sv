using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sv.Columns.Entities.HudTests.Glue;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using Unity.Properties;
using UnityEngine.UIElements;

namespace Sv.Columns.Entities.Tests
{
    public sealed class ColumnsHudTests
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

        [Test]
        public void EachEntitysHudShowsItsLanesPercentAndEventsAfterTheStep()
        {
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv hud");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type> { typeof(ColumnsStepSystem), typeof(ColumnsHudSystem<Hud>) });
                var manager = world.EntityManager;
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
                var calm = manager.CreateEntity(typeof(ColumnsTemplate), typeof(Hud));
                manager.SetComponentData(calm, new ColumnsTemplate { Value = pack.Template("dummy") });
                var hurt = manager.CreateEntity(typeof(ColumnsTemplate), typeof(Hud));
                manager.SetComponentData(hurt, new ColumnsTemplate { Value = pack.Template("shielded") });
                manager.AddBuffer<ColumnsLaneValue>(hurt).Add(new ColumnsLaneValue { Lane = pack.Lane("Health"), Value = 10 });
                for (var frame = 0; frame < 3; frame++)
                {
                    world.SetTime(new TimeData(frame / 60.0, 1f / 60f));
                    world.GetExistingSystemManaged<SimulationSystemGroup>().Update();
                    world.GetExistingSystemManaged<PresentationSystemGroup>().Update();
                }

                manager.CompleteAllTrackedJobs();
                var shown = manager.GetComponentData<Hud>(calm);
                Assert.AreEqual(100, shown.Health);
                Assert.AreEqual(100, shown.MaxHealth);
                Assert.AreEqual(0, shown.Shield);
                Assert.AreEqual(1f, shown.Health_Percent);
                Assert.IsFalse(shown.LowHealth);
                Assert.IsFalse(shown.Dead);
                shown = manager.GetComponentData<Hud>(hurt);
                Assert.AreEqual(10, shown.Health);
                Assert.AreEqual(30, shown.Shield);
                Assert.AreEqual(0.1f, shown.Health_Percent, 1e-6f);
                Assert.IsTrue(shown.LowHealth);
                Assert.IsFalse(shown.Dead);
                Assert.AreEqual(shown.Health_Percent, PropertyContainer.GetValue<Hud, float>(ref shown, "Health_Percent"), "UI Toolkit paths read the generated property bag");
                Assert.IsTrue(PropertyContainer.GetValue<Hud, bool>(ref shown, "LowHealth"));
                var huds = world.Unmanaged.GetUnsafeSystemRef<ColumnsHudSystem<Hud>>(world.GetExistingSystem<ColumnsHudSystem<Hud>>());
                Assert.AreEqual(6, huds.Shown, "two entities shown on each of three frames");
                Assert.AreEqual(1, huds.Probe, "the hud read ran under Burst");
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void TheWeaveHudShowsTheEntityAndWhatItsHandAnchorPointsAt()
        {
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv weave hud");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type> { typeof(ColumnsStepSystem), typeof(ColumnsHudSystem<WeaveHud>) });
                var manager = world.EntityManager;
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
                var player = manager.CreateEntity(typeof(ColumnsTemplate), typeof(WeaveHud));
                manager.SetComponentData(player, new ColumnsTemplate { Value = pack.Template("dummy") });
                var sword = manager.CreateEntity(typeof(ColumnsTemplate));
                manager.SetComponentData(sword, new ColumnsTemplate { Value = pack.Template("shielded") });
                manager.AddBuffer<ColumnsLaneValue>(sword).Add(new ColumnsLaneValue { Lane = pack.Lane("Health"), Value = 55 });
                Frames(world, 2);
                var shown = manager.GetComponentData<WeaveHud>(player);
                Assert.AreEqual(100, shown.Self.Health);
                Assert.IsFalse(shown.HasHand, "HandSlot 0 means no hand");
                Assert.AreEqual(0, shown.Hand.Health);

                using (var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>()))
                {
                    manager.CompleteAllTrackedJobs();
                    var host = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
                    host.Complete();
                    host.World.Set(manager.GetComponentData<ColumnsSlot>(player).Value, pack.Lane("HandSlot"), manager.GetComponentData<ColumnsSlot>(sword).Value + 1);
                }

                Frames(world, 1);
                shown = manager.GetComponentData<WeaveHud>(player);
                Assert.IsTrue(shown.HasHand, "the hand anchor now points at the sword");
                Assert.AreEqual(55, shown.Hand.Health);
                Assert.AreEqual(30, shown.Hand.Shield);
                Assert.AreEqual(0.55f, shown.Hand.Health_Percent, 1e-6f);
                Assert.AreEqual(100, shown.Self.Health, "the player's own values stay in Self");
                Assert.AreEqual(55, PropertyContainer.GetValue<WeaveHud, int>(ref shown, new PropertyPath("Hand.Health")), "the path a designer picks in UI Builder");
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void BackpackRowsListEachLiveItemWhoseOwnerLaneHoldsThePlayersSlotAndAllocateNothingWarm()
        {
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestHud/Pack~/arena-hud.json"));
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv hud rows");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type> { typeof(ColumnsStepSystem), typeof(ColumnsHudRowsSystem<BackpackRow>) });
                var manager = world.EntityManager;
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
                Entity Unit(string template, int health)
                {
                    var unit = manager.CreateEntity(typeof(ColumnsTemplate));
                    manager.SetComponentData(unit, new ColumnsTemplate { Value = pack.Template(template) });
                    manager.AddBuffer<ColumnsLaneValue>(unit).Add(new ColumnsLaneValue { Lane = pack.Lane("Health"), Value = health });
                    return unit;
                }

                var one = Unit("dummy", 100);
                var two = Unit("dummy", 90);
                manager.AddBuffer<BackpackRow>(one);
                manager.AddBuffer<BackpackRow>(two);
                var sword = Unit("shielded", 55);
                var potion = Unit("dummy", 7);
                var rock = Unit("dummy", 3);
                Frames(world, 2);
                Assert.AreEqual(0, manager.GetBuffer<BackpackRow>(one).Length, "Owner 0 means no owner");

                int SlotOf(Entity entity) => manager.GetComponentData<ColumnsSlot>(entity).Value;
                void Own(Entity item, Entity owner)
                {
                    using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
                    manager.CompleteAllTrackedJobs();
                    var host = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
                    host.Complete();
                    host.World.Set(SlotOf(item), pack.Lane("Owner"), owner == Entity.Null ? 0 : SlotOf(owner) + 1);
                }

                Own(potion, one);
                Own(sword, one);
                Own(rock, two);
                Frames(world, 1);
                var rows = manager.GetBuffer<BackpackRow>(one).AsNativeArray().ToArray();
                Assert.AreEqual(2, rows.Length);
                CollectionAssert.AreEquivalent(new[] { SlotOf(sword), SlotOf(potion) }, new[] { rows[0].Slot, rows[1].Slot }, "the rows are the player's items");
                Assert.Less(rows[0].Slot, rows[1].Slot, "rows come in slot order");
                var shownSword = Array.Find(rows, row => row.Slot == SlotOf(sword));
                Assert.AreEqual(55, shownSword.Item.Health);
                Assert.AreEqual(30, shownSword.Item.Shield);
                Assert.AreEqual(0.55f, shownSword.Item.Health_Percent, 1e-6f);
                Assert.AreEqual(55, PropertyContainer.GetValue<BackpackRow, int>(ref shownSword, new PropertyPath("Item.Health")), "the path a row template binds");
                var other = manager.GetBuffer<BackpackRow>(two);
                Assert.AreEqual(1, other.Length, "each owner lists only its own items");
                Assert.AreEqual(3, other[0].Item.Health);

                Own(potion, two);
                Frames(world, 1);
                Assert.AreEqual(1, manager.GetBuffer<BackpackRow>(one).Length, "an item handed over leaves the first backpack");
                Assert.AreEqual(2, manager.GetBuffer<BackpackRow>(two).Length);

                Frames(world, 16);
                var handle = world.GetExistingSystem<ColumnsHudRowsSystem<BackpackRow>>();
                for (var frame = 0; frame < 8; frame++)
                {
                    handle.Update(world.Unmanaged);
                }

                var before = GC.GetAllocatedBytesForCurrentThread();
                for (var frame = 0; frame < 32; frame++)
                {
                    handle.Update(world.Unmanaged);
                }

                var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
                Assert.AreEqual(0L, allocated, "warm row reads allocate nothing");
                Assert.AreEqual(2, manager.GetBuffer<BackpackRow>(two).Length, "the rows are rebuilt the same each frame");
                var system = world.Unmanaged.GetUnsafeSystemRef<ColumnsHudRowsSystem<BackpackRow>>(handle);
                Assert.AreEqual(1, system.Probe, "the row read ran under Burst");
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void TheGeneratedWeaveHudScreenNamesItsTypeForUiBuilderAndEverySectionPathResolves()
        {
            const string folder = "Assets/WeaveHudScreenTest";
            Directory.CreateDirectory(folder);
            try
            {
                VisualElement Clone(string file)
                {
                    File.Copy(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestHud/Pack~/" + file), folder + "/" + file, true);
                    UnityEditor.AssetDatabase.ImportAsset(folder + "/" + file, UnityEditor.ImportAssetOptions.ForceSynchronousImport);
                    return UnityEditor.AssetDatabase.LoadAssetAtPath<VisualTreeAsset>(folder + "/" + file).Instantiate();
                }

                var screen = Clone("WeaveHud.uxml");
                Assert.AreEqual(typeof(WeaveHud), screen.Q("weave-hud").dataSourceType, "the root's data-source-type is what UI Builder's path picker lists");
                var hud = new WeaveHud { HasHand = true };
                hud.Self.Health = 100;
                hud.Hand.Health = 55;
                Assert.AreEqual(100, PropertyContainer.GetValue<WeaveHud, int>(ref hud, new PropertyPath(screen.Q("self").dataSourcePath + ".Health")));
                Assert.AreEqual(55, PropertyContainer.GetValue<WeaveHud, int>(ref hud, new PropertyPath(screen.Q("hand").dataSourcePath + ".Health")), "Hand.Health resolves from the generated hand section");
                Assert.IsNotNull(screen.Q<ListView>("backpack"));
                var row = Clone("BackpackRow.uxml").Q("backpack-row");
                Assert.AreEqual(typeof(BackpackRow), row.dataSourceType);
                var item = new BackpackRow();
                item.Item.Health = 7;
                Assert.AreEqual(7, PropertyContainer.GetValue<BackpackRow, int>(ref item, new PropertyPath(row.Q("item").dataSourcePath + ".Health")), "a row template binds Item.Health");
            }
            finally
            {
                UnityEditor.AssetDatabase.DeleteAsset(folder);
            }
        }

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

        [TestCase(false)]
        [TestCase(true)]
        public void HudLanesEventsAnchorsAndRowOwnersFollowTheReplacementHost(bool shrinkLanes)
        {
            const string oldLanes = @"{""name"":""Health""},{""name"":""MaxHealth""},{""name"":""Shield""},{""name"":""HandSlot""}";
            const string newLanes = @"{""name"":""Owner""},{""name"":""HandSlot""},{""name"":""Shield""},{""name"":""MaxHealth""},{""name"":""Health""}";
            const string owner = @",{""name"":""Owner""}";
            const string padding = @",{""name"":""P0""},{""name"":""P1""},{""name"":""P2""},{""name"":""P3""}";
            const string dead = @"{""event"":{""name"":""Dead"",""enter"":""Health <= 0""}}";
            const string lowHealth = @"{""event"":{""name"":""LowHealth"",""enter"":""Health < 30""}}";
            string Pack(string lanes, string events, int itemHealth) => $@"{{
                ""lanes"": [{lanes}],
                ""channels"": [""Hit""],
                ""templates"": [
                    {{""name"":""player"",""values"":{{""Health"":100,""MaxHealth"":100}}}},
                    {{""name"":""item"",""values"":{{""Health"":{itemHealth},""MaxHealth"":100,""Shield"":15}}}}
                ],
                ""rules"": [{events}]
            }}";

            using var original = ColumnsPacks.Create(Pack(oldLanes + (shrinkLanes ? padding : "") + owner, dead + "," + lowHealth, 10));
            using var replacement = ColumnsPacks.Create(Pack(newLanes, lowHealth + "," + dead, 20));
            using var world = new World("sv hud replacement");
            DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
            {
                typeof(ColumnsStepSystem), typeof(ColumnsHudSystem<WeaveHud>), typeof(ColumnsHudRowsSystem<BackpackRow>),
            });
            var manager = world.EntityManager;
            var simulation = world.GetExistingSystemManaged<SimulationSystemGroup>();
            var presentation = world.GetExistingSystemManaged<PresentationSystemGroup>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            var settings = new ColumnsWorldConfig { Pack = original, Capacity = 128 };
            manager.SetComponentData(config, settings);
            var player = manager.CreateEntity(typeof(ColumnsTemplate), typeof(WeaveHud));
            manager.AddBuffer<BackpackRow>(player);
            var item = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.SetComponentData(item, new ColumnsTemplate { Value = 1 });
            using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());

            void Present(int expectedHealth)
            {
                var host = ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity());
                manager.CompleteAllTrackedJobs();
                host.Complete();
                var playerSlot = manager.GetComponentData<ColumnsSlot>(player).Value;
                var itemSlot = manager.GetComponentData<ColumnsSlot>(item).Value;
                var pack = host.World.Pack;
                host.World.Set(playerSlot, pack.Lane("HandSlot"), itemSlot + 1);
                host.World.Set(itemSlot, pack.Lane("Owner"), playerSlot + 1);
                presentation.Update();

                var shown = manager.GetComponentData<WeaveHud>(player);
                Assert.AreEqual(100, shown.Self.Health);
                Assert.IsTrue(shown.HasHand);
                Assert.AreEqual(expectedHealth, shown.Hand.Health);
                Assert.IsTrue(shown.Hand.LowHealth);
                Assert.IsFalse(shown.Hand.Dead);
                var rows = manager.GetBuffer<BackpackRow>(player);
                Assert.AreEqual(1, rows.Length);
                Assert.AreEqual(itemSlot, rows[0].Slot);
                Assert.AreEqual(expectedHealth, rows[0].Item.Health);
                Assert.IsTrue(rows[0].Item.LowHealth);
                Assert.IsFalse(rows[0].Item.Dead);
            }

            simulation.Update();
            var oldHost = hosts.GetSingletonEntity();
            Present(10);

            settings.Pack = replacement;
            manager.SetComponentData(config, settings);
            simulation.Update();
            Assert.AreNotEqual(oldHost, hosts.GetSingletonEntity());
            Present(20);
        }
    }
}
