using System.Text;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Sv.Unity.Authoring
{
    [DisallowMultipleComponent]
    public sealed class SvWorldAuthoring : MonoBehaviour
    {
        [Tooltip("The generated pack this world runs: the namespace it was generated with (Window > sv > Pack Authoring, or sv pack --host unity --namespace). The world is created when the scene loads, with the settings below, and disposed when it unloads; entities with a Template on their SvSlotAuthoring spawn into it. Leave empty to create the world from code (PackWorld.Create, then SvEntities.Publish on this entity).")]
        public string Pack = "";

        [Tooltip("Fixed Step steps sv once per fixed tick, after tl, in the fixed step group. Render Frame steps it once per rendered frame.")]
        public SvClock Clock = SvClock.FixedStep;

        [Tooltip("How many entities the world holds at most (sv slots).")]
        [Min(1)]
        public int Capacity = 65536;

        [Tooltip("Job workers that run each frame phase.")]
        [Min(1)]
        public int Workers = 1;

        [Tooltip("How many parts each frame phase is split into for the job workers.")]
        [Min(1)]
        public int Parts = 64;

        sealed class Baker : Baker<SvWorldAuthoring>
        {
            public override void Bake(SvWorldAuthoring authoring)
            {
                var pack = authoring.Pack ?? "";
                if (Encoding.UTF8.GetByteCount(pack) > FixedString128Bytes.UTF8MaxLengthInBytes)
                {
                    Debug.LogError($"SvWorldAuthoring on {authoring.name}: the Pack '{pack}' is longer than {FixedString128Bytes.UTF8MaxLengthInBytes} bytes; generate the pack under a shorter namespace.", authoring);
                    return;
                }

                var entity = GetEntity(TransformUsageFlags.None);
                AddComponent(entity, new SvWorldConfig { Pack = new FixedString128Bytes(pack), Capacity = authoring.Capacity, Workers = authoring.Workers, Parts = authoring.Parts });
                if (authoring.Clock == SvClock.FixedStep)
                {
                    AddComponent<SvFixedStep>(entity);
                }
            }
        }
    }
}
