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
                var wantsHud = authoring.Hud && (hud.Lanes.Count != 0 || hud.Percent.Count != 0);
                var wantsRows = authoring.HudRows && hud.Rows.Count != 0;
                if (authoring.Hud && !wantsHud)
                {
                    Debug.LogError("ColumnsEntityAuthoring on " + authoring.name + " asks for the HUD, but the pack on " + world.name + " has no timelines.hud lanes or percent; add them to the pack or untick Hud.", authoring);
                }

                if (authoring.HudRows && !wantsRows)
                {
                    Debug.LogError("ColumnsEntityAuthoring on " + authoring.name + " asks for HUD rows, but the pack on " + world.name + " has no timelines.hud.rows; add them to the pack or untick Hud Rows.", authoring);
                }

                if (wantsHud || wantsRows)
                {
                    var schema = ColumnsHudSchemaAttribute.Find(source, out var ambiguous);
                    if (schema == null)
                    {
                        var reason = ambiguous
                            ? "More than one generated HUD matches this pack. Keep one set of generated HUD types for the schema."
                            : "No generated HUD matches this pack. Regenerate its GlueEntities.g.cs with sv pack --host unity.";
                        Debug.LogError("ColumnsEntityAuthoring on " + authoring.name + " cannot bind its HUD. " + reason, authoring);
                    }
                    else
                    {
                        var family = schema.Family;
                        if (wantsHud)
                        {
                            AddComponent(entity, new ColumnsHudShown { Family = family });
                        }

                        if (wantsRows)
                        {
                            AddComponent(entity, new ColumnsHudRowsShown { Family = family });
                        }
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
