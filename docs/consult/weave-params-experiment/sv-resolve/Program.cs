using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using Sv.Columns;

public unsafe struct ParamRow
{
    public uint Mask;
    public fixed int Slot[7];
}

public static unsafe class Program
{
    const int JumpHeight = 0;
    const int CanComeBack = 2;

    public static void Main(string[] args)
    {
        var entities = int.Parse(args[0]);
        using var pack = PackJson.Read(File.ReadAllText(args[1])).Compile();
        using var world = new ColumnWorld(pack, capacity: entities, writerCount: 1, resolveParts: 64);
        var player = pack.Template("player");
        var goblin = pack.Template("goblin");
        var slots = new int[entities];
        for (var e = 0; e < entities; e++) slots[e] = world.Spawn((e / 64) % 2 == 0 ? player : goblin);
        for (var e = 0; e < entities; e += 7) world.Set(slots[e], pack.Lane("Dexterity"), 20 + e % 60);
        world.Step();
        var dex = pack.Lane("Dexterity");
        var back = pack.Lane("CanGoBackAfterTeleport");
        var view = world.View;
        var rows = (ParamRow*)NativeMemory.AllocZeroed((nuint)entities, (nuint)sizeof(ParamRow));
        var shuffled = (int[])slots.Clone();
        new Random(7).Shuffle(shuffled);
        var lanesField = typeof(ColumnWorld).GetField("lanes", BindingFlags.NonPublic | BindingFlags.Instance);
        var chunkIntsField = typeof(ColumnWorld).GetField("chunkInts", BindingFlags.NonPublic | BindingFlags.Instance);
        var lanes = (int*)Pointer.Unbox(lanesField.GetValue(world));
        var chunkInts = (int)chunkIntsField.GetValue(world);
        var chunkTemplate = new int[(entities + 63) / 64];
        for (var c = 0; c < chunkTemplate.Length; c++) chunkTemplate[c] = view.TemplateOf(c * 64);

        void ByEntityInSlotOrder()
        {
            for (var e = 0; e < entities; e++)
            {
                var s = slots[e];
                if (view.TemplateOf(s) != player) { rows[e].Mask = 0; continue; }
                rows[e].Slot[JumpHeight] = BitConverter.SingleToInt32Bits(view.Get(s, dex) * 0.1f + 2f);
                rows[e].Slot[CanComeBack] = view.Get(s, back) == 1 ? 1 : 0;
                rows[e].Mask = (1u << JumpHeight) | (1u << CanComeBack);
            }
        }

        void ByEntityShuffled()
        {
            for (var e = 0; e < entities; e++)
            {
                var s = shuffled[e];
                if (view.TemplateOf(s) != player) { rows[e].Mask = 0; continue; }
                rows[e].Slot[JumpHeight] = BitConverter.SingleToInt32Bits(view.Get(s, dex) * 0.1f + 2f);
                rows[e].Slot[CanComeBack] = view.Get(s, back) == 1 ? 1 : 0;
                rows[e].Mask = (1u << JumpHeight) | (1u << CanComeBack);
            }
        }

        void ByChunkLanePass()
        {
            for (var c = 0; c < chunkTemplate.Length; c++)
            {
                var row = rows + c * 64;
                var count = Math.Min(64, entities - c * 64);
                if (chunkTemplate[c] != player) { for (var r = 0; r < count; r++) row[r].Mask = 0; continue; }
                var dexLane = lanes + (long)c * chunkInts + dex * 64;
                var backLane = lanes + (long)c * chunkInts + back * 64;
                for (var r = 0; r < count; r++)
                {
                    row[r].Slot[JumpHeight] = BitConverter.SingleToInt32Bits(dexLane[r] * 0.1f + 2f);
                    row[r].Slot[CanComeBack] = backLane[r] == 1 ? 1 : 0;
                    row[r].Mask = (1u << JumpHeight) | (1u << CanComeBack);
                }
            }
        }

        foreach (var (name, pass) in new (string, Action)[] { ("entity-order, slot-sorted", ByEntityInSlotOrder), ("entity-order, shuffled slots", ByEntityShuffled), ("chunk lane pass", ByChunkLanePass) })
        {
            for (var w = 0; w < 20; w++) pass();
            var samples = new List<double>();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var round = 0; round < 15; round++)
            {
                var t = Stopwatch.GetTimestamp();
                for (var k = 0; k < 10; k++) pass();
                samples.Add(Stopwatch.GetElapsedTime(t).TotalMilliseconds / 10);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            samples.Sort();
            long check = 0;
            for (var e = 0; e < entities; e++) check += rows[e].Slot[JumpHeight] ^ rows[e].Slot[CanComeBack] ^ (int)rows[e].Mask;
            Console.WriteLine($"{name,-30} entities={entities} params=2 median_ms={samples[7]:F3} min={samples[0]:F3} max={samples[14]:F3} alloc_B={allocated} check={check}");
        }
        var e0 = 0;
        Console.WriteLine($"entity 0: template {(view.TemplateOf(slots[e0]) == player ? "player" : "goblin")} dex {view.Get(slots[e0], dex)} -> jump_height {BitConverter.Int32BitsToSingle(rows[e0].Slot[JumpHeight])}, can_come_back {rows[e0].Slot[CanComeBack]}; entity 64 (goblin) mask {rows[64].Mask}");
        NativeMemory.Free(rows);
    }
}
