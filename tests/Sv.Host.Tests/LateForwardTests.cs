namespace Sv.Host.Tests;

public sealed unsafe class LateForwardTests
{
    const int Healing = 1;
    const int Adopt = 2;
    const int Physical = 0;

    readonly record struct Input(long Frame, long Arrives, int Target, int Source, int Channel, Origin Origin, int Amount, int Hits);

    static HostOptions Options(int parts = 1, int framesPerEpoch = 2, int workers = 1) => new HostOptions
    {
        Workers = workers, Parts = parts, EntityCapacity = 256, RingEpochs = 16, FramesPerEpoch = framesPerEpoch, RawCapacity = 256,
    };

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void AHealToAHandReachesTheOwnerOfTheReplayedFrame(int lateFrame) =>
        Packs.Call(typeof(LateForwardTests), nameof(OwnerArrivesLate), RulePack.Kernels, lateFrame);

    static void OwnerArrivesLate<TKernels>(int lateFrame)
        where TKernels : struct, IPackKernels
    {
        var pack = HostPack.From(RulePack.Plan);
        using var straight = new FrameLoop<TKernels>(pack, Options());
        using var late = new FrameLoop<TKernels>(pack, Options());
        var slots = new int[3];
        foreach (var host in new[] { straight, late })
        {
            slots[0] = host.Spawn(0);
            slots[1] = host.Spawn(0);
            slots[2] = host.Spawn(2);
            host.Send(slots[0], EffectKey.NoSource, 0, Physical, 400);
            host.Send(slots[1], EffectKey.NoSource, 0, Physical, 400);
        }

        var owners = new Dictionary<long, int> { [2] = slots[0] + 1, [3] = slots[1] - slots[0] };
        for (var frame = 0L; frame < 7L; frame++)
        {
            foreach (var host in new[] { straight, late })
            {
                if (frame >= 1L)
                {
                    host.Send(slots[2], EffectKey.NoSource, 0, Healing, 5);
                }

                if (owners.TryGetValue(frame, out var change) && (host == straight || frame != lateFrame))
                {
                    host.Send(slots[2], EffectKey.NoSource, 0, Adopt, change);
                }

                host.Step();
            }
        }

        var record = new LoggedRecord(EffectKey.Pack(slots[2], EffectKey.NoSource, 0, Adopt, Origin.Direct, 0), owners[lateFrame], 1);
        Assert.Equal(lateFrame, late.Late(lateFrame, &record, 1));
        Assert.True(late.Resolve());
        Assert.Equal(0L, late.ReplayFaults);
        var health = Packs.Id(RulePack.Plan, ValueClass.Intrinsic, "Health");
        Assert.Equal(straight.Read(slots[0], health), late.Read(slots[0], health));
        Assert.Equal(straight.Read(slots[1], health), late.Read(slots[1], health));
        Assert.Equal(straight.Digest(), late.Digest());
    }

    [Fact]
    public void TheLogKeepsAForwardedInputAsItWasSent() =>
        Packs.Call(typeof(LateForwardTests), nameof(LogKeepsTheSentTarget), RulePack.Kernels);

    static void LogKeepsTheSentTarget<TKernels>()
        where TKernels : struct, IPackKernels
    {
        using var host = new FrameLoop<TKernels>(HostPack.From(RulePack.Plan), Options());
        var player = host.Spawn(0);
        var hand = host.Spawn(2);
        var lost = host.Spawn(2);
        host.Send(hand, EffectKey.NoSource, 0, Adopt, player + 1);
        host.Send(lost, EffectKey.NoSource, 0, Adopt, 200);
        host.Step();
        host.Send(player, EffectKey.NoSource, 0, Healing, 5, 2);
        host.Send(hand, EffectKey.NoSource, 0, Healing, 5, 3);
        host.Send(lost, EffectKey.NoSource, 0, Healing, 7);
        host.Step();
        Assert.Equal(1L, host.Canonical.DroppedDead);
        Assert.Equal(1, host.Canonical.Count);
        Assert.Equal(5, host.Canonical.Records[0].Hits);
        var logged = new LoggedRecord[3];
        Assert.Equal(3, host.Log.RecordCount(1L));
        fixed (LoggedRecord* records = logged)
        {
            Assert.Equal(3, host.Log.CopyRecords(1L, records, 3));
        }

        Assert.Equal(
            new[] { (player, 5, 2), (hand, 5, 3), (lost, 7, 1) },
            logged.Select(record => (EffectKey.Target(record.Key), record.Amount, record.Hits)));
    }

