using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Tl.Unity;
using Tl.Unity.Editor;
using UnityEditor;
using UnityEngine;

public static class SvColumnsMenuProbe
{
    static HashSet<string> Expected()
    {
        var wanted = TlMenuStubFiles.Wanted();
        if (wanted.Count == 0)
            throw new InvalidOperationException("Sv Columns: no generated TL menu sources requested");
        var expected = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in wanted)
        {
            var path = Path.Combine(TlMenuStubFiles.Folder, "TlMenus", pair.Key);
            if (!File.Exists(path) || !File.ReadAllBytes(path).SequenceEqual(Encoding.UTF8.GetBytes(pair.Value)))
                throw new InvalidOperationException("Sv Columns: missing or different TL menu source " + pair.Key);
            if (!expected.Add("Tl.Generated." + Path.GetFileNameWithoutExtension(pair.Key)))
                throw new InvalidOperationException("Sv Columns: duplicate expected TL menu " + pair.Key);
        }
        return expected;
    }

    static void RequireIdle()
    {
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
            throw new InvalidOperationException("Sv Columns: Editor compilation or import still in progress");
    }

    static void AddType(HashSet<string> actual, Type type)
    {
        if (type.IsAbstract || type.Namespace != "Tl.Generated" || type.Assembly.GetName().Name != "Tl.Generated.Menus.Editor")
            return;
        if (!actual.Add(type.FullName))
            throw new InvalidOperationException("Sv Columns: duplicate loaded TL menu type " + type.FullName);
    }

    public static void Generate()
    {
        TlMenuStubFiles.Sync();
        Debug.Log("SV-MENU-PROBE generated count=" + Expected().Count);
    }

    public static void RequireReady()
    {
        RequireIdle();
        if (TlMenuStubFiles.Sync())
            throw new InvalidOperationException("Sv Columns: TL menu sources changed after generation phase");
        RequireIdle();
        var expected = Expected();
        var actual = new HashSet<string>(StringComparer.Ordinal);
        foreach (var type in TypeCache.GetTypesDerivedFrom<TlMenuTrack>())
            AddType(actual, type);
        foreach (var type in TypeCache.GetTypesDerivedFrom<TlMenuMarker>())
            AddType(actual, type);
        if (!expected.SetEquals(actual))
            throw new InvalidOperationException("Sv Columns: missing TL menu types " + string.Join(", ", expected.Except(actual).OrderBy(name => name, StringComparer.Ordinal))
                + "; unexpected " + string.Join(", ", actual.Except(expected).OrderBy(name => name, StringComparer.Ordinal)));
        RequireIdle();
        Debug.Log("SV-MENU-PROBE ready count=" + actual.Count);
    }
}
