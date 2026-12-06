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
                using var pack = PackJson.Read(json).Compile();
                var entity = GetEntity(TransformUsageFlags.None);
                var overrides = authoring.Lanes ?? Array.Empty<LaneOverride>();
                var values = new ColumnsNamedLane[overrides.Length];
                for (var i = 0; i < overrides.Length; i++)
                {
                    values[i] = new ColumnsNamedLane { Name = overrides[i].Lane, Value = overrides[i].Value };
                }

                var lanes = AddBuffer<ColumnsLaneValue>(entity);
                var names = AddBuffer<ColumnsNameChar>(entity);
                AddComponent(entity, ColumnsBindings.WriteNamed(names, lanes, authoring.Template, values, pack));
            }

        }
    }
}
