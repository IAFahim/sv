namespace Sv.Laws.Tests;

public sealed unsafe class InputLogLaws
{
    static LoggedRecord[] External(int chunk, int count)
    {
        var records = new LoggedRecord[count];
        for (var at = 0; at < count; at++)
        {
            records[at] = new LoggedRecord(EffectKey.Pack(EffectKey.SlotOf(chunk, at % EffectKey.Rows), at, 0, 0, Origin.Direct, 0), at + 1, 1);
        }

        return records;
    }

    static void Record(InputLog log, long frame, LoggedRecord[] records)
    {
        fixed (LoggedRecord* r = records)
        {
            log.Record(frame, r, records.Length);
        }
    }

    [Theory]
    [MemberData(nameof(Seeds.Many), MemberType = typeof(Seeds))]
    public void LoggedRecordLawAgreesWithEffectKeyAndEffectLaw(ulong seed)
    {
        var gen = new Gen(seed);
        for (var round = 0; round < 2000; round++)
        {
            var origin = (Origin)gen.Below(4);
            var key = EffectKey.Pack(gen.AnyInt(), gen.AnyInt(), (byte)gen.Below(256), (byte)gen.Below(256), origin, gen.Below(4));
            var other = gen.Chance(30) ? key : EffectKey.Pack(gen.AnyInt(), gen.AnyInt(), (byte)gen.Below(256), (byte)gen.Below(256), (Origin)gen.Below(4), gen.Below(4));
            Assert.Equal(EffectKey.Chunk(key), LoggedRecordLaw.Chunk(key));
            Assert.Equal(origin == Origin.Direct || origin == Origin.Timeline, LoggedRecordLaw.External(key));

            var first = new LoggedRecord(key, gen.EdgeOrAny(), gen.EdgeOrAny());
            var second = new LoggedRecord(other, gen.Chance(30) ? first.Amount : gen.EdgeOrAny(), gen.EdgeOrAny());
            Assert.Equal(
                Math.Sign(EffectLaw.Compare(new Effect(first.Key, first.Amount, first.Hits), new Effect(second.Key, second.Amount, second.Hits))),
                Math.Sign(LoggedRecordLaw.Compare(first, second)));

            var a = gen.EdgeOrAny();
            var b = gen.EdgeOrAny();
            Assert.Equal(EffectLaw.Saturate32((long)a + b), LoggedRecordLaw.SaturatedHits(a, b));
        }
    }

    [Fact]
    public void CommandsAndStatOpsReadBackInOrderForTheFramesTheLogHolds()
    {
        using var log = new InputLog(4, 8, 3);
        Assert.Equal(4, log.Span);
        Assert.Equal(3, log.StatOpBytes);
        Assert.False(log.Holds(0));
        Assert.False(log.Holds(-1));

        log.Spawn(2, 1, 64);
        log.Kill(2, 65);
        var ops = stackalloc byte[] { 1, 2, 3, 4, 5, 6 };
        log.AppendStatOps(2, ops, 1);
        log.AppendStatOps(2, ops + 3, 1);
        log.AppendStatOps(2, null, 1);
        log.AppendStatOps(2, ops, 0);

        Assert.True(log.Holds(2));
        var commands = log.Commands(2, out var commandCount);
        Assert.Equal(2, commandCount);
        Assert.Equal(new StructuralCommand(CommandKind.Spawn, 1, 64), commands[0]);
        Assert.Equal(new StructuralCommand(CommandKind.Kill, -1, 65), commands[1]);
        var stored = log.StatOps(2, out var opCount);
        Assert.Equal(2, opCount);
        Assert.Equal(new byte[] { 1, 2, 3, 4, 5, 6 }, new ReadOnlySpan<byte>(stored, 6).ToArray());

        Assert.True(log.Commands(3, out var none) == null);
        Assert.Equal(0, none);
        Assert.True(log.StatOps(6, out var noOps) == null);
        Assert.Equal(0, noOps);

        log.Spawn(6, 0, 0);
        Assert.False(log.Holds(2));
        Assert.True(log.Holds(6));
        Assert.Equal(new StructuralCommand(CommandKind.Spawn, 0, 0), log.Commands(6, out var after)[0]);
        Assert.Equal(1, after);
        Assert.Throws<ArgumentOutOfRangeException>(() => log.Spawn(-1, 0, 0));
    }

    [Fact]
    public void ALogWithoutStatOpBytesIgnoresStatOps()
    {
        using var log = new InputLog(2, 1, 0);
        var ops = stackalloc byte[] { 9, 9, 9 };
        log.AppendStatOps(0, ops, 3);
        Assert.False(log.Holds(0));
        Assert.True(log.StatOps(0, out var count) == null);
        Assert.Equal(0, count);
    }

    [Fact]
    public void TruncateForgetsOnlyTheFramesAfterItsArgument()
    {
        using var log = new InputLog(8, 4, 0);
        for (var frame = 0; frame < 6; frame++)
        {
            Record(log, frame, External(frame % 4, frame + 1));
        }

        log.Truncate(3);
        for (var frame = 0; frame < 6; frame++)
        {
            Assert.Equal(frame <= 3, log.Holds(frame));
            Assert.Equal(frame <= 3 ? frame + 1 : 0, log.RecordCount(frame));
        }
    }

    [Fact]
    public void DroppedFromSumsWhatTheRecordLimitDroppedAtAndAfterAFrame()
    {
        const int limit = 5;
        using var log = new InputLog(16, 4, 0, limit);
        Assert.Equal(limit, log.FrameRecordLimit);
        var counts = new[] { 3, 7, 5, 12, 0, 9, 6, 1 };
        for (var frame = 0; frame < counts.Length; frame++)
        {
            Record(log, frame, External(1, counts[frame]));
        }

        var expectedTotal = counts.Sum(count => Math.Max(0, count - limit));
        Assert.Equal(expectedTotal, log.DroppedRecords);
        Assert.Equal(counts.Count(count => count > limit), log.CappedFrames);
        for (var from = 0; from <= counts.Length; from++)
        {
            Assert.Equal(counts.Skip(from).Sum(count => Math.Max(0, count - limit)), log.DroppedFrom(from));
        }

        for (var frame = 0; frame < counts.Length; frame++)
        {
            Assert.Equal(Math.Min(counts[frame], limit), log.RecordCount(frame));
        }
    }

    [Fact]
    public void ConstructorRefusesSizesItCannotHold()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(0, 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(1, 0, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(1, Slot.MaxChunks + 1, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(1, 1, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(1, 1, 0, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new InputLog(1, 1, 0, 1, -1L));
        using var widest = new InputLog(1, Slot.MaxChunks, 0);
        Assert.Equal(int.MaxValue, widest.FrameRecordLimit);
        Assert.Equal(int.MaxValue, widest.FrameBlockLimit);
    }
}
