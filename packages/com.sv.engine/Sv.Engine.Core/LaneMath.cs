using System.Runtime.CompilerServices;
#if NET
using System.Runtime.Intrinsics;
using System.Runtime.Intrinsics.Arm;
using System.Runtime.Intrinsics.X86;
#endif

namespace Sv
{
    public static unsafe class Mask
    {
        public const ulong PackMultiplier = 0x0102040810204080ul;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong PackEight(ulong flagBytes) => (flagBytes * PackMultiplier) >> 56;

        public static ulong Pack(byte* flags)
        {
            var words = (ulong*)flags;
            var mask = 0ul;
            for (var group = 0; group < 8; group++)
            {
                mask |= PackEight(words[group]) << (group << 3);
            }

            return mask;
        }

#if NET
        static readonly Vector128<byte> MaskWeights = Vector128.Create(0x8040201008040201ul).AsByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static Vector128<byte> PackMask16(Vector128<int> m0, Vector128<int> m1, Vector128<int> m2, Vector128<int> m3)
        {
            var p01 = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(m0), m1);
            var p23 = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(m2), m3);
            return AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(p01), p23).AsByte();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong ReduceMask64(Vector128<byte> b0, Vector128<byte> b1, Vector128<byte> b2, Vector128<byte> b3)
        {
            var p01 = AdvSimd.Arm64.AddPairwise(b0 & MaskWeights, b1 & MaskWeights);
            var p23 = AdvSimd.Arm64.AddPairwise(b2 & MaskWeights, b3 & MaskWeights);
            var q = AdvSimd.Arm64.AddPairwise(p01, p23);
            return AdvSimd.Arm64.AddPairwise(q, q).AsUInt64().ToScalar();
        }
