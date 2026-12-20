namespace Sv.Laws.Tests;

public sealed unsafe class LayoutLaws
{
    [Fact]
    public void SlotsAgreeWithEffectKeysAndSplitIntoChunkAndRow()
    {
        Assert.Equal(EffectKey.SlotBits, Slot.Bits);
        Assert.Equal(EffectKey.RowBits, Slot.RowBits);
        Assert.Equal(EffectKey.NoSource, Slot.None);
        Assert.Equal(EffectKey.ChunkLimit, Slot.MaxChunks);
        for (var slot = 0; slot < Slot.Capacity; slot += 641)
        {
            var chunk = Slot.Chunk(slot);
            var row = Slot.Row(slot);
            Assert.Equal(slot, Slot.Of(chunk, row));
            Assert.Equal(EffectKey.ChunkOf(slot), chunk);
            Assert.Equal(EffectKey.RowOf(slot), row);
            Assert.Equal(1ul << row, Slot.Bit(slot));
        }
    }

    [Fact]
    public void OnlyTheLastRowOfTheLastChunkIsReservedForNoSlot()
    {
        for (var chunk = 0; chunk < Slot.MaxChunks - 1; chunk += 97)
        {
            Assert.Equal(0ul, Slot.Reserved(chunk));
        }

        Assert.Equal(0ul, Slot.Reserved(Slot.MaxChunks - 2));
        Assert.Equal(Slot.Bit(Slot.None), Slot.Reserved(Slot.Chunk(Slot.None)));
    }

    [Fact]
    public void EventIdsSplitIntoALaneAndAWordThatJoinBack()
    {
        for (var raised = 0; raised < 1 << 16; raised++)
        {
            var lane = EventId.Lane(raised);
            var word = EventId.Word(raised);
            Assert.InRange(word, 0, EventId.PerLane - 1);
            Assert.Equal(raised, EventId.Of(lane, word));
        }

        Assert.Equal(EventId.Of(2, 3), EventId.Of(2, 3 + EventId.PerLane));
    }

    [Fact]
    public void AChunkMetaWordNamesItsTemplateAndZeroIsUnassigned()
    {
        Assert.Equal(-1, ChunkMeta.TemplateOf(ChunkMeta.Unassigned));
        for (var template = 0; template < 4096; template++)
        {
            var word = ChunkMeta.WordOf(template);
            Assert.NotEqual(ChunkMeta.Unassigned, word);
            Assert.Equal(template, ChunkMeta.TemplateOf(word));
        }

        Assert.Equal(int.MaxValue - 1, ChunkMeta.TemplateOf(ChunkMeta.WordOf(int.MaxValue - 1)));
    }

    [Fact]
    public void ClassOfReadsValueLanesAndCallsEveryOtherLaneMeta()
    {
        var classes = stackalloc LaneClass[] { LaneClass.Stat, LaneClass.Event, LaneClass.Retired, LaneClass.Intrinsic };
        var layout = new WorldLayout { Classes = classes, ValueLanes = 4 };
        for (var lane = 0; lane < 4; lane++)
        {
            Assert.Equal(classes[lane], layout.ClassOf(lane));
        }

        foreach (var lane in new[] { -1, 4, 5, int.MaxValue, int.MinValue })
        {
            Assert.Equal(LaneClass.Meta, layout.ClassOf(lane));
        }
    }

    [Fact]
    public void ValidateAcceptsPackLanesAndRefusesMetaUnknownClassesAndOutOfRangeSizes()
    {
        var pack = new[] { LaneClass.Retired, LaneClass.Stat, LaneClass.Intrinsic, LaneClass.Event };
        WorldLayout.Validate(pack, 0);
        WorldLayout.Validate(pack, 256);
        WorldLayout.Validate(ReadOnlySpan<LaneClass>.Empty, 4);
        WorldLayout.Validate(new LaneClass[WorldLayout.MaxLanesPerChunk - WorldLayout.MetaLanes], 4);

        Assert.Throws<ArgumentOutOfRangeException>(() => WorldLayout.Validate(pack, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldLayout.Validate(pack, 257));
        Assert.Throws<ArgumentOutOfRangeException>(() => WorldLayout.Validate(new LaneClass[WorldLayout.MaxLanesPerChunk - WorldLayout.MetaLanes + 1], 4));
        Assert.Throws<ArgumentException>(() => WorldLayout.Validate(new[] { LaneClass.Stat, LaneClass.Meta }, 4));
        Assert.Throws<ArgumentException>(() => WorldLayout.Validate(new[] { (LaneClass)5 }, 4));
        Assert.Throws<ArgumentException>(() => WorldLayout.Validate(new[] { (LaneClass)255 }, 4));
    }
}
