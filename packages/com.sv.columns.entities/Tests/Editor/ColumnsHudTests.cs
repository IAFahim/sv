using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sv.Columns.Entities.HudTests.Glue;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;
using Unity.Properties;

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
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Tests/Hud/Pack~/arena-hud.json"));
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
            var json = File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Tests/Hud/Pack~/arena-hud.json"));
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
    }
}
