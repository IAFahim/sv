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

        [Tooltip("Show this entity on the pack's HUD (timelines.hud): adds the generated Hud and WeaveHud components, which UI Toolkit binds to. Needs the pack's GlueEntities.g.cs in the project.")]
        public bool Hud;

        [Tooltip("List the pack's HUD rows owned by this entity (timelines.hud.rows): every live entity whose owner lane holds this entity's slot + 1, read each frame. Keep it to a few owners, such as the player.")]
        public bool HudRows;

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
                var source = PackJson.Read(json);
                using var pack = source.Compile();
                var entity = GetEntity(TransformUsageFlags.None);
                var hud = source.Timelines.Hud;
                if (authoring.Hud)
                {
                    if (hud.Lanes.Count == 0 && hud.Percent.Count == 0)
                    {
                        Debug.LogError("ColumnsEntityAuthoring on " + authoring.name + " asks for the HUD, but the pack on " + world.name + " has no timelines.hud lanes or percent; add them to the pack or untick Hud.", authoring);
                    }
                    else
                    {
                        AddComponent<ColumnsHudShown>(entity);
                    }
                }

                if (authoring.HudRows)
                {
                    if (hud.Rows.Count == 0)
                    {
                        Debug.LogError("ColumnsEntityAuthoring on " + authoring.name + " asks for HUD rows, but the pack on " + world.name + " has no timelines.hud.rows; add them to the pack or untick Hud Rows.", authoring);
                    }
                    else
                    {
                        AddComponent<ColumnsHudRowsShown>(entity);
                    }
                }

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
