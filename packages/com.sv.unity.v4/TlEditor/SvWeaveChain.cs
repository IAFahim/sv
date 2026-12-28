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
using UnityEditor.UIElements;
using UnityEngine.UIElements;
using UnityEngine.Playables;
using EcsWorld = Unity.Entities.World;
using Unity.Entities;
using Tl.Unity;
using UnityEngine;

namespace Sv.Unity.Timelines
{
    [InitializeOnLoad]
    [global::Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public sealed class SvWeaveChain : EditorWindow
    {
        static Action<TlClipEditor.TlChainRequest>? chain;
        static Func<string, string>? live;
        static Func<string, string>? guide;
        static TlPreview.ParamsPreview? scrub;
        static readonly List<Session> sessions = new List<Session>();

        static SvWeaveChain()
        {
            EditorApplication.delayCall += Register;
        }

        public static void Register()
        {
            EditorApplication.delayCall -= Register;
            if (TlClipEditor.ChainToHost != Pick)
            {
                chain = TlClipEditor.ChainToHost;
                TlClipEditor.ChainToHost = Pick;
            }
            if (TlExport.ParamSource != Guide)
            {
                guide = TlExport.ParamSource;
                TlExport.ParamSource = Guide;
            }
            if (TlPreview.PreviewParams != Preview)
            {
                scrub = TlPreview.PreviewParams;
                TlPreview.PreviewParams = Preview;
            }
            SvWeave.Published -= Track;
            SvWeave.Published += Track;
            AssemblyReloadEvents.beforeAssemblyReload -= Unregister;
            AssemblyReloadEvents.beforeAssemblyReload += Unregister;
            EditorApplication.playModeStateChanged -= Changing;
            EditorApplication.playModeStateChanged += Changing;
            EditorApplication.projectChanged -= CheckTarget;
            EditorApplication.projectChanged += CheckTarget;
        }

        static void Changing(PlayModeStateChange change)
        {
            if (change == PlayModeStateChange.ExitingPlayMode || change == PlayModeStateChange.ExitingEditMode) ResetSession();
        }

        static void ResetSession()
        {
            ClearTarget();
            foreach (var entry in sessions)
                if (entry.Rows.TryGetTarget(out var rows)) rows.Retired -= Retire;
            sessions.Clear();
            ReleaseLive();
        }

        public static void Unregister()
        {
            EditorApplication.delayCall -= Register;
            AssemblyReloadEvents.beforeAssemblyReload -= Unregister;
            EditorApplication.playModeStateChanged -= Changing;
            SvWeave.Published -= Track;
            EditorApplication.projectChanged -= CheckTarget;
            if (TlClipEditor.ChainToHost == Pick) TlClipEditor.ChainToHost = chain;
            if (TlExport.ParamSource == Guide) TlExport.ParamSource = guide;
            if (TlPreview.PreviewParams == Preview) TlPreview.PreviewParams = scrub;
            chain = null;
            guide = null;
            scrub = null;
            ResetSession();
        }

        static void Pick(TlClipEditor.TlChainRequest request)
        {
            var assets = AssetDatabase.FindAssets("t:SvWeave");
            if (assets.Length == 0 && chain != null) chain(request);
            else UnityEditor.PopupWindow.Show(request.Button, new Picker(request, assets, chain));
        }

        sealed class Session
        {
            internal readonly WeakReference<SvTimelineRows> Rows;
            readonly SvWeave asset;
            readonly string? text;
            string[]? templates;
            Dictionary<(string, string), string>? rules;

            internal Session(SvWeave source, SvTimelineRows rows)
            {
                Rows = new WeakReference<SvTimelineRows>(rows);
                asset = source;
                text = source.Timelines != null ? source.Timelines.text : null;
            }

            internal string Source(string name, int template)
            {
                if (asset == null || text == null) return "v3 program";
                if (rules == null)
                {
                    try
                    {
                        var schema = Read(new SvPackAuthoring(Folder(asset))).Schema;
                        templates = Array.ConvertAll(schema.Templates, item => item.Name);
                        rules = Rules(text);
                    }
                    catch (Exception error) { return asset.name + ": " + error.Message; }
                }
                if ((uint)template >= (uint)templates!.Length) return "template changed";
                return asset.name + " / " + templates[template] + " / " + Rule(rules, name, templates[template]);
            }
        }

        static void Track(SvWeave source, SvTimelineRows rows)
        {
            sessions.RemoveAll(entry => !entry.Rows.TryGetTarget(out _));
            sessions.Add(new Session(source, rows));
            rows.Retired += Retire;
            if (TlClipEditor.LiveValue == Live) return;
            live = TlClipEditor.LiveValue;
            TlClipEditor.LiveValue = Live;
        }

        static void Retire(SvTimelineRows retired)
        {
            sessions.RemoveAll(entry => !entry.Rows.TryGetTarget(out var rows) || rows == retired);
            ReleaseLive();
        }

        static void ReleaseLive()
        {
            if (sessions.Count != 0) return;
            if (TlClipEditor.LiveValue == Live) TlClipEditor.LiveValue = live;
            live = null;
        }

        static string Value(global::Tl.ParamType type, int value) => type switch
        {
            global::Tl.ParamType.Float => BitConverter.Int32BitsToSingle(value).ToString("R", System.Globalization.CultureInfo.InvariantCulture),
            global::Tl.ParamType.Bool => value == 0 ? "false" : "true",
            _ => value.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };

        public static string? Live(string name)
        {
            var parts = new List<string>();
            for (int i = sessions.Count - 1; i >= 0; i--)
            {
                var entry = sessions[i];
                if (!entry.Rows.TryGetTarget(out var rows) || !rows.Inspect(name, (slot, template, type, bits) =>
                {
                    parts.Add("sv v3 slot " + slot + ": " + name + " = " + Value(type, bits) + " ← " + entry.Source(name, template));
                })) sessions.RemoveAt(i);
            }
            var other = live?.Invoke(name);
            if (!string.IsNullOrEmpty(other)) parts.Add(other);
            ReleaseLive();
            return parts.Count == 0 ? null : string.Join("\n", parts);
        }

        static string? Guide(string name)
        {
            var parts = new List<string>();
            var other = guide?.Invoke(name);
            foreach (string guid in AssetDatabase.FindAssets("t:SvWeave"))
            {
                var asset = AssetDatabase.LoadAssetAtPath<SvWeave>(AssetDatabase.GUIDToAssetPath(guid));
                if (asset == null || asset.Timelines == null) continue;
                try
                {
                    var rule = JsonNode.Parse(asset.Timelines.text)?["params"]?[name];
                    if (rule != null) parts.Add("sv v3 " + asset.name + ": " + rule.ToJsonString());
                }
                catch (Exception error) { parts.Add(asset.name + ": " + error.Message); }
            }
            if (parts.Count == 0) return other;
            if (!string.IsNullOrEmpty(other)) parts.Add("Other source: " + other);
            return string.Join("<br>", parts);
        }

        static PlayableDirector? target;
        static PlayableAsset? timeline;
        static SvWeave? selected;
        static TextAsset? values;
        static TextAsset? sources;
        static string templateName = "";
        static ScrubRows? active;
        static string previewIssue = "";

        public static void SelectTarget(SvWeave asset, PlayableDirector director, string template)
        {
            ClearTarget();
            if (asset == null || asset.Values == null || asset.Timelines == null || director == null || director.playableAsset == null)
                throw new ArgumentException("Select a source, a director with a Timeline and a template.");
            var schema = Read(new SvPackAuthoring(Folder(asset))).Schema;
            if (!Array.Exists(schema.Templates, item => item.Name == template)) throw new ArgumentException("Unknown template " + template);
            target = director;
            timeline = director.playableAsset;
            selected = asset;
            values = asset.Values;
            sources = asset.Timelines;
            templateName = template;
        }

        public static void ClearTarget()
        {
            active?.Dispose();
            target = null;
            timeline = null;
            selected = null;
            values = sources = null;
            templateName = previewIssue = "";
        }

        static void CheckTarget()
        {
            if (ReferenceEquals(target, null)) return;
            if (target == null || selected == null || values == null || sources == null ||
                target.playableAsset != timeline || timeline == null || selected.Values != values || selected.Timelines != sources)
                ClearTarget();
        }

        public static IDisposable? Preview(EcsWorld world, Entity player, PlayableDirector director)
        {
            CheckTarget();
            if (target == null || director != target) return scrub?.Invoke(world, player, director);
            active?.Dispose();
            if (!world.IsCreated) return null;
            var manager = world.EntityManager;
            if (!manager.Exists(player) || manager.HasComponent<TimelineParamRow>(player)) return null;
            using var libraries = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineLibrary>());
            using var publishers = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineParams>());
            if (libraries.CalculateEntityCount() != 1 || !publishers.IsEmptyIgnoreFilter) return null;
            var library = libraries.GetSingleton<TimelineLibrary>().Kinds;
            var preview = new ScrubRows();
            try
            {
                var plan = Read(new SvPackAuthoring(Folder(selected!)));
                int role = Array.FindIndex(plan.Schema.Templates, t => t.Name == templateName);
                if (role < 0) throw new ArgumentException("The chosen template was removed. Choose another in Weave Overview.");
                var schema = PackTables.Of(plan);
                var pack = new HostPack(schema.Classes, schema.Channels, schema.Stats, schema.TemplateValues, schema.Cards,
                    schema.Sources, schema.CurveValues, schema.PackHash, schema.ChannelIds);
                var kinds = new Dictionary<string, global::Tl.ParamType>(StringComparer.Ordinal);
                string text = sources!.text;
                foreach (var item in PackJson.ReadTimelines(text).Params)
                {
                    int id = library.ParamOf(item.Param);
                    if (id < 0) throw new ArgumentException("Rebuild the library with the declared parameter '" + item.Param + "'.");
                    kinds[item.Param] = library.ParamTypeOf(id);
                }

                var program = HostParamRows.Load(Bake(plan, text, kinds), pack);
                if (program.LayoutOf(role).Count == 0)
                {
                    previewIssue = "No source for this template. The clip uses its baked values.";
                    return null;
                }

                var state = global::Sv.World.Create(pack.Classes, pack.Channels, Math.Max(256, pack.TemplateValues.Length * Slot.Rows));
                preview.State = state;
                foreach (var item in pack.TemplateValues) state.AddTemplate(Array.ConvertAll(item, value => unchecked((uint)value)));
                preview.Rows = new SvTimelineRows(manager, state, library, program);
                preview.Rows.Bind(player, state.Acquire(role));
                preview.Rows.Sample();
                active = preview;
                previewIssue = "";
                return preview;
            }
            catch (Exception error)
            {
                preview.Dispose();
                previewIssue = error.Message;
                return null;
            }
        }

