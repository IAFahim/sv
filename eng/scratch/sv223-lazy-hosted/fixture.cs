using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using NUnit.Framework;
using Sv.Columns.Entities.Timelines;
using Tl.Unity;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;

namespace Sv.Columns.Entities.TlTests
{
    public sealed class Sv223CurrentFrentAuthoredTests
    {
        struct ScheduledLaneSet : IJob
        {
            public ColumnsLaneSets.ParallelWriter Writer;
            public NativeArray<int> Witness;
            public int Slot;
            public int Lane;
            public int Value;

            [NativeSetThreadIndex]
            public int Injected;

            public void Execute()
            {
                Witness[0] = Injected;
                Witness[1] = JobsUtility.ThreadIndex;
                Witness[2] = JobsUtility.IsExecutingJob ? 1 : 0;
                Writer.Set(Slot, Lane, Value);
            }
        }

        [OneTimeSetUp]
        public void VerifyCurrentPortableAssemblies()
        {
            static void Check(Type type, string name, string env)
            {
                var a = type.Assembly;
                var path = Path.Combine(AppContext.BaseDirectory, name + ".dll");
                Assert.That(a.GetName().Name, Is.EqualTo(name));
                Assert.That(a.Location, Is.EqualTo(path));
                var expected = Environment.GetEnvironmentVariable(env);
                Assert.That(expected, Is.Not.Null.And.Not.Empty);
                var sha = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))).ToLowerInvariant();
                Assert.That(sha, Is.EqualTo(expected), name);
                TestContext.WriteLine("SV223_CURRENT_LOADED " + name + " " + sha);
            }
            Check(typeof(ColumnsTimelineRequestSystem), "Sv.Columns.Entities.Tl", "SV223_REQUEST_SHA");
            Check(typeof(ColumnsTimelineStartSystem), "Sv.Columns.Entities.Tl", "SV223_REQUEST_SHA");
            Check(typeof(ColumnWorld), "StudioSvColumns", "SV223_COLUMNS_SHA");
            Check(typeof(World), "Frent.Native.Entities", "SV223_FRENT_SHA");
            Check(typeof(global::Frent.Native.ComponentType), "Frent.Native", "SV223_NATIVE_SHA");
            Check(typeof(TimelineRequest), "Tl.Unity", "SV223_TL_SHA");
            Check(typeof(global::Tl.TimelineWorld), "StudioTlCore", "SV223_TLCORE_SHA");
            Assert.That(RuntimeInformation.FrameworkDescription, Is.EqualTo(".NET 10.0.14"));
            Assert.That(BurstCompiler.IsEnabled, Is.False);
            Assert.That(JobsUtility.ThreadIndexCount, Is.EqualTo(Math.Min(128, Math.Max(2, Environment.ProcessorCount) + 1)));
            Assert.That(JobsUtility.MaxJobThreadCount, Is.EqualTo(JobsUtility.ThreadIndexCount));
        }

        static Entity MakeUnit(EntityManager manager, int template)
        {
            var unit = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.SetComponentData(unit, new ColumnsTemplate { Value = template });
            manager.AddBuffer<TimelineRequest>(unit);
            return unit;
        }

        static Entity HostEntity(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            Assert.That(query.CalculateEntityCount(), Is.EqualTo(1));
            return query.GetSingletonEntity();
        }

        static BlobAssetReference<TlTimelineBlob> RegisterableName(string name, uint asset)
        {
            var bytes = Convert.FromHexString("544c423106000000000000000c00000000000000010000000000000050000000500000006000000060000000600000006000000000000000000000000000000000000000000000000000000000000000000000000c0000006000000000000000");
            var library = global::Tl.LibraryAssembler.Assemble(
                new[] { new global::Tl.LibraryPart { Name = name, Tlb = bytes } }, 60u, global::Tl.LibrarySettings.Default);
            Assert.That(library.Length, Is.GreaterThan(0));
            return TlTimelineBlobs.Create(new Unity.Entities.Hash128(asset, 0, 0, 0), 60, name, bytes, null, null);
        }

        static Entity Holder(EntityManager manager, BlobAssetReference<TlTimelineBlob> blob, ushort id)
        {
            var holder = manager.CreateEntity();
            manager.AddBuffer<TlTimelineSet>(holder).Add(new TlTimelineSet { Blob = blob, Id = id });
            return holder;
        }

        static string Drain(EntityManager manager, Entity unit)
        {
            var buffer = manager.GetBuffer<TimelineRequest>(unit);
            var rows = new string[buffer.Length];
            for (int i = 0; i < rows.Length; i++)
                rows[i] = buffer[i].Op + ":" + buffer[i].Timeline;
            buffer.Clear();
            return string.Join(",", rows);
        }

        static ColumnsBurstHost TickHost(World world, SystemHandle step, SystemHandle requests, ColumnsBurstHost? expected = null)
        {
            var manager = world.EntityManager;
            int frame = expected?.World.Frame ?? 0;
            step.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            manager.CompleteAllTrackedJobs();
            Assert.That(BurstCompiler.IsEnabled, Is.False);
            Assert.That(host.BucketRanBurst, Is.False);
            Assert.That(host.ResolveRanBurst, Is.False);
            world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Probe = -1;
            requests.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            Assert.That(world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Probe, Is.Zero);
            if (expected != null)
            {
                Assert.That(host, Is.SameAs(expected));
                Assert.That(host.World.Frame, Is.EqualTo(frame + 1));
            }

            return host;
        }

        static void CheckBindings(EntityManager manager, Entity config, params (int Event, ushort Timeline)[] expected)
        {
            var buffer = manager.GetBuffer<ColumnsTimelineRule>(config, true);
            Assert.That(buffer.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
            {
                Assert.That(buffer[i].Event, Is.EqualTo(expected[i].Event));
                Assert.That(buffer[i].Timeline, Is.EqualTo(expected[i].Timeline));
                Assert.That(buffer[i].FromAuthoredStart, Is.True);
            }
        }

        static void QueueScheduledSet(ColumnsBurstHost host, int slot, int lane, int value)
        {
            int before = host.View.Get(slot, lane);
            Assert.That(before, Is.Not.EqualTo(value));
            Assert.That(host.PendingSets, Is.Zero);
            long rejected = host.RefusedSets;
            using var witness = new NativeArray<int>(3, Allocator.TempJob);
            for (int i = 0; i < witness.Length; i++) witness[i] = -1;
            var job = new ScheduledLaneSet { Writer = host.Sets, Slot = slot, Lane = lane, Value = value, Injected = -1, Witness = witness };
            var handle = job.Schedule();
            handle.Complete();
            Assert.That(witness[2], Is.EqualTo(1), "the actual scheduled IJob body executed inside a Frent job scope");
            Assert.That(witness[0], Is.InRange(0, JobsUtility.ThreadIndexCount - 1));
            Assert.That(witness[1], Is.EqualTo(witness[0]));
            Assert.That(host.View.Get(slot, lane), Is.EqualTo(before), "the nested writer queued the supported edit without a direct lane write");
            Assert.That(host.PendingSets, Is.EqualTo(1));
            Assert.That(host.RefusedSets, Is.EqualTo(rejected));
        }

        [Test]
        [NonParallelizable]
        public void BoundQuietAndLateEdgesDiscriminateEntitySnapshotRetention()
        {
            const int count = 96;
            var arm = Environment.GetEnvironmentVariable("SV223_LAZY_ENTITY_SNAPSHOT");
            Assert.That(arm == "eager" || arm == "lazy", Is.True, "the paired operator must identify this exact arm");
            var lazy = arm == "lazy";
            Assert.That(UnsafeUtility.SizeOf<Entity>(), Is.EqualTo(8));
            Assert.That(UnsafeUtility.SizeOf<ColumnsSlot>(), Is.EqualTo(4));
            Assert.That(UnsafeUtility.SizeOf<ColumnsTimelineHeld>(), Is.EqualTo(4));

            var controlBlocks = UnsafeUtility.LiveBlocks;
            var controlBytes = UnsafeUtility.LiveBytes;
            using (var control = new NativeArray<int>(7, Allocator.Temp))
            {
                control[0] = 123;
                Assert.That(control.IsCreated, Is.True);
                Assert.That(control[0], Is.EqualTo(123));
                Assert.That(UnsafeUtility.LiveBlocks - controlBlocks, Is.EqualTo(1L));
                Assert.That(UnsafeUtility.LiveBytes - controlBytes, Is.EqualTo(28L));
            }
            Assert.That(UnsafeUtility.LiveBlocks, Is.EqualTo(controlBlocks));
            Assert.That(UnsafeUtility.LiveBytes, Is.EqualTo(controlBytes));
            TestContext.WriteLine("SV223_LAZY_FRENT_CONTROL 1 28 0 0");

            const string json = @"{""lanes"":[{""name"":""Flag"",""default"":1}],
                ""channels"":[""Input""],""templates"":[{""name"":""unit""}],
                ""rules"":[{""event"":{""name"":""Visible"",""enter"":""Flag > 0"",""stay"":""Flag > 0""}}],
                ""timelines"":{""starts"":[{""event"":""Visible"",""timeline"":""notice""}]}}";
            var source = PackJson.Read(json);
            using var pack = source.Compile();
            using var blob = ColumnsPacks.Create(json);
            using var notice = RegisterableName("notice", 1);
            using var world = new World("SV223 bound allocation discriminator");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig
            {
                Pack = blob, Capacity = 128, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows
            });
            var evt = pack.Event("Visible");
            Assert.That(evt, Is.Zero);
            var lane = pack.Lane("Flag");
            var starts = manager.AddBuffer<ColumnsTimelineStart>(config);
            foreach (var authored in source.Timelines.Starts)
                starts.Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            Assert.That(starts.Length, Is.EqualTo(1));
            Holder(manager, notice, 7);
            var units = new Entity[count];
            var slots = new int[count];
            var capacities = new int[count];
            for (var i = 0; i < count; i++)
            {
                units[i] = MakeUnit(manager, pack.Template("unit"));
                manager.GetBuffer<TimelineRequest>(units[i]).EnsureCapacity(2);
            }
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            CheckBindings(manager, config, (evt, (ushort)7));
            var host = TickHost(world, step, requests);
            var hostEntity = HostEntity(manager);
            Assert.That(host.World.Count, Is.EqualTo(count));
            Assert.That(host.Records.ThreadSets, Is.EqualTo(JobsUtility.ThreadIndexCount));
            var uniqueSlots = new System.Collections.Generic.HashSet<int>();
            for (var i = 0; i < count; i++)
            {
                slots[i] = manager.GetComponentData<ColumnsSlot>(units[i]).Value;
                Assert.That(uniqueSlots.Add(slots[i]), Is.True);
                Assert.That(host.View.IsAlive(slots[i]) && host.View.Event(slots[i], evt), Is.True);
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events, Is.EqualTo(1));
                Assert.That(Drain(manager, units[i]), Is.EqualTo("Start:7"));
                capacities[i] = manager.GetBuffer<TimelineRequest>(units[i]).Capacity;
                Assert.That(capacities[i], Is.GreaterThanOrEqualTo(2));
            }

            using var players = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsSlot>(),
                ComponentType.ReadOnly<TimelineRequest>(), ComponentType.ReadWrite<ColumnsTimelineHeld>());
            Assert.That(players.CalculateEntityCount(), Is.EqualTo(count));
            var order = new Entity[count];
            using (var snapshot = players.ToEntityArray(Allocator.Temp))
            {
                Assert.That(snapshot.Length, Is.EqualTo(count));
                for (var i = 0; i < count; i++) order[i] = snapshot[i];
            }
            var uniqueEntities = new System.Collections.Generic.HashSet<Entity>(order);
            Assert.That(uniqueEntities.SetEquals(units), Is.True);
            var last = Array.IndexOf(units, order[count - 1]);
            Assert.That(last, Is.InRange(0, count - 1));
            var lastSlot = slots[last];

            long expectedStarts = count, expectedStops = 0;
            bool lastOn = true;
            void Tick(string label, int edit, bool measured)
            {
                bool beforeOn = lastOn;
                if (edit >= 0)
                {
                    Assert.That(edit == 1, Is.Not.EqualTo(beforeOn));
                    QueueScheduledSet(host, lastSlot, lane, edit);
                    lastOn = edit == 1;
                }
                var expected = edit < 0 ? "" : lastOn ? "Start:7" : "Stop:7";
                var frame = host.World.Frame;
                step.Update(world.Unmanaged);
                host.Complete();
                manager.CompleteAllTrackedJobs();
                Assert.That(HostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(ColumnsStepSystem.HostOf(manager, hostEntity), Is.SameAs(host));
                Assert.That(host.World.Frame, Is.EqualTo(frame + 1));
                Assert.That(host.BucketRanBurst || host.ResolveRanBurst, Is.False);
                Assert.That(host.World.Count, Is.EqualTo(count));
                Assert.That(host.PendingSets, Is.Zero);
                CheckBindings(manager, config, (evt, (ushort)7));
                Assert.That(players.CalculateEntityCount(), Is.EqualTo(count));
                using (var snapshot = players.ToEntityArray(Allocator.Temp))
                {
                    Assert.That(snapshot.Length, Is.EqualTo(count));
                    for (var i = 0; i < count; i++) Assert.That(snapshot[i], Is.EqualTo(order[i]));
                }
                for (var i = 0; i < count; i++)
                {
                    Assert.That(manager.GetComponentData<ColumnsSlot>(units[i]).Value, Is.EqualTo(slots[i]));
                    Assert.That(host.View.IsAlive(slots[i]), Is.True);
                    Assert.That(host.View.Event(slots[i], evt), Is.EqualTo(i != last || lastOn));
                    Assert.That(host.View.Entered(slots[i], evt), Is.EqualTo(i == last && edit == 1));
                    Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events,
                        Is.EqualTo(i == last && !beforeOn ? 0 : 1));
                    var buffer = manager.GetBuffer<TimelineRequest>(units[i]);
                    Assert.That(buffer.Length, Is.Zero);
                    Assert.That(buffer.Capacity, Is.EqualTo(capacities[i]));
                }
                world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests).Probe = -1;
                var blocks = UnsafeUtility.LiveBlocks;
                var bytes = UnsafeUtility.LiveBytes;
                requests.Update(world.Unmanaged);
                var deltaBlocks = UnsafeUtility.LiveBlocks - blocks;
                var deltaBytes = UnsafeUtility.LiveBytes - bytes;
                manager.CompleteAllTrackedJobs();
                Assert.That(UnsafeUtility.LiveBlocks - blocks, Is.EqualTo(deltaBlocks));
                Assert.That(UnsafeUtility.LiveBytes - bytes, Is.EqualTo(deltaBytes));
                var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
                if (edit == 1) expectedStarts++;
                if (edit == 0) expectedStops++;
                Assert.That(counters.Probe, Is.Zero);
                Assert.That(counters.Started, Is.EqualTo(expectedStarts));
                Assert.That(counters.Stopped, Is.EqualTo(expectedStops));
                for (var i = 0; i < count; i++)
                {
                    Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(units[i]).Events,
                        Is.EqualTo(i == last && !lastOn ? 0 : 1));
                    Assert.That(Drain(manager, units[i]), Is.EqualTo(i == last ? expected : ""));
                    Assert.That(manager.GetBuffer<TimelineRequest>(units[i]).Capacity, Is.EqualTo(capacities[i]));
                }
                if (!measured) return;
                long expectedBlocks = lazy && edit < 0 ? 2L : 3L;
                long expectedBytes = count * (lazy && edit < 0 ? 8L : 16L);
                TestContext.WriteLine($"SV223_LAZY_FRENT_RETAINED arm={arm} phase={label} actors={count} tailOrdinal={count - 1} blocks={deltaBlocks} bytes={deltaBytes} starts={counters.Started} stops={counters.Stopped}");
                Assert.That(deltaBlocks, Is.EqualTo(expectedBlocks), "retained shim allocations in request-only interval");
                Assert.That(deltaBytes, Is.EqualTo(expectedBytes), "retained requested shim bytes, not allocator peak");
            }
            Tick("warm-stop", 0, false);
            Tick("warm-start", 1, false);
            Tick("warm-quiet", -1, false);
            Tick("quiet-on", -1, true);
            Tick("late-stop", 0, true);
            Tick("quiet-off", -1, true);
            Tick("late-start", 1, true);
            Tick("quiet-on-again", -1, true);
            Assert.That(expectedStarts, Is.EqualTo(98L));
            Assert.That(expectedStops, Is.EqualTo(2L));
            TestContext.WriteLine("SV223_LAZY_FRENT_CASE all-owner-order-and-retained-delta-controls-pass");
        }

        [TestCase(false)]
        [TestCase(true)]
        public void AuthoredBindingRetirementAndScheduledLaneWritesKeepExactHistory(bool highFirst)
        {
            const int last = PackLimits.Events - 1;
            var events = new string[PackLimits.Events];
            for (int i = 0; i <= last; i++)
            {
                var lane = i == last ? "High" : "Low";
                events[i] = $@"{{""event"":{{""name"":""E{i}"",""enter"":""{lane} > 0"",""stay"":""{lane} > 0""}}}}";
            }

            var json = @"{""lanes"":[{""name"":""Low"",""default"":1},{""name"":""High"",""default"":1}],
                ""channels"":[""Input""],""templates"":[{""name"":""unit""}],""rules"":[" + string.Join(",", events) +
                @"],""timelines"":{""starts"":[{""event"":""E0"",""timeline"":""low""},{""event"":""E1"",""timeline"":""middle""},{""event"":""E" +
                last + @""",""timeline"":""high""}]}}";
            var source = PackJson.Read(json);
            using var pack = source.Compile();
            Assert.That(pack.EventNames.Count, Is.EqualTo(PackLimits.Events));
            Assert.That(pack.Event("E0"), Is.Zero);
            Assert.That(pack.Event("E1"), Is.EqualTo(1));
            Assert.That(pack.Event("E" + last), Is.EqualTo(last));
            int lowLane = pack.Lane("Low"), highLane = pack.Lane("High");
            using var blob = ColumnsPacks.Create(json);
            using var low = RegisterableName("low", 1);
            using var middle = RegisterableName("middle", 2);
            using var high = RegisterableName("high", 3);
            using var world = new World("current Frent authored SV request");
            var manager = world.EntityManager;
            var start = world.CreateSystem<ColumnsTimelineStartSystem>();
            var step = world.CreateSystem<ColumnsFixedStepSystem>();
            var requests = world.CreateSystem<ColumnsTimelineRequestSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig), typeof(ColumnsFixedStep));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64, Writers = 1, ResolveParts = 1, Kernel = FrameKernel.Rows });
            var starts = manager.AddBuffer<ColumnsTimelineStart>(config);
            foreach (var authored in source.Timelines.Starts)
                starts.Add(new ColumnsTimelineStart { Event = pack.Event(authored.Event), Timeline = new FixedString64Bytes(authored.Timeline) });
            Assert.That(starts.Length, Is.EqualTo(3));

            var lowHolder = Holder(manager, low, 7);
            var middleHolder = Holder(manager, middle, 8);
            var highHolder = Holder(manager, high, 9);
            var unit = MakeUnit(manager, pack.Template("unit"));
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            CheckBindings(manager, config, (0, (ushort)7), (1, (ushort)8), (last, (ushort)9));
            var host = TickHost(world, step, requests);
            var hostEntity = HostEntity(manager);
            int slot = manager.GetComponentData<ColumnsSlot>(unit).Value;
            const int both = 1 | (1 << last);
            Assert.That(host.Records.ThreadSets, Is.EqualTo(JobsUtility.ThreadIndexCount));
            Assert.That(host.World.Count, Is.EqualTo(1));
            Assert.That(host.View.Event(slot, 0) && host.View.Event(slot, 1) && host.View.Event(slot, last), Is.True);
            Assert.That(Drain(manager, unit), Is.EqualTo("Start:7,Start:8,Start:9"));
            Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(unit).Events, Is.EqualTo(both | 2));

            int scheduled = 0;
            long refused = host.RefusedSets;
            void Tick(int held, int lowValue, int highValue, string expected = "")
            {
                TickHost(world, step, requests, host);
                Assert.That(HostEntity(manager), Is.EqualTo(hostEntity));
                Assert.That(manager.GetComponentData<ColumnsSlot>(unit).Value, Is.EqualTo(slot));
                Assert.That(host.World.Count, Is.EqualTo(1));
                Assert.That(host.PendingSets, Is.Zero);
                Assert.That(host.RefusedSets, Is.EqualTo(refused));
                Assert.That(host.View.Get(slot, lowLane), Is.EqualTo(lowValue));
                Assert.That(host.View.Get(slot, highLane), Is.EqualTo(highValue));
                Assert.That(host.View.Event(slot, 0), Is.EqualTo(lowValue != 0));
                Assert.That(host.View.Event(slot, last), Is.EqualTo(highValue != 0));
                Assert.That(manager.GetComponentData<ColumnsTimelineHeld>(unit).Events, Is.EqualTo(held));
                Assert.That(Drain(manager, unit), Is.EqualTo(expected));
            }

            void Edit(int lane, int value)
            {
                QueueScheduledSet(host, slot, lane, value);
                scheduled++;
            }

            manager.DestroyEntity(middleHolder);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            CheckBindings(manager, config, (0, (ushort)7), (last, (ushort)9));
            Tick(both, 1, 1);
            Assert.That(host.View.Event(slot, 1), Is.True);

            manager.DestroyEntity(highHolder);
            manager.DestroyEntity(lowHolder);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            CheckBindings(manager, config);
            Tick(both, 1, 1);
            int firstLane = highFirst ? highLane : lowLane;
            int survivor = highFirst ? 1 : 1 << last;
            Edit(firstLane, 0);
            Tick(survivor, highFirst ? 1 : 0, highFirst ? 0 : 1);
            Edit(firstLane, 1);
            Tick(survivor, 1, 1);
            Edit(firstLane, 0);
            Tick(survivor, highFirst ? 1 : 0, highFirst ? 0 : 1);

            Holder(manager, high, 19);
            Holder(manager, low, 17);
            start.Update(world.Unmanaged);
            manager.CompleteAllTrackedJobs();
            CheckBindings(manager, config, (0, (ushort)17), (last, (ushort)19));
            Edit(highFirst ? lowLane : highLane, 0);
            Tick(0, 0, 0, highFirst ? "Stop:17" : "Stop:19");
            Tick(0, 0, 0);

            Assert.That(scheduled, Is.EqualTo(4));
            var counters = world.Unmanaged.GetUnsafeSystemRef<ColumnsTimelineRequestSystem>(requests);
            Assert.That(counters.Started, Is.EqualTo(3L));
            Assert.That(counters.Stopped, Is.EqualTo(1L));
            TestContext.WriteLine($"SV223_CURRENT_AUTHORED highFirst={highFirst} scheduled=4 host-and-masks-pass managed-probes-zero");
        }
    }
}
