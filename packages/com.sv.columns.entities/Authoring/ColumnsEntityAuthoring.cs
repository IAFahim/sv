using System;
using Unity.Entities;
using UnityEngine;

namespace Sv.Columns.Entities
{
    public sealed class ColumnsEntityAuthoring : MonoBehaviour
    {
        public ColumnsWorldAuthoring? World;

        public string Template = string.Empty;

        public LaneOverride[] Lanes = Array.Empty<LaneOverride>();

        [Serializable]
        public struct LaneOverride
        {
            public string Lane;
            public int Value;
        }

        sealed class Baker : Baker<ColumnsEntityAuthoring>
        {
            public override void Bake(ColumnsEntityAuthoring authoring)
            {
                DependsOn(authoring.World);
                var world = authoring.World;
                if (world == null)
                {
                    throw new MissingReferenceException("ColumnsEntityAuthoring on " + authoring.name + " needs its ColumnsWorldAuthoring wired in the Inspector");
                }

                DependsOn(world.Pack);
                if (world.Pack == null)
                {
                    throw new MissingReferenceException("ColumnsWorldAuthoring on " + world.name + " needs a pack: wire a pack JSON TextAsset in the Inspector");
                }

                var json = world.Pack.text;
                var packId = UnityEngine.Hash128.Compute(json);
                using var pack = PackJson.Read(json).Compile();
                var entity = GetEntity(TransformUsageFlags.None);
                var lanes = AddBuffer<ColumnsLaneValue>(entity);
                var names = AddBuffer<ColumnsNameChar>(entity);
                var template = authoring.Template ?? string.Empty;
                AddComponent(entity, new ColumnsTemplate
                {
                    Value = pack.FindTemplate(template.AsSpan()),
                    Pack = packId,
                    Name = ColumnsName.Append(names, template),
                });
                foreach (var lane in authoring.Lanes ?? Array.Empty<LaneOverride>())
                {
                    var name = lane.Lane ?? string.Empty;
                    lanes.Add(new ColumnsLaneValue
                    {
                        Lane = pack.FindLane(name.AsSpan()),
                        Value = lane.Value,
                        Pack = packId,
                        Name = ColumnsName.Append(names, name),
                    });
                }
            }

        }
    }
}
