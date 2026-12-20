using Sv.Host;

namespace Sv.Laws.Tests;

public sealed class WorkRangeLaws
{
    delegate void Split(int items, int part, int parts, out int from, out int to);

    static readonly (string Name, int Minimum, Split Split)[] Splitters =
    {
        ("WorkRange.Of", WorkRange.MinimumItems, WorkRange.Of),
        ("Seal.Range", Seal.MinimumRange, Seal.Range),
    };

    static readonly int[] ItemCounts = { -5, 0, 1, 15, 16, 17, 31, 32, 33, 100, 1000, 4096, 1 << 20, int.MaxValue - 15 };

    static readonly int[] PartCounts = { -1, 0, 1, 2, 3, 4, 7, 11, 16, 64, 1000 };

    [Fact]
    public void PartsForUsesAtMostOnePartPerMinimumItems()
    {
        foreach (var items in ItemCounts)
        {
            foreach (var parts in PartCounts)
            {
                var most = (items + WorkRange.MinimumItems - 1) / WorkRange.MinimumItems;
                Assert.Equal(Math.Min(parts, most), WorkRange.PartsFor(items, parts));
            }
        }
    }

    [Fact]
    public void TheUsedPartsCoverEveryItemOnceInOrderAndDifferInSizeByAtMostOne()
    {
        foreach (var (name, minimum, split) in Splitters)
        {
            foreach (var items in ItemCounts)
            {
                foreach (var parts in PartCounts)
                {
                    var used = Math.Min(parts, (items + minimum - 1) / minimum);
                    var context = $"{name}({items}, part, {parts})";
                    if (used < 1)
                    {
                        split(items, 0, parts, out var emptyFrom, out var emptyTo);
                        Assert.True(emptyFrom == items && emptyTo == items, $"{context}: no part is used, so part 0 is empty at the end");
                        continue;
                    }

                    var next = 0;
                    var smallest = int.MaxValue;
                    var largest = 0;
                    for (var part = 0; part < used; part++)
                    {
                        split(items, part, parts, out var from, out var to);
                        Assert.True(from == next && to >= from, $"{context}: part {part} is [{from}, {to}) after {next}");
                        smallest = Math.Min(smallest, to - from);
                        largest = Math.Max(largest, to - from);
                        next = to;
                    }

                    Assert.True(next == items, $"{context}: the parts end at {next}");
                    Assert.True(largest - smallest <= 1, $"{context}: sizes {smallest} to {largest}");
                }
            }
        }
    }

    [Fact]
    public void APartOutsideTheUsedPartsIsEmptyAtTheEnd()
    {
        foreach (var (name, minimum, split) in Splitters)
        {
            foreach (var items in ItemCounts)
            {
                foreach (var parts in PartCounts)
                {
                    var used = Math.Max(0, Math.Min(parts, (items + minimum - 1) / minimum));
                    foreach (var part in new[] { -1, int.MinValue, used, used + 1, int.MaxValue })
                    {
                        split(items, part, parts, out var from, out var to);
                        Assert.True(from == items && to == items, $"{name}({items}, {part}, {parts}) gave [{from}, {to})");
                    }
                }
            }
        }
    }
}