        sealed class ScrubRows : IDisposable
        {
            internal global::Sv.World? State;
            internal SvTimelineRows? Rows;

            public void Dispose()
            {
                Rows?.Dispose();
                Rows = null;
                State?.Dispose();
                State = null;
                if (active == this) active = null;
            }
        }

        [MenuItem("Window/sv/Weave Overview (v3)")]
        public static void OverviewWindow()
        {
            var window = GetWindow<SvWeaveChain>("v3 Weave");
            if (Selection.activeObject is SvWeave asset) window.ShowSource(asset);
        }

        static string Describe(ParamSource source)
        {
            if (source.When != null) return source.When.ToString();
            if (source.From != null)
                return source.From + (source.AtLeast.HasValue ? " ≥ " + source.AtLeast : "") +
                    (source.AtMost.HasValue ? " ≤ " + source.AtMost : "");
            var parts = new List<string>();
            foreach (var term in source.Terms) parts.Add(term.From + " × " + term.Times);
            if (source.Add != null) parts.Add(source.Add);
            string value = string.Join(" + ", parts);
            if (source.Min != null || source.Max != null) value += " [" + (source.Min ?? "−∞") + ", " + (source.Max ?? "∞") + "]";
            return value;
        }

        static Dictionary<(string, string), string> Rules(string text)
        {
            var rules = new Dictionary<(string, string), string>();
            foreach (var item in PackJson.ReadTimelines(text).Params) rules[(item.Param, item.Template)] = Describe(item);
            return rules;
        }

