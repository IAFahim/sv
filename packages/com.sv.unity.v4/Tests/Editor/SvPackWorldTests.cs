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

        [TestCase(false)]
        [TestCase(true)]
        public void DuplicateAuthoredConfigsDoNotCreateAWorldUntilOnlyOneRemains(bool differentPacks)
        {
            using var ecs = new EcsWorld("sv duplicate authored configs");
            var manager = ecs.EntityManager;
            var referenceSystem = ecs.GetOrCreateSystem<SvPackWorldSystem<PackWorldSource>>();
            var legoSystem = ecs.GetOrCreateSystem<SvPackWorldSystem<global::Sv.Kernels.Lego.PackWorldSource>>();
            var releaseSystem = ecs.GetOrCreateSystem<SvWorldReleaseSystem>();
            var referencePack = default(PackWorldSource).Pack;
            var legoPack = default(global::Sv.Kernels.Lego.PackWorldSource).Pack;
            var reference = manager.CreateEntity(typeof(SvWorldConfig));
            var duplicate = manager.CreateEntity(typeof(SvWorldConfig), typeof(SvFixedStep));
            manager.SetComponentData(reference, Config(referencePack));
            manager.SetComponentData(duplicate, Config(differentPacks ? legoPack : referencePack));
            var unit = Spawning(manager, "player");
            LogAssert.Expect(LogType.Error, new Regex("More than one authored sv world.*Keep one"));

            for (var frame = 0; frame < 2; frame++)
            {
                releaseSystem.Update(ecs.Unmanaged);
                legoSystem.Update(ecs.Unmanaged);
                referenceSystem.Update(ecs.Unmanaged);
            }

            Assert.That(SvWorlds.Count, Is.Zero);
            Assert.That(manager.HasComponent<SvTemplate>(unit), Is.True);
            Assert.That(manager.HasComponent<SvSlot>(unit), Is.False);

            manager.DestroyEntity(duplicate);
            releaseSystem.Update(ecs.Unmanaged);
            referenceSystem.Update(ecs.Unmanaged);
            Assert.That(SvWorlds.Count, Is.EqualTo(1));
            Assert.That(manager.HasComponent<SvWorldHandle>(reference), Is.True);
            Assert.That(manager.HasComponent<SvSlot>(unit), Is.True);
        }

        [Test]
        public void UnloadingTheConfigClearsBindingsAndSurvivingUnitsSpawnAgain()
        {
            using var rig = new Rig();
            var manager = rig.Manager;
            var oldConfig = manager.CreateEntity(typeof(SvWorldConfig));
            manager.SetComponentData(oldConfig, Config(default(PackWorldSource).Pack));
            var survivor = Spawning(manager, "player");
            var removed = Spawning(manager, "sniper");
            rig.Frame();
            var firstWorld = rig.World(oldConfig);

            manager.DestroyEntity(removed);
            manager.DestroyEntity(oldConfig);
            rig.Frame();
            Assert.That(firstWorld!.IsDisposed, Is.True);
            Assert.That(manager.Exists(removed), Is.False);
            Assert.That(manager.HasComponent<SvSlot>(survivor), Is.False);
            Assert.That(manager.HasComponent<SvSlotCleanup>(survivor), Is.False);
            Assert.That(manager.HasComponent<SvTemplate>(survivor), Is.True);

            var replacementConfig = manager.CreateEntity(typeof(SvWorldConfig));
            manager.SetComponentData(replacementConfig, Config(default(PackWorldSource).Pack));
            rig.Frame();
            Assert.That(rig.World(replacementConfig), Is.Not.Null);
            Assert.That(manager.HasComponent<SvSlot>(survivor), Is.True);
            Assert.That(manager.HasComponent<SvSlotCleanup>(survivor), Is.True);
            Assert.That(rig.Pack.Spawned, Is.EqualTo(3));
        }

        [Test]
        public void AWorldPublishedFromCodePreventsAnAuthoredSecondWorld()
        {
            using var rig = new Rig();
            using var manual = PackWorld.Create(SvPackWorlds.OptionsOf(Config(default(PackWorldSource).Pack)));
            var manualHandle = SvEntities.Publish(rig.Manager, manual);
            var config = rig.Manager.CreateEntity(typeof(SvWorldConfig));
            rig.Manager.SetComponentData(config, Config(default(PackWorldSource).Pack));
            LogAssert.Expect(LogType.Error, new Regex("More than one authored sv world.*Keep one"));

            rig.Frame();
            Assert.That(SvWorlds.Count, Is.EqualTo(1));
            Assert.That(rig.World(config), Is.Null);
            Assert.That(rig.World(manualHandle), Is.SameAs(manual));
            SvEntities.Unpublish(rig.Manager, manualHandle);

            rig.Frame();
            Assert.That(rig.World(config), Is.Not.Null);
        }

        [Test]
        public void AUnitWaitsForItsAssignedPackEvenWhenBothPacksHaveTheTemplate()
        {
            using var rig = new Rig();
            var manager = rig.Manager;
            var legoPack = default(global::Sv.Kernels.Lego.PackWorldSource).Pack;
            var reference = manager.CreateEntity(typeof(SvWorldConfig));
            manager.SetComponentData(reference, Config(default(PackWorldSource).Pack));
            var unit = Spawning(manager, "sniper");
            manager.SetComponentData(unit, new SvTemplate { Name = new FixedString64Bytes("sniper"), Pack = new FixedString128Bytes(legoPack) });

            rig.Frame();
            Assert.That(manager.HasComponent<SvSlot>(unit), Is.False);
            Assert.That(manager.HasComponent<SvTemplate>(unit), Is.True);

            manager.DestroyEntity(reference);
            rig.Frame();
            var lego = manager.CreateEntity(typeof(SvWorldConfig));
            manager.SetComponentData(lego, Config(legoPack));
            var legoSystem = rig.Ecs.GetOrCreateSystem<SvPackWorldSystem<global::Sv.Kernels.Lego.PackWorldSource>>();
            legoSystem.Update(rig.Ecs.Unmanaged);
            Assert.That(rig.World(lego), Is.Not.Null);
            Assert.That(manager.HasComponent<SvSlot>(unit), Is.True);
        }

        [Test]
        public void SeparateEcsWorldsKeepTheirOwnSvWorldsAndSlots()
        {
            using var first = new Rig();
            using var second = new Rig();
            var config = Config(default(PackWorldSource).Pack);
            var firstConfig = first.Manager.CreateEntity(typeof(SvWorldConfig));
            var secondConfig = second.Manager.CreateEntity(typeof(SvWorldConfig));
            first.Manager.SetComponentData(firstConfig, config);
            second.Manager.SetComponentData(secondConfig, config);
            Spawning(first.Manager, "sniper");
            var survivor = Spawning(second.Manager, "player");
            first.Frame();
            second.Frame();
            var firstWorld = first.World(firstConfig);
            var secondWorld = second.World(secondConfig);
            Assert.That(firstWorld, Is.Not.SameAs(secondWorld));
            Assert.That(SvWorlds.Count, Is.EqualTo(2));

            first.Dispose();
            Assert.That(firstWorld!.IsDisposed, Is.True);
            Assert.That(secondWorld!.IsDisposed, Is.False);
            second.Frame();
            Assert.That(second.Manager.HasComponent<SvSlot>(survivor), Is.True);
            Assert.That(SvWorlds.Count, Is.EqualTo(1));
        }

        [Test]
        public void ExplicitPublicationRejectsASecondClockInTheSameEcsWorld()
        {
            using var rig = new Rig();
            var options = SvPackWorlds.OptionsOf(Config(default(PackWorldSource).Pack));
            using var fixedStep = PackWorld.Create(options);
            using var renderFrame = PackWorld.Create(options);
            var handle = SvEntities.Publish(rig.Manager, fixedStep, SvClock.FixedStep);

            Assert.Throws<InvalidOperationException>(() => SvEntities.Publish(rig.Manager, renderFrame, SvClock.RenderFrame));
            Assert.That(rig.World(handle), Is.SameAs(fixedStep));
            SvEntities.Unpublish(rig.Manager, handle);
            Assert.That(fixedStep.IsDisposed, Is.False);
        }
    }
}