#endif

        public static ulong Positive(int* lane)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.GreaterThan(Vector256.Load(lane + at), Vector256<int>.Zero).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var z = Vector128<int>.Zero;
                var b0 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane), z), Vector128.GreaterThan(Vector128.Load(lane + 4), z), Vector128.GreaterThan(Vector128.Load(lane + 8), z), Vector128.GreaterThan(Vector128.Load(lane + 12), z));
                var b1 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 16), z), Vector128.GreaterThan(Vector128.Load(lane + 20), z), Vector128.GreaterThan(Vector128.Load(lane + 24), z), Vector128.GreaterThan(Vector128.Load(lane + 28), z));
                var b2 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 32), z), Vector128.GreaterThan(Vector128.Load(lane + 36), z), Vector128.GreaterThan(Vector128.Load(lane + 40), z), Vector128.GreaterThan(Vector128.Load(lane + 44), z));
                var b3 = PackMask16(Vector128.GreaterThan(Vector128.Load(lane + 48), z), Vector128.GreaterThan(Vector128.Load(lane + 52), z), Vector128.GreaterThan(Vector128.Load(lane + 56), z), Vector128.GreaterThan(Vector128.Load(lane + 60), z));
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.GreaterThan(Vector128.Load(lane + at), Vector128<int>.Zero).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = lane[row] > 0 ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong NonZero(int* lane)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)(Vector256.Equals(Vector256.Load(lane + at), Vector256<int>.Zero).ExtractMostSignificantBits() ^ 0xFFu) << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var z = Vector128<int>.Zero;
                var b0 = PackMask16(Vector128.Equals(Vector128.Load(lane), z), Vector128.Equals(Vector128.Load(lane + 4), z), Vector128.Equals(Vector128.Load(lane + 8), z), Vector128.Equals(Vector128.Load(lane + 12), z));
                var b1 = PackMask16(Vector128.Equals(Vector128.Load(lane + 16), z), Vector128.Equals(Vector128.Load(lane + 20), z), Vector128.Equals(Vector128.Load(lane + 24), z), Vector128.Equals(Vector128.Load(lane + 28), z));
                var b2 = PackMask16(Vector128.Equals(Vector128.Load(lane + 32), z), Vector128.Equals(Vector128.Load(lane + 36), z), Vector128.Equals(Vector128.Load(lane + 40), z), Vector128.Equals(Vector128.Load(lane + 44), z));
                var b3 = PackMask16(Vector128.Equals(Vector128.Load(lane + 48), z), Vector128.Equals(Vector128.Load(lane + 52), z), Vector128.Equals(Vector128.Load(lane + 56), z), Vector128.Equals(Vector128.Load(lane + 60), z));
                return ReduceMask64(b0, b1, b2, b3) ^ ulong.MaxValue;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)(Vector128.Equals(Vector128.Load(lane + at), Vector128<int>.Zero).ExtractMostSignificantBits() ^ 0xFu) << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = lane[row] != 0 ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong EqualTo(int* lane, int value)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                var wanted = Vector256.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.Equals(Vector256.Load(lane + at), wanted).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var w = Vector128.Create(value);
                var b0 = PackMask16(Vector128.Equals(Vector128.Load(lane), w), Vector128.Equals(Vector128.Load(lane + 4), w), Vector128.Equals(Vector128.Load(lane + 8), w), Vector128.Equals(Vector128.Load(lane + 12), w));
                var b1 = PackMask16(Vector128.Equals(Vector128.Load(lane + 16), w), Vector128.Equals(Vector128.Load(lane + 20), w), Vector128.Equals(Vector128.Load(lane + 24), w), Vector128.Equals(Vector128.Load(lane + 28), w));
                var b2 = PackMask16(Vector128.Equals(Vector128.Load(lane + 32), w), Vector128.Equals(Vector128.Load(lane + 36), w), Vector128.Equals(Vector128.Load(lane + 40), w), Vector128.Equals(Vector128.Load(lane + 44), w));
                var b3 = PackMask16(Vector128.Equals(Vector128.Load(lane + 48), w), Vector128.Equals(Vector128.Load(lane + 52), w), Vector128.Equals(Vector128.Load(lane + 56), w), Vector128.Equals(Vector128.Load(lane + 60), w));
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                var wanted = Vector128.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.Equals(Vector128.Load(lane + at), wanted).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = lane[row] == value ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong Differ(int* first, int* second)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)(Vector256.Equals(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() ^ 0xFFu) << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var b0 = PackMask16(Vector128.Equals(Vector128.Load(first), Vector128.Load(second)), Vector128.Equals(Vector128.Load(first + 4), Vector128.Load(second + 4)), Vector128.Equals(Vector128.Load(first + 8), Vector128.Load(second + 8)), Vector128.Equals(Vector128.Load(first + 12), Vector128.Load(second + 12)));
                var b1 = PackMask16(Vector128.Equals(Vector128.Load(first + 16), Vector128.Load(second + 16)), Vector128.Equals(Vector128.Load(first + 20), Vector128.Load(second + 20)), Vector128.Equals(Vector128.Load(first + 24), Vector128.Load(second + 24)), Vector128.Equals(Vector128.Load(first + 28), Vector128.Load(second + 28)));
                var b2 = PackMask16(Vector128.Equals(Vector128.Load(first + 32), Vector128.Load(second + 32)), Vector128.Equals(Vector128.Load(first + 36), Vector128.Load(second + 36)), Vector128.Equals(Vector128.Load(first + 40), Vector128.Load(second + 40)), Vector128.Equals(Vector128.Load(first + 44), Vector128.Load(second + 44)));
                var b3 = PackMask16(Vector128.Equals(Vector128.Load(first + 48), Vector128.Load(second + 48)), Vector128.Equals(Vector128.Load(first + 52), Vector128.Load(second + 52)), Vector128.Equals(Vector128.Load(first + 56), Vector128.Load(second + 56)), Vector128.Equals(Vector128.Load(first + 60), Vector128.Load(second + 60)));
                return ReduceMask64(b0, b1, b2, b3) ^ ulong.MaxValue;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)(Vector128.Equals(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() ^ 0xFu) << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] != second[row] ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong Less(int* first, int* second)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.LessThan(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var b0 = PackMask16(Vector128.LessThan(Vector128.Load(first), Vector128.Load(second)), Vector128.LessThan(Vector128.Load(first + 4), Vector128.Load(second + 4)), Vector128.LessThan(Vector128.Load(first + 8), Vector128.Load(second + 8)), Vector128.LessThan(Vector128.Load(first + 12), Vector128.Load(second + 12)));
                var b1 = PackMask16(Vector128.LessThan(Vector128.Load(first + 16), Vector128.Load(second + 16)), Vector128.LessThan(Vector128.Load(first + 20), Vector128.Load(second + 20)), Vector128.LessThan(Vector128.Load(first + 24), Vector128.Load(second + 24)), Vector128.LessThan(Vector128.Load(first + 28), Vector128.Load(second + 28)));
                var b2 = PackMask16(Vector128.LessThan(Vector128.Load(first + 32), Vector128.Load(second + 32)), Vector128.LessThan(Vector128.Load(first + 36), Vector128.Load(second + 36)), Vector128.LessThan(Vector128.Load(first + 40), Vector128.Load(second + 40)), Vector128.LessThan(Vector128.Load(first + 44), Vector128.Load(second + 44)));
                var b3 = PackMask16(Vector128.LessThan(Vector128.Load(first + 48), Vector128.Load(second + 48)), Vector128.LessThan(Vector128.Load(first + 52), Vector128.Load(second + 52)), Vector128.LessThan(Vector128.Load(first + 56), Vector128.Load(second + 56)), Vector128.LessThan(Vector128.Load(first + 60), Vector128.Load(second + 60)));
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.LessThan(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] < second[row] ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong Greater(int* first, int* second)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.GreaterThan(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var b0 = PackMask16(Vector128.GreaterThan(Vector128.Load(first), Vector128.Load(second)), Vector128.GreaterThan(Vector128.Load(first + 4), Vector128.Load(second + 4)), Vector128.GreaterThan(Vector128.Load(first + 8), Vector128.Load(second + 8)), Vector128.GreaterThan(Vector128.Load(first + 12), Vector128.Load(second + 12)));
                var b1 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 16), Vector128.Load(second + 16)), Vector128.GreaterThan(Vector128.Load(first + 20), Vector128.Load(second + 20)), Vector128.GreaterThan(Vector128.Load(first + 24), Vector128.Load(second + 24)), Vector128.GreaterThan(Vector128.Load(first + 28), Vector128.Load(second + 28)));
                var b2 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 32), Vector128.Load(second + 32)), Vector128.GreaterThan(Vector128.Load(first + 36), Vector128.Load(second + 36)), Vector128.GreaterThan(Vector128.Load(first + 40), Vector128.Load(second + 40)), Vector128.GreaterThan(Vector128.Load(first + 44), Vector128.Load(second + 44)));
                var b3 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 48), Vector128.Load(second + 48)), Vector128.GreaterThan(Vector128.Load(first + 52), Vector128.Load(second + 52)), Vector128.GreaterThan(Vector128.Load(first + 56), Vector128.Load(second + 56)), Vector128.GreaterThan(Vector128.Load(first + 60), Vector128.Load(second + 60)));
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.GreaterThan(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] > second[row] ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong Below(int* value, int* whole, int numerator, int denominator)
        {
#if NET
            if (Avx2.IsSupported)
            {
                var mask = 0ul;
                var down = Vector256.Create(denominator);
                var up = Vector256.Create(numerator);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    var parts = Vector256.Load(value + at);
                    var wholes = Vector256.Load(whole + at);
                    var evenRows = Avx2.CompareGreaterThan(Avx2.Multiply(wholes, up), Avx2.Multiply(parts, down));
                    var oddParts = Avx2.ShiftRightLogical(parts.AsInt64(), 32).AsInt32();
                    var oddWholes = Avx2.ShiftRightLogical(wholes.AsInt64(), 32).AsInt32();
                    var oddRows = Avx2.CompareGreaterThan(Avx2.Multiply(oddWholes, up), Avx2.Multiply(oddParts, down));
                    mask |= (ulong)Avx2.Blend(evenRows.AsInt32(), oddRows.AsInt32(), 0xAA).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var down = Vector128.Create(denominator);
                var up = Vector128.Create(numerator);
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    var parts = Vector128.Load(value + at);
                    var wholes = Vector128.Load(whole + at);
                    var lo = Vector128.GreaterThan(AdvSimd.MultiplyWideningLower(wholes.GetLower(), up.GetLower()), AdvSimd.MultiplyWideningLower(parts.GetLower(), down.GetLower()));
                    var hi = Vector128.GreaterThan(AdvSimd.MultiplyWideningUpper(wholes, up), AdvSimd.MultiplyWideningUpper(parts, down));
                    var cmp = AdvSimd.ExtractNarrowingUpper(AdvSimd.ExtractNarrowingLower(lo), hi);
                    mask |= (ulong)cmp.ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = (long)value[row] * denominator < (long)whole[row] * numerator ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong LessFloat(float* first, float* second)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.LessThan(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var b0 = PackMask16(Vector128.LessThan(Vector128.Load(first), Vector128.Load(second)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 4), Vector128.Load(second + 4)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 8), Vector128.Load(second + 8)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 12), Vector128.Load(second + 12)).AsInt32());
                var b1 = PackMask16(Vector128.LessThan(Vector128.Load(first + 16), Vector128.Load(second + 16)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 20), Vector128.Load(second + 20)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 24), Vector128.Load(second + 24)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 28), Vector128.Load(second + 28)).AsInt32());
                var b2 = PackMask16(Vector128.LessThan(Vector128.Load(first + 32), Vector128.Load(second + 32)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 36), Vector128.Load(second + 36)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 40), Vector128.Load(second + 40)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 44), Vector128.Load(second + 44)).AsInt32());
                var b3 = PackMask16(Vector128.LessThan(Vector128.Load(first + 48), Vector128.Load(second + 48)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 52), Vector128.Load(second + 52)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 56), Vector128.Load(second + 56)).AsInt32(), Vector128.LessThan(Vector128.Load(first + 60), Vector128.Load(second + 60)).AsInt32());
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.LessThan(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] < second[row] ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }

        public static ulong GreaterFloat(float* first, float* second)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    mask |= (ulong)Vector256.GreaterThan(Vector256.Load(first + at), Vector256.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }

            if (AdvSimd.Arm64.IsSupported)
            {
                var b0 = PackMask16(Vector128.GreaterThan(Vector128.Load(first), Vector128.Load(second)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 4), Vector128.Load(second + 4)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 8), Vector128.Load(second + 8)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 12), Vector128.Load(second + 12)).AsInt32());
                var b1 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 16), Vector128.Load(second + 16)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 20), Vector128.Load(second + 20)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 24), Vector128.Load(second + 24)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 28), Vector128.Load(second + 28)).AsInt32());
                var b2 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 32), Vector128.Load(second + 32)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 36), Vector128.Load(second + 36)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 40), Vector128.Load(second + 40)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 44), Vector128.Load(second + 44)).AsInt32());
                var b3 = PackMask16(Vector128.GreaterThan(Vector128.Load(first + 48), Vector128.Load(second + 48)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 52), Vector128.Load(second + 52)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 56), Vector128.Load(second + 56)).AsInt32(), Vector128.GreaterThan(Vector128.Load(first + 60), Vector128.Load(second + 60)).AsInt32());
                return ReduceMask64(b0, b1, b2, b3);
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var mask = 0ul;
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    mask |= (ulong)Vector128.GreaterThan(Vector128.Load(first + at), Vector128.Load(second + at)).ExtractMostSignificantBits() << at;
                }

                return mask;
            }
