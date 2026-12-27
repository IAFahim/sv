#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using Sv.Host;
using Sv.Host.Weave;
using Sv.Rules;
using Sv.Unity.Editor;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEngine;

namespace Sv.Unity.Timelines
{
    [InitializeOnLoad]
    public static class SvWeaveChain
    {
        static SvWeaveChain()
        {
            EditorApplication.delayCall += Register;
        }

        static void Register()
        {
            var other = TlClipEditor.ChainToHost;
            TlClipEditor.ChainToHost = request =>
            {
                var assets = AssetDatabase.FindAssets("t:SvWeave");
                if (assets.Length == 0 && other != null) other(request);
                else PopupWindow.Show(request.Button, new Picker(request, assets, other));
            };
        }

        static PackPlan Read(SvWeave asset)
        {
            string file = AssetDatabase.GetAssetPath(asset.Values);
            if (Path.GetFileName(file) != PackSource.ValuesFile)
                throw new ArgumentException("Assign " + PackSource.ValuesFile + " from the v3 pack folder.");
            var pack = new SvPackAuthoring(Path.GetDirectoryName(file)!);
            var plan = pack.Validate();
            return plan.Value ?? throw new ArgumentException(string.Join("\n", SvPackAuthoring.Lines(plan)));
        }

        static byte[] Compile(PackPlan plan, string text, string? proposed = null, global::Tl.ParamType kind = default)
        {
            var kinds = new Dictionary<string, global::Tl.ParamType>(StringComparer.Ordinal);
            foreach (var item in PackJson.ReadTimelines(text).Params)
            {
                var declared = kind;
                if (item.Param != proposed && !TlProjectSettings.instance.TryParamType(item.Param, out declared))
                    throw new ArgumentException("Declare '" + item.Param + "' in Project Settings > Tl > Params.");
                kinds[item.Param] = declared;
            }
            return Bake(plan, text, kinds);
        }

        public static byte[] Bake(PackPlan plan, string text, IReadOnlyDictionary<string, global::Tl.ParamType> parameters)
        {
            var kinds = new Dictionary<string, ParamKind>(StringComparer.Ordinal);
            foreach (var pair in parameters) kinds.Add(pair.Key, (ParamKind)pair.Value);
            return HostParams.Compile(plan.Schema, text, kinds).Bake(plan.Hash);
        }

        static void Store(SvWeave asset, byte[] bytes)
        {
            using var target = new SerializedObject(asset);
            var program = target.FindProperty("program");
            program.arraySize = bytes.Length;
            for (int i = 0; i < bytes.Length; i++) program.GetArrayElementAtIndex(i).intValue = bytes[i];
            target.ApplyModifiedProperties();
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        public static void Rebuild(SvWeave asset)
        {
            if (asset.Timelines == null) throw new ArgumentException("Assign a separate timelines JSON file.");
            Store(asset, Compile(Read(asset), asset.Timelines.text));
        }

        public static string WithSource(string text, string name, string template, string source)
        {
            var data = JsonNode.Parse(text) as JsonObject ?? throw new ArgumentException("Timeline sources need a JSON object.");
            var bindings = data["params"] ??= new JsonObject();
            var overrides = bindings[name] ??= new JsonObject();
            overrides[template] = JsonNode.Parse(source) as JsonObject ?? throw new ArgumentException("Choose a number or condition.");
            return data.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }) + "\n";
        }

        public static void Chain(TlClipEditor.TlChainRequest request, SvWeave asset, string name, string template, string source)
        {
            var problem = TlProjectSettings.ParamNameProblem(name);
            if (!string.IsNullOrEmpty(problem)) throw new ArgumentException(problem);
            var settings = TlProjectSettings.instance;
            if (settings.TryParamType(name, out var existing) && existing != request.Type)
                throw new ArgumentException(name + " already has type " + existing);
            string path = AssetDatabase.GetAssetPath(asset.Timelines);
            if (!path.StartsWith("Assets/", StringComparison.Ordinal) || !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
                Array.IndexOf(SvPackAuthoring.FileNames, Path.GetFileName(path)) >= 0)
                throw new ArgumentException("Select a separate timelines JSON file in Assets.");
            string json = WithSource(File.ReadAllText(path), name, template, source);
            byte[] bytes = Compile(Read(asset), json, name, request.Type);
            using var clip = new SerializedObject(request.Clip);
            var field = clip.FindProperty(request.ParamPath) ?? throw new ArgumentException("Reopen Chain for this clip field.");
            if (!settings.TryParamType(name, out _) && !settings.TryAddParam(name, request.Type, out var error))
                throw new ArgumentException(error);
            File.WriteAllText(path, json, new UTF8Encoding(false));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            Store(asset, bytes);
            field.stringValue = name;
            clip.ApplyModifiedProperties();
        }

