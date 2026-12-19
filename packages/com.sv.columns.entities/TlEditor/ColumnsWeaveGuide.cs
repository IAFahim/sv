#nullable enable
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Tl.Unity.Editor;
using Unity.Entities;
using UnityEditor;
using UnityEngine;

namespace Sv.Columns.Entities.Timelines
{
    [InitializeOnLoad]
    public sealed class ColumnsWeaveGuide : EditorWindow
    {
        public const int LiveLimit = 8;

        readonly Dictionary<TextAsset, (string text, List<string[]> rows, List<string> problems)> shown = new Dictionary<TextAsset, (string, List<string[]>, List<string>)>();
        Vector2 scroll;

        [MenuItem("Window/sv/Weave Overview")]
        static void Open() => GetWindow<ColumnsWeaveGuide>("sv Weave");

        public static List<string[]> Overview(CompiledPack pack, IReadOnlyList<TlParamSetting> declared, List<string> problems)
        {
            var types = new Dictionary<string, global::Tl.ParamType>(System.StringComparer.Ordinal);
            foreach (var param in declared)
            {
                types[param.Name] = param.Type;
            }

            var names = new SortedSet<string>(types.Keys, System.StringComparer.Ordinal);
            foreach (var name in pack.Params.Names)
            {
                names.Add(name);
            }

            var header = new string[2 + pack.TemplateNames.Count];
            header[0] = "param";
            header[1] = "tl type";
            for (var t = 0; t < pack.TemplateNames.Count; t++)
            {
                header[2 + t] = pack.TemplateNames[t];
            }

            var rows = new List<string[]> { header };
            foreach (var name in names)
            {
                var row = new string[header.Length];
                row[0] = name;
                var known = types.TryGetValue(name, out var type);
                row[1] = known ? type.ToString().ToLowerInvariant() : "missing";
                if (!known)
                {
                    problems.Add("'" + name + "' has an sv source but is not a param in Project Settings > Tl, so no clip can chain it and the weave does not start");
                }

                var index = pack.Params.IndexOf(name);
                var sourced = false;
                for (var t = 0; t < pack.TemplateNames.Count; t++)
                {
                    var rule = index < 0 ? null : pack.Params.Rule(index, t);
                    row[2 + t] = rule ?? "default";
                    sourced |= rule != null;
                    if (known && rule != null && rule.StartsWith("bool") != (type == global::Tl.ParamType.Bool))
                    {
                        row[2 + t] = "! " + rule;
                        problems.Add("'" + name + "' on " + pack.TemplateNames[t] + " is a " + (rule.StartsWith("bool") ? "bool" : "number") + " source but the tl param is " + row[1]);
                    }
                }

                if (known && !sourced)
                {
                    problems.Add("'" + name + "' has no sv source in this pack, so every entity plays the clip's default");
                }

                rows.Add(row);
            }

            return rows;
        }

        void OnGUI()
        {
            scroll = EditorGUILayout.BeginScrollView(scroll);
            var any = false;
            foreach (var world in Object.FindObjectsByType<ColumnsWorldAuthoring>(FindObjectsInactive.Include))
            {
                if (world.Pack == null)
                {
                    continue;
                }

                any = true;
                EditorGUILayout.LabelField("sv pack " + world.Pack.name, EditorStyles.boldLabel);
                if (!shown.TryGetValue(world.Pack, out var view) || view.text != world.Pack.text)
                {
                    var problems = new List<string>();
                    List<string[]> rows;
                    try
                    {
                        using var pack = PackJson.Read(world.Pack.text).Compile();
                        rows = Overview(pack, TlProjectSettings.instance.Params, problems);
                    }
                    catch (PackException error)
                    {
                        rows = new List<string[]>();
                        problems.Add("the pack does not compile: " + error.Message);
                    }

                    view = (world.Pack.text, rows, problems);
                    shown[world.Pack] = view;
                }

                foreach (var problem in view.problems)
                {
                    EditorGUILayout.HelpBox(problem, MessageType.Warning);
                }

                for (var r = 0; r < view.rows.Count; r++)
                {
                    using (new EditorGUILayout.HorizontalScope())
                    {
                        for (var c = 0; c < view.rows[r].Length; c++)
                        {
                            EditorGUILayout.LabelField(new GUIContent(view.rows[r][c], view.rows[r][c]), r == 0 ? EditorStyles.boldLabel : EditorStyles.label, GUILayout.Width(c < 2 ? 110 : 220));
                        }
                    }
                }
            }

            if (!any)
            {
                EditorGUILayout.HelpBox("No ColumnsWorldAuthoring with a pack in the open scenes. Weave params run on sv v4 columns worlds only; an sv v3 world (SvWorldAuthoring, or one a script creates) has no weave params in Unity yet.", MessageType.Info);
            }

            EditorGUILayout.EndScrollView();
        }

        static ColumnsWeaveGuide()
        {
            TlExport.ParamSource = Source;
            TlClipEditor.LiveValue = Live;
            TlClipEditor.ChainToHost = ColumnsWeaveChain.Open;
            TlPreview.PreviewParams = ColumnsWeaveChain.Preview;
            ColumnsEntityAuthoringEditor.Extra = ColumnsWeaveChain.TemplateRows;
            Undo.undoRedoPerformed -= ColumnsPackEdit.FlushAll;
            Undo.undoRedoPerformed += ColumnsPackEdit.FlushAll;
        }

        public static string? Live(string param)
        {
            var lines = new List<string>();
            foreach (var world in World.All)
            {
                var manager = world.EntityManager;
                using var weaves = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsWeaveHandle>());
                using var hosts = manager.CreateEntityQuery(ComponentType.ReadOnly<ColumnsState>(), ComponentType.ReadOnly<ColumnsHostHandle>());
                if (weaves.CalculateEntityCount() != 1 || hosts.CalculateEntityCount() != 1)
                {
                    continue;
                }

                manager.CompleteAllTrackedJobs();
                var weave = GCHandle.FromIntPtr(weaves.GetSingleton<ColumnsWeaveHandle>().Value).Target as ColumnsWeave;
                var text = weave?.Explain(ColumnsStepSystem.HostOf(manager, hosts.GetSingletonEntity()).View, param, LiveLimit);
                if (text != null)
                {
                    lines.Add(text);
                }
            }

            return lines.Count == 0 ? null : string.Join("\n", lines);
        }

        public static string? Source(string param)
        {
            var parts = new List<string>();
            var seen = new HashSet<TextAsset>();
            foreach (var world in Object.FindObjectsByType<ColumnsWorldAuthoring>(FindObjectsInactive.Include))
            {
                if (world.Pack == null || !seen.Add(world.Pack))
                {
                    continue;
                }

                try
                {
                    using var pack = PackJson.Read(world.Pack.text).Compile();
                    var index = pack.Params.IndexOf(param);
                    if (index >= 0)
                    {
                        parts.Add("sv pack " + world.Pack.name + ": " + pack.Params.Source(pack, index));
                    }
                }
                catch (PackException error)
                {
                    parts.Add("sv pack " + world.Pack.name + " does not compile: " + error.Message);
                }
            }

            return seen.Count == 0 ? "no sv pack in the open scenes" : parts.Count == 0 ? null : string.Join("<br>", parts);
        }
    }
}
