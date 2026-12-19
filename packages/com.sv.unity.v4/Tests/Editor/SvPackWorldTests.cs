using System;
using System.Text.RegularExpressions;
using NUnit.Framework;
using Sv.Host;
using Sv.Kernels.Reference;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.TestTools;
using EcsWorld = Unity.Entities.World;

namespace Sv.Unity.Tests
{
    public sealed class SvPackWorldTests
    {
        const int FramesBeforeDestroy = 3;
        const int FramesAfterDestroy = 2;

        [SetUp]
        public void SetUp() => SvWorlds.DisposeAll();

        [TearDown]
        public void TearDown() => SvWorlds.DisposeAll();

        static SvWorldConfig Config(string pack) => new SvWorldConfig { Pack = new FixedString128Bytes(pack), Capacity = 1 << 12, Workers = 1, Parts = 64 };

        sealed class Rig : IDisposable
        {
            public readonly EcsWorld Ecs = new EcsWorld("sv-pack-world-test");
            readonly SystemHandle pack;
            readonly SystemHandle release;
            readonly SystemHandle step;

            public Rig()
            {
                pack = Ecs.GetOrCreateSystem<SvPackWorldSystem<PackWorldSource>>();
                release = Ecs.GetOrCreateSystem<SvWorldReleaseSystem>();
                step = Ecs.GetOrCreateSystem<SvStepSystem>();
            }

            public EntityManager Manager => Ecs.EntityManager;

            public ref SvPackWorldSystem<PackWorldSource> Pack => ref Ecs.Unmanaged.GetUnsafeSystemRef<SvPackWorldSystem<PackWorldSource>>(pack);

            public void Frame()
            {
                pack.Update(Ecs.Unmanaged);
                release.Update(Ecs.Unmanaged);
                step.Update(Ecs.Unmanaged);
            }

            public ISvWorld? World(Entity config) =>
                Manager.HasComponent<SvWorldHandle>(config) ? SvEntities.WorldOf(Manager.GetComponentData<SvWorldHandle>(config)) : null;

            public void Dispose()
            {
                if (Ecs.IsCreated)
                {
                    Ecs.Dispose();
                }
            }
        }

        static Entity Spawning(EntityManager manager, string template)
        {
            var entity = manager.CreateEntity(typeof(SvTemplate));
            manager.SetComponentData(entity, new SvTemplate { Name = new FixedString64Bytes(template) });
            return entity;
        }

        [Test]
        public void A_world_config_naming_the_pack_creates_the_world_spawns_template_entities_and_steps_like_a_hand_made_twin()
        {
            using var rig = new Rig();
            var manager = rig.Manager;
            var config = manager.CreateEntity(typeof(SvWorldConfig));
            manager.SetComponentData(config, Config(default(PackWorldSource).Pack));
            var player = Spawning(manager, "player");
            var sniper = Spawning(manager, "sniper");
            var unknown = Spawning(manager, "no_such_template");
            LogAssert.Expect(LogType.Error, new Regex("asks for template 'no_such_template'.*Its templates: player, "));

            rig.Frame();
            var sv = rig.World(config);
            Assert.That(sv, Is.Not.Null, "the pack system created no world for the config that names its pack");
            Assert.That(SvWorlds.Count, Is.EqualTo(1));
            Assert.That(manager.HasComponent<SvWorldOwned>(config), Is.True);
            Assert.That(manager.HasComponent<SvSlot>(player) && manager.HasComponent<SvSlotCleanup>(player), Is.True, "the player template entity got no slot and cleanup");
            Assert.That(manager.HasComponent<SvSlot>(sniper) && manager.HasComponent<SvSlotCleanup>(sniper), Is.True, "the sniper template entity got no slot and cleanup");
            Assert.That(manager.HasComponent<SvSlot>(unknown) || manager.HasComponent<SvTemplate>(unknown), Is.False, "an unknown template was spawned or left waiting");
            Assert.That(rig.Pack.Created, Is.EqualTo(1));
            Assert.That(rig.Pack.Spawned, Is.EqualTo(2));
            Assert.That(rig.Pack.Refused, Is.EqualTo(1));

            using var twin = PackWorld.Create(SvPackWorlds.OptionsOf(Config(default(PackWorldSource).Pack)));
            var entityOrder = new[] { player, sniper };
            Array.Sort(entityOrder);
            var twinPlayer = -1;
            var twinSniper = -1;
            foreach (var entity in entityOrder)
            {
                if (entity == player)
                {
                    twinPlayer = twin.Spawn((int)Template.player);
                }
                else
                {
                    twinSniper = twin.Spawn((int)Template.sniper);
                }
            }

            Assert.That(manager.GetComponentData<SvSlot>(player).Value, Is.EqualTo(twinPlayer));
            Assert.That(manager.GetComponentData<SvSlot>(sniper).Value, Is.EqualTo(twinSniper));
            twin.Step();
            for (var frame = 1; frame < FramesBeforeDestroy; frame++)
            {
                rig.Frame();
                twin.Step();
            }

            Assert.That(sv!.LastDigest, Is.EqualTo(twin.LastDigest), "the created world drifted from the hand-made twin");
            manager.DestroyEntity(sniper);
            twin.Kill(twinSniper);
            for (var frame = 0; frame < FramesAfterDestroy; frame++)
            {
                rig.Frame();
                twin.Step();
            }

            Assert.That(sv.LastDigest, Is.EqualTo(twin.LastDigest), "the destroyed entity's slot was not killed like the twin's");
            Assert.That(manager.Exists(sniper), Is.False, "the destroyed entity kept its slot cleanup");

            manager.DestroyEntity(config);
            rig.Frame();
            Assert.That(sv.IsDisposed, Is.True, "destroying the config entity left its world running");
            twin.Dispose();
            Assert.That(SvWorlds.Count, Is.EqualTo(0), "a world is still live after the config entity and the twin went");
        }

