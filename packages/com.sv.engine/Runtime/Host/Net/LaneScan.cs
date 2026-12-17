#if NET
using System.Runtime.CompilerServices;
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
#endif

namespace Sv.Host.Net
{
    public static unsafe class LaneScan
    {
#if NET
        static readonly Vector128<byte> MaskWeights = Vector128.Create(0x8040201008040201ul).AsByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static Vector128<byte> PackMask16(Vector128<int> m0, Vector128<int> m1, Vector128<int> m2, Vector128<int> m3)
        {
            var p01 = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(m0), m1);
            var p23 = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(m2), m3);
            return AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(p01), p23).AsByte();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        internal static ulong ReduceMask64(Vector128<byte> b0, Vector128<byte> b1, Vector128<byte> b2, Vector128<byte> b3)
        {
            var p01 = AdvSimd.Arm64.AddPairwise(b0 & MaskWeights, b1 & MaskWeights);
            var p23 = AdvSimd.Arm64.AddPairwise(b2 & MaskWeights, b3 & MaskWeights);
            var q = AdvSimd.Arm64.AddPairwise(p01, p23);
            return AdvSimd.Arm64.AddPairwise(q, q).AsUInt64().ToScalar();
        }
#endif

        public static ulong NonZero(Width width, int* lane)
        {
#if NET
            if (width == Width.Vector256)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)(Vector256.Equals(Vector256.Load(lane + at), Vector256<int>.Zero).ExtractMostSignificantBits() ^ 0xFFu) << at;
                }

                return mask;
            }

            if (width == Width.Vector128)
            {
                if (AdvSimd.Arm64.IsSupported)
                {
                    var z = Vector128<int>.Zero;
                    var b0 = PackMask16(Vector128.Equals(Vector128.Load(lane), z), Vector128.Equals(Vector128.Load(lane + 4), z), Vector128.Equals(Vector128.Load(lane + 8), z), Vector128.Equals(Vector128.Load(lane + 12), z));
                    var b1 = PackMask16(Vector128.Equals(Vector128.Load(lane + 16), z), Vector128.Equals(Vector128.Load(lane + 20), z), Vector128.Equals(Vector128.Load(lane + 24), z), Vector128.Equals(Vector128.Load(lane + 28), z));
                    var b2 = PackMask16(Vector128.Equals(Vector128.Load(lane + 32), z), Vector128.Equals(Vector128.Load(lane + 36), z), Vector128.Equals(Vector128.Load(lane + 40), z), Vector128.Equals(Vector128.Load(lane + 44), z));
                    var b3 = PackMask16(Vector128.Equals(Vector128.Load(lane + 48), z), Vector128.Equals(Vector128.Load(lane + 52), z), Vector128.Equals(Vector128.Load(lane + 56), z), Vector128.Equals(Vector128.Load(lane + 60), z));
                    return ReduceMask64(b0, b1, b2, b3) ^ ulong.MaxValue;
                }

                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)(Vector128.Equals(Vector128.Load(lane + at), Vector128<int>.Zero).ExtractMostSignificantBits() ^ 0xFu) << at;
                }

                return mask;
            }
#endif
            return NonZeroScalar(lane);
        }

        public static ulong NonZeroScalar(int* lane)
        {
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = lane[row] != 0 ? (byte)1 : (byte)0;
            }

            return Mask.Pack(flags);
        }

        public static ulong Positive(Width width, int* lane)
        {
#if NET
            if (width == Width.Vector256)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.GreaterThan(Vector256.Load(lane + at), Vector256<int>.Zero).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (width == Width.Vector128)
            {
                if (AdvSimd.Arm64.IsSupported)
                {
                    var z = Vector128<int>.Zero;
                    var b0 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane), z), Vector128.GreaterThan(Vector128.Load(lane + 4), z), Vector128.GreaterThan(Vector128.Load(lane + 8), z), Vector128.GreaterThan(Vector128.Load(lane + 12), z));
                    var b1 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 16), z), Vector128.GreaterThan(Vector128.Load(lane + 20), z), Vector128.GreaterThan(Vector128.Load(lane + 24), z), Vector128.GreaterThan(Vector128.Load(lane + 28), z));
                    var b2 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 32), z), Vector128.GreaterThan(Vector128.Load(lane + 36), z), Vector128.GreaterThan(Vector128.Load(lane + 40), z), Vector128.GreaterThan(Vector128.Load(lane + 44), z));
                    var b3 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 48), z), Vector128.GreaterThan(Vector128.Load(lane + 52), z), Vector128.GreaterThan(Vector128.Load(lane + 56), z), Vector128.GreaterThan(Vector128.Load(lane + 60), z));
                    return ReduceMask64(b0, b1, b2, b3);
                }

                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.GreaterThan(Vector128.Load(lane + at), Vector128<int>.Zero).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            return PositiveScalar(lane);
        }

        public static ulong PositiveScalar(int* lane)
        {
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = lane[row] > 0 ? (byte)1 : (byte)0;
            }

            return Mask.Pack(flags);
        }

        public static ulong Differ(Width width, int* first, int* second)
        {
#if NET
            if (width == Width.Vector256)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)(Vector256.Equals(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() ^ 0xFFu) << at;
                }

                return mask;
            }

            if (width == Width.Vector128)
            {
                if (AdvSimd.Arm64.IsSupported)
                {
                    var b0 = PackMask16(Vector128.Equals(Vector128.Load(first), Vector128.Load(second)), Vector128.Equals(Vector128.Load(first + 4), Vector128.Load(second + 4)), Vector128.Equals(Vector128.Load(first + 8), Vector128.Load(second + 8)), Vector128.Equals(Vector128.Load(first + 12), Vector128.Load(second + 12)));
                    var b1 = PackMask16(Vector128.Equals(Vector128.Load(first + 16), Vector128.Load(second + 16)), Vector128.Equals(Vector128.Load(first + 20), Vector128.Load(second + 20)), Vector128.Equals(Vector128.Load(first + 24), Vector128.Load(second + 24)), Vector128.Equals(Vector128.Load(first + 28), Vector128.Load(second + 28)));
                    var b2 = PackMask16(Vector128.Equals(Vector128.Load(first + 32), Vector128.Load(second + 32)), Vector128.Equals(Vector128.Load(first + 36), Vector128.Load(second + 36)), Vector128.Equals(Vector128.Load(first + 40), Vector128.Load(second + 40)), Vector128.Equals(Vector128.Load(first + 44), Vector128.Load(second + 44)));
                    var b3 = PackMask16(Vector128.Equals(Vector128.Load(first + 48), Vector128.Load(second + 48)), Vector128.Equals(Vector128.Load(first + 52), Vector128.Load(second + 52)), Vector128.Equals(Vector128.Load(first + 56), Vector128.Load(second + 56)), Vector128.Equals(Vector128.Load(first + 60), Vector128.Load(second + 60)));
                    return ReduceMask64(b0, b1, b2, b3) ^ ulong.MaxValue;
                }

                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)(Vector128.Equals(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() ^ 0xFu) << at;
                }

                return mask;
            }
#endif
            return DifferScalar(first, second);
        }

        public static ulong DifferScalar(int* first, int* second)
        {
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] != second[row] ? (byte)1 : (byte)0;
            }

            return Mask.Pack(flags);
        }

        public static void Broadcast(Width width, int* lane, int value)
        {
#if NET
            if (width == Width.Vector256)
            {
                var filled = Vector256.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    filled.Store(lane + at);
                }

                return;
            }

            if (width == Width.Vector128)
            {
                var filled = Vector128.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    filled.Store(lane + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                lane[row] = value;
            }
        }
    }
}
