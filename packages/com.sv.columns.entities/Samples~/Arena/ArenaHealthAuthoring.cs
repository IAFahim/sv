using Unity.Entities;
using UnityEngine;

namespace Sv.Columns.Entities.Samples.Arena
{
    public sealed class ArenaHealthAuthoring : MonoBehaviour
    {
        public ColumnsWorldAuthoring? World;

        public string Lane = "Health";

        public string DeadEvent = "Dead";

        sealed class Baker : Baker<ArenaHealthAuthoring>
        {
            public override void Bake(ArenaHealthAuthoring authoring)
            {
                DependsOn(authoring.World);
                if (authoring.World == null || authoring.World.Pack == null)
                {
                    throw new MissingReferenceException("ArenaHealthAuthoring on " + authoring.name + " needs its World (with a pack) wired in the Inspector");
                }

                DependsOn(authoring.World.Pack);
                using var pack = PackJson.Read(authoring.World.Pack.text).Compile();
                AddComponent(GetEntity(TransformUsageFlags.None), new ArenaHealth { Lane = pack.Lane(authoring.Lane), DeadEvent = pack.Event(authoring.DeadEvent) });
            }
        }
    }
}
