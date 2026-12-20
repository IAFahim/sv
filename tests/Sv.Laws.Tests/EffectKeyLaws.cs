namespace Sv.Laws.Tests;

public sealed class EffectKeyLaws
{
    static EffectFields AnyFields(Gen gen) =>
        new(gen.AnyInt(), gen.AnyInt(), (byte)gen.Below(256), (byte)gen.Below(256), (Origin)gen.Below(256), gen.AnyInt(), gen.EdgeOrAny(), gen.EdgeOrAny());

    static void SameFields(in EffectFields expected, in EffectFields actual)
    {
        Assert.Equal(expected.Target, actual.Target);
        Assert.Equal(expected.Source, actual.Source);
        Assert.Equal(expected.Kind, actual.Kind);
        Assert.Equal(expected.Channel, actual.Channel);
        Assert.Equal(expected.Origin, actual.Origin);
        Assert.Equal(expected.Depth, actual.Depth);
        Assert.Equal(expected.Amount, actual.Amount);
        Assert.Equal(expected.Hits, actual.Hits);
    }

    [Theory]
    [MemberData(nameof(Seeds.Many), MemberType = typeof(Seeds))]
    public void FieldsMaskToTheirWidthsAndUnpackGivesBackWhatPackTook(ulong seed)
    {
        var gen = new Gen(seed);
        for (var round = 0; round < 2000; round++)
        {
            var fields = AnyFields(gen);
            Assert.InRange(fields.Target, 0, EffectKey.SlotMask);
            Assert.InRange(fields.Source, 0, EffectKey.SlotMask);
            Assert.InRange((int)fields.Origin, 0, 3);
            Assert.InRange((int)fields.Depth, 0, EffectKey.DepthLimit);
            var effect = EffectKey.Pack(fields);
            Assert.Equal(EffectKey.Pack(fields.Target, fields.Source, fields.Kind, fields.Channel, fields.Origin, fields.Depth), effect.Key);
            SameFields(fields, EffectKey.Unpack(effect));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds.Many), MemberType = typeof(Seeds))]
    public void WithTargetWithoutSourceAndWithoutKindChangeOnlyTheirOwnField(ulong seed)
    {
        var gen = new Gen(seed);
        for (var round = 0; round < 2000; round++)
        {
            var fields = AnyFields(gen);
            var key = EffectKey.Pack(fields).Key;
            var target = gen.AnyInt();

            SameFields(
                new EffectFields(target, fields.Source, fields.Kind, fields.Channel, fields.Origin, fields.Depth, 0, 0),
                EffectKey.Unpack(new Effect(EffectKey.WithTarget(key, target), 0, 0)));
            SameFields(
                new EffectFields(fields.Target, EffectKey.NoSource, fields.Kind, fields.Channel, fields.Origin, fields.Depth, 0, 0),
                EffectKey.Unpack(new Effect(EffectKey.WithoutSource(key), 0, 0)));
            SameFields(
                new EffectFields(fields.Target, fields.Source, 0, fields.Channel, fields.Origin, fields.Depth, 0, 0),
                EffectKey.Unpack(new Effect(EffectKey.WithoutKind(key), 0, 0)));
        }
    }

    [Fact]
    public void EverySlotSplitsIntoAChunkAndARowThatJoinBackToIt()
    {
        for (var slot = 0; slot <= EffectKey.SlotMask; slot += 997)
        {
            var chunk = EffectKey.ChunkOf(slot);
            var row = EffectKey.RowOf(slot);
            Assert.InRange(chunk, 0, EffectKey.ChunkLimit - 1);
            Assert.InRange(row, 0, EffectKey.RowMask);
            Assert.Equal(slot, EffectKey.SlotOf(chunk, row));

            var key = EffectKey.Pack(slot, EffectKey.NoSource, 0, 0, Origin.Direct, 0);
            Assert.Equal(chunk, EffectKey.Chunk(key));
            Assert.Equal(row, EffectKey.Row(key));
        }

        Assert.Equal(EffectKey.SlotMask, EffectKey.SlotOf(EffectKey.ChunkLimit - 1, EffectKey.RowMask));
        Assert.Equal(EffectKey.SlotOf(3, 5), EffectKey.SlotOf(3, 5 + EffectKey.Rows));
    }

    [Theory]
    [MemberData(nameof(Seeds.Few), MemberType = typeof(Seeds))]
    public void SameKeyAndAmountIsCompareEqualAndIgnoresHits(ulong seed)
    {
        var gen = new Gen(seed);
        for (var round = 0; round < 4000; round++)
        {
            var first = EffectKey.Pack(AnyFields(gen));
            var second = gen.Below(3) switch
            {
                0 => new Effect(first.Key, first.Amount, gen.AnyInt()),
                1 => new Effect(first.Key, gen.Chance(50) ? first.Amount : gen.EdgeOrAny(), first.Hits),
                _ => EffectKey.Pack(AnyFields(gen)),
            };

            Assert.Equal(EffectLaw.Compare(first, second) == 0, EffectLaw.SameKeyAndAmount(first, second));
            Assert.Equal(-EffectLaw.Compare(second, first), EffectLaw.Compare(first, second));
        }
    }

    [Theory]
    [MemberData(nameof(Seeds.Few), MemberType = typeof(Seeds))]
    public void KeysOrderByTargetBeforeEveryOtherField(ulong seed)
    {
        var gen = new Gen(seed);
        for (var round = 0; round < 4000; round++)
        {
            var low = AnyFields(gen);
            var high = AnyFields(gen);
            if (low.Target == high.Target)
            {
                continue;
            }

            if (low.Target > high.Target)
            {
                (low, high) = (high, low);
            }

            Assert.True(EffectLaw.Compare(EffectKey.Pack(low), EffectKey.Pack(high)) < 0, $"{gen}: target {low.Target} must sort before {high.Target}");
        }
    }
}
