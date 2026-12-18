using System.Text;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Sv.Columns.Entities
{
    [DisallowMultipleComponent]
    public sealed class ColumnsWorldAuthoring : MonoBehaviour
    {
        public TextAsset? Pack;

        [Min(64)]
        public int Capacity = 4096;

        [Min(1)]
        public int Writers = 1;

        [Min(0)]
        public int ResolveParts;

        public FrameKernel Kernel = FrameKernel.Rows;

        [Tooltip("Frames kept for Rewind, Inputs and Resimulate (0 keeps none and costs nothing)")]
        [Range(0, ColumnWorld.HistoryLimit)]
        public int History;

        [Tooltip("Step in FixedStepSimulationSystemGroup, once per fixed tick, after tl.unity's timelines. Off: once per rendered frame. The pack's timeline cards, outbox and starts run on the fixed step only, so with tl.unity in the project the world switches to it on its own when the timelines load before the world's first step.")]
        public bool FixedStep;

        sealed class Baker : Baker<ColumnsWorldAuthoring>
        {
            public override void Bake(ColumnsWorldAuthoring authoring)
            {
                DependsOn(authoring.Pack);
                if (authoring.Pack == null)
                {
                    throw new MissingReferenceException("ColumnsWorldAuthoring on " + authoring.name + " needs a pack: wire a pack JSON TextAsset in the Inspector");
                }

                var json = authoring.Pack.text;
                var source = PackJson.Read(json);
                using var compiled = source.Compile();
                var starts = source.Timelines.Starts;
                for (var i = 0; i < starts.Count; i++)
                {
                    if (Encoding.UTF8.GetByteCount(starts[i].Timeline) > FixedString64Bytes.UTF8MaxLengthInBytes)
                    {
                        throw new System.ArgumentException("ColumnsWorldAuthoring on " + authoring.name + ": the pack starts timeline '" + starts[i].Timeline + "', a name longer than " + FixedString64Bytes.UTF8MaxLengthInBytes + " bytes; rename the timeline");
                    }
                }

                var blob = ColumnsPacks.Create(json);
                AddBlobAsset(ref blob, out _);
                var entity = GetEntity(TransformUsageFlags.None);
                if (starts.Count > 0)
                {
                    var rules = AddBuffer<ColumnsTimelineStart>(entity);
                    for (var i = 0; i < starts.Count; i++)
                    {
                        rules.Add(new ColumnsTimelineStart { Event = compiled.Event(starts[i].Event), Timeline = new FixedString64Bytes(starts[i].Timeline) });
                    }
                }

                if (authoring.FixedStep)
                {
                    AddComponent<ColumnsFixedStep>(entity);
                }

                AddComponent(entity, new ColumnsWorldConfig
                {
                    Pack = blob,
                    Capacity = authoring.Capacity,
                    Writers = authoring.Writers,
                    ResolveParts = authoring.ResolveParts,
                    Kernel = authoring.Kernel,
                    History = authoring.History,
                });
            }
        }
    }
}
