using System.Diagnostics;
using BindExp;
using Tl;

public static unsafe class Program
{
    public static int Main(string[] args)
    {
        var library = File.ReadAllBytes(args[0]);
        var mode = args[1];
        if (mode == "size") { Console.WriteLine($"sizeof(LibraryStep)={sizeof(LibraryStep)}"); return 0; }
        if (mode == "trace") return Trace(library);
        if (mode == "count") return Count(library, int.Parse(args[2]), args[3], int.Parse(args[4]));
        return Bench(library, int.Parse(args[2]), args.Length > 3 ? args[3] : "none");
    }

    static int Playing(PlaybackTable players, int entities)
    {
        var n = 0;
        for (var e = 0; e < entities; e++) if (players.IsPlaying(e, 1)) n++;
        return n;
    }

    static int Count(byte[] library, int entities, string bound, int ticks)
    {
        using var world = new TimelineWorld(library);
        using var players = new PlaybackTable(entities);
        using var kinds = new KindStore(world, players);
        var body = kinds.Column<Body>();
        if (Environment.GetEnvironmentVariable("PULSE_TABLE") == "0") typeof(KindStore).GetField("PulseHitsEnabled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(kinds, false);
        using var binds = new BindHost(entities);
        for (var e = 0; e < entities; e++)
        {
            if (bound == "all") binds.SetPlayer(e, 30 + e % 40, e & 1);
            players.Start(e, 1, (ushort)(e % 150));
        }
        for (var step = 0; step < 600 + ticks; step++) { world.Tick(players, true); binds.Run(world, players); }
        Console.WriteLine(body[0].X + body[0].Y);
        return 0;
    }

    static int Trace(byte[] library)
    {
        using var world = new TimelineWorld(library);
        using var players = new PlaybackTable(2);
        using var kinds = new KindStore(world, players);
        var body = kinds.Column<Body>();
        if (Environment.GetEnvironmentVariable("PULSE_TABLE") == "0") typeof(KindStore).GetField("PulseHitsEnabled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(kinds, false);
        using var binds = new BindHost(2);
        binds.SetPlayer(0, dexterity: 50, canComeBackAfterTeleport: 0);
        players.Start(0, 1);
        players.Start(1, 1);
        for (var step = 0; step < 150; step++)
        {
            world.Tick(players, true);
            binds.Run(world, players);
            if (step % 10 == 0 || step >= 88 && step <= 92 || step >= 118 && step <= 121)
                Console.WriteLine($"{step,4}  player x {body[0].X,5} y {body[0].Y,8:F4} | goblin x {body[1].X,5} y {body[1].Y,8:F4}");
        }
        return 0;
    }

    static int Bench(byte[] library, int entities, string bound)
    {
        using var world = new TimelineWorld(library);
        using var players = new PlaybackTable(entities);
        using var kinds = new KindStore(world, players);
        var body = kinds.Column<Body>();
        if (Environment.GetEnvironmentVariable("PULSE_TABLE") == "0") typeof(KindStore).GetField("PulseHitsEnabled", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(kinds, false);
        using var binds = new BindHost(entities);
        for (var e = 0; e < entities; e++)
        {
            if (bound == "all" || bound == "half" && (e & 1) == 0) binds.SetPlayer(e, 30 + e % 40, e & 1);
            players.Start(e, 1, (ushort)(e % 150));
        }
        for (var step = 0; step < 300; step++) { world.Tick(players, true); binds.Run(world, players); }
        binds.ResolveTicks = 0;
        var samples = new List<double>();
        long allocated = 0;
        var sw = new Stopwatch();
        for (var round = 0; round < 7; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            sw.Restart();
            for (var step = 0; step < 150; step++) { world.Tick(players, true); binds.Run(world, players); }
            sw.Stop();
            var delta = GC.GetAllocatedBytesForCurrentThread() - before;
            allocated += delta;
            samples.Add(sw.Elapsed.TotalMilliseconds / 150);
        }
        samples.Sort();
        double hash = 0;
        for (var e = 0; e < entities; e++) hash += body[e].X * 31 + body[e].Y;
        Console.WriteLine($"{BindHost.Name,-8} pulsetable={(Environment.GetEnvironmentVariable("PULSE_TABLE") == "0" ? "off" : "on")} resolve={(Environment.GetEnvironmentVariable("BIND_RESOLVE") == "0" ? "once" : "tick")} playing={Playing(players, entities)} dropped={players.DroppedStarts} bound={bound,-4} entities={entities} median_ms_per_tick={samples[3]:F3} min={samples[0]:F3} max={samples[6]:F3} warm_alloc_B={allocated} resolve_ms_per_tick={binds.ResolveTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / (7 * 150):F3} checksum={hash:R}");
        return 0;
    }
}
