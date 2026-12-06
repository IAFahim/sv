using System;
using System.Collections.Generic;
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
                var template = Find(pack.TemplateNames, pack.TemplateNames.Count, authoring.Template, out var missingTemplate);
                AddComponent(entity, new ColumnsTemplate { Value = template, Pack = packId, MissingName = missingTemplate });
                var lanes = AddBuffer<ColumnsLaneValue>(entity);
                foreach (var lane in authoring.Lanes ?? Array.Empty<LaneOverride>())
                {
                    var id = Find(pack.LaneNames, pack.LaneNames.Count - 2, lane.Lane, out var missingLane);
                    lanes.Add(new ColumnsLaneValue { Lane = id, Value = lane.Value, Pack = packId, MissingName = missingLane });
                }
            }

            int Find(IReadOnlyList<string> names, int count, string name, out BlobAssetReference<BlobString> missing)
            {
                for (var i = 0; i < count; i++)
                {
                    if (string.Equals(names[i], name, StringComparison.Ordinal))
                    {
                        missing = default;
                        return i;
                    }
                }

                missing = ColumnsPacks.CreateName(name ?? string.Empty);
                AddBlobAsset(ref missing, out _);
                return -1;
            }
        }
    }
}
