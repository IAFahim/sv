from pathlib import Path
import sys

root = Path(__file__).resolve().parents[1]
adapter = root / "packages/com.sv.unity.v4"
pack = root / "src/Sv.Columns/Pack"
host = root / "src/Sv.Host"
check = sys.argv[1:] == ["--check"]


def section(text, start, end=None):
    first = text.index(start)
    return text[first:text.index(end, first) if end else None]


def write(relative, text):
    file = adapter / relative
    if check:
        if not file.exists() or text != file.read_text():
            sys.exit(f"stale source: {relative}, run python3 tools/sync-weave.py")
    else:
        file.write_text(text)


def body(file):
    source = (pack / file).read_text()
    return source[source.index("namespace Sv.Columns\n{") + len("namespace Sv.Columns\n{\n"):source.rindex("}")]


cond = body("Cond.cs")
param = body("ParamSources.cs")
kernel = (root / "src/Sv.Columns/Runtime/ParamKernel.cs").read_text()
runtime = (host / "HostParamRows.cs").read_text().replace("using Sv.Columns;", """using System.Runtime.CompilerServices;
using Sv.Host.Weave;

[assembly: InternalsVisibleTo("Sv.Unity.V4.Tl.Editor")]""")
runtime += """
namespace Sv.Host.Weave
{
"""
runtime += section(cond, "    public enum CondOp", "    public sealed class Cond").replace("public enum", "internal enum")
runtime += section(param, "    public enum ParamKind", "    public sealed class ParamRule").replace("public enum", "internal enum")
runtime += "    internal static class ParamKernel\n    {\n"
runtime += section(kernel, "        const long Micros =", "        public static void ResolveChunk")
runtime += section(kernel, "        [MethodImpl(MethodImplOptions.AggressiveInlining)]\n        public static int IntOf")
write("Sv.Unity.V4.Tl/SvParamRows.cs", "#nullable enable\n" + runtime)

json_reader = body("PackJson.cs")
column = body("ColumnPack.cs")
compiler = (host / "HostParams.cs").read_text().replace("using Sv.Columns;", "using Sv.Host.Weave;")
compiler = compiler[:compiler.index("        public void Resolve(")] + section(compiler, "        sealed class Compiler")
editor = """#nullable enable
using System.IO;
using System.Runtime.CompilerServices;
""" + compiler
editor += "\nnamespace Sv.Host.Weave\n{\n"
editor += section(body("PackCompiler.cs"), "    public sealed class PackException", "    public static class PackLimits")
editor += section(cond, "    public sealed class Cond")
editor += section(body("CondText.cs"), "    public static class CondText")
editor += section(column, "    public sealed class TimelineOutbox", "        public static List<string> EventNames") + "    }\n\n"
editor += section(column, "    public sealed class HudRows", "    public sealed class ColumnPack")
editor += section(param, "    public sealed class ParamRule", "        internal string Text") + section(param, "        public static bool TryMicros", "    public sealed class ParamSources")
editor += "    internal static class PackJson\n    {\n"
editor += section(json_reader, "        public static TimelineGlue ReadTimelines", "        static RuleSpec? Rule(")
editor += section(json_reader, "        static Cond? When(")
write("Sv.Unity.V4.Tl.Editor/SvTimelineCompiler.cs", (editor + "}\n").replace("public sealed class ", "internal sealed class ").replace("public static class ", "internal static class ").replace("public sealed unsafe class ", "internal sealed unsafe class "))
