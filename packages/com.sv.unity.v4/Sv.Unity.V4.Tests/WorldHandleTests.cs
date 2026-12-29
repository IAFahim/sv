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

        [TestCase(StoragePolicy.Shared, false)]
        [TestCase(StoragePolicy.Shared, true)]
        [TestCase(StoragePolicy.Dense, false)]
        [TestCase(StoragePolicy.Dense, true)]
        public void RewindingAnImportRetiresOnlyItsDiscardedLifetime(StoragePolicy policy, bool early)
        {
            using var world = IdentityWorld(policy);
            using var source = IdentityWorld(policy);
            var slot = world.Acquire(0);
            var neighbor = world.Acquire(1);
            Assert.That(Slot.Chunk(neighbor), Is.Not.EqualTo(Slot.Chunk(slot)));
            Assert.That(source.Acquire(0), Is.EqualTo(slot));
            Assert.That(world.Write(slot, 0, 13), Is.True);
            Assert.That(source.Write(slot, 0, 947), Is.True);
            world.EndFrame();
            var before = world.Epoch;
            var digest = world.Digest();
            using var initial = early ? world.TrackSlots() : null;
            var original = initial?.LifetimeOf(slot) ?? 0;

            LoadIdentityImage(world, source, slot);
            Assert.That(world.Read(slot, 0), Is.EqualTo(947));
            using var slots = world.TrackSlots();
            var imported = slots.LifetimeOf(slot);
            var outside = slots.LifetimeOf(neighbor);
            Assert.That(imported, Is.Not.EqualTo(0ul));
            if (early)
                Assert.That(imported, Is.Not.EqualTo(original));

            world.EndFrame();
            Assert.That(world.Rewind(world.Epoch), Is.True);
            Assert.That(slots.LifetimeOf(slot), Is.EqualTo(imported));
            Assert.That(world.Rewind(before), Is.True);
            Assert.That(world.Read(slot, 0), Is.EqualTo(13));
            Assert.That(world.Digest(), Is.EqualTo(digest));
            Assert.That(slots.LifetimeOf(neighbor), Is.EqualTo(outside));
            var restored = slots.LifetimeOf(slot);
            Assert.That(restored, Is.Not.EqualTo(0ul));
            Assert.That(restored, Is.Not.EqualTo(imported));
            Assert.That(world.Rewind(before), Is.True);
            Assert.That(slots.LifetimeOf(slot), Is.EqualTo(restored));
        }

        [TestCase(StoragePolicy.Shared)]
        [TestCase(StoragePolicy.Dense)]
        public unsafe void ImportIdentityEpochsRespectRewindBranchesAndExpiredRingEntries(StoragePolicy policy)
        {
            using var world = IdentityWorld(policy);
            using var source = IdentityWorld(policy);
            var a = world.Acquire(0);
            var b = world.Acquire(1);
            Assert.That(source.Acquire(0), Is.EqualTo(a));
            Assert.That(source.Acquire(1), Is.EqualTo(b));
            Assert.That(world.Write(a, 0, 101), Is.True);
            Assert.That(world.Write(b, 0, 202), Is.True);
            Assert.That(source.Write(a, 0, 301), Is.True);
            Assert.That(source.Write(b, 0, 402), Is.True);
            world.EndFrame();

            using var slots = world.TrackSlots();
            var first = world.Epoch;
            var originalA = slots.LifetimeOf(a);
            var originalB = slots.LifetimeOf(b);
            LoadIdentityImage(world, source, a);
            var a1 = slots.LifetimeOf(a);
            Assert.That(a1, Is.Not.EqualTo(originalA));
            Assert.That(slots.LifetimeOf(b), Is.EqualTo(originalB));
            LoadIdentityImage(world, source, a);
            var a2 = slots.LifetimeOf(a);
            Assert.That(a2, Is.Not.EqualTo(a1));

            world.EndFrame();
            var second = world.Epoch;
            LoadIdentityImage(world, source, b);
            var b2 = slots.LifetimeOf(b);
            Assert.That(world.Rewind(second), Is.True);
            Assert.That(world.Read(a, 0), Is.EqualTo(301));
            Assert.That(world.Read(b, 0), Is.EqualTo(202));
            Assert.That(slots.LifetimeOf(a), Is.EqualTo(a2));
            Assert.That(slots.LifetimeOf(b), Is.Not.EqualTo(b2));
            var b3 = slots.LifetimeOf(b);
            Assert.That(world.Rewind(first), Is.True);
            Assert.That(world.Read(a, 0), Is.EqualTo(101));
            Assert.That(slots.LifetimeOf(a), Is.Not.EqualTo(a2));
            Assert.That(slots.LifetimeOf(b), Is.EqualTo(b3));

            LoadIdentityImage(world, source, a);
            var a4 = slots.LifetimeOf(a);
            Assert.That(world.Rewind(first), Is.True);
            Assert.That(slots.LifetimeOf(a), Is.Not.EqualTo(a4));
            var unchanged = slots.LifetimeOf(a);
            byte bad = 0;
            Assert.That(world.LoadChunk(Slot.Chunk(a), &bad, 1), Is.Not.EqualTo(ChunkImageFault.None));
            Assert.That(world.Rewind(first), Is.True);
            Assert.That(slots.LifetimeOf(a), Is.EqualTo(unchanged));

            LoadIdentityImage(world, source, a);
            var expired = slots.LifetimeOf(a);
            for (var step = 0; step < 6; step++)
                world.EndFrame();
            Assert.That(world.Rewind(first), Is.False);
            Assert.That(slots.LifetimeOf(a), Is.EqualTo(expired));
            var latest = world.Epoch;
            Assert.That(world.Rewind(latest), Is.True);
            Assert.That(slots.LifetimeOf(a), Is.EqualTo(expired));

            LoadIdentityImage(world, source, b);
            var b4 = slots.LifetimeOf(b);
            Assert.That(world.Rewind(latest), Is.True);
            Assert.That(slots.LifetimeOf(b), Is.Not.EqualTo(b4));
            Assert.That(slots.LifetimeOf(a), Is.EqualTo(expired));
        }

        [TestCase(StoragePolicy.Shared)]
        [TestCase(StoragePolicy.Dense)]
        public void ImportIdentitySurvivesAnObserverTurnoverUntilRewind(StoragePolicy policy)
        {
            using var world = IdentityWorld(policy);
            using var source = IdentityWorld(policy);
            var slot = world.Acquire(0);
            Assert.That(source.Acquire(0), Is.EqualTo(slot));
            world.EndFrame();
            using (world.TrackSlots())
                LoadIdentityImage(world, source, slot);

            using var slots = world.TrackSlots();
            var imported = slots.LifetimeOf(slot);
            Assert.That(world.Rewind(world.Epoch), Is.True);
            Assert.That(slots.LifetimeOf(slot), Is.Not.EqualTo(imported));
            world.EndFrame();
            var epoch = world.Epoch;
            var surviving = slots.LifetimeOf(slot);
            Assert.That(world.Release(slot), Is.True);
            Assert.That(world.Rewind(epoch), Is.True);
            Assert.That(slots.LifetimeOf(slot), Is.EqualTo(surviving));
        }

        static global::Sv.World IdentityWorld(StoragePolicy policy)
        {
            var world = global::Sv.World.Create(new[] { LaneClass.Intrinsic }, 0, 128, policy, 4, 1);
            Assert.That(world.AddTemplate(new uint[] { 0 }), Is.EqualTo(0));
            Assert.That(world.AddTemplate(new uint[] { 0 }), Is.EqualTo(1));
            return world;
        }

        static unsafe void LoadIdentityImage(global::Sv.World world, global::Sv.World source, int slot)
        {
            var bytes = new byte[ChunkImage.MaxBytes(world.Layout)];
            fixed (byte* ptr = bytes)
            {
                var chunk = Slot.Chunk(slot);
                var length = source.SaveChunk(chunk, ptr, bytes.Length);
                Assert.That(length > 0, Is.True);
                Assert.That(world.LoadChunk(chunk, ptr, length), Is.EqualTo(ChunkImageFault.None));
            }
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
