#if GENERATED
using Tl;

public sealed class BindHost : IDisposable
{
    public const string Name = "main";

    public long ResolveTicks;

    public BindHost(int entities) { }

    public void SetPlayer(int entity, int dexterity, int canComeBackAfterTeleport) { }

    public void Run(TimelineWorld world, PlaybackTable players) => new Tl.Generated.TlAuto_BindExp_Gen().Run(world, players, true);

    public void Dispose() { }
}
#endif
