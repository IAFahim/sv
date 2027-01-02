using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using Sv.Columns.Canon;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Jobs.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.TestTools;

namespace Sv.Columns.Entities.Tests
{
    public sealed class ColumnsEntitiesTests
    {
        static string Arena() => File.ReadAllText(Path.GetFullPath("Packages/com.sv.columns/Packs~/arena.json"));

        static string Hex(ulong value) => value.ToString("X16");

        static void AssertBurst(ColumnsBurstHost host)
        {
            Debug.Log("SVCOLUMNS entities burst enabled " + BurstCompiler.IsEnabled + ", bucket probe " + (host.BucketRanBurst ? 1 : 0) + ", resolve probe " + (host.ResolveRanBurst ? 1 : 0) + ", threads " + host.Records.ThreadSets + ", parts " + host.World.ResolveParts);
            if (BurstCompiler.IsEnabled)
            {
                Assert.IsTrue(host.BucketRanBurst, "the bucket job ran managed");
                Assert.IsTrue(host.ResolveRanBurst, "the resolve job ran managed");
            }
        }

        [TestCase(FrameKernel.Rows, 1, 1)]
        [TestCase(FrameKernel.Rows, 3, 7)]
        [TestCase(FrameKernel.Rows, 2, 0)]
        [TestCase(FrameKernel.Scalar, 1, 1)]
        [TestCase(FrameKernel.Scalar, 2, 5)]
        public void TheCanonRunOnTheBurstHostHasTheDotNetDigest(FrameKernel kernel, int writers, int parts)
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, CanonRun.Capacity, writers, parts, kernel);
            Assert.AreEqual(Hex(CanonRun.Pinned), Hex(CanonRun.Run(host.World, host.Step)));
            AssertBurst(host);
        }

        [TestCase(FrameKernel.Rows)]
        [TestCase(FrameKernel.Scalar)]
        public void ComplementMasksSelectExactlyTheExpectedRows(FrameKernel kernel)
        {
            var source = new ColumnPack();
            source.Lanes.Add(new LaneSpec("Input"));
            source.Lanes.Add(new LaneSpec("Output"));
            source.Channels.Add("Score");
            var unit = new TemplateSpec("unit");
            unit.Ops.Add(new OpSpec("Score", 1, when: Cond.Ge("Input", 0)));
            unit.Ops.Add(new OpSpec("Score", 2, when: Cond.Le("Input", 0)));
            unit.Ops.Add(new OpSpec("Score", 4, when: Cond.Ne("Input", 0)));
            unit.Ops.Add(new OpSpec("Score", 8, when: Cond.Not(Cond.Ge("Input", 0))));
            source.Templates.Add(unit);
            source.Rules.Add(new FlowRule("Output", new[] { "Score" }, Array.Empty<string>()));
            using var pack = source.Compile();
            using var host = new ColumnsBurstHost(pack, 128, 1, 1, kernel);
            var world = host.World;
            var values = new[] { int.MinValue, -1, 0, 1, int.MaxValue };
            var input = pack.Lane("Input");
            var output = pack.Lane("Output");
            for (var i = 0; i < 67; i++)
            {
                world.Set(world.Spawn(0), input, values[i % values.Length]);
            }

            host.Step();
            AssertBurst(host);
            for (var i = 0; i < 67; i++)
            {
                var value = values[i % values.Length];
                Assert.AreEqual(value < 0 ? 14 : value == 0 ? 3 : 5, world.Get(i, output), $"row {i}, input {value}");
            }
        }

        [TestCase(FrameKernel.Rows)]
        [TestCase(FrameKernel.Scalar)]
        public void TheBurstHostKeepsAnOverflowingFlowUntilBoundsAndStore(FrameKernel kernel)
        {
            var source = new ColumnPack();
            source.Lanes.Add(new LaneSpec("Input", int.MinValue));
            source.Lanes.Add(new LaneSpec("Flow"));
            source.Lanes.Add(new LaneSpec("Bounded"));
            source.Channels.Add("Hit");
            var template = new TemplateSpec("unit");
            for (var i = 0; i < 32; i++)
            {
                template.Ops.Add(new OpSpec("Hit", -32767, "Input"));
            }

            template.Ops.Add(new OpSpec("Hit", -32, "Input"));
            source.Templates.Add(template);
            var hit = new[] { "Hit" };
            source.Rules.Add(new ScaleRule(hit, 16, null, null));
            for (var i = 0; i < 256; i++)
            {
                source.Rules.Add(new FlowRule("Flow", hit, Array.Empty<string>()));
            }

            source.Rules.Add(new BoundsRule("Bounded", Bound.Of("Flow"), default));
            using var pack = source.Compile();
            using var host = new ColumnsBurstHost(pack, 64, kernel: kernel);
            var slot = host.World.Spawn(pack.Template("unit"));
            host.Step();
            Assert.AreEqual(int.MaxValue, host.View.Get(slot, pack.Lane("Flow")));
            Assert.AreEqual(int.MaxValue, host.View.Get(slot, pack.Lane("Bounded")));
            AssertBurst(host);
        }

        [TestCase(FrameKernel.Rows, 1)]
        [TestCase(FrameKernel.Rows, 0)]
        [TestCase(FrameKernel.Scalar, 3)]
        public void TheCanonRunSentFromABurstJobHasTheDotNetDigest(FrameKernel kernel, int parts)
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, CanonRun.Capacity, 1, parts, kernel);
            using var traffic = new ColumnsTraffic(4000);
            Assert.AreEqual(Hex(CanonRun.Pinned), Hex(BurstCanon(host, traffic)));
            Assert.AreEqual(BurstCompiler.IsEnabled, traffic.RanBurst);
            AssertBurst(host);
        }

        static ulong BurstCanon(ColumnsBurstHost host, ColumnsTraffic traffic)
        {
            var world = host.World;
            var pack = world.Pack;
            var slots = new int[600];
            var count = 0;
            for (var t = 0; t < pack.TemplateNames.Count; t++)
            {
                for (var i = 0; i < 60; i++)
                {
                    slots[count++] = world.Spawn(t);
                }
            }

            var channels = pack.ChannelNames.Count;
            var state = 0x2545F491u;
            var hash = 0xCBF29CE484222325ul;
            for (var frame = 0; frame < CanonRun.Frames; frame++)
            {
                if (frame == 12)
                {
                    world.Set(slots[7], pack.Lane("ImmuneMask"), 0b101);
                    world.Set(slots[70], pack.Lane("KindMask"), 0b10);
                }

                if (frame == 24)
                {
                    world.Despawn(slots[3]);
                    slots[3] = world.Spawn(pack.Template("phoenix"));
                }

                for (var r = 0; r < 4000; r++)
                {
                    state ^= state << 13;
                    state ^= state >> 17;
                    state ^= state << 5;
                    var target = slots[(int)((state >> 7) % (uint)count)];
                    var channel = (int)((state >> 11) % (uint)channels);
                    var amount = (int)((state >> 15) % 41u) - 12;
                    var hits = 1 + (int)((state >> 23) & 3u);
                    if ((state & 7u) == 0)
                    {
                        traffic.SendFrom(slots[(int)((state >> 9) % (uint)count)], target, channel, amount, hits);
                    }
                    else
                    {
                        traffic.Send(target, channel, amount, hits);
                    }
                }

                host.Schedule(traffic.Schedule(host.Sender));
                host.Complete();
                hash = (hash ^ world.Digest()) * 0x100000001B3ul;
            }

            return hash;
        }

        [Test]
        public void TheBurstHostMatchesTheClassicStepUnderRandomTraffic()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            var lanes = new List<int>();
            for (var l = 0; l < pack.LaneNames.Count; l++)
            {
                if (pack.LaneNames[l][0] != '@')
                {
                    lanes.Add(l);
                }
            }

            using var traffic = new ColumnsTraffic(1200);
            for (var seed = 1; seed <= 6; seed++)
            {
                var dice = new System.Random(seed);
                var writers = 1 + seed % 3;
                var parts = 1 + seed % 5;
                using var host = new ColumnsBurstHost(pack, 2048, writers, parts, seed % 2 == 0 ? FrameKernel.Rows : FrameKernel.Scalar);
                using var classic = new ColumnWorld(pack, 2048, writers, parts);
                var live = new List<int>();
                for (var i = dice.Next(50, 400); i > 0; i--)
                {
                    var template = dice.Next(pack.TemplateNames.Count);
                    var slot = classic.Spawn(template);
                    Assert.AreEqual(slot, host.World.Spawn(template));
                    live.Add(slot);
                }

                for (var frame = 0; frame < 30; frame++)
                {
                    for (var i = dice.Next(0, 1200); i > 0; i--)
                    {
                        var target = dice.Next(4) == 0 ? dice.Next(-3, 2100) : live[dice.Next(live.Count)];
                        var channel = dice.Next(4) == 0 ? dice.Next(-1, 18) : dice.Next(pack.ChannelNames.Count);
                        var amount = dice.Next(6) == 0 ? (long)dice.Next(-1, 2) << 40 : dice.Next(-30, 51);
                        var hits = dice.Next(1, 4);
                        var source = live[dice.Next(live.Count)];
                        var road = dice.Next(10);
                        if (road == 0)
                        {
                            var raw = ((ulong)(uint)dice.Next(0, 1 << 22) << Record.TargetShift) | (uint)dice.Next(0, 1 << 20);
                            classic.Writer(0).SendRecord(raw);
                            traffic.SendRecord(raw);
                        }
                        else if (road < 3)
                        {
                            var writer = dice.Next(writers);
                            classic.Writer(writer).SendFrom(source, target, channel, amount, hits);
                            host.World.Writer(writer).SendFrom(source, target, channel, amount, hits);
                        }
                        else if (road < 5)
                        {
                            classic.Writer(0).SendFrom(source, target, channel, amount, hits);
                            traffic.SendFrom(source, target, channel, amount, hits);
                        }
                        else
                        {
                            classic.Writer(0).Send(target, channel, amount, hits);
                            traffic.Send(target, channel, amount, hits);
                        }
                    }

                    if (dice.Next(3) == 0)
                    {
                        var slot = live[dice.Next(live.Count)];
                        var lane = lanes[dice.Next(lanes.Count)];
                        var value = dice.Next(10) == 0 ? dice.Next(int.MinValue / 2, int.MaxValue / 2) : dice.Next(-10, 90);
                        classic.Set(slot, lane, value);
                        host.World.Set(slot, lane, value);
                    }

                    if (dice.Next(20) == 0 && live.Count > 1)
                    {
                        var gone = live[dice.Next(live.Count)];
                        live.Remove(gone);
                        classic.Despawn(gone);
                        host.World.Despawn(gone);
                    }

                    if (dice.Next(20) == 0)
                    {
                        var template = dice.Next(pack.TemplateNames.Count);
                        var slot = classic.Spawn(template);
                        Assert.AreEqual(slot, host.World.Spawn(template));
                        live.Add(slot);
                    }

                    classic.Step();
                    host.Schedule(traffic.Schedule(host.Sender));
                    host.Complete();
                    Assert.AreEqual(Hex(classic.Digest()), Hex(host.World.Digest()), "seed " + seed + " frame " + frame);
                    Assert.AreEqual(classic.Dropped, host.World.Dropped, "seed " + seed + " frame " + frame);
                }

                AssertBurst(host);
            }
        }

        [TestCase(FrameKernel.Rows)]
        [TestCase(FrameKernel.Scalar)]
        public void HitsSentToADeadUnitDoNotReachTheUnitThatTakesItsSlot(FrameKernel kernel)
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 128, 2, 1, kernel);
            using var traffic = new ColumnsTraffic(256);
            var world = host.World;
            var dummy = pack.Template("dummy");
            var health = pack.Lane("Health");
            var physical = pack.Channel("Physical");
            var old = world.Spawn(dummy);
            var neighbor = world.Spawn(dummy);
            host.Step();
            for (var i = 0; i < 255; i++)
            {
                traffic.Send(old, physical, 1, 1);
            }

            traffic.Send(neighbor, physical, 7, 1);
            traffic.Schedule(host.Sender).Complete();
            world.Writer(1).Send(old, physical, 40);
            world.Despawn(old);
            Assert.AreEqual(old, world.Spawn(dummy));
            host.Sender.Send(old, physical, 5);
            world.Writer(0).Send(old, physical, 6);
            host.Step();
            Assert.AreEqual(89, world.Get(old, health));
            Assert.AreEqual(93, world.Get(neighbor, health));
            Assert.AreEqual(256L, world.Dropped);
            host.Sender.Send(old, physical, 10);
            host.Step();
            Assert.AreEqual(79, world.Get(old, health));
            Assert.AreEqual(256L, world.Dropped);
            AssertBurst(host);
        }

        [Test]
        public void TheCanonLateInputRunOnTheBurstHostIsPinned()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            var shapes = new[] { (FrameKernel.Rows, 1, 1), (FrameKernel.Rows, 3, 7), (FrameKernel.Scalar, 2, 5) };
            foreach (var (kernel, writers, parts) in shapes)
            {
                using var host = new ColumnsBurstHost(pack, CanonRun.Capacity, writers, parts, kernel, history: CanonRun.LateHistory);
                var digest = CanonRun.RunWithLateInput(host.World, host.Step, host.Resimulate);
                Assert.AreEqual(Hex(CanonRun.PinnedLate), Hex(digest), kernel + " writers " + writers + " parts " + parts);
                AssertBurst(host);
            }
        }

        static List<int> Alive(ColumnWorld world)
        {
            var slots = new List<int>();
            for (var slot = 0; slot < world.Capacity; slot++)
            {
                if (world.IsAlive(slot))
                {
                    slots.Add(slot);
                }
            }

            return slots;
        }

        static void SameInputs(ColumnWorld classic, ColumnsBurstHost host, string where)
        {
            for (var f = classic.OldestFrame; f < classic.Frame; f++)
            {
                var expected = classic.Inputs(f);
                var actual = host.Inputs(f);
                Assert.AreEqual(expected.ActionCount, actual.ActionCount, where + " actions of frame " + f);
                Assert.AreEqual(expected.RecordCount, actual.RecordCount, where + " records of frame " + f);
                var left = new ulong[expected.RecordCount];
                var right = new ulong[actual.RecordCount];
                for (var i = 0; i < left.Length; i++)
                {
                    left[i] = expected.Record(i);
                    right[i] = actual.Record(i);
                }

                Array.Sort(left);
                Array.Sort(right);
                CollectionAssert.AreEqual(left, right, where + " record set of frame " + f);
            }
        }

        [Test]
        public void TheBurstHostWithHistoryMatchesTheClassicWorldThroughLateInputsAndRewinds()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var traffic = new ColumnsTraffic(1200);
            for (var seed = 1; seed <= 6; seed++)
            {
                var dice = new System.Random(100 + seed);
                var writers = 1 + seed % 3;
                var parts = 1 + seed % 5;
                var structure = seed % 2 == 1;
                using var host = new ColumnsBurstHost(pack, 2048, writers, parts, seed % 3 == 0 ? FrameKernel.Scalar : FrameKernel.Rows, history: 8);
                using var classic = new ColumnWorld(pack, 2048, writers, parts, history: 8);
                for (var i = dice.Next(50, 400); i > 0; i--)
                {
                    var template = dice.Next(pack.TemplateNames.Count);
                    Assert.AreEqual(classic.Spawn(template), host.World.Spawn(template));
                }

                for (var frame = 0; frame < 40; frame++)
                {
                    var live = Alive(classic);
                    var where = "seed " + seed + " frame " + frame;
                    if (frame > 3 && dice.Next(4) == 0)
                    {
                        var at = Math.Max(classic.OldestFrame, classic.Frame - 1 - dice.Next(6));
                        if (dice.Next(5) == 0)
                        {
                            classic.Rewind(at);
                            host.Rewind(at);
                            Assert.AreEqual(Hex(classic.Digest()), Hex(host.World.Digest()), where + " rewind to " + at);
                            continue;
                        }

                        for (var i = dice.Next(1, 4); i > 0; i--)
                        {
                            var target = live[dice.Next(live.Count)];
                            var road = dice.Next(structure ? 5 : 3);
                            if (road == 0)
                            {
                                var raw = ((ulong)(uint)target << Record.TargetShift) | (uint)dice.Next(0, 1 << 20);
                                classic.Inputs(at).AddRecord(raw);
                                host.Inputs(at).AddRecord(raw);
                            }
                            else if (road == 1)
                            {
                                var send = ColumnAction.Send(target, dice.Next(pack.ChannelNames.Count), dice.Next(-20, 60), dice.Next(1, 3));
                                classic.Inputs(at).AddAction(send);
                                host.Inputs(at).AddAction(send);
                            }
                            else if (road == 2)
                            {
                                var send = ColumnAction.SendFrom(live[dice.Next(live.Count)], target, dice.Next(pack.ChannelNames.Count), dice.Next(-20, 60), 1);
                                classic.Inputs(at).InsertAction(0, send);
                                host.Inputs(at).InsertAction(0, send);
                            }
                            else if (road == 3)
                            {
                                var spawn = ColumnAction.Spawn(dice.Next(pack.TemplateNames.Count));
                                classic.Inputs(at).AddAction(spawn);
                                host.Inputs(at).AddAction(spawn);
                            }
                            else
                            {
                                var gone = ColumnAction.Despawn(target);
                                classic.Inputs(at).AddAction(gone);
                                host.Inputs(at).AddAction(gone);
                            }
                        }

                        classic.Resimulate();
                        host.Resimulate();
                        Assert.AreEqual(Hex(classic.Digest()), Hex(host.World.Digest()), where + " resimulated from " + at);
                        Assert.AreEqual(classic.Dropped, host.World.Dropped, where + " resimulated from " + at);
                        SameInputs(classic, host, where);
                        live = Alive(classic);
                    }

                    if (dice.Next(4) == 0)
                    {
                        var template = dice.Next(pack.TemplateNames.Count);
                        Assert.AreEqual(classic.Spawn(template), host.World.Spawn(template));
                    }

                    if (dice.Next(6) == 0 && live.Count > 1)
                    {
                        var gone = live[dice.Next(live.Count)];
                        classic.Despawn(gone);
                        host.World.Despawn(gone);
                    }

                    live = Alive(classic);
                    for (var i = dice.Next(0, 1200); i > 0; i--)
                    {
                        var target = dice.Next(5) == 0 ? dice.Next(-3, 2100) : live[dice.Next(live.Count)];
                        var channel = dice.Next(5) == 0 ? dice.Next(-1, 18) : dice.Next(pack.ChannelNames.Count);
                        var amount = dice.Next(-30, 51);
                        var source = dice.Next(8) == 0 ? dice.Next(-2, 2100) : live[dice.Next(live.Count)];
                        var road = dice.Next(10);
                        if (road == 0)
                        {
                            var raw = ((ulong)(uint)dice.Next(0, 1 << 22) << Record.TargetShift) | (uint)dice.Next(0, 1 << 20);
                            classic.Writer(0).SendRecord(raw);
                            traffic.SendRecord(raw);
                        }
                        else if (road < 3)
                        {
                            var writer = dice.Next(writers);
                            classic.Writer(writer).SendFrom(source, target, channel, amount, 1);
                            host.World.Writer(writer).SendFrom(source, target, channel, amount, 1);
                        }
                        else if (road < 5)
                        {
                            classic.Writer(0).SendFrom(source, target, channel, amount, 2);
                            traffic.SendFrom(source, target, channel, amount, 2);
                        }
                        else
                        {
                            classic.Writer(0).Send(target, channel, amount, 1);
                            traffic.Send(target, channel, amount, 1);
                        }
                    }

                    classic.Step();
                    host.Schedule(traffic.Schedule(host.Sender));
                    host.Complete();
                    Assert.AreEqual(Hex(classic.Digest()), Hex(host.World.Digest()), where);
                    Assert.AreEqual(classic.Dropped, host.World.Dropped, where);
                }

                SameInputs(classic, host, "seed " + seed);
                AssertBurst(host);
            }
        }

        [Test]
        public void WarmBurstFramesWithHistoryAndAWarmResimulateAllocateNothing()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 4096, 2, 0, history: 16);
            using var traffic = new ColumnsTraffic(4096);
            var fire = pack.Channel("Fire");
            var slots = new int[3000];
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i] = host.World.Spawn(i % pack.TemplateNames.Count);
            }

            void Frames(int count)
            {
                for (var f = 0; f < count; f++)
                {
                    for (var i = 0; i < slots.Length; i++)
                    {
                        traffic.Send(slots[i], fire, 1, 1);
                    }

                    host.World.Writer(f & 1).Send(slots[f % slots.Length], fire, 2);
                    host.Schedule(traffic.Schedule(host.Sender));
                    host.Complete();
                    if ((f & 7) == 7)
                    {
                        host.Inputs(host.World.Frame - 5).AddRecord(((ulong)(uint)slots[f] << Record.TargetShift) | (uint)fire);
                        host.Resimulate();
                    }
                }
            }

            Frames(64);
            var windows = new long[4];
            var start = GC.GetAllocatedBytesForCurrentThread();
            windows[0] = GC.GetAllocatedBytesForCurrentThread() - start;
            for (var w = 1; w < windows.Length; w++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                Frames(32);
                windows[w] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Debug.Log("SVCOLUMNS entities warm allocation per 32 burst frames with history and 4 resimulates, after an empty window of " + windows[0] + " B: " + string.Join(", ", Array.ConvertAll(windows, w => w.ToString()), 1, windows.Length - 1) + " B");
            Assert.AreEqual(0L, windows[windows.Length - 1] - windows[0]);
            AssertBurst(host);
        }

        [Test]
        public void WarmBurstFramesAllocateNothing()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 4096, 2, 0);
            using var traffic = new ColumnsTraffic(4096);
            var fire = pack.Channel("Fire");
            var slots = new int[3000];
            for (var i = 0; i < slots.Length; i++)
            {
                slots[i] = host.World.Spawn(i % pack.TemplateNames.Count);
            }

            void Frames(int count)
            {
                for (var f = 0; f < count; f++)
                {
                    for (var i = 0; i < slots.Length; i++)
                    {
                        traffic.Send(slots[i], fire, 1, 1);
                    }

                    host.World.Writer(f & 1).Send(slots[f % slots.Length], fire, 2);
                    host.Schedule(traffic.Schedule(host.Sender));
                    host.Complete();
                }
            }

            Frames(64);
            var windows = new long[4];
            var start = GC.GetAllocatedBytesForCurrentThread();
            windows[0] = GC.GetAllocatedBytesForCurrentThread() - start;
            for (var w = 1; w < windows.Length; w++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                Frames(32);
                windows[w] = GC.GetAllocatedBytesForCurrentThread() - before;
            }

            Debug.Log("SVCOLUMNS entities warm allocation per 32 burst frames, after an empty window of " + windows[0] + " B: " + string.Join(", ", Array.ConvertAll(windows, w => w.ToString()), 1, windows.Length - 1) + " B");
            Assert.AreEqual(0L, windows[windows.Length - 1] - windows[0]);
        }

        [Test]
        public void TheHostRefusesWorkAfterDispose()
        {
            var pack = PackJson.Read(Arena()).Compile();
            var host = new ColumnsBurstHost(pack, 256, 1, 1, FrameKernel.Rows, true);
            host.Schedule();
            Assert.IsTrue(host.Running);
            host.Dispose();
            host.Dispose();
            Assert.Throws<ObjectDisposedException>(() => host.Schedule());
            Assert.Throws<ObjectDisposedException>(() => new ColumnWorld(pack, 64).Dispose());
        }

        sealed class Mirror : IDisposable
        {
            public readonly CompiledPack Pack;
            public readonly ColumnWorld World;

            public Mirror(string json, int capacity, int parts, int history = 0)
            {
                Pack = PackJson.Read(json).Compile();
                World = new ColumnWorld(Pack, capacity, 1, parts, history: history);
            }

            public void Dispose()
            {
                World.Dispose();
                Pack.Dispose();
            }
        }

        static Entity HostEntity(EntityManager manager)
        {
            using var query = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
            return query.GetSingletonEntity();
        }

        [Test]
        public void Hits_on_a_destroyed_entity_do_not_reach_the_entity_that_takes_its_slot()
        {
            using var blob = ColumnsPacks.Create(Arena());
            using var world = new World("sv slot reuse");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var old = manager.CreateEntity(typeof(ColumnsTemplate));
            system.Update(world.Unmanaged);

            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var pack = host.World.Pack;
            var slot = manager.GetComponentData<ColumnsSlot>(old).Value;
            host.Sender.Send(slot, pack.Channel("Physical"), 40);
            manager.DestroyEntity(old);
            var young = manager.CreateEntity(typeof(ColumnsTemplate));
            system.Update(world.Unmanaged);
            host.Complete();

            Assert.AreEqual(slot, manager.GetComponentData<ColumnsSlot>(young).Value);
            Assert.AreEqual(100, host.World.Get(slot, pack.Lane("Health")));
            Assert.AreEqual(1L, host.World.Dropped);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void A_failed_spawn_batch_keeps_previous_slots_owned(bool invalidLane)
        {
            using var blob = ColumnsPacks.Create(Arena());
            using var world = new World("sv spawn batch");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var valid = new Entity[invalidLane ? 1 : 64];
            for (var i = 0; i < valid.Length; i++)
            {
                valid[i] = manager.CreateEntity(typeof(ColumnsTemplate));
            }

            var pending = manager.CreateEntity(typeof(ColumnsTemplate));
            var all = new List<Entity>(valid) { pending };
            all.Sort();
            var failed = invalidLane ? pending : all[all.Count - 1];
            if (invalidLane)
            {
                manager.AddBuffer<ColumnsLaneValue>(pending).Add(new ColumnsLaneValue { Lane = -1, Value = 10 });
            }

            var reason = invalidLane ? "lane override ID -1 is out of range" : "no slot available for template ID 0";
            LogAssert.Expect(LogType.Error, $"sv columns: {failed} could not spawn: {reason}");
            system.Update(world.Unmanaged);
            var owned = all.FindAll(entity => entity != failed);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            Assert.AreEqual(1, host.World.Frame);
            Assert.AreEqual(owned.Count, host.World.Count);
            foreach (var entity in owned)
            {
                Assert.IsTrue(manager.HasComponent<ColumnsSlotCleanup>(entity));
                Assert.IsTrue(host.World.IsAlive(manager.GetComponentData<ColumnsSlot>(entity).Value));
            }

            Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(failed));
            system.Update(world.Unmanaged);
            host.Complete();
            LogAssert.NoUnexpectedReceived();
            Assert.AreEqual(2, host.World.Frame);
            if (invalidLane)
            {
                manager.GetBuffer<ColumnsLaneValue>(pending).Clear();
            }
            else
            {
                manager.DestroyEntity(owned[0]);
            }

            system.Update(world.Unmanaged);
            host.Complete();
            Assert.IsTrue(manager.HasComponent<ColumnsSlotCleanup>(failed));
            Assert.AreEqual(3, host.World.Frame);
        }

        [BurstCompile]
        struct SetLaneJob : IJob
        {
            public ColumnsLaneSets.ParallelWriter Sets;
            public int Slot;
            public int Lane;

            public void Execute() => Sets.Set(Slot, Lane, 10);
        }

        [Test]
        public void A_lane_edit_dependency_is_consumed_by_the_frame_it_precedes()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 64, history: 2);
            var slot = host.World.Spawn(pack.Template("dummy"));
            var lane = pack.Lane("Shield");
            var producer = new SetLaneJob { Sets = host.Sets, Slot = slot, Lane = lane }.Schedule();
            host.Schedule(producer);
            host.Complete();

            Assert.AreEqual(10, host.World.Get(slot, lane));
            Assert.AreEqual(0, host.PendingSets);
            Assert.AreEqual(10, host.Inputs(0).Action(1).Value);
        }

        [Test]
        public void Refusals_after_bucketing_belong_to_the_next_frame()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 64, history: 3);
            host.Schedule().Complete();
            host.Sender.Send(-1, pack.Channel("Fire"), 1);
            host.Complete();

            Assert.AreEqual(0L, host.World.Dropped);
            host.Step();
            Assert.AreEqual(1L, host.World.Dropped);
            host.Rewind(1);
            Assert.AreEqual(0L, host.World.Dropped);
        }

        [Test]
        public void Burst_resimulation_refuses_to_discard_a_pending_refused_send()
        {
            using var pack = PackJson.Read(Arena()).Compile();
            using var host = new ColumnsBurstHost(pack, 64, history: 3);
            var slot = host.World.Spawn(pack.Template("dummy"));
            var lane = pack.Lane("Health");
            host.Step();
            host.Inputs(0).AddAction(ColumnAction.Set(slot, lane, 85));
            host.Sender.Send(-1, pack.Channel("Fire"), 1);

            Assert.Throws<InvalidOperationException>(() => host.Resimulate());
            host.Step();
            host.Resimulate();
            Assert.AreEqual(1L, host.World.Dropped);
            Assert.AreEqual(85, host.World.Get(slot, lane));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Numeric_edits_while_waiting_for_capacity_are_used_on_spawn(bool editTemplate)
        {
            const string json = @"{""lanes"":[{""name"":""Health""},{""name"":""Shield""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""},{""name"":""npc""}]}";
            using var blob = ColumnsPacks.Create(json);
            using var world = new World("sv capacity edits");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 128 });
            var fillers = new Entity[2, 64];
            for (var template = 0; template < 2; template++)
            {
                for (var i = 0; i < 64; i++)
                {
                    fillers[template, i] = manager.CreateEntity(typeof(ColumnsTemplate));
                    manager.SetComponentData(fillers[template, i], new ColumnsTemplate { Value = template });
                }
            }

            system.Update(world.Unmanaged);
            var pending = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.AddBuffer<ColumnsLaneValue>(pending).Add(new ColumnsLaneValue { Lane = 0, Value = 55 });
            LogAssert.Expect(LogType.Error, $"sv columns: {pending} could not spawn: no slot available for template ID 0");
            system.Update(world.Unmanaged);
            Assert.IsFalse(manager.HasComponent<ColumnsSlot>(pending));

            var templateId = editTemplate ? 1 : 0;
            if (editTemplate)
            {
                manager.SetComponentData(pending, new ColumnsTemplate { Value = templateId });
            }

            var values = manager.GetBuffer<ColumnsLaneValue>(pending);
            values[0] = new ColumnsLaneValue { Lane = 1, Value = 55 };
            LogAssert.Expect(LogType.Error, $"sv columns: {pending} could not spawn: no slot available for template ID {templateId}");
            system.Update(world.Unmanaged);
            Assert.IsFalse(manager.HasComponent<ColumnsSlot>(pending));
            manager.DestroyEntity(fillers[templateId, 0]);
            system.Update(world.Unmanaged);

            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var slot = manager.GetComponentData<ColumnsSlot>(pending).Value;
            Assert.AreEqual(templateId, host.World.TemplateOf(slot));
            Assert.AreEqual(0, host.World.Get(slot, 0));
            Assert.AreEqual(55, host.World.Get(slot, 1));
            Assert.IsFalse(manager.HasBuffer<ColumnsNameChar>(pending));
        }

        [Test]
        public void Pooled_numeric_respawns_never_allocate_name_storage()
        {
            const string json = @"{""lanes"":[{""name"":""Health""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""}]}";
            using var blob = ColumnsPacks.Create(json);
            using var world = new World("sv pool");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var pooled = manager.CreateEntity();
            manager.AddBuffer<ColumnsLaneValue>(pooled).Add(new ColumnsLaneValue { Lane = 0, Value = 37 });

            for (var i = 0; i < 32; i++)
            {
                manager.AddComponent<ColumnsTemplate>(pooled);
                system.Update(world.Unmanaged);
                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                var slot = manager.GetComponentData<ColumnsSlot>(pooled).Value;
                Assert.AreEqual(37, host.World.Get(slot, 0));
                Assert.IsFalse(manager.HasBuffer<ColumnsNameChar>(pooled));
                manager.RemoveComponent<ColumnsTemplate>(pooled);
                system.Update(world.Unmanaged);
                Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(pooled));
            }
        }

        [Test]
        public void Named_replacement_reuses_storage_and_removal_releases_it()
        {
            const string json = @"{""lanes"":[{""name"":""Health""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""}]}";
            using var blob = ColumnsPacks.Create(json);
            using var world = new World("sv named storage");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var entity = manager.CreateEntity();
            var overrides = new[] { new ColumnsNamedLane { Name = new string('S', 520), Value = 55 } };
            ColumnsBindings.SetNamed(manager, entity, "hero", overrides);
            var capacity = manager.GetBuffer<ColumnsNameChar>(entity, true).Capacity;
            for (var i = 0; i < 32; i++)
            {
                ColumnsBindings.SetNamed(manager, entity, "hero", overrides);
                var names = manager.GetBuffer<ColumnsNameChar>(entity, true);
                Assert.AreEqual(524, names.Length);
                Assert.AreEqual(capacity, names.Capacity);
            }

            ColumnsBindings.SetNamed(manager, entity, "hero", ReadOnlySpan<ColumnsNamedLane>.Empty);
            Assert.AreEqual(4, manager.GetBuffer<ColumnsNameChar>(entity, true).Length);
            Assert.Less(manager.GetBuffer<ColumnsNameChar>(entity, true).Capacity, capacity);
            Assert.AreEqual(0, manager.GetBuffer<ColumnsLaneValue>(entity, true).Length);
            system.Update(world.Unmanaged);
            Assert.IsTrue(manager.HasComponent<ColumnsSlot>(entity));
            manager.RemoveComponent<ColumnsTemplate>(entity);
            system.Update(world.Unmanaged);
            Assert.IsFalse(manager.HasBuffer<ColumnsNameChar>(entity));
            Assert.IsFalse(manager.HasBuffer<ColumnsLaneValue>(entity));
        }

        [Test]
        public void A_pooled_named_entity_keeps_numeric_overrides_staged_for_its_next_spawn()
        {
            const string json = @"{""lanes"":[{""name"":""Health""},{""name"":""Shield""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""}]}";
            using var blob = ColumnsPacks.Create(json);
            using var world = new World("sv named to numeric");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var entity = manager.CreateEntity();
            ColumnsBindings.SetNamed(manager, entity, "hero", new[] { new ColumnsNamedLane { Name = "Shield", Value = 55 } });
            system.Update(world.Unmanaged);
            manager.RemoveComponent<ColumnsTemplate>(entity);
            manager.GetBuffer<ColumnsLaneValue>(entity).Add(new ColumnsLaneValue { Lane = 0, Value = 37 });
            system.Update(world.Unmanaged);

            Assert.IsFalse(manager.HasBuffer<ColumnsNameChar>(entity));
            var lanes = manager.GetBuffer<ColumnsLaneValue>(entity, true);
            Assert.AreEqual(1, lanes.Length);
            Assert.AreEqual(0, lanes[0].Lane);
            Assert.AreEqual(37, lanes[0].Value);

            manager.AddComponent<ColumnsTemplate>(entity);
            system.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var slot = manager.GetComponentData<ColumnsSlot>(entity).Value;
            Assert.AreEqual(37, host.World.Get(slot, 0));
            Assert.AreEqual(0, host.World.Get(slot, 1));
        }

        [Test]
        public void An_unchanged_pending_wave_does_zero_binding_comparisons()
        {
            const string json = @"{""lanes"":[{""name"":""Health""},{""name"":""Shield""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""}]}";
            using var original = ColumnsPacks.Create(json);
            using var missing = ColumnsPacks.Create(json.Replace(@",{""name"":""Shield""}", ""));
            using var world = new World("sv pending wave");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var lifecycle = world.GetExistingSystem<ColumnsStepper>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = original, Capacity = 256 });
            var units = new Entity[128];
            var overrides = new[] { new ColumnsNamedLane { Name = "Shield", Value = 55 } };
            for (var i = 0; i < units.Length; i++)
            {
                units[i] = manager.CreateEntity();
                ColumnsBindings.SetNamed(manager, units[i], "hero", overrides);
            }

            Array.Sort(units);
            system.Update(world.Unmanaged);
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = missing, Capacity = 256 });
            foreach (var unit in units)
            {
                LogAssert.Expect(LogType.Error, $"sv columns: {unit} could not spawn: lane override 'Shield' is absent from the pack");
            }

            system.Update(world.Unmanaged);
            var comparisons = world.Unmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle).FailureBindingComparisons;
            for (var frame = 0; frame < 8; frame++)
            {
                system.Update(world.Unmanaged);
            }

            Assert.AreEqual(comparisons, world.Unmanaged.GetUnsafeSystemRef<ColumnsStepper>(lifecycle).FailureBindingComparisons);
            Assert.IsFalse(manager.HasComponent<ColumnsSlot>(units[0]));
            overrides[0].Name = "Health";
            ColumnsBindings.SetNamed(manager, units[0], "hero", overrides);
            system.Update(world.Unmanaged);
            Assert.IsTrue(manager.HasComponent<ColumnsSlot>(units[0]));
            Assert.IsFalse(manager.HasComponent<ColumnsSlot>(units[1]));

            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = original, Capacity = 256 });
            system.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            Assert.AreEqual(55, host.World.Get(manager.GetComponentData<ColumnsSlot>(units[0]).Value, host.World.Pack.Lane("Health")));
            Assert.AreEqual(55, host.World.Get(manager.GetComponentData<ColumnsSlot>(units[1]).Value, host.World.Pack.Lane("Shield")));
            Assert.AreEqual(units.Length, host.World.Count);
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Numeric_ids_use_the_pack_active_at_spawn(bool spawnedBeforeSwap)
        {
            const string before = @"{""lanes"":[{""name"":""Health"",""default"":100},{""name"":""Shield"",""default"":10}],""channels"":[""Hit""],""templates"":[{""name"":""hero""},{""name"":""npc""}]}";
            const string after = @"{""lanes"":[{""name"":""Shield"",""default"":20},{""name"":""Health"",""default"":200}],""channels"":[""Hit""],""templates"":[{""name"":""npc""},{""name"":""hero""}]}";
            using var oldPack = ColumnsPacks.Create(before);
            using var newPack = ColumnsPacks.Create(after);
            using var world = new World("sv numeric pack swap");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = oldPack, Capacity = 64 });
            var unit = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.AddBuffer<ColumnsLaneValue>(unit).Add(new ColumnsLaneValue { Lane = 1, Value = 55 });
            if (!spawnedBeforeSwap)
            {
                manager.AddComponent<Disabled>(unit);
            }

            system.Update(world.Unmanaged);
            Assert.AreEqual(spawnedBeforeSwap, manager.HasComponent<ColumnsSlot>(unit));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = newPack, Capacity = 64 });
            manager.RemoveComponent<Disabled>(unit);
            system.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var slot = manager.GetComponentData<ColumnsSlot>(unit).Value;
            Assert.AreEqual(host.World.Pack.Template("npc"), host.World.TemplateOf(slot));
            Assert.AreEqual(55, host.World.Get(slot, host.World.Pack.Lane("Health")));
            Assert.AreEqual(20, host.World.Get(slot, host.World.Pack.Lane("Shield")));
            Assert.IsFalse(manager.HasBuffer<ColumnsNameChar>(unit));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ReplacingThePackRemapsSurvivingTemplatesAndOverridesByName(bool observeGap)
        {
            const string oldJson = @"{
                ""lanes"": [{""name"":""Health"",""default"":100},{""name"":""Shield"",""default"":10}],
                ""channels"": [""Hit""],
                ""templates"": [{""name"":""hero""},{""name"":""npc""}]
            }";
            const string nextJson = @"{
                ""lanes"": [{""name"":""Shield"",""default"":20},{""name"":""Health"",""default"":200}],
                ""channels"": [""Hit""],
                ""templates"": [{""name"":""npc""},{""name"":""hero""}]
            }";
            using var oldBlob = ColumnsPacks.Create(oldJson);
            using var nextBlob = ColumnsPacks.Create(nextJson);
            using var world = new World("sv remap");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = oldBlob, Capacity = 128 });
            var hero = manager.CreateEntity();
            ColumnsBindings.SetNamed(manager, hero, "hero", new[] { new ColumnsNamedLane { Name = "Shield", Value = 55 } });
            system.Update(world.Unmanaged);
            Assert.IsTrue(manager.HasComponent<ColumnsSlotCleanup>(hero));

            manager.AddComponent<Disabled>(hero);
            if (observeGap)
            {
                manager.RemoveComponent<ColumnsWorldConfig>(config);
                system.Update(world.Unmanaged);
                Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(hero));
                manager.AddComponent<ColumnsWorldConfig>(config);
            }

            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = nextBlob, Capacity = 128 });
            var npc = manager.CreateEntity(typeof(ColumnsTemplate));
            system.Update(world.Unmanaged);
            Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(hero));
            manager.RemoveComponent<Disabled>(hero);
            system.Update(world.Unmanaged);

            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var pack = host.World.Pack;
            var heroSlot = manager.GetComponentData<ColumnsSlot>(hero).Value;
            var npcSlot = manager.GetComponentData<ColumnsSlot>(npc).Value;
            Assert.AreEqual(pack.Template("hero"), host.World.TemplateOf(heroSlot));
            Assert.AreEqual(pack.Template("npc"), host.World.TemplateOf(npcSlot));
            var names = manager.GetBuffer<ColumnsNameChar>(hero, true);
            Assert.AreEqual("hero", manager.GetComponentData<ColumnsTemplate>(hero).Name.Read(names).ToString());
            Assert.AreEqual("Shield", manager.GetBuffer<ColumnsLaneValue>(hero, true)[0].Name.Read(names).ToString());
            Assert.AreEqual(55, host.World.Get(heroSlot, pack.Lane("Shield")));
            Assert.AreEqual(200, host.World.Get(heroSlot, pack.Lane("Health")));
        }

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void Pending_bindings_follow_two_pack_swaps_even_when_names_are_temporarily_missing(bool missingTemplate, bool missingLane)
        {
            const string original = @"{""lanes"":[{""name"":""Health""},{""name"":""Shield""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""},{""name"":""npc""}]}";
            const string reordered = @"{""lanes"":[{""name"":""Shield""},{""name"":""Health""}],""channels"":[""Hit""],""templates"":[{""name"":""npc""},{""name"":""hero""}]}";
            var middle = reordered;
            if (missingTemplate)
            {
                middle = middle.Replace(@",{""name"":""hero""}", "");
            }

            if (missingLane)
            {
                middle = middle.Replace(@"{""name"":""Shield""},", "");
            }

            using var first = ColumnsPacks.Create(original);
            using var second = ColumnsPacks.Create(middle);
            using var third = ColumnsPacks.Create(original.Replace("Hit", "Strike"));
            using var world = new World("sv pending binding");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            var unit = manager.CreateEntity();
            ColumnsBindings.SetNamed(manager, unit, "hero", new[] { new ColumnsNamedLane { Name = "Shield", Value = 55 } });
            SetPack(first);
            Assert.IsTrue(manager.HasComponent<ColumnsSlot>(unit));
            manager.AddComponent<Disabled>(unit);
            SetPack(second);
            Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(unit));

            if (missingTemplate || missingLane)
            {
                manager.RemoveComponent<Disabled>(unit);
                var reason = missingTemplate ? "template 'hero' is absent from the pack" : "lane override 'Shield' is absent from the pack";
                LogAssert.Expect(LogType.Error, $"sv columns: {unit} could not spawn: {reason}");
                system.Update(world.Unmanaged);
                Assert.IsFalse(manager.HasComponent<ColumnsSlot>(unit));
                manager.AddComponent<Disabled>(unit);
            }

            SetPack(third);
            manager.RemoveComponent<Disabled>(unit);
            system.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            var slot = manager.GetComponentData<ColumnsSlot>(unit).Value;
            Assert.AreEqual(host.World.Pack.Template("hero"), host.World.TemplateOf(slot));
            Assert.AreEqual(55, host.World.Get(slot, host.World.Pack.Lane("Shield")));

            void SetPack(BlobAssetReference<ColumnsPackBlob> blob)
            {
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
                system.Update(world.Unmanaged);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Live_baked_ids_from_the_incoming_pack_are_not_remapped_as_outgoing_ids(bool missingLane)
        {
            const string before = @"{""lanes"":[{""name"":""Health""},{""name"":""Shield""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""},{""name"":""npc""}]}";
            const string after = @"{""lanes"":[{""name"":""Shield""},{""name"":""Health""}],""channels"":[""Hit""],""templates"":[{""name"":""npc""},{""name"":""hero""}]}";
            using var previousPack = ColumnsPacks.Create(before);
            using var restoredPack = ColumnsPacks.Create(after);
            var storage = new BlobAssetStore(128);
            var root = new GameObject("columns");
            var authoredUnit = new GameObject("hero");
            var text = new TextAsset(missingLane ? after.Replace(@"{""name"":""Shield""},", "") : after);
            var baked = new World("incoming bake");
            try
            {
                var authoring = root.AddComponent<ColumnsWorldAuthoring>();
                authoring.Pack = text;
                var authored = authoredUnit.AddComponent<ColumnsEntityAuthoring>();
                authored.World = authoring;
                authored.Template = "hero";
                authored.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Shield", Value = 99 } };
                Bake(baked, storage, root, authoredUnit);
                var bakedManager = baked.EntityManager;
                using var bakedConfigs = bakedManager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWorldConfig>());
                using var bakedTemplates = bakedManager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTemplate>());
                var incoming = bakedTemplates.GetSingletonEntity();

                using var world = new World("sv live bake");
                var manager = world.EntityManager;
                var system = world.CreateSystem<ColumnsStepSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                var settings = new ColumnsWorldConfig { Pack = previousPack, Capacity = 128 };
                manager.SetComponentData(config, settings);
                var rebaked = Create(37);
                var outgoing = Create(42);
                system.Update(world.Unmanaged);

                manager.SetComponentData(rebaked, bakedManager.GetComponentData<ColumnsTemplate>(incoming));
                manager.GetBuffer<ColumnsNameChar>(rebaked).CopyFrom(bakedManager.GetBuffer<ColumnsNameChar>(incoming, true));
                var rebakedValues = manager.GetBuffer<ColumnsLaneValue>(rebaked);
                rebakedValues[0] = bakedManager.GetBuffer<ColumnsLaneValue>(incoming)[0];
                settings.Pack = bakedConfigs.GetSingleton<ColumnsWorldConfig>().Pack;
                manager.SetComponentData(config, settings);
                if (missingLane)
                {
                    var first = rebaked.CompareTo(outgoing) < 0 ? rebaked : outgoing;
                    var second = first == rebaked ? outgoing : rebaked;
                    LogAssert.Expect(LogType.Error, $"sv columns: {first} could not spawn: lane override 'Shield' is absent from the pack");
                    LogAssert.Expect(LogType.Error, $"sv columns: {second} could not spawn: lane override 'Shield' is absent from the pack");
                }

                system.Update(world.Unmanaged);
                if (missingLane)
                {
                    Assert.IsFalse(manager.HasComponent<ColumnsSlot>(rebaked));
                    Assert.IsFalse(manager.HasComponent<ColumnsSlot>(outgoing));
                    settings.Pack = restoredPack;
                    manager.SetComponentData(config, settings);
                    system.Update(world.Unmanaged);
                }

                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                AssertBinding(rebaked, 99);
                AssertBinding(outgoing, 42);

                Entity Create(int shield)
                {
                    var entity = manager.CreateEntity();
                    ColumnsBindings.SetNamed(manager, entity, "hero", new[] { new ColumnsNamedLane { Name = "Shield", Value = shield } });
                    return entity;
                }

                void AssertBinding(Entity entity, int shield)
                {
                    var slot = manager.GetComponentData<ColumnsSlot>(entity).Value;
                    Assert.AreEqual(host.World.Pack.Template("hero"), host.World.TemplateOf(slot));
                    Assert.AreEqual(shield, host.World.Get(slot, host.World.Pack.Lane("Shield")));
                }
            }
            finally
            {
                baked.Dispose();
                storage.Dispose();
                UnityEngine.Object.DestroyImmediate(authoredUnit);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(text);
            }
        }

        [Test]
        public void A_pending_copy_keeps_its_baked_lane_name_after_the_original_is_rebaked()
        {
            var lane = new string('S', 520);
            var original = @"{""lanes"":[{""name"":""Health""}],""channels"":[""Hit""],""templates"":[{""name"":""hero""}]}";
            var replacement = original.Replace(@"[{""name"":""Health""}]", @"[{""name"":""Health""},{""name"":""" + lane + @"""}]");
            using var oldPack = ColumnsPacks.Create(original);
            using var newPack = ColumnsPacks.Create(replacement);
            using var world = new World("sv pending copy");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = oldPack, Capacity = 64 });
            var root = new GameObject("columns");
            var unit = new GameObject("hero");
            var text = new TextAsset(original);
            try
            {
                var worldAuthoring = root.AddComponent<ColumnsWorldAuthoring>();
                worldAuthoring.Pack = text;
                var authored = unit.AddComponent<ColumnsEntityAuthoring>();
                authored.World = worldAuthoring;
                authored.Template = "hero";
                authored.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = lane, Value = 69 } };

                Entity pending;
                using (var originalStore = new BlobAssetStore(128))
                using (var baked = new World("original bake"))
                {
                    Bake(baked, originalStore, root, unit);
                    using var bindings = baked.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTemplate>());
                    using var source = bindings.ToEntityArray(Allocator.Temp);
                    using var copied = new NativeArray<Entity>(1, Allocator.Temp);
                    manager.CopyEntitiesFrom(baked.EntityManager, source, copied);
                    pending = copied[0];
                    LogAssert.Expect(LogType.Error, $"sv columns: {pending} could not spawn: lane override '{lane}' is absent from the pack");
                    system.Update(world.Unmanaged);
                    Assert.IsFalse(manager.HasComponent<ColumnsSlot>(pending));

                    authored.Lanes[0].Lane = "Health";
                    using var updatedStore = new BlobAssetStore(128);
                    using var updated = new World("replacement bake");
                    Bake(updated, updatedStore, root, unit);
                    using var updatedBindings = updated.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTemplate>());
                    var rebaked = updatedBindings.GetSingletonEntity();
                    Assert.AreEqual(0, updated.EntityManager.GetBuffer<ColumnsLaneValue>(rebaked)[0].Lane);
                }

                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = newPack, Capacity = 64 });
                system.Update(world.Unmanaged);
                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                var slot = manager.GetComponentData<ColumnsSlot>(pending).Value;
                Assert.AreEqual(69, host.World.Get(slot, host.World.Pack.Lane(lane)));
                Assert.AreEqual(0, host.World.Get(slot, host.World.Pack.Lane("Health")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unit);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(text);
            }
        }

        [Test]
        public void An_instance_of_an_older_baked_prefab_spawns_against_the_active_pack()
        {
            const string original = @"{
                ""lanes"":[{""name"":""Health"",""default"":100},{""name"":""Shield""}],
                ""channels"":[""Hit""],""templates"":[{""name"":""hero""},{""name"":""npc""}]}";
            const string replacement = @"{
                ""lanes"":[{""name"":""Shield""},{""name"":""Health"",""default"":200}],
                ""channels"":[""Hit""],""templates"":[{""name"":""npc""},{""name"":""hero""}]}";
            using var newPack = ColumnsPacks.Create(replacement);
            using var store = new BlobAssetStore(128);
            using var world = new World("sv prefab swap");
            var manager = world.EntityManager;
            var root = new GameObject("columns");
            var unit = new GameObject("hero");
            var text = new TextAsset(original);
            try
            {
                var authoring = root.AddComponent<ColumnsWorldAuthoring>();
                authoring.Pack = text;
                var authored = unit.AddComponent<ColumnsEntityAuthoring>();
                authored.World = authoring;
                authored.Template = "hero";
                authored.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Shield", Value = 55 } };
                Bake(world, store, root, unit);

                using var configs = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWorldConfig>());
                using var bindings = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTemplate>());
                var config = configs.GetSingletonEntity();
                var prefab = bindings.GetSingletonEntity();
                manager.AddComponent<Prefab>(prefab);
                var system = world.CreateSystem<ColumnsStepSystem>();
                system.Update(world.Unmanaged);
                Assert.IsFalse(manager.HasComponent<ColumnsSlot>(prefab));

                var settings = manager.GetComponentData<ColumnsWorldConfig>(config);
                settings.Pack = newPack;
                manager.SetComponentData(config, settings);
                system.Update(world.Unmanaged);
                var instance = manager.Instantiate(prefab);
                system.Update(world.Unmanaged);

                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                var slot = manager.GetComponentData<ColumnsSlot>(instance).Value;
                Assert.AreEqual(host.World.Pack.Template("hero"), host.World.TemplateOf(slot));
                Assert.AreEqual(200, host.World.Get(slot, host.World.Pack.Lane("Health")));
                Assert.AreEqual(55, host.World.Get(slot, host.World.Pack.Lane("Shield")));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(unit);
                UnityEngine.Object.DestroyImmediate(root);
                UnityEngine.Object.DestroyImmediate(text);
            }
        }

        [TestCase(-1)]
        [TestCase(int.MaxValue)]
        public void AnInvalidTemplateLeavesOnlyThatEntityPending(int invalidTemplate)
        {
            using var blob = ColumnsPacks.Create(Arena());
            using var world = new World("sv invalid template");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 64 });
            var first = manager.CreateEntity(typeof(ColumnsTemplate));
            var second = manager.CreateEntity(typeof(ColumnsTemplate));
            var invalid = first.CompareTo(second) < 0 ? first : second;
            var valid = invalid == first ? second : first;
            manager.SetComponentData(invalid, new ColumnsTemplate { Value = invalidTemplate });

            LogAssert.Expect(LogType.Error, $"sv columns: {invalid} could not spawn: template ID {invalidTemplate} is out of range");
            system.Update(world.Unmanaged);
            Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(invalid));
            Assert.IsTrue(manager.HasComponent<ColumnsSlotCleanup>(valid));
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            Assert.AreEqual(1, host.World.Frame);
            var validSlot = manager.GetComponentData<ColumnsSlot>(valid).Value;
            Assert.IsTrue(host.World.IsAlive(validSlot));

            manager.AddBuffer<ColumnsLaneValue>(invalid).Add(new ColumnsLaneValue { Lane = 0, Value = 20 });
            LogAssert.Expect(LogType.Error, $"sv columns: {invalid} could not spawn: template ID {invalidTemplate} is out of range");
            system.Update(world.Unmanaged);
            host.Complete();
            Assert.AreEqual(2, host.World.Frame);

            manager.SetComponentData(invalid, new ColumnsTemplate());
            system.Update(world.Unmanaged);
            host.Complete();
            Assert.AreEqual(3, host.World.Frame);
            Assert.AreEqual(2, host.World.Count);
            Assert.AreEqual(validSlot, manager.GetComponentData<ColumnsSlot>(valid).Value);
            Assert.IsTrue(manager.HasComponent<ColumnsSlotCleanup>(invalid));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Replacing_the_config_rebinds_slots_to_the_new_pack(bool observeEmptyUpdate)
        {
            const string oldJson = "{\"lanes\":[{\"name\":\"Health\",\"default\":100}],\"channels\":[\"Hit\"],\"templates\":[{\"name\":\"unit\"}]}";
            using var oldPack = ColumnsPacks.Create(oldJson);
            using var newPack = ColumnsPacks.Create(oldJson.Replace("100", "200"));
            using var world = new World("sv config replacement");
            var manager = world.EntityManager;
            var system = world.CreateSystem<ColumnsStepSystem>();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = oldPack, Capacity = 64 });
            var survivor = manager.CreateEntity(typeof(ColumnsTemplate));
            var gone = manager.CreateEntity(typeof(ColumnsTemplate));
            system.Update(world.Unmanaged);
            var oldHost = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            oldHost.Complete();
            Assert.AreEqual(2, oldHost.World.Count);

            manager.DestroyEntity(gone);
            manager.DestroyEntity(config);
            if (observeEmptyUpdate)
            {
                system.Update(world.Unmanaged);
                using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsHostHandle>());
                Assert.IsTrue(hosts.IsEmpty);
                Assert.IsFalse(manager.HasComponent<ColumnsSlot>(survivor));
            }

            config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = newPack, Capacity = 128 });
            var newcomer = manager.CreateEntity(typeof(ColumnsTemplate));
            system.Update(world.Unmanaged);
            var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
            host.Complete();
            Assert.AreNotSame(oldHost, host);
            Assert.AreEqual(128, host.World.Capacity);
            Assert.AreEqual(2, host.World.Count);
            Assert.IsFalse(manager.Exists(gone));
            foreach (var entity in new[] { survivor, newcomer })
            {
                var slot = manager.GetComponentData<ColumnsSlot>(entity).Value;
                Assert.AreEqual(200, host.World.Get(slot, host.World.Pack.Lane("Health")));
            }
        }

        [Test]
        public void TheStepSystemSpawnsStepsAndDespawnsEntitiesLikeTheClassicWorld()
        {
            var json = Arena();
            var blob = ColumnsPacks.Create(json);
            using var mirror = new Mirror(json, 1024, 3);
            var world = new World("sv columns test");
            try
            {
                var manager = world.EntityManager;
                var system = world.CreateSystem<ColumnsStepSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 1024, Writers = 1, ResolveParts = 3, Kernel = FrameKernel.Rows });
                var pack = mirror.Pack;
                var health = pack.Lane("Health");
                var shield = pack.Lane("Shield");
                var entities = new List<Entity>();
                for (var i = 0; i < 200; i++)
                {
                    var entity = manager.CreateEntity(typeof(ColumnsTemplate));
                    manager.SetComponentData(entity, new ColumnsTemplate { Value = i % pack.TemplateNames.Count });
                    if (i % 7 == 0)
                    {
                        var values = manager.AddBuffer<ColumnsLaneValue>(entity);
                        values.Add(new ColumnsLaneValue { Lane = health, Value = 40 + i });
                        values.Add(new ColumnsLaneValue { Lane = shield, Value = i });
                    }

                    entities.Add(entity);
                }

                var slots = new Dictionary<Entity, int>();
                var spawnOrder = new List<Entity>(entities);
                spawnOrder.Sort();
                foreach (var entity in spawnOrder)
                {
                    var index = entities.IndexOf(entity);
                    var slot = mirror.World.Spawn(index % pack.TemplateNames.Count);
                    if (index % 7 == 0)
                    {
                        mirror.World.Set(slot, health, 40 + index);
                        mirror.World.Set(slot, shield, index);
                    }

                    slots[entity] = slot;
                }

                system.Update(world.Unmanaged);
                mirror.World.Step();
                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()));
                foreach (var entity in entities)
                {
                    Assert.AreEqual(slots[entity], manager.GetComponentData<ColumnsSlot>(entity).Value);
                }

                var channels = pack.ChannelNames.Count;
                for (var frame = 0; frame < 20; frame++)
                {
                    var sender = manager.GetComponentData<ColumnsState>(HostEntity(manager)).Sender;
                    for (var i = 0; i < 300; i++)
                    {
                        var target = slots[entities[(i * 31 + frame) % entities.Count]];
                        var channel = (i + frame) % channels;
                        var amount = (i * 13 + frame) % 41 - 12;
                        sender.Send(target, channel, amount);
                        mirror.World.Writer(0).Send(target, channel, amount);
                    }

                    if (frame == 5)
                    {
                        var gone = new List<int>();
                        for (var i = 3; i < entities.Count; i += 9)
                        {
                            gone.Add(slots[entities[i]]);
                            manager.DestroyEntity(entities[i]);
                        }

                        gone.Sort();
                        foreach (var slot in gone)
                        {
                            mirror.World.Despawn(slot);
                        }

                        for (var i = entities.Count - 1; i >= 3; i--)
                        {
                            if ((i - 3) % 9 == 0)
                            {
                                entities.RemoveAt(i);
                            }
                        }
                    }

                    if (frame == 9)
                    {
                        var dropped = entities[10];
                        manager.RemoveComponent<ColumnsTemplate>(dropped);
                        mirror.World.Despawn(slots[dropped]);
                        entities.Remove(dropped);
                        system.Update(world.Unmanaged);
                        mirror.World.Step();
                        host.Complete();
                        Assert.IsFalse(manager.HasComponent<ColumnsSlot>(dropped));
                        Assert.IsFalse(manager.HasComponent<ColumnsSlotCleanup>(dropped));
                        Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()));
                        continue;
                    }

                    if (frame == 12)
                    {
                        var born = manager.CreateEntity(typeof(ColumnsTemplate));
                        manager.SetComponentData(born, new ColumnsTemplate { Value = pack.Template("phoenix") });
                        slots[born] = mirror.World.Spawn(pack.Template("phoenix"));
                        entities.Add(born);
                    }

                    system.Update(world.Unmanaged);
                    mirror.World.Step();
                    host.Complete();
                    Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()), "frame " + frame);
                    Assert.AreEqual(mirror.World.Dropped, host.World.Dropped);
                }

                var view = manager.GetComponentData<ColumnsState>(HostEntity(manager)).View;
                foreach (var entity in entities)
                {
                    var slot = manager.GetComponentData<ColumnsSlot>(entity).Value;
                    Assert.AreEqual(slots[entity], slot);
                    Assert.AreEqual(mirror.World.Get(slot, health), view.Get(slot, health));
                }

                AssertBurst(host);
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [MethodImpl(MethodImplOptions.NoInlining)]
        static WeakReference HostIn(World world)
        {
            var manager = world.EntityManager;
            return new WeakReference(ColumnsStepSystem.HostOf(manager, HostEntity(manager)));
        }

        [Test]
        public void TheStepSystemKeepsHistoryAndResimulatesLateInputsLikeTheClassicWorld()
        {
            var json = Arena();
            var blob = ColumnsPacks.Create(json);
            using var mirror = new Mirror(json, 1024, 3, 8);
            var world = new World("sv columns history test");
            try
            {
                var manager = world.EntityManager;
                var system = world.CreateSystem<ColumnsStepSystem>();
                var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
                manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 1024, Writers = 1, ResolveParts = 3, Kernel = FrameKernel.Rows, History = 8 });
                var pack = mirror.Pack;
                var entities = new List<Entity>();
                for (var i = 0; i < 150; i++)
                {
                    var entity = manager.CreateEntity(typeof(ColumnsTemplate));
                    manager.SetComponentData(entity, new ColumnsTemplate { Value = i % pack.TemplateNames.Count });
                    entities.Add(entity);
                }

                var spawnOrder = new List<Entity>(entities);
                spawnOrder.Sort();
                var slots = new Dictionary<Entity, int>();
                foreach (var entity in spawnOrder)
                {
                    slots[entity] = mirror.World.Spawn(entities.IndexOf(entity) % pack.TemplateNames.Count);
                }

                system.Update(world.Unmanaged);
                mirror.World.Step();
                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()));
                var channels = pack.ChannelNames.Count;
                var fire = pack.Channel("Fire");
                for (var frame = 0; frame < 24; frame++)
                {
                    var sender = manager.GetComponentData<ColumnsState>(HostEntity(manager)).Sender;
                    for (var i = 0; i < 200; i++)
                    {
                        var target = slots[entities[(i * 17 + frame) % entities.Count]];
                        var channel = (i + frame) % channels;
                        var amount = (i * 7 + frame) % 37 - 10;
                        sender.Send(target, channel, amount);
                        mirror.World.Writer(0).Send(target, channel, amount);
                    }

                    system.Update(world.Unmanaged);
                    mirror.World.Step();
                    host.Complete();
                    Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()), "frame " + frame);
                    if (frame % 6 == 5)
                    {
                        var at = host.World.Frame - 4;
                        var target = slots[entities[frame]];
                        var late = ((ulong)(uint)target << Record.TargetShift) | (uint)frame;
                        mirror.World.Inputs(at).AddRecord(late);
                        host.Inputs(at).AddRecord(late);
                        var send = ColumnAction.Send(slots[entities[frame + 1]], fire, 30, 2);
                        mirror.World.Inputs(at).AddAction(send);
                        host.Inputs(at).AddAction(send);
                        mirror.World.Resimulate();
                        host.Resimulate();
                        Assert.AreEqual(mirror.World.Frame, host.World.Frame);
                        Assert.AreEqual(Hex(mirror.World.Digest()), Hex(host.World.Digest()), "resimulated at frame " + frame);
                        Assert.AreEqual(mirror.World.Dropped, host.World.Dropped);
                    }
                }

                system.Update(world.Unmanaged);
                host.Complete();
                var state = manager.GetComponentData<ColumnsState>(HostEntity(manager));
                Assert.AreEqual(host.World.Frame - 1, state.Frame);
                AssertBurst(host);
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }
        }

        [Test]
        public void DisposingTheWorldFreesTheHost()
        {
            var blob = ColumnsPacks.Create(Arena());
            var world = new World("sv columns dispose");
            WeakReference host;
            try
            {
                var system = world.CreateSystem<ColumnsStepSystem>();
                var config = world.EntityManager.CreateEntity(typeof(ColumnsWorldConfig));
                world.EntityManager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 512, Writers = 1 });
                system.Update(world.Unmanaged);
                system.Update(world.Unmanaged);
                host = HostIn(world);
            }
            finally
            {
                world.Dispose();
                blob.Dispose();
            }

            for (var i = 0; i < 3; i++)
            {
                GC.Collect();
                GC.WaitForPendingFinalizers();
            }

            Assert.IsFalse(host.IsAlive);
        }

        static void Bake(World world, BlobAssetStore store, params GameObject[] roots)
        {
            var hybrid = typeof(Baker<>).Assembly;
            var utility = hybrid.GetType("Unity.Entities.BakingUtility", true)!;
            MethodInfo? bake = null;
            foreach (var method in utility.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var parameters = method.GetParameters();
                if (method.Name == "BakeGameObjects" && parameters.Length == 3 && parameters[1].ParameterType == typeof(GameObject[]))
                {
                    bake = method;
                }
            }

            Assert.IsNotNull(bake, "BakingUtility.BakeGameObjects(World, GameObject[], BakingSettings) is gone");
            var settingsType = bake!.GetParameters()[2].ParameterType;
            object? settings = null;
            foreach (var constructor in settingsType.GetConstructors(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
            {
                var parameters = constructor.GetParameters();
                if (parameters.Length == 2 && parameters[0].ParameterType.IsEnum && parameters[1].ParameterType == typeof(BlobAssetStore))
                {
                    settings = constructor.Invoke(new object[] { Enum.Parse(parameters[0].ParameterType, "AssignName"), store });
                }
            }

            Assert.IsNotNull(settings, "BakingSettings(BakingFlags, BlobAssetStore) is gone");
            bake.Invoke(null, new object[] { world, roots, settings! });
        }

        [Test]
        public void BakedAuthoringStepsInTheSystem()
        {
            var json = Arena();
            var pack = new TextAsset(json);
            var columns = new GameObject("columns world");
            var unit = new GameObject("unit");
            var store = new BlobAssetStore(128);
            var world = new World("sv columns bake");
            try
            {
                var authoring = columns.AddComponent<ColumnsWorldAuthoring>();
                authoring.Pack = pack;
                authoring.Capacity = 256;
                authoring.ResolveParts = 2;
                var entity = unit.AddComponent<ColumnsEntityAuthoring>();
                entity.World = authoring;
                entity.Template = "burning";
                entity.Lanes = new[] { new ColumnsEntityAuthoring.LaneOverride { Lane = "Health", Value = 60 } };
                Bake(world, store, columns, unit);
                var manager = world.EntityManager;
                using var configs = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWorldConfig>());
                var config = configs.GetSingleton<ColumnsWorldConfig>();
                Assert.AreEqual(256, config.Capacity);
                Assert.AreEqual(json, ColumnsPacks.JsonOf(ref config.Pack.Value));
                using var compiled = PackJson.Read(json).Compile();
                using var units = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsTemplate>());
                var baked = units.GetSingletonEntity();
                Assert.AreEqual(compiled.Template("burning"), manager.GetComponentData<ColumnsTemplate>(baked).Value);
                var lanes = manager.GetBuffer<ColumnsLaneValue>(baked);
                Assert.AreEqual(1, lanes.Length);
                Assert.AreEqual(compiled.Lane("Health"), lanes[0].Lane);
                var system = world.CreateSystem<ColumnsStepSystem>();
                for (var f = 0; f < 3; f++)
                {
                    system.Update(world.Unmanaged);
                }

                var host = ColumnsStepSystem.HostOf(manager, HostEntity(manager));
                host.Complete();
                var slot = manager.GetComponentData<ColumnsSlot>(baked).Value;
                Assert.IsTrue(host.View.IsAlive(slot));
                Assert.Less(host.View.Get(slot, compiled.Lane("Health")), 60);
            }
            finally
            {
                world.Dispose();
                store.Dispose();
                UnityEngine.Object.DestroyImmediate(columns);
                UnityEngine.Object.DestroyImmediate(unit);
                UnityEngine.Object.DestroyImmediate(pack);
            }
        }

        [UnityTest]
        public IEnumerator InPlayModeTheDefaultWorldStepsTheColumns()
        {
            yield return new EnterPlayMode();
            var world = World.DefaultGameObjectInjectionWorld;
            Assert.IsNotNull(world);
            var manager = world.EntityManager;
            var blob = ColumnsPacks.Create(Arena());
            using var compiled = PackJson.Read(Arena()).Compile();
            var config = manager.CreateEntity(typeof(ColumnsWorldConfig));
            manager.SetComponentData(config, new ColumnsWorldConfig { Pack = blob, Capacity = 512, Writers = 1, ResolveParts = (JobsUtility.JobWorkerCount + 1) * 2 });
            var unit = manager.CreateEntity(typeof(ColumnsTemplate));
            manager.SetComponentData(unit, new ColumnsTemplate { Value = compiled.Template("burning") });
            for (var f = 0; f < 6; f++)
            {
                yield return null;
            }

            var states = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsState>());
            states.CompleteDependency();
            var state = states.GetSingleton<ColumnsState>();
            states.Dispose();
            Assert.Greater(state.Frame, 0);
            var slot = manager.GetComponentData<ColumnsSlot>(unit).Value;
            Assert.Less(state.View.Get(slot, compiled.Lane("Health")), 100);
            if (BurstCompiler.IsEnabled)
            {
                Assert.IsTrue(state.BurstBucket && state.BurstResolve);
            }

            yield return new ExitPlayMode();
            blob.Dispose();
        }
    }
}
