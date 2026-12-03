#nullable enable
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Sv.Columns.Entities.Timelines
{
    public sealed class ColumnsPackEdit : ScriptableObject
    {
        [SerializeField] TextAsset? pack;
        [SerializeField] string json = string.Empty;

        public static string Text(TextAsset pack)
        {
            var path = FullPath(pack);
            return path != null && File.Exists(path) ? File.ReadAllText(path) : pack.text;
        }

        public static void Write(TextAsset pack, string json, string undoName)
        {
            var edit = Find(pack);
            if (edit == null)
            {
                edit = CreateInstance<ColumnsPackEdit>();
                edit.hideFlags = HideFlags.HideAndDontSave;
                edit.pack = pack;
            }

            edit.json = Text(pack);
            Undo.RecordObject(edit, undoName);
            edit.json = json;
            edit.Flush();
        }

        public static void FlushAll()
        {
            foreach (var edit in Resources.FindObjectsOfTypeAll<ColumnsPackEdit>())
            {
                edit.Flush();
            }
        }

        static ColumnsPackEdit? Find(TextAsset pack)
        {
            foreach (var edit in Resources.FindObjectsOfTypeAll<ColumnsPackEdit>())
            {
                if (edit.pack == pack)
                {
                    return edit;
                }
            }

            return null;
        }

        static string? FullPath(TextAsset pack)
        {
            var path = AssetDatabase.GetAssetPath(pack);
            return string.IsNullOrEmpty(path) ? null : Path.GetFullPath(path);
        }

        void Flush()
        {
            if (pack == null || FullPath(pack) is not string full || (File.Exists(full) && File.ReadAllText(full) == json))
            {
                return;
            }

            File.WriteAllText(full, json);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(pack), ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
        }
    }
}
