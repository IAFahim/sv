namespace Sv.Laws.Tests;

public sealed unsafe class JournalLaws
{
    public static IEnumerable<object[]> Shapes() =>
        from ring in new[] { 2, 3, 5, Journal.DefaultRing }
        from framesPerEpoch in new[] { 1, 2, 3 }
        from frames in new[] { 0, 1, 7, 40, 101 }
        select new object[] { ring, framesPerEpoch, frames };

    static uint ExpectedCurrent(int framesPerEpoch, int frames) => 1u + (uint)(frames / framesPerEpoch);

    static uint ExpectedOldest(int ring, uint current) => current >= (uint)ring ? current - (uint)ring + 1u : 1u;

    static long ExpectedBegin(int framesPerEpoch, uint epoch) => (long)(epoch - 1u) * framesPerEpoch;

    [Theory]
    [MemberData(nameof(Shapes))]
    public void EpochsOpenEveryFramesPerEpochAndTheRingKeepsTheNewest(int ring, int framesPerEpoch, int frames)
    {
        using var world = TestWorlds.Create(StoragePolicy.Shared, 64, ring, framesPerEpoch);
        for (var frame = 0; frame < frames; frame++)
        {
            world.EndFrame();
        }

        var journal = world.Journal;
        var current = ExpectedCurrent(framesPerEpoch, frames);
        var oldest = ExpectedOldest(ring, current);
        Assert.Equal(ring, journal.Ring);
        Assert.Equal(current, journal.Current);
        Assert.Equal(oldest, journal.Oldest);
        Assert.Equal(current, world.Epoch);
        Assert.Equal(oldest, world.OldestEpoch);

        for (var epoch = 0u; epoch <= current + 2u; epoch++)
        {
            var held = epoch >= oldest && epoch <= current;
            Assert.Equal(held, journal.Holds(epoch));
            Assert.Equal(held ? ExpectedBegin(framesPerEpoch, epoch) : -1L, journal.BeginOf(epoch));
            Assert.Equal(0, journal.Count(epoch));
            Assert.True(journal.Entries(epoch) == null || held, $"epoch {epoch} is outside the ring but has entries");
        }

        for (long frame = -1; frame <= frames + 3; frame++)
        {
            var expected = frame < ExpectedBegin(framesPerEpoch, oldest) ? 0u : Math.Min(current, (uint)(frame / framesPerEpoch) + 1u);
            Assert.Equal(expected, journal.AtOrBefore(frame));
            Assert.Equal(expected, world.EpochAtOrBefore(frame));
        }
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void RewindForgetsTheEpochsAfterItAndAdvancingReopensThemFromItsBegin(int ring, int framesPerEpoch, int frames)
    {
        using var world = TestWorlds.Create(StoragePolicy.Dense, 64, ring, framesPerEpoch);
        for (var frame = 0; frame < frames; frame++)
        {
            world.EndFrame();
        }

        var journal = world.Journal;
        var current = journal.Current;
        var oldest = journal.Oldest;
        Assert.False(world.Rewind(oldest - 1u));
        Assert.False(world.Rewind(current + 1u));
        Assert.Equal(current, journal.Current);

        var target = oldest + (current - oldest) / 2u;
        Assert.True(world.Rewind(target));
        Assert.Equal(target, journal.Current);
        Assert.Equal(ExpectedBegin(framesPerEpoch, target), world.Frame);
        Assert.True(journal.Holds(target));
        for (var later = target + 1u; later <= current; later++)
        {
            Assert.False(journal.Holds(later));
            Assert.Equal(-1L, journal.BeginOf(later));
        }

        for (var frame = 0; frame < framesPerEpoch; frame++)
        {
            world.EndFrame();
        }

        Assert.Equal(target + 1u, journal.Current);
        Assert.Equal(ExpectedBegin(framesPerEpoch, target + 1u), journal.BeginOf(target + 1u));
    }

    [Theory]
    [MemberData(nameof(Shapes))]
    public void AfterARewindTheOldestEpochIsStillHeldUntilTheRingMovesPastIt(int ring, int framesPerEpoch, int frames)
    {
        for (var back = 0u; back < (uint)ring; back++)
        {
            using var world = TestWorlds.Create(StoragePolicy.Shared, 64, ring, framesPerEpoch);
            for (var frame = 0; frame < frames; frame++)
            {
                world.EndFrame();
            }

            var oldest = world.OldestEpoch;
            var newest = world.Epoch;
            if (newest < oldest + back)
            {
                continue;
            }

            Assert.True(world.Rewind(newest - back));
            Assert.Equal(oldest, world.OldestEpoch);
            for (var step = 0; step < 2 * ring * framesPerEpoch; step++)
            {
                var journal = world.Journal;
                Assert.Equal(Math.Max(oldest, ExpectedOldest(ring, journal.Current)), journal.Oldest);
                for (var epoch = journal.Oldest; epoch <= journal.Current; epoch++)
                {
                    Assert.True(journal.Holds(epoch));
                    Assert.Equal(ExpectedBegin(framesPerEpoch, epoch), journal.BeginOf(epoch));
                }

                world.EndFrame();
            }
        }
    }

    [Fact]
    public void ARingShorterThanTwoEpochsIsRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new Journal(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new Journal(0));
        using var journal = new Journal(2);
        Assert.Equal(1u, journal.Current);
        Assert.Equal(1u, journal.Oldest);
        Assert.Equal(0L, journal.BeginOf(1u));
        Assert.Equal(0, journal.Expiring(out var chunks));
        Assert.True(chunks == null);
    }
}