#endif
            var flags = stackalloc byte[Lanes.Rows];
            for (var row = 0; row < Lanes.Rows; row++)
            {
                flags[row] = first[row] > second[row] ? (byte)1 : (byte)0;
            }

            return Pack(flags);
        }
    }

    public static unsafe class LaneMath
    {
        public static void Fill(int* lane, int value)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var broadcast = Vector256.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    broadcast.Store(lane + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var broadcast = Vector128.Create(value);
                for (var at = 0; at < Lanes.Rows; at += 16)
                {
                    broadcast.Store(lane + at);
                    broadcast.Store(lane + at + 4);
                    broadcast.Store(lane + at + 8);
                    broadcast.Store(lane + at + 12);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                lane[row] = value;
            }
        }

        public static void FillWords(ulong* lane, ulong value)
        {
            for (var word = 0; word < Lanes.Words; word++)
            {
                lane[word] = value;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Copy(void* source, void* destination) => Memory.Copy(source, destination, (nuint)Lanes.Bytes);

        public static void Select(ulong mask, int* whenSet, int* whenClear, int* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var rowBits = Vector256.Create(1, 2, 4, 8, 16, 32, 64, 128);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    var chosen = Vector256.Equals(Vector256.Create((int)(mask >> at) & 0xFF) & rowBits, rowBits);
                    Vector256.ConditionalSelect(chosen, Vector256.Load(whenSet + at), Vector256.Load(whenClear + at)).Store(output + at);
                }

                return;
            }
            if (Vector128.IsHardwareAccelerated)
            {
                var rowBits = Vector128.Create(1, 2, 4, 8);
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    var chosen = Vector128.Equals(Vector128.Create((int)(mask >> at) & 0xF) & rowBits, rowBits);
                    Vector128.ConditionalSelect(chosen, Vector128.Load(whenSet + at), Vector128.Load(whenClear + at)).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = ((mask >> row) & 1ul) != 0ul ? whenSet[row] : whenClear[row];
            }
        }

        public static void Add(int* first, int* second, int* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    (Vector256.Load(first + at) + Vector256.Load(second + at)).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 16)
                {
                    (Vector128.Load(first + at) + Vector128.Load(second + at)).Store(output + at);
                    (Vector128.Load(first + at + 4) + Vector128.Load(second + at + 4)).Store(output + at + 4);
                    (Vector128.Load(first + at + 8) + Vector128.Load(second + at + 8)).Store(output + at + 8);
                    (Vector128.Load(first + at + 12) + Vector128.Load(second + at + 12)).Store(output + at + 12);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = unchecked(first[row] + second[row]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int AddSaturate(int first, int second)
        {
            var sum = unchecked(first + second);
            return ((first ^ sum) & (second ^ sum)) < 0 ? (first >> 31) ^ int.MaxValue : sum;
        }

        public static void AddSaturate(int* first, int* second, int* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var top = Vector256.Create(int.MaxValue);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    var a = Vector256.Load(first + at);
                    var b = Vector256.Load(second + at);
                    var sum = a + b;
                    var overflow = Vector256.LessThan((a ^ sum) & (b ^ sum), Vector256<int>.Zero);
                    Vector256.ConditionalSelect(overflow, Vector256.ShiftRightArithmetic(a, 31) ^ top, sum).Store(output + at);
                }

                return;
            }

            if (AdvSimd.IsSupported)
            {
                for (var at = 0; at < Lanes.Rows; at += 16)
                {
                    AdvSimd.AddSaturate(Vector128.Load(first + at), Vector128.Load(second + at)).Store(output + at);
                    AdvSimd.AddSaturate(Vector128.Load(first + at + 4), Vector128.Load(second + at + 4)).Store(output + at + 4);
                    AdvSimd.AddSaturate(Vector128.Load(first + at + 8), Vector128.Load(second + at + 8)).Store(output + at + 8);
                    AdvSimd.AddSaturate(Vector128.Load(first + at + 12), Vector128.Load(second + at + 12)).Store(output + at + 12);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var top = Vector128.Create(int.MaxValue);
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    var a = Vector128.Load(first + at);
                    var b = Vector128.Load(second + at);
                    var sum = a + b;
                    var overflow = Vector128.LessThan((a ^ sum) & (b ^ sum), Vector128<int>.Zero);
                    Vector128.ConditionalSelect(overflow, Vector128.ShiftRightArithmetic(a, 31) ^ top, sum).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = AddSaturate(first[row], second[row]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Clamp(int value, int floor, int ceiling)
        {
            var low = floor < ceiling ? floor : ceiling;
            return value < low ? low : value > ceiling ? ceiling : value;
        }

        public static void Clamp(int* value, int* floor, int* ceiling, int* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    var high = Vector256.Load(ceiling + at);
                    var low = Vector256.Min(Vector256.Load(floor + at), high);
                    Vector256.Max(Vector256.Min(Vector256.Load(value + at), high), low).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    var high = Vector128.Load(ceiling + at);
                    var low = Vector128.Min(Vector128.Load(floor + at), high);
                    Vector128.Max(Vector128.Min(Vector128.Load(value + at), high), low).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = Clamp(value[row], floor[row], ceiling[row]);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int BoundOf(float value) =>
            float.IsNaN(value) ? 0 : value >= 2147483648.0f ? int.MaxValue : value < -2147483648.0f ? int.MinValue : unchecked((int)value);

        public static void BoundOf(float* value, int* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                var top = Vector256.Create(2147483648.0f);
                var bottom = Vector256.Create(-2147483648.0f);
                var max = Vector256.Create(int.MaxValue);
                var min = Vector256.Create(int.MinValue);
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    var v = Vector256.Load(value + at);
                    var truncated = Vector256.ConvertToInt32(v);
                    var number = Vector256.Equals(v, v).AsInt32();
                    var above = Vector256.GreaterThanOrEqual(v, top).AsInt32();
                    var below = Vector256.LessThan(v, bottom).AsInt32();
                    var bounded = Vector256.ConditionalSelect(above, max, Vector256.ConditionalSelect(below, min, truncated));
                    (bounded & number).Store(output + at);
                }

                return;
            }

            if (AdvSimd.IsSupported)
            {
                for (var at = 0; at < Lanes.Rows; at += 16)
                {
                    AdvSimd.ConvertToInt32RoundToZero(Vector128.Load(value + at)).Store(output + at);
                    AdvSimd.ConvertToInt32RoundToZero(Vector128.Load(value + at + 4)).Store(output + at + 4);
                    AdvSimd.ConvertToInt32RoundToZero(Vector128.Load(value + at + 8)).Store(output + at + 8);
                    AdvSimd.ConvertToInt32RoundToZero(Vector128.Load(value + at + 12)).Store(output + at + 12);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                var top = Vector128.Create(2147483648.0f);
                var bottom = Vector128.Create(-2147483648.0f);
                var max = Vector128.Create(int.MaxValue);
                var min = Vector128.Create(int.MinValue);
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    var v = Vector128.Load(value + at);
                    var truncated = Vector128.ConvertToInt32(v);
                    var number = Vector128.Equals(v, v).AsInt32();
                    var above = Vector128.GreaterThanOrEqual(v, top).AsInt32();
                    var below = Vector128.LessThan(v, bottom).AsInt32();
                    var bounded = Vector128.ConditionalSelect(above, max, Vector128.ConditionalSelect(below, min, truncated));
                    (bounded & number).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = BoundOf(value[row]);
            }
        }

        public static void ToFloat(int* value, float* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    Vector256.ConvertToSingle(Vector256.Load(value + at)).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    Vector128.ConvertToSingle(Vector128.Load(value + at)).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = value[row];
            }
        }

        public static void AddFloat(float* first, float* second, float* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    (Vector256.Load(first + at) + Vector256.Load(second + at)).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    (Vector128.Load(first + at) + Vector128.Load(second + at)).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = (float)(first[row] + second[row]);
            }
        }

        public static void SubtractFloat(float* first, float* second, float* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    (Vector256.Load(first + at) - Vector256.Load(second + at)).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    (Vector128.Load(first + at) - Vector128.Load(second + at)).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = (float)(first[row] - second[row]);
            }
        }

        public static void MultiplyFloat(float* first, float* second, float* output)
        {
#if NET
            if (Vector256.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 8)
                {
                    (Vector256.Load(first + at) * Vector256.Load(second + at)).Store(output + at);
                }

                return;
            }

            if (Vector128.IsHardwareAccelerated)
            {
                for (var at = 0; at < Lanes.Rows; at += 4)
                {
                    (Vector128.Load(first + at) * Vector128.Load(second + at)).Store(output + at);
                }

                return;
            }
#endif
            for (var row = 0; row < Lanes.Rows; row++)
            {
                output[row] = (float)(first[row] * second[row]);
            }
        }

        public static uint RowLevels(ulong* eventLane, int row)
        {
            var levels = 0u;
            for (var word = 0; word < Lanes.Words; word++)
            {
                levels |= (uint)((eventLane[word] >> row) & 1ul) << word;
            }

            return levels;
        }

        public static uint UsedWords(ulong* eventLane)
        {
            var used = 0u;
            for (var word = 0; word < Lanes.Words; word++)
            {
                used |= eventLane[word] != 0ul ? 1u << word : 0u;
            }

            return used;
        }

        public static uint RowLevels(ulong* eventLane, int row, uint usedWords)
        {
            var levels = 0u;
            while (usedWords != 0u)
            {
                var word = Bits.Tzcnt(usedWords);
                usedWords &= usedWords - 1u;
                levels |= (uint)((eventLane[word] >> row) & 1ul) << word;
            }

            return levels;
        }

        public static void SetRowLevels(ulong* eventLane, int row, uint levels)
        {
            var bit = 1ul << row;
            for (var word = 0; word < Lanes.Words; word++)
            {
                var set = ((levels >> word) & 1u) != 0u;
                eventLane[word] = set ? eventLane[word] | bit : eventLane[word] & ~bit;
            }
        }

        public static void BlendWords(ulong mask, ulong* whenSet, ulong* whenClear, ulong* output)
        {
            for (var word = 0; word < Lanes.Words; word++)
            {
                output[word] = (whenSet[word] & mask) | (whenClear[word] & ~mask);
            }
        }

        public static ulong DifferWords(ulong* first, ulong* second)
        {
            var differ = 0ul;
            for (var word = 0; word < Lanes.Words; word++)
            {
                differ |= first[word] ^ second[word];
            }

            return differ;
        }
    }
}
