using System;
using System.Collections.Generic;
using Sv.Unity.Authoring;
using UnityEditor;

namespace Sv.Unity.Editor
{
    [CustomEditor(typeof(SvWorldAuthoring))]
    public sealed class SvWorldAuthoringEditor : UnityEditor.Editor
    {
        const string FromCode = "(none: created from code)";

        public static List<ISvPackSource> GeneratedPacks()
        {
            var packs = new List<ISvPackSource>();
            foreach (var type in TypeCache.GetTypesDerivedFrom<ISvPackSource>())
            {
                if (type.IsValueType && !type.IsGenericTypeDefinition && Activator.CreateInstance(type) is ISvPackSource source)
                {
                    packs.Add(source);
                }
            }

            packs.Sort((a, b) => string.CompareOrdinal(a.Pack, b.Pack));
            return packs;
        }

        public override void OnInspectorGUI()
        {
            serializedObject.Update();
            var pack = serializedObject.FindProperty(nameof(SvWorldAuthoring.Pack));
            var packs = GeneratedPacks();
            var names = new string[packs.Count + 1];
            names[0] = FromCode;
            var chosen = 0;
            for (var at = 0; at < packs.Count; at++)
            {
                names[at + 1] = packs[at].Pack;
                if (packs[at].Pack == pack.stringValue)
                {
                    chosen = at + 1;
                }
            }

            if (pack.stringValue.Length > 0 && chosen == 0)
            {
                EditorGUILayout.PropertyField(pack);
                EditorGUILayout.HelpBox("No generated pack is named " + pack.stringValue + ". Generate it (Window > sv > Pack Authoring) or pick another.", MessageType.Error);
            }
            else
            {
                var picked = EditorGUILayout.Popup(new UnityEngine.GUIContent("Pack", pack.tooltip), chosen, names);
                pack.stringValue = picked == 0 ? "" : names[picked];
                if (picked == 0)
                {
                    EditorGUILayout.HelpBox("No pack: nothing creates this world. Pick the generated pack, or create it from code with PackWorld.Create and SvEntities.Publish on this entity.", MessageType.Info);
                }
                else
                {
                    EditorGUILayout.HelpBox("Templates: " + packs[picked - 1].Templates, MessageType.None);
                }
            }

            DrawPropertiesExcluding(serializedObject, "m_Script", nameof(SvWorldAuthoring.Pack));
            serializedObject.ApplyModifiedProperties();
        }
    }
}
