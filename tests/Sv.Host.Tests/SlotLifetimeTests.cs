using Sv.Pack;

namespace Sv.Host.Tests;

public sealed unsafe class SlotLifetimeTests
{
    static World Create(HostPack pack)
    {
        var state = World.Create(pack.Classes, pack.Channels, 256, ringEpochs: 4, framesPerEpoch: 1);
        foreach (var template in pack.TemplateValues) state.AddTemplate(template.Select(x => unchecked((uint)x)).ToArray());
        return state;
    }

    [Fact]
    public void An_observer_sees_the_same_slot_recycled_after_an_unsampled_ring_without_changing_rewind()
    {
        var plan = WeavePack.Plan;
        var pack = HostPack.From(plan);
        using var a = Create(pack);
        using var b = Create(pack);
        using var watch = a.TrackSlots();
        int player = Packs.Template(plan, "player");
        int lane = plan.Schema.FindByName(ValueClass.Intrinsic, "Health")!.Lane;
        int id = a.Acquire(player);
        Assert.Equal(id, b.Acquire(player));
        ulong first = watch.LifetimeOf(id);
        Assert.NotEqual(0UL, first);
        a.EndFrame();
        b.EndFrame();
        var epoch = a.Epoch;
        a.Write(id, lane, 13);
        b.Write(id, lane, 13);
        Assert.True(a.Release(id));
        Assert.True(b.Release(id));
        Assert.Equal(0UL, watch.LifetimeOf(id));
        a.EndFrame();
        b.EndFrame();
        Assert.True(a.Rewind(epoch));
        Assert.True(b.Rewind(epoch));
        Assert.Equal(first, watch.LifetimeOf(id));
        Assert.Equal(a.Digest(), b.Digest());
        Assert.True(a.Release(id));
        Assert.True(b.Release(id));
        for (int i = 0; i < a.RingEpochs; i++)
        {
            Assert.Equal(a.Digest(), b.Digest());
            a.EndFrame();
            b.EndFrame();
        }
        Assert.Equal(id, a.Acquire(player));
        Assert.Equal(id, b.Acquire(player));
        Assert.NotEqual(first, watch.LifetimeOf(id));
        Assert.Equal(a.Digest(), b.Digest());
    }

    [Fact]
    public void Replacing_a_chunk_expires_that_chunk_and_disposal_fails_closed()
    {
        var plan = WeavePack.Plan;
        var pack = HostPack.From(plan);
        using var state = Create(pack);
        int slot = state.Acquire(0);
        int other = state.Acquire(1);
        using var watch = state.TrackSlots();
        using var peer = state.TrackSlots();
        ulong before = watch.LifetimeOf(slot);
        ulong outside = peer.LifetimeOf(other);
        var bytes = new byte[ChunkImage.MaxBytes(state.Layout)];
        fixed (byte* at = bytes)
        {
            int count = state.SaveChunk(Slot.Chunk(slot), at, bytes.Length);
            Assert.NotEqual(ChunkImageFault.None, state.LoadChunk(Slot.Chunk(slot), at, count - 1));
            Assert.Equal(before, watch.LifetimeOf(slot));
            Assert.Equal(ChunkImageFault.None, state.LoadChunk(Slot.Chunk(slot), at, count));
        }
        Assert.NotEqual(before, watch.LifetimeOf(slot));
        Assert.Equal(watch.LifetimeOf(slot), peer.LifetimeOf(slot));
        Assert.Equal(outside, peer.LifetimeOf(other));
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        ulong sum = 0;
        for (int i = 0; i < 1000; i++) sum += peer.LifetimeOf(other);
        Assert.Equal(0L, GC.GetAllocatedBytesForCurrentThread() - allocated);
        Assert.Equal(1000UL * outside, sum);
        state.Dispose();
        Assert.Equal(0UL, watch.LifetimeOf(slot));
        peer.Dispose();
        peer.Dispose();
    }
}
