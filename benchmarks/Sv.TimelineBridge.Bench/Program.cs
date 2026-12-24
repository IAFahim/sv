using System.Diagnostics;
using System.Globalization;
using Sv.Columns;
using Sv.Columns.Timelines.Glue;
using Tl;
using Tl.Gen.Tlb;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
const int capacity = 16384, frames = 96, ring = 24, corrections = 8, runs = 3;
var predictedFrames = args.Contains("--deep") ? ring : 4;
using var pack = PackJson.Read(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "arena-tl.json"))).Compile();
var library = LibraryAssembler.Assemble([new LibraryPart
{
    Name = "poison",
    Tlb = TimelineBaker.BakeTyped(new TypedTimeline
    {
        Duration = 12,
        Loops = true,
        Tracks = { new TypedTrack
        {
            Type = typeof(TlNoSettings<PoisonCardClip>),
            Clips = { new TypedClip { Type = typeof(PoisonCardClip), End = 12, Data = BitConverter.GetBytes(3) } },
        } },
    }),
}], 60, LibrarySettings.Default);
foreach (var active in new[] { 128, capacity })
{
    ulong expected = 0;
    foreach (var corrected in new[] { false, true })
    {
        var walls = new double[runs];
        var bridges = new double[runs];
        var rebinds = new double[runs];
        long managed = 0;
        for (var run = -1; run < runs; run++)
        {
            using var world = new ColumnWorld(pack, capacity, history: ring);
            using var timelines = new TimelineWorld(library);
            using var players = new PlaybackTable(capacity);
            using var image = new PlaybackImage();
            var requests = new TimelineRequests(timelines, pack);
            var health = pack.Lane("Health");
            var slots = new int[active];
            for (var i = 0; i < active; i++) slots[i] = world.Spawn(pack.Template("dummy"));
            long bridgeTicks = 0, restoreTicks = 0;
            var ordered = TlStateHash.Begin();
            unsafe void Step(int frame, bool prediction, bool verify)
            {
                for (var i = frame % 59; i < slots.Length; i += 59)
                    world.Set(slots[i], health, prediction || ((i + frame / 59) & 1) == 0 ? 15 : 100);
                world.Step();
                var start = Stopwatch.GetTimestamp();
                requests.Apply(players, world);
                bridgeTicks += Stopwatch.GetTimestamp() - start;
                if (verify)
                {
                    var pending = players.Pending;
                    ordered.Int(pending->Count);
                    for (var r = 0; r < pending->Count; r++)
                    {
                        ref readonly var item = ref pending->Item(r);
                        ordered.Int(item.Entity); ordered.Int((int)item.Op); ordered.Int(item.Timeline); ordered.Int(item.At);
                    }
                }
                timelines.ApplyRequests(players);
                timelines.Advance(players);
            }
            for (var f = 0; f < ring + 16; f++) Step(f, false, false);
            if (corrected) players.Save(image);
            bridgeTicks = 0;
            var bytes = GC.GetAllocatedBytesForCurrentThread();
            var t0 = Stopwatch.GetTimestamp();
            for (var f = 0; f < frames; f++)
            {
                if (corrected && f % (frames / corrections) == 0)
                {
                    var saved = world.Frame;
                    players.Save(image);
                    for (var guess = 0; guess < predictedFrames; guess++) Step(f + guess, true, false);
                    world.Rewind(saved);
                    players.Restore(image);
                    var t = Stopwatch.GetTimestamp();
                    requests.RestoreEventState(world);
                    restoreTicks += Stopwatch.GetTimestamp() - t;
                }
                Step(f, false, run == -1);
            }
            var elapsed = Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
            var allocated = GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (run != -1)
            {
                walls[run] = elapsed / frames;
                bridges[run] = bridgeTicks * 1000d / Stopwatch.Frequency / (frames + (corrected ? corrections * predictedFrames : 0));
                rebinds[run] = restoreTicks * 1000d / Stopwatch.Frequency / corrections;
                managed = Math.Max(managed, allocated);
                continue;
            }
            var digest = Digest(world, players);
            ordered.Lane(digest);
            if (!corrected) expected = ordered.Value;
            else if (expected != ordered.Value) throw new InvalidOperationException($"The restored host diverged: {expected:X16} vs {ordered.Value:X16}");
        }
        Array.Sort(walls); Array.Sort(bridges); Array.Sort(rebinds);
        Console.WriteLine($"active={active}/{capacity} corrected={corrected} predicted={predictedFrames} frameMs={walls[runs / 2]:F5} bridgeMs={bridges[runs / 2]:F5} restoreBridgeMs={rebinds[runs / 2]:F5} managedB={managed} orderedReplayDigest={expected:X16}");
    }
}

static unsafe ulong Digest(ColumnWorld world, PlaybackTable players)
{
    var hash = TlStateHash.Begin();
    hash.Lane(world.Digest());
    var view = players.View;
    for (var s = 0; s < players.EntityCapacity; s++) hash.Slots(view.RunOf(s), view.SlotCountOf(s));
    return hash.Value;
}
