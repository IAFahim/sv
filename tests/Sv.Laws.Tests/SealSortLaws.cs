namespace Sv.Laws.Tests;

public sealed unsafe class SealSortLaws
{
    static Effect[] OneChunk(Gen gen, int count, int chunk)
    {
        var effects = new Effect[count];
        for (var at = 0; at < count; at++)
        {
            var row = gen.Below(gen.Chance(50) ? 3 : EffectKey.Rows);
            var source = gen.Chance(20) ? EffectKey.NoSource : gen.Below(5);
            var key = EffectKey.Pack(EffectKey.SlotOf(chunk, row), source, (byte)gen.Below(3), (byte)gen.Below(4), (Origin)gen.Below(4), gen.Below(4));
            effects[at] = new Effect(key, gen.Between(-1000, 1000), gen.Between(1, 5));
        }

        return effects;
    }

    static bool InOrder(Effect[] effects)
    {
        for (var at = 1; at < effects.Length; at++)
        {
            if (EffectLaw.Precedes(effects[at], effects[at - 1]))
            {
                return false;
            }
        }

        return true;
    }

    static (ulong, int, int)[] Bag(IEnumerable<Effect> effects) =>
        effects.Select(effect => (effect.Key, effect.Amount, effect.Hits)).OrderBy(item => item).ToArray();

    static Effect[] Sorted(Effect[] effects)
    {
        var data = (Effect[])effects.Clone();
        var temp = new Effect[data.Length];
        var rows = stackalloc int[EffectKey.Rows];
        fixed (Effect* d = data)
        fixed (Effect* t = temp)
        {
            var result = Seal.Sort(d, t, data.Length, rows);
            Assert.True(result == d || result == t);
            return result == d ? data : temp;
        }
    }

    static long Total(IEnumerable<Effect> effects) => effects.Sum(effect => EffectLaw.Term(effect.Amount, effect.Hits));

    public static IEnumerable<object[]> SizesAndSeeds() =>
        from count in new[] { 0, 1, 2, Seal.SmallSort, Seal.SmallSort + 1, Seal.RunLength * 3 + 5, 500 }
        from seed in new[] { 1ul, 2ul, 3ul, 17ul }
        select new object[] { count, seed };

    [Theory]
    [MemberData(nameof(SizesAndSeeds))]
    public void SortOfOneChunkIsAnOrderedPermutationAndAscendingAgreesWithPrecedes(int count, ulong seed)
    {
        var gen = new Gen(seed);
        var effects = OneChunk(gen, count, gen.Below(EffectKey.ChunkLimit));
        fixed (Effect* e = effects)
        {
            Assert.Equal(InOrder(effects), Seal.Ascending(e, effects.Length));
        }

        var sorted = Sorted(effects);
        Assert.True(InOrder(sorted), $"{gen}: Sort left {count} effects out of order");
        Assert.Equal(Bag(effects), Bag(sorted));
        fixed (Effect* s = sorted)
        {
            Assert.True(Seal.Ascending(s, sorted.Length));
        }

        var inserted = (Effect[])effects.Clone();
        fixed (Effect* i = inserted)
        {
            Seal.Insertion(i, inserted.Length);
        }

        Assert.True(InOrder(inserted));
        Assert.Equal(Bag(effects), Bag(inserted));
        Assert.Equal(Bag(sorted), Bag(Sorted(sorted)));
    }

    [Theory]
    [MemberData(nameof(SizesAndSeeds))]
    public void CoalesceByKeyLeavesOneRecordPerKeyWithItsTotalAndKeepsLoneRecords(int count, ulong seed)
    {
        var gen = new Gen(seed);
        var sorted = Sorted(OneChunk(gen, count, 7));
        var output = new Effect[Math.Max(1, sorted.Length)];
        int written;
        fixed (Effect* s = sorted)
        fixed (Effect* o = output)
        {
            written = Seal.CoalesceByKey(s, sorted.Length, o);
        }

        var coalesced = output.Take(written).ToArray();
        Assert.True(coalesced.Select(effect => effect.Key).Zip(coalesced.Skip(1).Select(effect => effect.Key), (a, b) => a < b).All(ascending => ascending));
        foreach (var group in sorted.GroupBy(effect => effect.Key))
        {
            var kept = coalesced.Where(effect => effect.Key == group.Key).ToArray();
            if (group.Count() == 1)
            {
                Assert.Equal(new[] { group.Single() }, kept);
            }
            else if (Total(group) == 0)
            {
                Assert.Empty(kept);
            }
            else
            {
                Assert.Equal(new[] { new Effect(group.Key, (int)Total(group), 1) }, kept);
            }
        }

        Assert.Equal(Total(sorted), Total(coalesced));
    }

    [Theory]
    [MemberData(nameof(SizesAndSeeds))]
    public void DegradeKeepsEachTargetAndChannelTotalAndDropsSourceThenKind(int count, ulong seed)
    {
        var gen = new Gen(seed);
        var sorted = Sorted(OneChunk(gen, count, 3));
        var rows = stackalloc int[EffectKey.Rows];
        foreach (var level in new[] { 0, 1, 2, 3 })
        {
            var segment = (Effect[])sorted.Clone();
            var temp = new Effect[segment.Length];
            int written;
            fixed (Effect* s = segment)
            fixed (Effect* t = temp)
            {
                written = Seal.Degrade(s, t, segment.Length, level, rows);
            }

            var degraded = segment.Take(written).ToArray();
            Assert.True(InOrder(degraded), $"{gen}: level {level} output out of order");
            Assert.Equal(degraded.Length, degraded.Select(effect => effect.Key).Distinct().Count());
            foreach (var group in sorted.GroupBy(effect => (EffectKey.Target(effect.Key), EffectKey.Channel(effect.Key))))
            {
                Assert.Equal(Total(group), Total(degraded.Where(effect => (EffectKey.Target(effect.Key), EffectKey.Channel(effect.Key)) == group.Key)));
            }

            foreach (var effect in degraded)
            {
                if (level >= 2)
                {
                    Assert.Equal(EffectKey.NoSource, EffectKey.Source(effect.Key));
                }

                if (level >= 3)
                {
                    Assert.Equal(0, EffectKey.Kind(effect.Key));
                }
            }
        }
    }
}
