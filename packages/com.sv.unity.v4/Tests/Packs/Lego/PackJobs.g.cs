using Sv.Host;
using Sv.Unity;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;

[assembly: global::Unity.Entities.RegisterGenericSystemType(typeof(global::Sv.Unity.SvPackWorldSystem<global::Sv.Kernels.Lego.PackWorldSource>))]

namespace Sv.Kernels.Lego
{
    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealCountJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealCount(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealPlanTotalsJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealPlanTotals(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealPlanOffsetsJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealPlanOffsets(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealScatterJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealScatter(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealOrderJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealOrder(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SealCompactJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.SealCompact(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct LogExamineJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.LogExamine(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct DecideJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.Decide(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct CommitJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.Commit(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct EdgeEmitsJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.EdgeEmits(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct DigestJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.Digest(Context, part);
        }
    }

    [BurstCompile(FloatMode = FloatMode.Strict, FloatPrecision = FloatPrecision.Standard, CompileSynchronously = true)]
    public unsafe struct SourcesJob : IJobParallelFor
    {
        [NativeDisableUnsafePtrRestriction] public FrameContext* Context;
        [NativeDisableUnsafePtrRestriction] public int* Probe;

        public void Execute(int part)
        {
            SvProbe.Mark(Probe);
            Phases<HostKernels>.Sources(Context, part);
        }
    }

    public sealed unsafe class PackJobs : SvJobs
    {
        public override void Run(FramePhase phase, FrameContext* context, int parts)
        {
            switch (phase)
            {
                case FramePhase.SealCount: new SealCountJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.SealPlanTotals: new SealPlanTotalsJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.SealPlanOffsets: new SealPlanOffsetsJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.SealScatter: new SealScatterJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.SealOrder: new SealOrderJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.SealCompact: new SealCompactJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.LogExamine: new LogExamineJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.Decide: new DecideJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.Commit: new CommitJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.EdgeEmits: new EdgeEmitsJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.Digest: new DigestJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
                case FramePhase.Sources: new SourcesJob { Context = context, Probe = ProbeAt(phase) }.Schedule(parts, 1).Complete(); break;
            }
        }
    }

    public static class PackWorld
    {
        public static SvWorld<HostKernels> Create(HostOptions options) => new SvWorld<HostKernels>(PackData.Create(), options, new PackJobs());
    }

    public struct PackWorldSource : ISvPackSource
    {
        public string Pack => "Sv.Kernels.Lego";

        public string Templates => "dummy, sniper, rifleman, beast, regen_low, regen_full, shielded, vampire, thorny, ward_charges, masked, jumper, caster, crit_target, executioner, weakened, phoenix, converter, converter_fireproof, tank, alchemist, trained, player_half, hand, pet, bloodmage, worked_example_player, bloodmage_warded, lucky";

        public int Template(string name)
        {
            switch (name)
            {
                case "dummy": return 0;
                case "sniper": return 1;
                case "rifleman": return 2;
                case "beast": return 3;
                case "regen_low": return 4;
                case "regen_full": return 5;
                case "shielded": return 6;
                case "vampire": return 7;
                case "thorny": return 8;
                case "ward_charges": return 9;
                case "masked": return 10;
                case "jumper": return 11;
                case "caster": return 12;
                case "crit_target": return 13;
                case "executioner": return 14;
                case "weakened": return 15;
                case "phoenix": return 16;
                case "converter": return 17;
                case "converter_fireproof": return 18;
                case "tank": return 19;
                case "alchemist": return 20;
                case "trained": return 21;
                case "player_half": return 22;
                case "hand": return 23;
                case "pet": return 24;
                case "bloodmage": return 25;
                case "worked_example_player": return 26;
                case "bloodmage_warded": return 27;
                case "lucky": return 28;
                default: return -1;
            }
        }

        public ISvWorld Create(HostOptions options) => PackWorld.Create(options);
    }
}
