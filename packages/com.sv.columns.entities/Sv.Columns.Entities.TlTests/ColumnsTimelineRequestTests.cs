using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using Sv.Columns.Entities.Timelines;
using Sv.Columns.Entities.TlTests.Glue;
using Tl.Unity;
using Unity.Burst;
using Unity.Core;
using Unity.Entities;

namespace Sv.Columns.Entities.TlTests
{
    [DisableAutoCreation]
    [UpdateInGroup(typeof(FixedStepSimulationSystemGroup), OrderFirst = true)]
    public partial class LowHealthScriptSystem : SystemBase
    {
        public const int HurtTick = 2;
        public const int HealTick = 6;
        public const int Ticks = 10;

        public Entity Unit;
        public int Tick;
        public readonly List<string> Seen = new List<string>();

        public bool Done => Tick >= Ticks;

        protected override void OnUpdate()
        {
            if (Done)
            {
                World.GetExistingSystemManaged<ColumnsFixedStepGroup>().Enabled = false;
                return;
            }

            if (Tick == HurtTick)
            {
                EntityManager.SetComponentData(Unit, new FireOut { Value = 75 });
            }

            if (Tick == HealTick)
            {
                EntityManager.SetComponentData(Unit, new HealingOut { Value = 20 });
            }

            if (EntityManager.HasBuffer<TimelineRequest>(Unit))
            {
                var requests = EntityManager.GetBuffer<TimelineRequest>(Unit);
                for (var i = 0; i < requests.Length; i++)
                {
                    Seen.Add(Tick + " " + requests[i].Op + " " + requests[i].Timeline);
                }

                requests.Clear();
            }

            Tick++;
        }
    }

    public sealed class ColumnsTimelineRequestTests
    {
        const float FixedStep = 1f / 60f;
        const ushort Poison = 7;

        static string Pack() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns.entities/Sv.Columns.Entities.TestGlue/Pack~/arena-tl.json"));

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
        public void An_sv_event_that_enters_starts_its_timeline_and_one_that_leaves_stops_it()
        {
            var json = Pack();
            var blob = ColumnsPacks.Create(json);
            using var pack = PackJson.Read(json).Compile();
            var world = new World("sv columns timeline requests");
            try
            {
                DefaultWorldInitialization.AddSystemsToRootLevelSystemGroups(world, new List<Type>
                {
                    typeof(FixedStepSimulationSystemGroup),
                    typeof(ColumnsFixedStepGroup),
                    typeof(ColumnsSendGroup),
                    typeof(ColumnsEventGroup),
                    typeof(ColumnsFixedStepSystem),
                    typeof(ColumnsOutboxSystem<FireOut>),
                    typeof(ColumnsOutboxSystem<HealingOut>),
                    typeof(ColumnsTimelineRequestSystem),
                    typeof(LowHealthScriptSystem),
                });
                world.GetExistingSystemManaged<FixedStepSimulationSystemGroup>().Timestep = FixedStep;
                var manager = world.EntityManager;
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 256, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
                TimelineRules.AddTo(ColumnsTimelines.Rules(manager, config), pack, name => name == "poison" ? Poison : (ushort)0);
                var unit = manager.CreateEntity(typeof(ColumnsTemplate), typeof(FireOut), typeof(HealingOut));
                manager.SetComponentData(unit, new ColumnsTemplate { Value = pack.Template("dummy") });
                manager.AddBuffer<TimelineRequest>(unit);
                var script = world.GetExistingSystemManaged<LowHealthScriptSystem>();
                script.Unit = unit;
                var simulation = world.GetExistingSystemManaged<SimulationSystemGroup>();
                for (var render = 0; render < LowHealthScriptSystem.Ticks * 4 && !script.Done; render++)
                {
                    world.SetTime(new TimeData(render / 30.0, 1f / 30f));
                    simulation.Update();
                }

                manager.CompleteAllTrackedJobs();
                Assert.IsTrue(script.Done, "the script did not reach its last tick");
                var startTick = LowHealthScriptSystem.HurtTick + 1;
                var stopTick = LowHealthScriptSystem.HealTick + 1;
                CollectionAssert.AreEqual(new[] { startTick + " Start " + Poison, stopTick + " Stop " + Poison }, script.Seen, "LowHealth enters on the hurt tick's frame and leaves on the heal tick's frame");
                var requests = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(world.GetExistingSystem<ColumnsTimelineRequestSystem>());
                Assert.AreEqual(1L, requests.Started);
                Assert.AreEqual(1L, requests.Stopped);
                Assert.IsTrue(manager.HasComponent<ColumnsTimelineHeld>(unit), "the request system did not track the unit's events");
                if (BurstCompiler.IsEnabled)
                {
                    Assert.AreEqual(1, requests.Probe, "the timeline request system ran managed");
                }
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void A_held_event_cannot_stop_the_replacement_packs_timeline_at_the_same_index()
        {
            const string json = @"{
                ""lanes"":[{""name"":""Flag"",""default"":1}],
                ""channels"":[""Fire""],
                ""templates"":[{""name"":""unit""}],
                ""rules"":[{""event"":{""name"":""OldEvent"",""enter"":""Flag > 0""}}]
            }";
            const ushort unrelated = 19;
            using var before = ColumnsPacks.Create(json);
            using var after = ColumnsPacks.Create(json.Replace("OldEvent", "NewEvent").Replace(@"""default"":1", @"""default"":0"));
            using var world = new World("sv held event host replacement");
            var manager = world.EntityManager;
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            var settings = new ColumnsWorldConfig { Pack = before, Capacity = 64 };
            manager.SetComponentData(config, settings);
            ColumnsTimelines.Rules(manager, config).Add(new ColumnsTimelineRule { Event = 0, Timeline = Poison });
            var unit = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.AddBuffer<TimelineRequest>(unit);

            step.Update(world.Unmanaged);
            requests.Update(world.Unmanaged);

            var buffer = manager.GetBuffer<TimelineRequest>(unit);
            Assert.AreEqual(1, buffer.Length);
            Assert.AreEqual(global::Tl.RequestOp.Start, buffer[0].Op);
            Assert.AreEqual(Poison, buffer[0].Timeline);
            Assert.AreEqual(1, manager.GetComponentData<ColumnsTimelineHeld>(unit).Events);
            buffer.Clear();

            settings.Pack = after;
            manager.SetComponentData(config, settings);
            var rules = ColumnsTimelines.Rules(manager, config);
            rules[0] = new ColumnsTimelineRule { Event = 0, Timeline = unrelated };
            step.Update(world.Unmanaged);
            requests.Update(world.Unmanaged);

            Assert.AreEqual(0, manager.GetBuffer<TimelineRequest>(unit).Length);
            Assert.AreEqual(0, manager.GetComponentData<ColumnsTimelineHeld>(unit).Events);
            Assert.AreEqual(0L, world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Stopped);
        }
    }
}