        static string Rule(Dictionary<(string, string), string> rules, string name, string template) =>
            rules.TryGetValue((name, template), out var source) || rules.TryGetValue((name, "*"), out source) ? source : "clip default";

        public static List<string[]> Overview(PackPlan plan, string text, IReadOnlyList<TlParamSetting> declared, List<string> issues)
        {
            var types = new SortedDictionary<string, global::Tl.ParamType>(StringComparer.Ordinal);
            foreach (var param in declared) types[param.Name] = param.Type;
            var names = new SortedSet<string>(types.Keys, StringComparer.Ordinal);
            var rules = Rules(text);
            foreach (var key in rules.Keys)
            {
                if (names.Add(key.Item1)) issues.Add("Declare '" + key.Item1 + "' in Project Settings > Tl > Params.");
            }

            var header = new List<string> { "Parameter", "TL type" };
            foreach (var template in plan.Schema.Templates) header.Add(template.Name);
            var result = new List<string[]> { header.ToArray() };
            foreach (var name in names)
            {
                var row = new string[header.Count];
                row[0] = name;
                row[1] = types.TryGetValue(name, out var type) ? type.ToString() : "missing";
                for (int i = 2; i < header.Count; i++)
                    row[i] = Rule(rules, name, header[i]);
                result.Add(row);
            }
            if (issues.Count == 0)
            {
                var kinds = new Dictionary<string, ParamKind>(StringComparer.Ordinal);
                foreach (var item in types) kinds.Add(item.Key, (ParamKind)item.Value);
                try { issues.AddRange(HostParams.Compile(plan.Schema, text, kinds).Warnings); }
                catch (PackException e) { issues.AddRange(e.Problems); }
            }
            return result;
        }

