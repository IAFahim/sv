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
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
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
    }
}
