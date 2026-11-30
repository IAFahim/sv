using NUnit.Framework;
using Sv.Host.Net;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

namespace Sv.Unity.Tests
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct LaneHelpersJob : IJob
    {
        public const int MaskCount = 20;
        public const int LaneCount = 11;

        [NativeDisableUnsafePtrRestriction] public int* First;
        [NativeDisableUnsafePtrRestriction] public int* Second;
        [NativeDisableUnsafePtrRestriction] public int* Floor;
        [NativeDisableUnsafePtrRestriction] public int* Ceiling;
        [NativeDisableUnsafePtrRestriction] public ulong* MasksOut;
        [NativeDisableUnsafePtrRestriction] public int* LanesOut;
        [NativeDisableUnsafePtrRestriction] public int* RanAs;
        public ulong SelectedRows;
        public int Constant;

        public void Execute()
        {
            SvProbe.Witness(ref *RanAs);
            var masks = MasksOut;
            masks[0] = Mask.Positive(First);
            masks[1] = Mask.NonZero(First);
            masks[2] = Mask.EqualTo(First, Constant);
            masks[3] = Mask.Differ(First, Second);
            masks[4] = Mask.Less(First, Second);
            masks[5] = Mask.Greater(First, Second);
            masks[6] = Mask.Below(First, Second, 3, 7);
            masks[7] = StatLaw.Below(First, Second, 3, 7);
            for (var width = Width.Scalar; width <= Width.Vector256; width++)
            {
                var at = 8 + 4 * (int)width;
                masks[at] = LaneScan.NonZero(width, First);
                masks[at + 1] = LaneScan.Positive(width, First);
                masks[at + 2] = LaneScan.Differ(width, First, Second);
                var folded = LanesOut + 64 * (8 + (int)width);
                LaneMath.Copy(First, folded);
                masks[at + 3] = CommitFold.Lane(width, folded, Second, Floor, Ceiling, SelectedRows);
            }

            var lanes = LanesOut;
            LaneMath.Select(SelectedRows, First, Second, lanes);
            LaneMath.Add(First, Second, lanes + 64);
            LaneMath.AddSaturate(First, Second, lanes + 128);
            LaneMath.Clamp(First, Floor, Ceiling, lanes + 192);
            StatLaw.Rescale(First, 1, 1000, lanes + 256);
            StatLaw.Rescale(First, 1000, 1, lanes + 320);
            StatLaw.Cap(First, Second, lanes + 384);
            StatLaw.Added(First, Constant, lanes + 448);
        }
    }

    public sealed unsafe class BurstLaneLawTests
    {
        static readonly string[] MaskNames =
        {
            "Mask.Positive", "Mask.NonZero", "Mask.EqualTo", "Mask.Differ", "Mask.Less", "Mask.Greater", "Mask.Below", "StatLaw.Below",
            "LaneScan.NonZero scalar", "LaneScan.Positive scalar", "LaneScan.Differ scalar", "CommitFold.Lane changed scalar",
            "LaneScan.NonZero 128", "LaneScan.Positive 128", "LaneScan.Differ 128", "CommitFold.Lane changed 128",
            "LaneScan.NonZero 256", "LaneScan.Positive 256", "LaneScan.Differ 256", "CommitFold.Lane changed 256",
        };

        static readonly string[] LaneNames =
        {
            "LaneMath.Select", "LaneMath.Add", "LaneMath.AddSaturate", "LaneMath.Clamp", "StatLaw.Rescale up", "StatLaw.Rescale down", "StatLaw.Cap", "StatLaw.Added",
            "CommitFold.Lane values scalar", "CommitFold.Lane values 128", "CommitFold.Lane values 256",
        };

        ulong seed = 0x9E3779B97F4A7C15ul;

        int NextInputValue()
        {
            seed ^= seed << 13;
            seed ^= seed >> 7;
            seed ^= seed << 17;
            switch ((int)(seed >> 61))
            {
                case 0: return 0;
                case 1: return int.MaxValue - (int)(seed & 3);
                case 2: return int.MinValue + (int)(seed & 3);
                case 3: return (int)(seed & 255) - 128;
                default: return (int)seed;
            }
        }

        [Test]
        public void Every_lane_helper_gives_the_same_bits_in_Burst_and_managed()
        {
            var first = new int[64];
            var second = new int[64];
            var floor = new int[64];
            var ceiling = new int[64];
            var burstMasks = new ulong[LaneHelpersJob.MaskCount];
            var managedMasks = new ulong[LaneHelpersJob.MaskCount];
            var burstLanes = new int[64 * LaneHelpersJob.LaneCount];
            var managedLanes = new int[64 * LaneHelpersJob.LaneCount];
            for (var round = 0; round < 64; round++)
            {
                for (var row = 0; row < 64; row++)
                {
                    first[row] = NextInputValue();
                    second[row] = (row & 3) == 0 ? first[row] : NextInputValue();
                    floor[row] = NextInputValue();
                    ceiling[row] = NextInputValue();
                }

                var selectedRows = ((ulong)(uint)NextInputValue() << 32) | (uint)NextInputValue();
                var constant = first[NextInputValue() & 63];
                var burstRanAs = SvProbe.Unseen;
                var managedRanAs = SvProbe.Unseen;
                fixed (int* firstLane = first, secondLane = second, floorLane = floor, ceilingLane = ceiling, burstLaneOut = burstLanes, managedLaneOut = managedLanes)
                fixed (ulong* burstMaskOut = burstMasks, managedMaskOut = managedMasks)
                {
                    var job = new LaneHelpersJob { First = firstLane, Second = secondLane, Floor = floorLane, Ceiling = ceilingLane, SelectedRows = selectedRows, Constant = constant };
                    job.MasksOut = burstMaskOut;
                    job.LanesOut = burstLaneOut;
                    job.RanAs = &burstRanAs;
                    job.Run();
                    job.MasksOut = managedMaskOut;
                    job.LanesOut = managedLaneOut;
                    job.RanAs = &managedRanAs;
                    job.Execute();
                }

                Assert.That(burstRanAs, Is.EqualTo(SvProbe.Burst), "the lane helper job ran as managed code, so this test compared managed with managed");
                Assert.That(managedRanAs, Is.EqualTo(SvProbe.Managed), "the direct Execute call must read Managed, otherwise the Burst witness proves nothing");
                for (var mask = 0; mask < LaneHelpersJob.MaskCount; mask++)
                {
                    Assert.That(burstMasks[mask], Is.EqualTo(managedMasks[mask]), $"round {round}: {MaskNames[mask]} differs between Burst and managed code");
                }

                for (var lane = 0; lane < LaneHelpersJob.LaneCount; lane++)
                {
                    for (var row = 0; row < 64; row++)
                    {
                        Assert.That(burstLanes[lane * 64 + row], Is.EqualTo(managedLanes[lane * 64 + row]), $"round {round}: {LaneNames[lane]} row {row} differs between Burst and managed code");
                    }
                }
            }
        }
    }
}