        [NonSerialized] ObjectField? sourceField;
        [NonSerialized] ObjectField? directorField;
        [NonSerialized] ScrollView? contents;
        [NonSerialized] string choice = "";

        void CreateGUI()
        {
            sourceField = new ObjectField("Timeline sources") { objectType = typeof(SvWeave), allowSceneObjects = false };
            directorField = new ObjectField("Scrub director") { objectType = typeof(PlayableDirector), allowSceneObjects = true };
            contents = new ScrollView(ScrollViewMode.VerticalAndHorizontal);
            sourceField.RegisterValueChangedCallback(_ => { choice = ""; ClearTarget(); Refresh(); });
            directorField.RegisterValueChangedCallback(_ => { ClearTarget(); Refresh(); });
            rootVisualElement.Add(sourceField);
            rootVisualElement.Add(directorField);
            rootVisualElement.Add(new Button(Refresh) { text = "Refresh sources" });
            rootVisualElement.Add(contents);
            var first = Selection.activeObject as SvWeave;
            if (first == null)
            {
                var assets = AssetDatabase.FindAssets("t:SvWeave");
                if (assets.Length == 1) first = AssetDatabase.LoadAssetAtPath<SvWeave>(AssetDatabase.GUIDToAssetPath(assets[0]));
            }
            ShowSource(first);
        }

        void ShowSource(SvWeave? asset)
        {
            sourceField?.SetValueWithoutNotify(asset);
            if (selected != asset) ClearTarget();
            else directorField?.SetValueWithoutNotify(target);
            Refresh();
        }

        void OnEnable()
        {
            EditorApplication.projectChanged += Refresh;
            Undo.undoRedoPerformed += Refresh;
        }

        void OnDisable()
        {
            EditorApplication.projectChanged -= Refresh;
            Undo.undoRedoPerformed -= Refresh;
            ClearTarget();
        }

        void Refresh()
        {
            if (contents == null) return;
            CheckTarget();
            contents.Clear();
            var asset = sourceField!.value as SvWeave;
            if (asset == null || asset.Timelines == null)
            {
                contents.Add(new HelpBox("Select an sv Timeline sources asset with a values file and separate timelines JSON.", HelpBoxMessageType.Info));
                return;
            }
            try
            {
                var plan = Read(new SvPackAuthoring(Folder(asset)));
                var errors = new List<string>();
                var rows = Overview(plan, asset.Timelines.text, TlProjectSettings.instance.Params, errors);
                foreach (var error in errors) contents.Add(new HelpBox(error, HelpBoxMessageType.Warning));
                var options = new List<string>();
                foreach (var template in plan.Schema.Templates) options.Add(template.Name);
                if (options.Count != 0)
                {
                    var picker = new PopupField<string>("Scrub template", options, Math.Max(0, options.IndexOf(choice)));
                    choice = picker.value;
                    picker.RegisterValueChangedCallback(change => { choice = change.newValue; ClearTarget(); Refresh(); });
                    contents.Add(picker);
                    var director = directorField!.value as PlayableDirector;
                    if (director != null && director.playableAsset != null)
                    {
                        contents.Add(new Button(() =>
                        {
                            if (target == director && selected == asset) ClearTarget();
                            else SelectTarget(asset, director, choice);
                            Refresh();
                        }) { text = target == director && selected == asset ? "Stop scrub override" : "Scrub with this template" });
                    }
                    contents.Add(new HelpBox("Scrub uses template defaults for the selected director in this editor session. Play mode reads the published actor rows.", HelpBoxMessageType.Info));
                    if (previewIssue.Length != 0) contents.Add(new HelpBox(previewIssue, HelpBoxMessageType.Warning));
                }

                foreach (var row in rows)
                {
                    var cells = new VisualElement { style = { flexDirection = FlexDirection.Row } };
                    for (int i = 0; i < row.Length; i++)
                    {
                        var label = new Label(row[i]) { tooltip = row[i] };
                        label.style.width = i == 0 ? 150 : i == 1 ? 90 : 215;
                        label.style.whiteSpace = WhiteSpace.Normal;
                        if (row == rows[0]) label.style.unityFontStyleAndWeight = FontStyle.Bold;
                        cells.Add(label);
                    }
                    contents.Add(cells);
                }
            }
            catch (Exception error)
            {
                contents.Add(new HelpBox(error.Message, HelpBoxMessageType.Error));
            }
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
            if (GUILayout.Button("Open v3 Weave Overview")) SvWeaveChain.OverviewWindow();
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
