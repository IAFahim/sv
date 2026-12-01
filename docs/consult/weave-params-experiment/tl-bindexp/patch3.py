import re, sys
src = open(sys.argv[1]).read()
clips = {"0": "JumpClip", "1": "TeleportClip"}
for n, clip in clips.items():
    m = re.search(r"internal static void Frame_%s\(.*?\nframe = new Tl\.Frame<[^\n]*;\n\}\n" % n, src, re.S)
    orig = m.group(0)
    bound = orig.replace(f"Frame_{n}(", f"Frame_{n}_Bound(", 1)
    sig = f"out Tl.Frame<Tl.TlNoSettings<global::BindExp.{clip}>, global::BindExp.{clip}> frame)"
    bound = bound.replace(sig, sig[:-1] + ", ushort __b1, ushort __b2, int __e)")
    copy = f"clip = *(global::BindExp.{clip}*)firstPtr;"
    bound = bound.replace(copy, copy + "\nif (__b1 != 0) global::BindPatch.Apply(ref clip, global::BindTables.Lists + __b1, global::BindTables.Rows + __e);")
    second = f"global::BindExp.{clip} __second = *(global::BindExp.{clip}*)secondPtr;"
    bound = bound.replace(second, second + "\nif (__b2 != 0) global::BindPatch.Apply(ref __second, global::BindTables.Lists + __b2, global::BindTables.Rows + __e);")
    src = src.replace(orig, orig + bound)
i = src.index("internal struct KindPulses_")
head, tail = src[:i], src[i:]
def call(m):
    n = m.group(2); clip = clips[n]; args = m.group(3)
    t = f"Tl.TlNoSettings<global::BindExp.{clip}>"
    decl = f"{t} __t{n}; global::BindExp.{clip} __cc{n}; Tl.Frame<{t}, global::BindExp.{clip}> __f{n};\n"
    a = args.replace(f"out var __t{n}, out var __cc{n}, out var __f{n}", f"out __t{n}, out __cc{n}, out __f{n}")
    return (decl + f"if ((__def->FirstBind | __def->SecondBind) == 0) Frame_{n}({a});\n"
            + f"else Frame_{n}_Bound({a}, __def->FirstBind, __def->FactorSpan == 0 ? (ushort)0 : __def->SecondBind, __e);")
head, k = re.subn(r"(Frame_(\d)\((__row\d, [^;]*out var __f\d)\);)", call, head)
open(sys.argv[2], "w").write(head + tail)
print("call sites split:", k)