    [Theory]
    [InlineData(1, 1, 1)]
    [InlineData(5, 2, 1)]
    [InlineData(5, 3, 3)]
    public void LateInputsGiveTheStraightRunWhateverAForwarderPointsAt(int parts, int framesPerEpoch, int workers)
    {
        for (var seed = 0; seed < 120; seed++)
        {
            Packs.Call(typeof(LateForwardTests), nameof(RandomSession), RulePack.Kernels, seed, Options(parts, framesPerEpoch, workers));
        }
    }

    static void RandomSession<TKernels>(int seed, HostOptions options)
        where TKernels : struct, IPackKernels
    {
        var random = new Random(77_000 + seed);
        var pack = HostPack.From(RulePack.Plan);
        using var straight = new FrameLoop<TKernels>(pack, options);
        using var late = new FrameLoop<TKernels>(pack, options);
        var templates = new int[random.Next(4) == 0 ? random.Next(3, 80) : random.Next(3, 12)];
        for (var at = 0; at < templates.Length; at++)
        {
            templates[at] = random.Next(3);
        }

        var slots = templates.Select(template => straight.Spawn(template)).ToArray();
        Assert.Equal(slots, templates.Select(template => late.Spawn(template)));
        var ownerLane = Packs.Id(RulePack.Plan, ValueClass.Intrinsic, "Owner");
        foreach (var slot in slots)
        {
            straight.Send(slot, EffectKey.NoSource, 0, Physical, 200);
            late.Send(slot, EffectKey.NoSource, 0, Physical, 200);
        }

        var waiting = new List<Input>();
        const long frames = 40L;
        for (var frame = 0L; frame < frames; frame++)
        {
            if (random.Next(6) == 0)
            {
                var victim = slots[random.Next(slots.Length)];
                Assert.Equal(straight.Kill(victim), late.Kill(victim));
            }

            for (var count = random.Next(6); count > 0; count--)
            {
                var channel = random.Next(3);
                var hits = channel == Adopt ? 1 : random.Next(1, 4);
                var target = slots[random.Next(slots.Length)];
                var owner = random.Next(5) == 0 ? -1 : slots[random.Next(slots.Length)];
                var amount = channel == Adopt ? owner - straight.Read(target, ownerLane) : channel == Physical ? random.Next(20, 60) : random.Next(1, 8);
                var source = random.Next(2) == 0 ? EffectKey.NoSource : slots[random.Next(slots.Length)];
                var arrives = frame < frames - 8L && random.Next(3) == 0 ? frame + random.Next(1, 7) : frame;
                var input = new Input(frame, arrives, target, source, channel, random.Next(4) == 0 ? Origin.Timeline : Origin.Direct, amount, hits);
                straight.Send(target, source, 0, channel, amount, hits, input.Origin);
                if (arrives == frame)
                {
                    late.Send(target, source, 0, channel, amount, hits, input.Origin);
                }
                else if (amount != 0)
                {
                    waiting.Add(input);
                }
            }

            straight.Step();
            late.Step();
            foreach (var input in waiting.Where(input => input.Arrives == frame))
            {
                var record = new LoggedRecord(EffectKey.Pack(input.Target, input.Source, 0, (byte)input.Channel, input.Origin, 0), input.Amount, input.Hits);
                Assert.Equal(input.Frame, late.Late(input.Frame, &record, 1));
            }

            late.Resolve();
            if (waiting.RemoveAll(input => input.Arrives == frame) >= 0 && waiting.Count == 0)
            {
                Assert.True(straight.Digest() == late.Digest(), $"seed {seed}: the run with late inputs differs after frame {frame}");
            }
        }

        Assert.Empty(waiting);
        Assert.Equal(0L, late.ReplayFaults);
        Assert.Equal(straight.Digest(), late.Digest());
    }

    [Fact]
    public void WarmFramesWithForwardedInputsDoNotAllocate() =>
        Packs.Call(typeof(LateForwardTests), nameof(WarmForwarding), RulePack.Kernels);

    static void WarmForwarding<TKernels>()
        where TKernels : struct, IPackKernels
    {
        using var host = new FrameLoop<TKernels>(HostPack.From(RulePack.Plan), Options(4));
        var player = host.Spawn(0);
        var hand = host.Spawn(2);
        host.Send(hand, EffectKey.NoSource, 0, Adopt, player + 1);
        host.Step();
        Play(host, hand, 200);
        var before = GC.GetAllocatedBytesForCurrentThread();
        Play(host, hand, 200);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - before);
    }

    static void Play<TKernels>(FrameLoop<TKernels> host, int hand, int frames)
        where TKernels : struct, IPackKernels
    {
        for (var frame = 0; frame < frames; frame++)
        {
            for (var send = 0; send < 300; send++)
            {
                host.Send(hand, EffectKey.NoSource, 0, Healing, 1 + (send & 15));
            }

            host.Step();
        }
    }
}