        [Test]
        public void Disposing_the_ecs_world_disposes_the_world_it_created()
        {
            var rig = new Rig();
            var config = rig.Manager.CreateEntity(typeof(SvWorldConfig), typeof(SvFixedStep));
            rig.Manager.SetComponentData(config, Config(default(PackWorldSource).Pack));
            rig.Frame();
            var sv = rig.World(config);
            Assert.That(sv, Is.Not.Null);
            Assert.That(SvEntities.ClockOf(rig.Manager, config), Is.EqualTo(SvClock.FixedStep));
            rig.Dispose();
            Assert.That(sv!.IsDisposed, Is.True, "the ECS world went and its sv world stayed");
            Assert.That(SvWorlds.Count, Is.EqualTo(0));
        }

        [Test]
        public void A_config_without_a_pack_or_with_another_pack_is_left_for_code_to_publish()
        {
            using var rig = new Rig();
            var empty = rig.Manager.CreateEntity(typeof(SvWorldConfig));
            rig.Manager.SetComponentData(empty, Config(""));
            var other = rig.Manager.CreateEntity(typeof(SvWorldConfig));
            rig.Manager.SetComponentData(other, Config("Some.Other.Pack"));
            rig.Frame();
            Assert.That(rig.Manager.HasComponent<SvWorldHandle>(empty) || rig.Manager.HasComponent<SvWorldHandle>(other), Is.False);
            Assert.That(SvWorlds.Count, Is.EqualTo(0));
        }

        [Test]
        public void A_render_frame_world_publishes_its_view_and_events_after_each_step()
        {
            using var sv = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 });
            using var ecs = new EcsWorld("sv-render-frame-view-test");
            var step = ecs.GetOrCreateSystem<SvStepSystem>();
            var handle = SvEntities.Publish(ecs.EntityManager, sv);
            var target = sv.Spawn((int)Template.player);
            var source = sv.Spawn((int)Template.sniper);
            sv.Send(target, source, (int)Kind.Sniper, (int)Channel.Physical, 7, 1, Origin.Direct);
            for (var frame = 0; frame < 3; frame++)
            {
                step.Update(ecs.Unmanaged);
                var published = ecs.EntityManager.GetComponentData<SvFrame>(handle);
                Assert.That(published.IsOpen, Is.True, "the render frame clock published no open frame");
                Assert.That(published.Frame, Is.EqualTo(sv.Frame), "the published frame lags the sv world");
                Assert.That(published.LastDigest, Is.EqualTo(sv.LastDigest), "the published digest lags the sv world");
            }
        }
    }
}
