#nullable enable
using System;
using System.Collections.Generic;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Tl.Unity;
using Tl.Unity.Editor;
using Unity.Entities;
using UnityEditor;
using UnityEngine;
using UnityEngine.Playables;

namespace Sv.Columns.Entities.Timelines
{
    [global::Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
    public static class ColumnsWeaveChain
    {
        public const string Every = "*";

        static readonly JsonSerializerOptions Layout = new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        static readonly JsonSerializerOptions Line = new JsonSerializerOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

        public static string Number(string lane, string times, string add)
        {
            var source = new JsonObject { ["terms"] = new JsonArray(new JsonArray(JsonValue.Create(lane), JsonValue.Create(times))) };
            if (!string.IsNullOrWhiteSpace(add) && add.Trim() != "0")
            {
                source["add"] = add.Trim();
            }

            return source.ToJsonString(Line);
        }

        public static string Condition(string when) => new JsonObject { ["when"] = when }.ToJsonString(Line);

        public static bool IsBool(string source) => JsonNode.Parse(source) is JsonObject body && (body["when"] != null || body["from"] != null);

        public static string WithSource(string packJson, string param, string template, string? source)
        {
            var root = JsonNode.Parse(packJson) as JsonObject ?? throw new ArgumentException("the pack is not a JSON object");
            var timelines = Child(root, "timelines");
            var all = Child(timelines, "params");
            var rules = Child(all, param);
            if (source == null)
            {
                rules.Remove(template);
            }
            else
            {
                rules[template] = JsonNode.Parse(source);
            }

            if (rules.Count == 0)
            {
                all.Remove(param);
            }

            if (all.Count == 0)
            {
                timelines.Remove("params");
            }

            if (timelines.Count == 0)
            {
                root.Remove("timelines");
            }

            return root.ToJsonString(Layout) + "\n";
        }

        static JsonObject Child(JsonObject parent, string name)
        {
            if (parent[name] is JsonObject existing)
            {
                return existing;
            }

            var made = new JsonObject();
            parent[name] = made;
            return made;
        }

        public static string? SourceOf(string packJson, string param, string template) =>
            ((JsonNode.Parse(packJson) as JsonObject)?["timelines"]?["params"]?[param]?[template])?.ToJsonString(Line);

        public static ParamKind KindOf(global::Tl.ParamType type) =>
            type == global::Tl.ParamType.Bool ? ParamKind.Bool : type == global::Tl.ParamType.Int ? ParamKind.Int : ParamKind.Float;

        public static string? Problem(string packJson, string? param = null, global::Tl.ParamType type = global::Tl.ParamType.Float)
        {
            try
            {
                using var pack = PackJson.Read(packJson).Compile();
                var names = pack.Params.Names;
                if (names.Count == 0)
                {
                    return null;
                }

                var kinds = new ParamKind[names.Count];
                for (var p = 0; p < names.Count; p++)
                {
                    kinds[p] = KindOf(names[p] == param ? type : TlProjectSettings.instance.TryParamType(names[p], out var declared) ? declared : global::Tl.ParamType.Float);
                }

                return WithSchemas<string?>(pack, schemas =>
                {
                    using var resolver = new ParamResolver(pack, kinds, Law.Rows, schemas);
                    return null;
                });
            }
            catch (PackException error)
            {
                return string.Join("\n", error.Problems);
            }
            catch (Exception error) when (error is KeyNotFoundException || error is ArgumentException)
            {
                return error.Message;
            }
        }

        public static string? Chain(TlClipEditor.TlChainRequest request, TextAsset pack, string param, string template, string source)
        {
            var problem = TlProjectSettings.ParamNameProblem(param);
            if (problem != null)
            {
                return problem;
            }

            bool isBool;
            try
            {
                isBool = IsBool(source);
            }
            catch (JsonException bad)
            {
                return bad.Message;
            }

            if (isBool != (request.Type == global::Tl.ParamType.Bool))
            {
                return request.Field + " is " + (request.Type == global::Tl.ParamType.Bool ? "a bool, so it needs a condition" : "a number, so it needs a number source, not a condition");
            }

            if (TlProjectSettings.instance.TryParamType(param, out var declared) && declared != request.Type)
            {
                return "'" + param + "' is already a " + declared + " param; " + request.Field + " needs a " + request.Type + " one";
            }

            string json;
            try
            {
                json = WithSource(ColumnsPackEdit.Text(pack), param, template, source);
            }
            catch (Exception invalid) when (invalid is JsonException || invalid is ArgumentException)
            {
                return "the pack file is not valid JSON: " + invalid.Message;
            }

            problem = Problem(json, param, request.Type);
            if (problem != null)
            {
                return problem;
            }

            var name = "Chain " + request.Field + " to sv";
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            if (!TlProjectSettings.instance.TryParamType(param, out _) && !TlProjectSettings.instance.TryAddParam(param, request.Type, out var error))
            {
                return error;
            }

            using (var clip = new SerializedObject(request.Clip))
            {
                clip.FindProperty(request.ParamPath).stringValue = param;
                clip.ApplyModifiedProperties();
            }

            ColumnsPackEdit.Write(pack, json, name);
            Undo.CollapseUndoOperations(group);
            return null;
        }

        public static string? Edit(TextAsset pack, string param, string template, string? source)
        {
            string json;
            try
            {
                json = WithSource(ColumnsPackEdit.Text(pack), param, template, source);
            }
            catch (Exception error) when (error is JsonException || error is ArgumentException)
            {
                return error.Message;
            }

            var problem = Problem(json);
            if (problem != null)
            {
                return problem;
            }

            Undo.IncrementCurrentGroup();
            ColumnsPackEdit.Write(pack, json, (source == null ? "Remove " : "Edit ") + param + " for " + template);
            return null;
        }

        static T WithSchemas<T>(CompiledPack pack, Func<IReadOnlyDictionary<string, CompiledPack>, T> use)
        {
            var schemas = new Dictionary<string, CompiledPack>(StringComparer.Ordinal);
            List<TextAsset>? open = null;
            try
            {
                foreach (var anchor in pack.Params.Anchors)
                {
                    string? name = anchor.Pack;
                    if (name == null || schemas.ContainsKey(name)) continue;
                    open ??= OpenPacks();
                    TextAsset? match = null;
                    foreach (var asset in open)
                    {
                        if (asset.name != name) continue;
                        if (match != null) throw new ArgumentException("More than one open Columns pack is named '" + name + "'. Choose a unique asset name.");
                        match = asset;
                    }

                    if (match == null)
                        throw new ArgumentException("Open a ColumnsWorldAuthoring with pack asset '" + name + "' to check anchor '" + anchor.Name + "'.");
                    schemas.Add(name, PackJson.Read(ColumnsPackEdit.Text(match)).Compile());
                }

                return use(schemas);
            }
            finally
            {
                foreach (var schema in schemas.Values) schema.Dispose();
            }
        }

        public static List<string> Lanes(CompiledPack pack) => WithSchemas(pack, schemas =>
        {
            var lanes = new List<string>();
            void Add(string name, CompiledPack schema)
            {
                foreach (var lane in schema.LaneNames)
                {
                    if (lane[0] != '@') lanes.Add(name + "." + lane);
                }
            }

            Add("self", pack);
            foreach (var anchor in pack.Params.Anchors)
            {
                Add(anchor.Name, anchor.Pack == null ? pack : schemas[anchor.Pack]);
            }

            return lanes;
        });

        internal static List<TextAsset> OpenPacks()
        {
            var packs = new List<TextAsset>();
            foreach (var world in UnityEngine.Object.FindObjectsByType<ColumnsWorldAuthoring>(FindObjectsInactive.Include))
            {
                if (world.Pack != null && !packs.Contains(world.Pack))
                {
                    packs.Add(world.Pack);
                }
            }

            return packs;
        }

        internal static void Open(TlClipEditor.TlChainRequest request)
        {
            PopupWindow.Show(request.Button, new ChainPopup(request, OpenPacks()));
        }

        static string? namesOf;
        static readonly List<string> Names = new List<string>();

        static IReadOnlyList<string> ParamNames(string json)
        {
            if (json == namesOf)
            {
                return Names;
            }

            namesOf = json;
            Names.Clear();
            try
            {
                using var compiled = PackJson.Read(json).Compile();
                Names.AddRange(compiled.Params.Names);
            }
            catch (PackException)
            {
            }

            return Names;
        }

        internal static void TemplateRows(ColumnsEntityAuthoring authoring)
        {
            var pack = authoring.World != null ? authoring.World.Pack : null;
            if (pack == null || string.IsNullOrEmpty(authoring.Template))
            {
                return;
            }

            var json = ColumnsPackEdit.Text(pack);
            var names = ParamNames(json);
            if (names.Count == 0)
            {
                return;
            }

            EditorGUILayout.Space();
            EditorGUILayout.LabelField("Params of template " + authoring.Template, EditorStyles.boldLabel);
            var key = "sv.weave.rows." + AssetDatabase.GetAssetPath(pack) + "." + authoring.Template;
            foreach (var param in names)
            {
                var own = SourceOf(json, param, authoring.Template);
                var shared = SourceOf(json, param, Every);
                using (new EditorGUILayout.HorizontalScope())
                {
                    EditorGUILayout.LabelField(new GUIContent(param, own != null ? "This template's own source." : shared != null ? "The source every template shares. Type here to give this template its own." : "No source: the clip plays its default."), GUILayout.Width(110));
                    var typed = EditorGUILayout.DelayedTextField(own ?? shared ?? string.Empty);
                    if (typed != (own ?? shared ?? string.Empty))
                    {
                        SessionState.SetString(key + "." + param, Edit(pack, param, authoring.Template, string.IsNullOrWhiteSpace(typed) ? null : typed) ?? string.Empty);
                    }

                    using (new EditorGUI.DisabledScope(own == null))
                    {
                        if (GUILayout.Button(new GUIContent("Remove", "Remove this template's own source; the shared one, if any, applies again."), GUILayout.Width(64)))
                        {
                            SessionState.SetString(key + "." + param, Edit(pack, param, authoring.Template, null) ?? string.Empty);
                        }
                    }
                }

                var problem = SessionState.GetString(key + "." + param, string.Empty);
                if (problem.Length > 0)
                {
                    EditorGUILayout.HelpBox(problem, MessageType.Warning);
                }
            }
        }

        public static IDisposable? Preview(World world, Entity entity, PlayableDirector director)
        {
            var authoring = director != null ? director.GetComponent<ColumnsEntityAuthoring>() : null;
            var pack = authoring != null && authoring.World != null ? authoring.World.Pack : null;
            if (authoring == null || pack == null)
            {
                return null;
            }

            var manager = world.EntityManager;
            using var libraries = manager.CreateEntityQuery(ComponentType.ReadOnly<TimelineLibrary>());
            if (libraries.CalculateEntityCount() != 1)
            {
                return null;
            }

            return PreviewRows.Create(ColumnsPackEdit.Text(pack), authoring.Template, authoring.Lanes, libraries.GetSingleton<TimelineLibrary>().Kinds, manager, entity);
        }

        sealed unsafe class PreviewRows : IDisposable
        {
            readonly CompiledPack pack;
            readonly ColumnWorld world;
            readonly ParamResolver resolver;
            readonly global::Tl.ParamTable table;

            PreviewRows(CompiledPack pack, ColumnWorld world, ParamResolver resolver, global::Tl.ParamTable table)
            {
                this.pack = pack;
                this.world = world;
                this.resolver = resolver;
                this.table = table;
            }

            public static PreviewRows? Create(string json, string templateName, ColumnsEntityAuthoring.LaneOverride[]? lanes, KindIndex library, EntityManager manager, Entity entity)
            {
                CompiledPack pack;
                try
                {
                    pack = PackJson.Read(json).Compile();
                }
                catch (PackException)
                {
                    return null;
                }

                var names = pack.Params.Names;
                var kinds = new ParamKind[names.Count];
                var ids = new int[names.Count];
                var template = -1;
                for (var t = 0; t < pack.TemplateNames.Count; t++)
                {
                    template = pack.TemplateNames[t] == templateName ? t : template;
                }

                for (var p = 0; p < names.Count; p++)
                {
                    ids[p] = library.ParamOf(names[p]);
                    kinds[p] = KindOf(ids[p] < 0 ? global::Tl.ParamType.Float : library.ParamTypeOf(ids[p]));
                }

                if (names.Count == 0 || template < 0 || Array.IndexOf(ids, -1) >= 0)
                {
                    pack.Dispose();
                    return null;
                }

                var capacity = pack.TemplateNames.Count * Law.Rows;
                ColumnWorld? world = null;
                ParamResolver? resolver = null;
                global::Tl.ParamTable? table = null;
                try
                {
                    world = new ColumnWorld(pack, capacity);
                    var slot = world.Spawn(template);
                    foreach (var lane in lanes ?? Array.Empty<ColumnsEntityAuthoring.LaneOverride>())
                    {
                        world.Set(slot, pack.Lane(lane.Lane), lane.Value);
                    }

                    resolver = new ParamResolver(pack, kinds, capacity);
                    table = new global::Tl.ParamTable(library.ParamCount, Math.Max(1, resolver.Stride), capacity);
                    var slots = resolver.LayoutOf(template);
                    if (slots.Count == 0)
                    {
                        table.Dispose();
                        resolver.Dispose();
                        world.Dispose();
                        pack.Dispose();
                        return null;
                    }

                    var paramOfSlot = new ushort[slots.Count];
                    for (var s = 0; s < slots.Count; s++)
                    {
                        paramOfSlot[s] = (ushort)ids[slots[s]];
                    }

                    table.SetLayout(slot, table.AddLayout(paramOfSlot));
                    resolver.Bind(table.ValuesOf(0), resolver.Stride);
                    resolver.Resolve(world.View, ReadOnlySpan<ColumnView>.Empty);
                    var rows = manager.CreateEntity(typeof(TimelineParams));
                    manager.SetComponentData(rows, TimelineParams.For(library, table.Rows));
                    manager.AddComponentData(entity, new TimelineParamRow { Value = slot });
                    return new PreviewRows(pack, world, resolver, table);
                }
                catch (Exception error) when (error is PackException || error is KeyNotFoundException || error is ArgumentException)
                {
                    UnityEngine.Debug.LogWarning("sv weave preview plays the baked values: " + error.Message);
                    table?.Dispose();
                    resolver?.Dispose();
                    world?.Dispose();
                    pack.Dispose();
                    return null;
                }
            }

            public void Dispose()
            {
                table.Dispose();
                resolver.Dispose();
                world.Dispose();
                pack.Dispose();
            }
        }

        sealed class ChainPopup : PopupWindowContent
        {
            readonly TlClipEditor.TlChainRequest request;
            readonly List<TextAsset> packs;
            int pack;
            int template;
            int lane;
            string times = "1";
            string add = "0";
            string when = string.Empty;
            string name;
            string? problem;

            public ChainPopup(TlClipEditor.TlChainRequest request, List<TextAsset> packs)
            {
                this.request = request;
                this.packs = packs;
                name = request.Suggested;
            }

            public override Vector2 GetWindowSize() => new Vector2(380, 210);

            public override void OnGUI(Rect rect)
            {
                EditorGUILayout.LabelField("Chain " + request.Field + " to sv", EditorStyles.boldLabel);
                if (packs.Count == 0)
                {
                    EditorGUILayout.HelpBox("For v4, open a scene with a ColumnsWorldAuthoring and assign its pack. For v3, create an sv > Timeline sources asset, assign its values and timelines JSON, then reopen Chain.", MessageType.Info);
                    return;
                }

                var names = new string[packs.Count];
                for (var i = 0; i < names.Length; i++)
                {
                    names[i] = packs[i].name;
                }

                pack = EditorGUILayout.Popup("Pack", Math.Min(pack, packs.Count - 1), names);
                CompiledPack compiled;
                try
                {
                    compiled = PackJson.Read(ColumnsPackEdit.Text(packs[pack])).Compile();
                }
                catch (PackException error)
                {
                    EditorGUILayout.HelpBox("The pack does not compile: " + error.Message, MessageType.Error);
                    return;
                }

                using (compiled)
                {
                    var templates = new List<string> { "every template" };
                    templates.AddRange(compiled.TemplateNames);
                    template = EditorGUILayout.Popup("Template", Math.Min(template, templates.Count - 1), templates.ToArray());
                    name = EditorGUILayout.TextField("Param", name);
                    string source;
                    if (request.Type == global::Tl.ParamType.Bool)
                    {
                        when = EditorGUILayout.TextField(new GUIContent("When", "A condition, like: Health < 50% of MaxHealth and not event Warded"), when);
                        source = Condition(when);
                    }
                    else
                    {
                        string[] lanes;
                        try { lanes = Lanes(compiled).ToArray(); }
                        catch (Exception error) when (error is ArgumentException || error is PackException)
                        {
                            EditorGUILayout.HelpBox(error.Message, MessageType.Error);
                            return;
                        }
                        times = EditorGUILayout.TextField("Times", times);
                        add = EditorGUILayout.TextField("Plus", add);
                        if (lanes.Length == 0)
                        {
                            EditorGUILayout.HelpBox("The selected pack has no numeric lanes.", MessageType.Info);
                            return;
                        }

                        lane = EditorGUILayout.Popup("Value", Math.Min(lane, lanes.Length - 1), lanes);
                        source = Number(lanes[lane], times, add);
                    }

                    if (problem != null)
                    {
                        EditorGUILayout.HelpBox(problem, MessageType.Warning);
                    }

                    if (GUILayout.Button("Chain"))
                    {
                        problem = Chain(request, packs[pack], name.Trim(), template == 0 ? Every : templates[template], source);
                        if (problem == null)
                        {
                            editorWindow.Close();
                        }
                    }
                }
            }
        }
    }
}
