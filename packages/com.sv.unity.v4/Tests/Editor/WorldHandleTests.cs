using System;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Sv.Host;
using Sv.Kernels.Reference;
using Sv.Unity;
using Unity.Entities;

namespace Sv.Unity.Tests
{
    public sealed class WorldHandleTests
    {
        [SetUp]
        public void SetUp() => SvWorlds.DisposeAll();

        [TearDown]
        public void TearDown() => SvWorlds.DisposeAll();

        [Test]
        public void Disposing_the_ecs_world_frees_the_handle_it_held()
        {
            var ecs = new global::Unity.Entities.World("sv-handle-release-test");
            ecs.GetOrCreateSystem<SvStepSystem>();
            var weak = PublishAndDrop(ecs.EntityManager);
            ecs.Dispose();
            for (var round = 0; round < 3; round++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.That(weak.IsAlive, Is.False, "the sv world stayed reachable after its ECS world was disposed");
        }

        [Test]
        public void Unpublish_after_the_step_system_is_destroyed_frees_nothing_twice()
        {
            using var world = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 });
            using var ecs = new global::Unity.Entities.World("sv-handle-unpublish-test");
            var system = ecs.GetOrCreateSystem<SvStepSystem>();
            var manager = ecs.EntityManager;
            var handle = SvEntities.Publish(manager, world);
            ecs.DestroySystem(system);
            Assert.That(manager.GetComponentData<SvWorldHandle>(handle).Value, Is.EqualTo(IntPtr.Zero));
            SvEntities.Unpublish(manager, handle);
            Assert.That(manager.Exists(handle), Is.False);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A_replacement_world_does_not_inherit_released_slots_from_an_unpublished_world(bool fixedStep)
        {
            var options = new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 };
            using var first = PackWorld.Create(options);
            using var replacement = PackWorld.Create(options);
            using var twin = PackWorld.Create(options);
            using var ecs = new global::Unity.Entities.World("sv-republished-slot-lifetime");
            var render = ecs.GetOrCreateSystem<SvStepSystem>();
            var open = ecs.GetOrCreateSystem<SvOpenFrameSystem>();
            var fixedClock = ecs.GetOrCreateSystem<SvFixedStepSystem>();
            var manager = ecs.EntityManager;
            var clock = fixedStep ? SvClock.FixedStep : SvClock.RenderFrame;
            void Step()
            {
                if (fixedStep)
                {
                    open.Update(ecs.Unmanaged);
                    fixedClock.Update(ecs.Unmanaged);
                }
                else
                {
                    render.Update(ecs.Unmanaged);
                }
            }

            var firstHandle = SvEntities.Publish(manager, first, clock);
            var staleActor = manager.CreateEntity();
            var oldSlot = SvEntities.Attach(manager, staleActor, first, 0);
            Step();
            SvEntities.Unpublish(manager, firstHandle);
            var oldBindingRemained = manager.HasComponent<SvSlot>(staleActor);
            var oldCleanupRemained = manager.HasComponent<SvSlotCleanup>(staleActor);
            Assert.That(first.IsDisposed, Is.False);
            Assert.That(first.Loop.World.StateOf(oldSlot), Is.EqualTo(SlotState.Live));
            Assert.That(manager.Exists(staleActor), Is.True);

            var replacementHandle = SvEntities.Publish(manager, replacement, clock);
            var replacementActor = manager.CreateEntity();
            var neighbor = manager.CreateEntity();
            var replacementSlot = SvEntities.Attach(manager, replacementActor, replacement, 0);
            var neighborSlot = SvEntities.Attach(manager, neighbor, replacement, 0);
            Assert.That(replacementSlot, Is.EqualTo(oldSlot));
            Assert.That(neighborSlot, Is.Not.EqualTo(replacementSlot));
            Assert.That(twin.Spawn(0), Is.EqualTo(replacementSlot));
            Assert.That(twin.Spawn(0), Is.EqualTo(neighborSlot));

            manager.DestroyEntity(staleActor);
            Step();
            twin.Step();
            Assert.That(replacement.Loop.World.StateOf(replacementSlot), Is.EqualTo(SlotState.Live), "destroying an actor from the unpublished world killed the replacement slot");
            Assert.That(replacement.Loop.World.StateOf(neighborSlot), Is.EqualTo(SlotState.Live));
            Assert.That(replacement.LastDigest, Is.EqualTo(twin.LastDigest));
            Assert.That(manager.GetComponentData<SvSlot>(replacementActor).Value, Is.EqualTo(replacementSlot));
            Assert.That(manager.GetComponentData<SvSlot>(neighbor).Value, Is.EqualTo(neighborSlot));
            Assert.That(manager.Exists(staleActor), Is.False);
            Assert.That(oldBindingRemained, Is.False);
            Assert.That(oldCleanupRemained, Is.False);
            Assert.That(first.IsDisposed, Is.False);
            Assert.That(first.Loop.World.StateOf(oldSlot), Is.EqualTo(SlotState.Live));
            SvEntities.Unpublish(manager, replacementHandle);
            Assert.That(replacement.IsDisposed, Is.False);
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference PublishAndDrop(EntityManager manager)
        {
            var world = PackWorld.Create(new HostOptions { Workers = 1, EntityCapacity = 1 << 12, RawCapacity = 1 << 12 });
            SvEntities.Publish(manager, world);
            var weak = new WeakReference(world);
            world.Dispose();
            return weak;
        }
    }
}
