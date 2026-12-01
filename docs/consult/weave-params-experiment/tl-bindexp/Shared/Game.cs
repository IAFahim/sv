using Tl;

namespace BindExp
{
    [TlClip("Exp/Jump")]
    public struct JumpClip
    {
        public float Height;
    }

    public struct JumpTrack : ITlTrack<JumpClip>
    {
        [Feeds(typeof(JumpKind))]
        public static float HeightAlongTheArc(in TlFrame<JumpClip> frame)
            => 4f * frame.Clip.Height * frame.Progress * (1f - frame.Progress);
    }

    [TlKind]
    public struct JumpKind
    {
        public static void Combine(ref float total, in float next) => total += next;

        public static void Apply(in float heightThisTick, ref Body body) => body.Y = heightThisTick;
    }

    [TlClip("Exp/Teleport")]
    public struct TeleportClip
    {
        public float Distance;
        public bool ComeBack;
    }

    public struct TeleportTrack : ITlTrack<TeleportClip>
    {
        [Pulse(typeof(TeleportKind), On = ClipEvent.Start)]
        public static float JumpAtClipStart(in TlFrame<TeleportClip> frame)
            => frame.Direction * frame.Clip.Distance;

        [Pulse(typeof(TeleportKind), On = ClipEvent.End)]
        public static float ReturnAtClipEnd(in TlFrame<TeleportClip> frame)
            => frame.Clip.ComeBack ? -frame.Direction * frame.Clip.Distance : 0f;
    }

    [TlKind(Accepts = KindEntries.Pulses, Mode = KindMode.Each)]
    public struct TeleportKind
    {
        public static void Apply(in float jumpDistance, ref Body body) => body.X += jumpDistance;
    }

    [TlState]
    public partial struct Body
    {
        public float X;
        public float Y;
    }
}