        sealed class Picker : PopupWindowContent
        {
            readonly TlClipEditor.TlChainRequest request;
            readonly Action<TlClipEditor.TlChainRequest>? other;
            SvWeave? binding;
            string param;
            readonly List<string> templates = new List<string>();
            readonly List<string> lanes = new List<string>();
            int template;
            int lane;
            string threshold = "";
            string problem = "";

            public Picker(TlClipEditor.TlChainRequest request, string[] assets, Action<TlClipEditor.TlChainRequest>? other)
            {
                this.request = request;
                this.other = other;
                param = request.Suggested;
                if (assets.Length == 1) Choose(AssetDatabase.LoadAssetAtPath<SvWeave>(AssetDatabase.GUIDToAssetPath(assets[0])));
            }

            void Choose(SvWeave? selected)
            {
                binding = selected;
                template = lane = 0;
                templates.Clear();
                lanes.Clear();
                problem = "";
                if (binding == null) return;
                try
                {
                    var schema = Read(binding).Schema;
                    templates.Add("*");
                    foreach (var item in schema.Templates) templates.Add(item.Name);
                    foreach (var item in schema.Stats) lanes.Add(item.Name);
                    foreach (var item in schema.Intrinsics) lanes.Add(item.Name);
                    if (lanes.Count == 0) problem = "The selected pack has no stats or intrinsics.";
                }
                catch (Exception error) { problem = error.Message; }
            }

            public override Vector2 GetWindowSize() => new Vector2(420, 295);

            public override void OnGUI(Rect rect)
            {
                EditorGUILayout.LabelField("Chain " + request.Field + " to sv v3", EditorStyles.boldLabel);
                var selected = (SvWeave?)EditorGUILayout.ObjectField("Timeline sources", binding, typeof(SvWeave), false);
                if (selected != binding) Choose(selected);
                if (binding == null)
                    EditorGUILayout.HelpBox("Create > sv > Timeline sources. Assign the v3 pack's values file and a separate JSON file containing {}.", MessageType.Info);
                else if (lanes.Count != 0)
                {
                    param = EditorGUILayout.TextField("Timeline parameter", param);
                    template = EditorGUILayout.Popup("Template (* for all)", template, templates.ToArray());
                    lane = EditorGUILayout.Popup("Stat or intrinsic", lane, lanes.ToArray());
                    bool condition = request.Type == global::Tl.ParamType.Bool;
                    if (condition) threshold = EditorGUILayout.TextField("Below", threshold);
                    if (GUILayout.Button("Chain"))
                    {
                        try
                        {
                            var source = condition
                                ? new JsonObject { ["when"] = lanes[lane] + " < " + threshold }
                                : new JsonObject { ["terms"] = new JsonArray(new JsonArray("self." + lanes[lane], "1")) };
                            Chain(request, binding, param.Trim(), templates[template], source.ToJsonString());
                            editorWindow.Close();
                            return;
                        }
                        catch (Exception e) { problem = e.Message; }
                    }
                }
                if (other != null && GUILayout.Button("Other Timeline source"))
                {
                    editorWindow.Close();
                    other(request);
                    return;
                }
                if (problem.Length > 0) EditorGUILayout.HelpBox(problem, MessageType.Error);
            }
        }
    }

    [CustomEditor(typeof(SvWeave))]
    sealed class SvWeaveInspector : UnityEditor.Editor
    {
        string result = "";

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (GUILayout.Button("Compile Timeline sources"))
            {
                try
                {
                    SvWeaveChain.Rebuild((SvWeave)target);
                    result = "Compiled";
                }
                catch (Exception e) { result = e.Message; }
            }
            if (result.Length > 0) EditorGUILayout.HelpBox(result, result == "Compiled" ? MessageType.Info : MessageType.Error);
        }
    }
}
