using Unity.Entities;
using UnityEngine;

namespace Sv.Columns.Entities.Samples.Arena
{
    public sealed class ArenaAttackAuthoring : MonoBehaviour
    {
        public ColumnsWorldAuthoring? World;

        public GameObject? Target;

        public string Channel = "Fire";

        public int Amount = 5;

        [Tooltip("Seconds between hits. Zero sends once per simulation update.")]
        [Min(0f)]
        public float HitInterval;

        [Tooltip("Seconds before the first paced hit, after the attacker and target have slots.")]
        [Min(0f)]
        public float FirstHitDelay;

        sealed class Baker : Baker<ArenaAttackAuthoring>
        {
            public override void Bake(ArenaAttackAuthoring authoring)
            {
                DependsOn(authoring.World);
                if (authoring.World == null || authoring.World.Pack == null || authoring.Target == null)
                {
                    throw new MissingReferenceException("ArenaAttackAuthoring on " + authoring.name + " needs its World (with a pack) and Target wired in the Inspector");
                }

                DependsOn(authoring.World.Pack);
                using var pack = PackJson.Read(authoring.World.Pack.text).Compile();
                AddComponent(GetEntity(TransformUsageFlags.None), new ArenaAttack
                {
                    Target = GetEntity(authoring.Target, TransformUsageFlags.None),
                    Channel = pack.Channel(authoring.Channel),
                    Amount = authoring.Amount,
                    HitInterval = authoring.HitInterval,
                    FirstHitDelay = authoring.FirstHitDelay,
                });
            }
        }
    }
}
