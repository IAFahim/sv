using System.Globalization;
using Sv.Rules;

namespace Sv.Laws.Tests;

public sealed class ScaledZeroAuthoringLaws
{
    const string Empty = """{"schema":1,"rows":[]}""";

    static PackSource Source(int scale, string value)
    {
        string s = scale.ToString(CultureInfo.InvariantCulture);
        return new PackSource(
            $$"""{"schema":1,"nextLane":2,"rows":[{"id":0,"name":"Stamina","class":"stat","scale":{{s}},"default":{{value}}},{"id":1,"name":"Charge","class":"intrinsic","scale":{{s}},"default":{{value}}}]}""",
            Empty, Empty, Empty);
    }

    public static IEnumerable<object[]> ZeroForms()
    {
        for (int scale = 1; scale <= 1_000_000; scale *= 10)
            foreach (string zero in new[] { "0e-8", "-0.0E-8", "0.000e-8" })
                yield return new object[] { scale, zero };
    }

    [Theory]
    [MemberData(nameof(ZeroForms))]
    public void EquivalentAuthoredZeroValuesCompileToTheSameCanonicalPack(int scale, string zero)
    {
        var canonical = PackCompiler.Compile(Source(scale, "0"));
        Assert.True(canonical.Value != null, string.Join("\n", canonical.Diagnostics));
        var authored = PackCompiler.Compile(Source(scale, zero));
        Assert.True(authored.Value != null, string.Join("\n", authored.Diagnostics));
        Assert.Equal(0, Assert.Single(authored.Value!.Schema.Stats).IntDefault);
        Assert.Equal(0, Assert.Single(authored.Value.Schema.Intrinsics).IntDefault);
        Assert.Equal(canonical.Value!.Hash, authored.Value.Hash);
        var written = PackWriter.Write(authored.Value.Pack);
        Assert.Equal(PackWriter.Write(canonical.Value.Pack).Values, written.Values);
        var reread = PackCompiler.Compile(written);
        Assert.NotNull(reread.Value);
        Assert.Equal(canonical.Value.Hash, reread.Value!.Hash);
    }

    [Theory]
    [InlineData(1, 0)]
    [InlineData(10, 1)]
    [InlineData(100, 2)]
    [InlineData(1000, 3)]
    [InlineData(10000, 4)]
    [InlineData(100000, 5)]
    [InlineData(1000000, 6)]
    public void NonzeroExactAndSubStepDecimalContractsAreUnchanged(int scale, int power)
    {
        string exponent = power.ToString(CultureInfo.InvariantCulture);
        string tiny = (power + 1).ToString(CultureInfo.InvariantCulture);
        var exact = PackCompiler.Compile(Source(scale, "1e-" + exponent));
        Assert.NotNull(exact.Value);
        Assert.Equal(1, Assert.Single(exact.Value!.Schema.Stats).IntDefault);
        Assert.Equal(1, Assert.Single(exact.Value.Schema.Intrinsics).IntDefault);
        var negative = PackCompiler.Compile(Source(scale, "-1e-" + exponent));
        Assert.NotNull(negative.Value);
        Assert.Equal(-1, Assert.Single(negative.Value!.Schema.Stats).IntDefault);
        Assert.Equal(-1, Assert.Single(negative.Value.Schema.Intrinsics).IntDefault);
        foreach (string inexact in new[] { "1e-" + tiny, "-1e-" + tiny })
        {
            var refused = PackCompiler.Compile(Source(scale, inexact));
            Assert.Null(refused.Value);
            Assert.Contains(refused.Diagnostics, d => d.Code == DiagnosticCode.NotExact);
        }
    }
}
