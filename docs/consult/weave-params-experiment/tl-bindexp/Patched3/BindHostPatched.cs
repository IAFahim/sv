using System.Runtime.InteropServices;
using BindExp;
using Tl;

public unsafe struct ParamRow
{
    public uint Mask;
    public fixed int Slot[7];
}

public static unsafe class BindTables
{
    public static ParamRow* Rows;
    public static byte* Lists;
}

public static unsafe class BindPatch
{
    public static void Apply(ref JumpClip clip, byte* paramOfField, ParamRow* row)
    {
        var mask = row->Mask;
        var height = paramOfField[0];
        if ((mask >> height & 1u) != 0) clip.Height = BitConverter.Int32BitsToSingle(row->Slot[height]);
    }

    public static void Apply(ref TeleportClip clip, byte* paramOfField, ParamRow* row)
    {
        var mask = row->Mask;
        var distance = paramOfField[0];
        if ((mask >> distance & 1u) != 0) clip.Distance = BitConverter.Int32BitsToSingle(row->Slot[distance]);
        var comeBack = paramOfField[1];
        if ((mask >> comeBack & 1u) != 0) clip.ComeBack = row->Slot[comeBack] != 0;
    }
}

public sealed unsafe class BindHost : IDisposable
{
    public const string Name = "patched3";
    const int JumpHeight = 0;
    const int TeleportDistance = 1;
    const int CanComeBack = 2;
    const byte Unbound = 31;
    readonly int entities;
    readonly int* dexterityLane;
    readonly int* canComeBackLane;
    readonly byte* hasProfile;
    readonly bool resolveEveryTick = Environment.GetEnvironmentVariable("BIND_RESOLVE") != "0";
    readonly bool bindClips = Environment.GetEnvironmentVariable("BIND_CLIPS") != "0";
    bool stepsBound;
    public long ResolveTicks;

    public BindHost(int entities)
    {
        this.entities = entities;
        BindTables.Rows = (ParamRow*)NativeMemory.AllocZeroed((nuint)entities, (nuint)sizeof(ParamRow));
        BindTables.Lists = (byte*)NativeMemory.AllocZeroed(16, 1);
        BindTables.Lists[1] = JumpHeight;
        BindTables.Lists[2] = TeleportDistance;
        BindTables.Lists[3] = CanComeBack;
        BindTables.Lists[2] = Unbound;
        dexterityLane = (int*)NativeMemory.AllocZeroed((nuint)entities, 4);
        canComeBackLane = (int*)NativeMemory.AllocZeroed((nuint)entities, 4);
        hasProfile = (byte*)NativeMemory.AllocZeroed((nuint)entities, 1);
    }

    void BindSteps(PlaybackTable players)
    {
        stepsBound = true;
        if (!bindClips) return;
        var kinds = players.Kinds;
        for (var window = 0; window < 2; window++)
            for (ushort tick = 0; tick < 150; tick++)
            {
                var step = kinds.StepOf(1, window, tick);
                if (step == null) continue;
                step->FirstBind = step->WindowStart == 0 ? (ushort)1 : (ushort)2;
            }
    }

    public void SetPlayer(int entity, int dexterity, int canComeBackAfterTeleport)
    {
        dexterityLane[entity] = dexterity;
        canComeBackLane[entity] = canComeBackAfterTeleport;
        hasProfile[entity] = 1;
        Resolve(entity);
    }

    void Resolve(int e)
    {
        var row = BindTables.Rows + e;
        row->Slot[JumpHeight] = BitConverter.SingleToInt32Bits(dexterityLane[e] * 0.1f + 2f);
        row->Slot[CanComeBack] = canComeBackLane[e] == 1 ? 1 : 0;
        row->Mask = (1u << JumpHeight) | (1u << CanComeBack);
    }

    public void Run(TimelineWorld world, PlaybackTable players)
    {
        if (!stepsBound) BindSteps(players);
        if (resolveEveryTick)
        {
            var t = System.Diagnostics.Stopwatch.GetTimestamp();
            for (var e = 0; e < entities; e++) if (hasProfile[e] != 0) Resolve(e);
            ResolveTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t;
        }
        new Tl.Generated.TlAuto_BindExp_Gen().Run(world, players, true);
    }

    public void Dispose()
    {
        NativeMemory.Free(BindTables.Rows); NativeMemory.Free(BindTables.Lists);
        NativeMemory.Free(dexterityLane); NativeMemory.Free(canComeBackLane); NativeMemory.Free(hasProfile);
    }
}
