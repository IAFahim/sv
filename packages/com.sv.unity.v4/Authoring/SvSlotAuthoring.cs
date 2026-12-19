using System.Text;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;

namespace Sv.Unity.Authoring
{
    [DisallowMultipleComponent]
    public sealed class SvSlotAuthoring : MonoBehaviour
    {
        [Tooltip("The authored sv world that spawns this entity. Assign it when using a Template.")]
        public SvWorldAuthoring? World;

        [Tooltip("The sv template this entity spawns as, by its name in the assigned world's templates.sv.json. Leave empty to bind the fixed Slot below instead.")]
        public string Template = "";

        [Tooltip("Used only when Template is empty: the sv slot this entity stands for, spawned by your own code. Outbox cells on it send from this slot, and sv events on this slot start its timelines.")]
        [Min(0)]
        public int Slot;

        sealed class Baker : Baker<SvSlotAuthoring>
        {
            public override void Bake(SvSlotAuthoring authoring)
            {
                var template = authoring.Template ?? "";
                if (template.Length == 0)
                {
                    AddComponent(GetEntity(TransformUsageFlags.None), new SvSlot { Value = authoring.Slot });
                    return;
                }

                if (Encoding.UTF8.GetByteCount(template) > FixedString64Bytes.UTF8MaxLengthInBytes)
                {
                    Debug.LogError($"SvSlotAuthoring on {authoring.name}: the Template '{template}' is longer than {FixedString64Bytes.UTF8MaxLengthInBytes} bytes.", authoring);
                    return;
                }

                DependsOn(authoring.World);
                var pack = authoring.World != null ? authoring.World.Pack : null;
                if (string.IsNullOrEmpty(pack) || Encoding.UTF8.GetByteCount(pack) > FixedString128Bytes.UTF8MaxLengthInBytes)
                {
                    Debug.LogError($"SvSlotAuthoring on {authoring.name}: assign a World with a valid generated Pack to spawn the Template '{template}'.", authoring);
                    return;
                }

                AddComponent(GetEntity(TransformUsageFlags.None), new SvTemplate
                {
                    Name = new FixedString64Bytes(template),
                    Pack = new FixedString128Bytes(pack)
                });
            }
        }
    }
}
