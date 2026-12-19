using System.Runtime.Intrinsics;
using Sv.Host.Net;

namespace Sv.Laws.Tests;

public sealed unsafe class LaneScanLaws
{
    static readonly Width[] AllWidths = { Width.Scalar, Width.Vector128, Width.Vector256 };

    static bool Accelerated(Width width) =>
        width == Width.Scalar || (width == Width.Vector128 ? Vector128.IsHardwareAccelerated : Vector256.IsHardwareAccelerated);

    static int[] Lane(Gen gen)
    {
        var lane = new int[Lanes.Rows];
        var zeros = gen.Below(4);
        for (var row = 0; row < lane.Length; row++)
        {
            lane[row] = zeros switch
            {
                0 => gen.EdgeOrAny(),
                1 => gen.Chance(50) ? 0 : gen.EdgeOrAny(),
                2 => gen.Chance(95) ? 0 : gen.EdgeOrAny(),
                _ => gen.Chance(5) ? 0 : gen.EdgeOrAny(),
            };
        }

        return lane;
    }

    static ulong Bits(int[] lane, Func<int, int, bool> keep)
    {
        var mask = 0ul;
        for (var row = 0; row < Lanes.Rows; row++)
        {
            if (keep(row, lane[row]))
            {
                mask |= 1ul << row;
            }
        }

        return mask;
    }

    public static IEnumerable<object[]> WidthsAndSeeds() =>
        from width in AllWidths
        from seed in new[] { 1ul, 2ul, 3ul, 17ul }
        select new object[] { width, seed };

    [Theory]
    [MemberData(nameof(WidthsAndSeeds))]
    public void NonZeroPositiveAndDifferSetExactlyTheRowsTheirDefinitionSelects(Width width, ulong seed)
    {
        if (!Accelerated(width))
        {
            Assert.True(Widths.Widest() < width, $"{width} is not accelerated but the host would choose it");
            return;
        }

        var gen = new Gen(seed);
        for (var trial = 0; trial < 500; trial++)
        {
            var first = Lane(gen);
            var second = gen.Chance(30) ? (int[])first.Clone() : Lane(gen);
            if (gen.Chance(50))
            {
                second[gen.Below(Lanes.Rows)] = first[gen.Below(Lanes.Rows)];
            }

            var nonZero = Bits(first, (_, value) => value != 0);
            var positive = Bits(first, (_, value) => value > 0);
            var differ = Bits(first, (row, value) => value != second[row]);
            fixed (int* a = first)
            fixed (int* b = second)
            {
                Assert.Equal(nonZero, LaneScan.NonZeroScalar(a));
                Assert.Equal(positive, LaneScan.PositiveScalar(a));
                Assert.Equal(differ, LaneScan.DifferScalar(a, b));
                Assert.True(nonZero == LaneScan.NonZero(width, a), $"{gen} {width} trial {trial} NonZero");
                Assert.True(positive == LaneScan.Positive(width, a), $"{gen} {width} trial {trial} Positive");
                Assert.True(differ == LaneScan.Differ(width, a, b), $"{gen} {width} trial {trial} Differ");
                Assert.Equal(0ul, LaneScan.Differ(width, a, a));
            }
        }
    }

    [Theory]
    [InlineData(Width.Scalar)]
    [InlineData(Width.Vector128)]
    [InlineData(Width.Vector256)]
    public void EveryRowAloneIsSeenByItsOwnBit(Width width)
    {
        if (!Accelerated(width))
        {
            return;
        }

        var lane = new int[Lanes.Rows];
        var other = new int[Lanes.Rows];
        fixed (int* a = lane)
        fixed (int* b = other)
        {
            Assert.Equal(0ul, LaneScan.NonZero(width, a));
            Assert.Equal(0ul, LaneScan.Positive(width, a));
            for (var row = 0; row < Lanes.Rows; row++)
            {
                foreach (var value in new[] { int.MinValue, -1, 1, int.MaxValue })
                {
                    lane[row] = value;
                    Assert.Equal(1ul << row, LaneScan.NonZero(width, a));
                    Assert.Equal(value > 0 ? 1ul << row : 0ul, LaneScan.Positive(width, a));
                    Assert.Equal(1ul << row, LaneScan.Differ(width, a, b));
                }

                lane[row] = 0;
            }
        }
    }

    [Theory]
    [InlineData(Width.Scalar)]
    [InlineData(Width.Vector128)]
    [InlineData(Width.Vector256)]
    public void BroadcastWritesTheValueIntoAllSixtyFourRowsAndNothingPast(Width width)
    {
        if (!Accelerated(width))
        {
            return;
        }

        foreach (var value in new[] { int.MinValue, -1, 0, 7, int.MaxValue })
        {
            var buffer = new int[Lanes.Rows + 2];
            buffer[0] = 11;
            buffer[Lanes.Rows + 1] = 13;
            fixed (int* start = buffer)
            {
                LaneScan.Broadcast(width, start + 1, value);
            }

            Assert.Equal(11, buffer[0]);
            Assert.Equal(13, buffer[Lanes.Rows + 1]);
            for (var row = 1; row <= Lanes.Rows; row++)
            {
                Assert.Equal(value, buffer[row]);
            }
        }
    }

    [Fact]
    public void ChooseNeverPicksAWidthWiderThanTheHostAccelerates()
    {
        var widest = Widths.Widest();
        Assert.Equal(widest, Widths.Choose(null));
        Assert.Equal(widest, Widths.Choose(""));
        Assert.Equal(Width.Scalar, Widths.Choose("scalar"));
        Assert.Equal(Width.Scalar, Widths.Choose("SCALAR"));
        Assert.Equal(widest < Width.Vector128 ? widest : Width.Vector128, Widths.Choose("128"));
        Assert.Equal(widest, Widths.Choose("256"));
        Assert.Equal(widest, Widths.Choose("anything else"));
        Assert.Equal(Vector256.IsHardwareAccelerated ? Width.Vector256 : Vector128.IsHardwareAccelerated ? Width.Vector128 : Width.Scalar, widest);
    }
}
