using System.Text.Json;

namespace Sv.Columns.Tests;

public sealed class PackJsonGrammarTests
{
    [Fact]
    public void EveryUnescapedControlCharacterInAStringIsAJsonError()
    {
        for (var code = 0; code < 32; code++)
        {
            Reject(GamePack("A", "A" + (char)code + "> 0"));
        }
    }

    [Fact]
    public void EveryUnicodeEscapeRequiresFourAsciiHexDigits()
    {
        for (var digit = 0; digit < 4; digit++)
        {
            for (var code = 0; code < 128; code++)
            {
                var wrong = (char)code;
                if (char.IsAsciiHexDigit(wrong)) continue;
                var hex = "0041".ToCharArray();
                hex[digit] = wrong;
                Reject(GamePack("\\u" + new string(hex), "A > 0"));
            }

            foreach (var wrong in new[] { '\u00a0', '\u0661', '\uff10', '\uff21' })
            {
                var hex = "0041".ToCharArray();
                hex[digit] = wrong;
                Reject(GamePack("\\u" + new string(hex), "A > 0"));
            }
        }
    }

    [Fact]
    public void OnlyJsonWhitespaceIsAcceptedBetweenTokens()
    {
        for (var code = 0; code <= char.MaxValue; code++)
        {
            var space = (char)code;
            if (!char.IsWhiteSpace(space) || space is ' ' or '\t' or '\r' or '\n') continue;
            Reject(GamePack("A", "A > 0", space.ToString()));
        }
    }

    [Theory]
    [InlineData("A", "A > 0", "")]
    [InlineData("A", "A\\t> 0", "")]
    [InlineData("A", "A\\n> 0", "")]
    [InlineData("A", "A\\r> 0", "")]
    [InlineData("A", "A\\f> 0", "")]
    [InlineData("A", "A\\u000b> 0", "")]
    [InlineData("\\u004A", "J > 0", "")]
    [InlineData("\\u004a", "J > 0", "")]
    [InlineData("A", "A > 0", " \t\r\n")]
    public void StandardWhitespaceAndEscapesPreserveGameState(string lane, string condition, string prefix)
    {
        var json = GamePack(lane, condition, prefix);
        using var parsed = JsonDocument.Parse(json);
        using var pack = PackJson.Read(json).Compile();
        using var world = new ColumnWorld(pack, 64);
        var unit = world.Spawn(pack.Template("unit"));
        world.Step();
        Assert.True(world.Event(unit, pack.Event("Ready")));
        var start = Assert.Single(pack.Source.Timelines.Starts);
        Assert.Equal("Ready", start.Event);
        Assert.Equal("Retreat", start.Timeline);
    }

    static void Reject(string json)
    {
        Assert.ThrowsAny<JsonException>(() => { using var parsed = JsonDocument.Parse(json); });
        var error = Assert.Throws<PackException>(() => PackJson.Read(json));
        Assert.Contains("json line", error.Message);
    }

    static string GamePack(string lane, string condition, string prefix = "") => prefix
        + "{\"lanes\":[{\"name\":\"" + lane + "\",\"default\":20}],\"channels\":[\"Tick\"],\"templates\":[{\"name\":\"unit\"}],\"rules\":[{\"event\":{\"name\":\"Ready\",\"enter\":\"" + condition + "\"}}],\"timelines\":{\"starts\":[{\"event\":\"Ready\",\"timeline\":\"Retreat\"}]}}";
}
