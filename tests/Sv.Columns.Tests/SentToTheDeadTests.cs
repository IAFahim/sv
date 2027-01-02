namespace Sv.Columns.Tests;

[Collection(AllocationCollection.Name)]
public sealed unsafe class SentToTheDeadTests
{
    static readonly CompiledPack Pack = ArenaPack.Build().Compile();

    static readonly int Dummy = Pack.Template("dummy");

    static readonly int Health = Pack.Lane("Health");

    static readonly int Physical = Pack.Channel("Physical");

    static void Step(ColumnWorld world, bool fused)
    {
        if (fused)
        {
            world.StepFused();
        }
        else
        {
            world.Step();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void HitsSentToADeadUnitDoNotReachTheUnitThatTakesItsSlot(bool fused)
    {
        using var world = new ColumnWorld(Pack, 128, 2);
        var old = world.Spawn(Dummy);
        var neighbor = world.Spawn(Dummy);
        Step(world, fused);
        world.Writer(0).Send(old, Physical, 40);
        world.Writer(0).Send(neighbor, Physical, 7);
        world.Writer(1).SendFrom(neighbor, old, Physical, 40);
        world.Despawn(old);
        world.Writer(1).Send(old, Physical, 40);
        var young = world.Spawn(Dummy);
        Assert.Equal(old, young);
        world.Writer(1).Send(young, Physical, 5);
        world.Writer(0).Send(neighbor, Physical, 2);
        Step(world, fused);
        Assert.Equal(95, world.Get(young, Health));
        Assert.Equal(91, world.Get(neighbor, Health));
        Assert.Equal(3L, world.Dropped);
        world.Writer(0).Send(young, Physical, 10);
        Step(world, fused);
        Assert.Equal(85, world.Get(young, Health));
        Assert.Equal(3L, world.Dropped);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void EveryUnitOfASlotGetsOnlyTheHitsSentWhileItHeldTheSlot(bool fused)
    {
        using var world = new ColumnWorld(Pack, 64);
        var slot = world.Spawn(Dummy);
        for (var unit = 1; unit <= 5; unit++)
        {
            world.Writer(0).Send(slot, Physical, unit);
            world.Despawn(slot);
            Assert.Equal(slot, world.Spawn(Dummy));
        }

        world.Writer(0).Send(slot, Physical, 11);
        Step(world, fused);
        Assert.Equal(89, world.Get(slot, Health));
        Assert.Equal(5L, world.Dropped);
    }

    [Fact]
    public void AnAimPastTheWorldHitsNobody()
    {
        using var world = new ColumnWorld(Pack, 128);
        var tower = world.Spawn(Dummy);
        var aimed = world.Capacity + 1;
        world.Writer(0).SendFrom(tower, aimed - 1, Physical, 10);
        world.Step();
        Assert.Equal(100, world.Get(tower, Health));
        Assert.Equal(1L, world.Dropped);
    }

    [Fact]
    public void ARewindForgetsTheSendsAndSpawnsItUndoes()
    {
        using var world = new ColumnWorld(Pack, 64, history: 4);
        var slot = world.Spawn(Dummy);
        world.Step();
        world.Writer(0).Send(slot, Physical, 40);
        world.Despawn(slot);
        Assert.Equal(slot, world.Spawn(Dummy));
        world.Rewind(1);
        world.Writer(0).Send(slot, Physical, 9);
        world.Step();
        Assert.Equal(91, world.Get(slot, Health));
        Assert.Equal(0L, world.Dropped);
    }

    [Theory]
    [InlineData(1, 1)]
    [InlineData(3, 2)]
    public void ChurnBetweenSendsMatchesTheReference(int writers, int parts)
    {
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var dice = new Dice(seed * 7919);
            using var twin = new Lockstep(Pack, 192, writers, parts);
            var live = new List<int>();
            for (var frame = 0; frame < 40; frame++)
            {
                for (var act = dice.Range(0, 30); act > 0; act--)
                {
                    if (live.Count > 0 && dice.Chance(60))
                    {
                        twin.SendFrom(dice.Pick(live), dice.Chance(20) ? dice.Next(192) : dice.Pick(live), dice.Pick(Pack.ChannelNames), dice.Range(-9, 30), dice.Next(writers));
                    }
                    else if (live.Count > 0 && dice.Chance(50))
                    {
                        var gone = dice.Pick(live);
                        live.Remove(gone);
                        twin.Despawn(gone);
                    }
                    else
                    {
                        var slot = twin.TrySpawn(Pack.TemplateNames[dice.Next(3)]);
                        if (slot >= 0)
                        {
                            live.Add(slot);
                        }
                    }
                }

                twin.Step();
                _ = twin.Dropped;
            }
        }
    }

    [Fact]
    public void ResimulatedChurnEqualsAFreshRunOfTheLog()
    {
        const int capacity = 192;
        for (ulong seed = 1; seed <= 30; seed++)
        {
            var dice = new Dice(seed * 104_729);
            using var classic = new ColumnWorld(Pack, capacity, 2, 2, history: 8);
            using var fused = new ColumnWorld(Pack, capacity, 2, 2, history: 8);
            var worlds = new[] { classic, fused };
            var script = new FrameScript();
            for (var frame = 0; frame < 30; frame++)
            {
                for (var act = dice.Range(0, 20); act > 0; act--)
                {
                    var roll = dice.Next(10);
                    var slot = dice.Next(capacity);
                    var amount = dice.Range(1, 30);
                    var template = dice.Next(3);
                    var writer = dice.Next(2);
                    foreach (var world in worlds)
                    {
                        if (roll < 6)
                        {
                            world.Writer(writer).Send(slot, Physical, amount);
                        }
                        else if (roll < 8)
                        {
                            world.TrySpawn(template, out _);
                        }
                        else if (world.IsAlive(slot))
                        {
                            world.Despawn(slot);
                        }
                    }
                }

                classic.Step();
                fused.StepFused();
                script.Capture(classic, frame);
                Assert.Equal(classic.Digest(), fused.Digest());
                Assert.Equal(classic.Dropped, fused.Dropped);
                if (frame > 4 && dice.Chance(40))
                {
                    var late = frame - dice.Next(4);
                    var inputs = classic.Inputs(late);
                    var action = dice.Chance(50) ? ColumnAction.Send(dice.Next(capacity), Physical, dice.Range(1, 30)) : ColumnAction.Spawn(dice.Next(3));
                    var at = dice.Range(0, inputs.ActionCount);
                    inputs.InsertAction(at, action);
                    fused.Inputs(late).InsertAction(at, action);
                    classic.Resimulate();
                    fused.ResimulateFused();
                    Assert.Equal(classic.Digest(), fused.Digest());
                    Assert.Equal(classic.Dropped, fused.Dropped);
                    for (var f = late; f <= frame; f++)
                    {
                        script.Capture(classic, f);
                    }
                }

                Assert.Equal(script.Fresh(Pack, capacity, frame + 1)[frame + 1], classic.Digest());
            }
        }
    }

    [Fact]
    public void RecordsThatAHostKeepsOutsideTheWritersFollowTheSameRule()
    {
        const int capacity = 192;
        const int room = 512;
        var dice = new Dice(31);
        using var classic = new ColumnWorld(Pack, capacity, 2);
        using var hosted = new ColumnWorld(Pack, capacity, 1);
        var records = stackalloc ulong[2 * room];
        var scratch = stackalloc ulong[2 * room];
        var starts = stackalloc int[2 * (hosted.Chunks + 2)];
        var counts = stackalloc int[2];
        var watched = stackalloc int*[2] { counts, counts + 1 };
        var buckets = stackalloc RecordBucket[4];
        hosted.WatchHostSends(watched, 2);
        for (var frame = 0; frame < 200; frame++)
        {
            counts[0] = counts[1] = 0;
            for (var act = dice.Range(0, 60); act > 0; act--)
            {
                var slot = dice.Next(capacity);
                if (dice.Chance(60))
                {
                    var list = dice.Next(2);
                    var record = Record.Pack(slot, Physical, 0, 0, dice.Range(1, 9));
                    classic.Writer(list).SendRecord(record);
                    records[list * room + counts[list]++] = record;
                }
                else if (classic.IsAlive(slot))
                {
                    classic.Despawn(slot);
                    hosted.Despawn(slot);
                }
                else
                {
                    Assert.Equal(classic.TrySpawn(Dummy, out var taken), hosted.TrySpawn(Dummy, out var same));
                    Assert.Equal(taken, same);
                }
            }

            classic.Step();
            var refused = 0L;
            for (var list = 0; list < 2; list++)
            {
                var gone = hosted.DropEarlierSends(1 + list, records + list * room, counts[list]);
                counts[list] -= gone;
                refused += gone;
            }

            var open = hosted.OpenFrame();
            for (var s = 0; s < open.Writers; s++)
            {
                open.BucketWriter(s);
                buckets[s] = open.WriterBucket(s);
            }

            for (var list = 0; list < 2; list++)
            {
                buckets[open.Writers + list] = open.Bucket(records + list * room, counts[list], scratch + list * room, starts + list * (hosted.Chunks + 2), out _);
            }

            open.Resolve(0, buckets, open.Writers + 2);
            hosted.CloseFrame(refused, 0);
            Assert.Equal(classic.Digest(), hosted.Digest());
            Assert.Equal(classic.Dropped, hosted.Dropped);
        }

        Assert.True(classic.Dropped > 100);
    }

    [Fact]
    public void WarmFramesWithSendsAndChurnDoNotAllocate()
    {
        using var world = new ColumnWorld(Pack, 256, 2);
        var slots = Enumerable.Range(0, 100).Select(_ => world.Spawn(Dummy)).ToArray();
        Churn(world, slots, 200);
        var least = long.MaxValue;
        for (var window = 0; window < 3; window++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            Churn(world, slots, 200);
            least = Math.Min(least, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        Assert.Equal(0L, least);
    }

    static void Churn(ColumnWorld world, int[] slots, int frames)
    {
        for (var frame = 0; frame < frames; frame++)
        {
            for (var at = 0; at < slots.Length; at++)
            {
                world.Writer(at & 1).Send(slots[at], Physical, 1);
                world.Despawn(slots[at]);
                slots[at] = world.Spawn(Dummy);
            }

            world.Step();
        }
    }
}
