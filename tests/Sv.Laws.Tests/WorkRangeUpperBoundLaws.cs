using Sv.Host;

namespace Sv.Laws.Tests;

public sealed class WorkRangeUpperBoundLaws
{
    static readonly int[] RequestedParts = { 1, 2, 3, 4, 7, 16, 63, 1024, int.MaxValue };

    static int Count(int items, int minimum)
        => items / minimum + (items % minimum == 0 ? 0 : 1);

    [Fact]
    public void EveryFinalInt32CountKeepsTheRequestedHostPartitions()
    {
        for (var offset = 0; offset < 64; offset++)
        {
            var items = int.MaxValue - offset;
            foreach (var parts in RequestedParts)
            {
                Assert.Equal(Math.Min(parts, Count(items, WorkRange.MinimumItems)), WorkRange.PartsFor(items, parts));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void LargestWorkloadsStillCoverTheFirstMiddleAndFinalIntervals(bool host)
    {
        for (var offset = 0; offset < 64; offset++)
        {
            var items = int.MaxValue - offset;
            foreach (var parts in RequestedParts)
            {
                var used = Math.Min(parts, Count(items, host ? WorkRange.MinimumItems : Seal.MinimumRange));
                foreach (var part in new[] { -1, 0, used / 2, used - 1, used })
                {
                    int from;
                    int to;
                    if (host)
                    {
                        WorkRange.Of(items, part, parts, out from, out to);
                    }
                    else
                    {
                        Seal.Range(items, part, parts, out from, out to);
                    }

                    var expectedFrom = (uint)part < (uint)used ? (int)((long)items * part / used) : items;
                    var expectedTo = (uint)part < (uint)used ? (int)((long)items * (part + 1) / used) : items;
                    Assert.Equal((expectedFrom, expectedTo), (from, to));
                }
            }
        }
    }
}
