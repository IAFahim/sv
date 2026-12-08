using System;
using System.IO;
using System.Text;
using Sv.Pack;
using Sv.Rules;
using Xunit;

namespace ScenarioTests
{
    public sealed class PackBinaryTests
    {
        [Theory]
        [InlineData("reference")]
        [InlineData("lego")]
        public void Packed_bytes_match_the_binary_stream_format(string pack)
        {
            var plan = Packs.Plan(Path.Combine(Packs.RepositoryRoot, "packs", pack));
            Compare(plan, plan.Hash);
        }

        [Fact]
        public void Packed_section_sizes_count_utf8_bytes_not_characters()
        {
            var source = PackFolder.Read(Packs.ReferenceFolder);
            var renamed = new PackSource(source.Values, source.Rules, source.Cards,
                source.Templates.Replace("\"rifleman\"", "\"Málaga_戦士\"", StringComparison.Ordinal));
            var verified = PackCompiler.Compile(renamed);
            var plan = Assert.IsType<PackPlan>(verified.Value);
            Compare(plan, 0xFEDCBA9876543210ul);
        }

        static void Compare(PackPlan plan, ulong hash)
        {
            var canonical = PackWriter.Write(plan.Pack);
            using var expected = new MemoryStream();
            using var writer = new BinaryWriter(expected);
            writer.Write(new byte[] { (byte)'S', (byte)'V', (byte)'B', (byte)'1' });
            writer.Write(hash);
            foreach (var text in new[] { canonical.Values, canonical.Rules, canonical.Cards, canonical.Templates })
            {
                var bytes = Encoding.UTF8.GetBytes(text);
                writer.Write(bytes.Length);
                writer.Write(bytes);
            }

            var image = PackBinary.Write(plan.Pack, hash);
            Assert.Equal(expected.ToArray(), image);
            var unpacked = PackBinary.Read(image, out var storedHash);
            Assert.Equal(hash, storedHash);
            Assert.Equal(canonical.Values, unpacked.Values);
            Assert.Equal(canonical.Rules, unpacked.Rules);
            Assert.Equal(canonical.Cards, unpacked.Cards);
            Assert.Equal(canonical.Templates, unpacked.Templates);
        }
    }
}
