using Sv.Rules;
using Sv.Rules.Emit;
using R = Sv.Rules.Reference;

namespace Sv.Laws.Tests;

public sealed class ChainTagCanonicalLaws
{
    const string Values = """{"schema":1,"nextLane":3,"rows":[{"id":0,"name":"Focus","class":"stat","default":0},{"id":1,"name":"Charge","class":"intrinsic","default":0},{"lane":2,"word":0,"name":"BlueReady","class":"event"},{"lane":2,"word":1,"name":"BrightReady","class":"event"},{"id":0,"name":"Bump","class":"channel","into":"Charge"}]}""";
    const string Empty = """{"schema":1,"rows":[]}""";
    const string Templates = """{"schema":1,"rows":[{"id":0,"name":"quiet"},{"id":1,"name":"lit","values":{"Charge":1}},{"id":2,"name":"focused","values":{"Focus":2}}]}""";
    const string First = """{"id":10,"name":"bright_charge","layer":"chain","tags":["bright"],"when":{"gt":["self.Charge",0]}}""";
    const string Second = """{"id":20,"name":"blue_focus","layer":"chain","tags":["blue","bright"],"when":{"gt":["self.Focus",0]}}""";
    const string Events = """{"id":30,"name":"blue_ready","layer":"event","event":"BlueReady","enter":{"any":"blue"}},{"id":40,"name":"bright_ready","layer":"event","event":"BrightReady","enter":{"any":"bright"}}""";
    const ulong OrderedHash = 0x3C375D28A8EA9AF9UL;

    static PackSource Source(bool reversed) => new(Values, "{\"schema\":1,\"rows\":[" +
        (reversed ? Second + "," + First : First + "," + Second) + "," + Events + "]}", Empty, Templates);

    static PackPlan Compile(PackSource source)
    {
        var result = PackCompiler.Compile(source);
        Assert.True(result.Value != null, string.Join("\n", result.Diagnostics));
        Assert.Empty(result.Diagnostics);
        return result.Value!;
    }

    static void EventsMatch(PackPlan plan)
    {
        var machine = new R.Interpreter(plan);
        var state = machine.NewWorld(4);
        var inputs = new R.FrameInputs().Spawn(0, 0).Spawn(1, 1).Spawn(2, 2);
        for (var frame = 0; frame < 5; frame++)
        {
            if (frame == 1)
            {
                inputs.StatOps.Add(new R.RefStatOp(R.StatOpKind.Add, 0, 0, 77, ShapeKind.Added, 2));
            }

            if (frame == 3)
            {
                inputs.StatOps.Add(new R.RefStatOp(R.StatOpKind.Remove, 0, 0, 77, ShapeKind.Added, 2));
            }

            var step = machine.Step(state, inputs);
            state = step.State;
            inputs = new R.FrameInputs();
            var active = frame is 1 or 2;
            Assert.Equal(active ? 2 : 0, state.Stat(0, 0));
            Assert.Equal(active, state.Event(0, 64));
            Assert.Equal(active, state.Event(0, 65));
            Assert.False(state.Event(1, 64));
            Assert.True(state.Event(1, 65));
            Assert.True(state.Event(2, 64));
            Assert.True(state.Event(2, 65));
            var expected = frame switch
            {
                0 => new[] { (64, 2, true), (65, 1, true), (65, 2, true) },
                1 => new[] { (64, 0, true), (65, 0, true) },
                3 => new[] { (64, 0, false), (65, 0, false) },
                _ => Array.Empty<(int, int, bool)>(),
            };
            Assert.Equal(expected, step.Events.Select(e => (e.Event, e.Slot, e.Entered)));
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ChainTagCanonicalizationKeepsStableRuleIdsAndEventMeaning(bool reversed)
    {
        var original = Compile(Source(reversed));
        var first = PackWriter.Write(original.Pack);
        var reread = Compile(first);
        var second = PackWriter.Write(reread.Pack);
        EventsMatch(original);
        EventsMatch(reread);
        Assert.Equal(new[] { 10, 20 }, original.Pack.Chains.Select(c => c.Id));
        Assert.Equal(new[] { 10, 20 }, reread.Pack.Chains.Select(c => c.Id));
        var ordered = PackWriter.Write(Compile(Source(false)).Pack);
        Assert.Equal(ordered.Values, first.Values);
        Assert.Equal(ordered.Rules, first.Rules);
        Assert.Equal(ordered.Cards, first.Cards);
        Assert.Equal(ordered.Templates, first.Templates);
        Assert.Equal(new[] { "bright", "blue" }, original.Schema.Tags);
        Assert.Equal(OrderedHash, original.Hash);
        Assert.Equal(OrderedHash, reread.Hash);
        Assert.Equal(first.Values, second.Values);
        Assert.Equal(first.Rules, second.Rules);
        Assert.Equal(first.Cards, second.Cards);
        Assert.Equal(first.Templates, second.Templates);
        var rawFiles = HostEmitter.Unity(original, "Sv.Kernels.ChainTags");
        var canonicalFiles = HostEmitter.Unity(reread, "Sv.Kernels.ChainTags");
        Assert.Equal(rawFiles.Count, canonicalFiles.Count);
        for (var i = 0; i < rawFiles.Count; i++)
        {
            Assert.Equal(rawFiles[i].Key, canonicalFiles[i].Key);
            if (rawFiles[i].Key != "Rules.map.txt")
            {
                Assert.Equal(rawFiles[i].Value, canonicalFiles[i].Value);
            }
        }
    }
}
