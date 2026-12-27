#nullable enable
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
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

        static string Folder(SvWeave asset)
        {
            string file = AssetDatabase.GetAssetPath(asset.Values);
            if (Path.GetFileName(file) != PackSource.ValuesFile)
                throw new ArgumentException("Assign " + PackSource.ValuesFile + " from the v3 pack folder.");
            return Path.GetDirectoryName(file)!;
        }

        static PackPlan Read(SvPackAuthoring pack)
        {
            var plan = pack.Validate();
            return plan.Value ?? throw new ArgumentException(string.Join("\n", SvPackAuthoring.Lines(plan)));
        }

        static Dictionary<string, global::Tl.ParamType> Types(string text, string? proposed = null, global::Tl.ParamType kind = default)
        {
            var kinds = new Dictionary<string, global::Tl.ParamType>(StringComparer.Ordinal);
            foreach (var item in PackJson.ReadTimelines(text).Params)
            {
                var declared = kind;
                if (item.Param != proposed && !TlProjectSettings.instance.TryParamType(item.Param, out declared))
                    throw new ArgumentException("Declare '" + item.Param + "' in Project Settings > Tl > Params.");
                kinds[item.Param] = declared;
            }
            return kinds;
        }

        static byte[] Compile(PackPlan plan, string text, string? proposed = null, global::Tl.ParamType kind = default) =>
            Bake(plan, text, Types(text, proposed, kind));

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
            Store(asset, Compile(Read(new SvPackAuthoring(Folder(asset))), asset.Timelines.text));
        }

        public static void Export(SvWeave asset, string directory)
        {
            if (asset.Timelines == null) throw new ArgumentException("Assign a separate timelines JSON file.");
            string path = AssetDatabase.GetAssetPath(asset.Timelines);
            if (!path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) || Array.IndexOf(SvPackAuthoring.FileNames, Path.GetFileName(path)) >= 0)
                throw new ArgumentException("Assign a separate timelines JSON file.");
            string text = File.ReadAllText(path);
            if (Path.GetFullPath(path) == Path.GetFullPath(Path.Combine(directory, "timelines.sv.json")))
                throw new IOException("Choose a different export folder from the authoring sources.");
            Export(Folder(asset), text, Types(text), directory);
        }

        public static void Export(string folder, string text, IReadOnlyDictionary<string, global::Tl.ParamType> parameters, string directory)
        {
            if (Path.GetFullPath(Path.Combine(folder, PackSource.ValuesFile)) == Path.GetFullPath(Path.Combine(directory, PackSource.ValuesFile)))
                throw new IOException("Choose a different export folder from the authoring pack.");
            var pack = new SvPackAuthoring(folder);
            Bake(Read(pack), text, parameters);
            var kinds = new JsonObject();
            var names = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var item in PackJson.ReadTimelines(text).Params) names.Add(item.Param);
            foreach (string name in names) kinds[name] = parameters[name].ToString();
            var files = new SortedDictionary<string, string>(StringComparer.Ordinal)
            {
                ["timelines.sv.json"] = text,
                ["timelines.types.json"] = kinds.ToJsonString() + "\n"
            };
            for (int i = 0; i < SvPackAuthoring.FileNames.Length; i++) files.Add(SvPackAuthoring.FileNames[i], pack.Text(i));
            Write(files, directory);
        }

        static void Write(SortedDictionary<string, string> files, string directory)
        {
            if (!Path.IsPathFullyQualified(directory) || !Directory.Exists(directory))
                throw new IOException("Choose an existing export folder by absolute path.");
            const string receipt = ".sv-timelines";
            string manifest = Path.Combine(directory, receipt);
            using var hash = SHA256.Create();
            string Digest(string text) => Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(text)));
            var next = new StringBuilder();
            var prior = new StringBuilder();
            foreach (var pair in files)
            {
                next.Append(pair.Key).Append(' ').Append(Digest(pair.Value)).Append('\n');
                string path = Path.Combine(directory, pair.Key);
                if (Directory.Exists(path)) throw new IOException("A folder occupies " + path);
                if (File.Exists(path))
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked file at " + path);
                    prior.Append(pair.Key).Append(' ').Append(Digest(File.ReadAllText(path))).Append('\n');
                }
            }

            if (File.Exists(manifest))
            {
                if ((File.GetAttributes(manifest) & FileAttributes.ReparsePoint) != 0 || File.ReadAllText(manifest) != prior.ToString())
                    throw new IOException("The previous export has changed. Choose another folder to preserve your edits.");
            }
            else if (prior.Length > 0 || Directory.Exists(manifest))
                throw new IOException("The destination already contains SV source files. Choose another folder.");

            files.Add(receipt, next.ToString());
            string staging = Path.Combine(directory, "." + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(staging);
            var moved = new List<string>();
            bool restoring = false;
            try
            {
                foreach (var pair in files) File.WriteAllText(Path.Combine(staging, pair.Key), pair.Value, new UTF8Encoding(false));
                foreach (var name in files.Keys)
                {
                    string path = Path.Combine(directory, name);
                    string staged = Path.Combine(staging, name);
                    if (File.Exists(path)) File.Replace(staged, path, staged + ".old");
                    else File.Move(staged, path);
                    moved.Add(name);
                }
            }
            catch
            {
                restoring = true;
                foreach (string name in moved)
                {
                    string backup = Path.Combine(staging, name + ".old");
                    string path = Path.Combine(directory, name);
                    if (File.Exists(backup)) File.Replace(backup, path, null);
                    else File.Delete(path);
                }
                restoring = false;
                throw;
            }
            finally
            {
                if (!restoring) Directory.Delete(staging, true);
            }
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
            byte[] bytes = Compile(Read(new SvPackAuthoring(Folder(asset))), json, name, request.Type);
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
                    var schema = Read(new SvPackAuthoring(Folder(binding))).Schema;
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
        MessageType severity;

        public override void OnInspectorGUI()
        {
            DrawDefaultInspector();
            if (GUILayout.Button("Compile Timeline sources"))
            {
                try
                {
                    SvWeaveChain.Rebuild((SvWeave)target);
                    result = "Compiled";
                    severity = MessageType.Info;
                }
                catch (Exception e) { result = e.Message; severity = MessageType.Error; }
            }
            if (GUILayout.Button("Export pack and Timeline sources"))
            {
                string directory = EditorUtility.OpenFolderPanel("Export pack and Timeline sources", "", "");
                if (directory.Length == 0) return;
                try
                {
                    SvWeaveChain.Export((SvWeave)target, directory);
                    result = "Exported to " + directory;
                    severity = MessageType.Info;
                }
                catch (Exception e) { result = e.Message; severity = MessageType.Error; }
            }
            if (result.Length > 0) EditorGUILayout.HelpBox(result, severity);
        }
    }
}
