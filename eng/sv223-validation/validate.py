#!/usr/bin/env python3
import hashlib
import json
import math
import os
from pathlib import Path, PurePosixPath
from xml.parsers import expat
import stat
import re
import shutil
import signal
import statistics
import subprocess
import sys
import time
import xml.etree.ElementTree as ET

BASE = "aeb0fbf5e0e18fbae7230a4aaf49833138dcdd1c"
BASE_TREE = "81d4d3dcf0c1390a1dbf73f7a408372f73af070f"
DIRECT = "16095ae190825b29088b05c00cd498c4cbf79b24"
DIRECT_TREE = "da0268ecb8a23f4d53010cbf5ded3a8498df937c"
HISTORY = "33062ba17548706b5fc3271ad8a469fe6796c4c4"
TL = "fb42b4e9394d131dad67713746e15cb743c6725f"
PRODUCT = "packages/com.sv.columns.entities/Sv.Columns.Entities.Tl/ColumnsTimelineRequestSystem.cs"
FIXTURE = "packages/com.sv.columns.entities/Sv.Columns.Entities.TlTests/ColumnsTimelineStartTests.cs"
BLOBS = {"stock": "5884852250b13dd1a94229f60d186147f795bc5e",
         "snapshot": "f4b3769bc6d2924b218d83564d02cb987b5a7cad",
         "direct": "f4d4acfa9eb966f76eb0cf906d26539ed6e72448"}
OVERLAY = "d5137a2686d8cacc1e9bc6b6650ea4d062c46e81"
OVERLAY_SHA = "78f334ca08e386023a373f8fb05bdc51e3a55eaf27c9ffea8563d6954108d0c9"
TEST_PREFIX = "Sv.Columns.Entities.TlTests.ColumnsTimelineStartTests."
RED = "An_event_that_leaves_while_unbound_does_not_stop_the_rebound_timeline"
CONTROLS = ("A_live_event_that_leaves_on_the_rebind_tick_keeps_its_leaving_edge",
            "A_stable_authored_binding_has_one_start_and_one_stop_without_repeat")
CASES = ("bound96", "zero3", "zero96", "active96",
         "mixed6-forward", "mixed6-reverse", "mixed9-forward", "mixed9-reverse",
         "mixed396-forward", "mixed396-reverse")
PINS = {
    "bound-steady-96": "a062d8c7ab3e18329f5039b8c81868c6525e700a0b8c8027ca94daf162beee9e",
    "bound-leave-96": "611ffc4faa6c5ac704cb14c339e7b61777376b1a3a9e7725bb073a316168b85f",
    "bound-enter-96": "d6d04240c5a10dd3ffed14a838235f179148f812b4bbedf75c82ce21602109e6",
    "unbound-zero-96": "76971da6e845addf17eea394ba4e37721e3c263bb6a5a65514d1a7d3707d60fa",
    "unbound-active-96": "45bec318a7b1f782c61ab93973043772c6f145cc6d205333a0d758e22d4c55ef",
    "unbound-zero-3": "a36172ebce08bfe11648d557aaf86406809188a7c1f880650b47279cfa6b2f97",
    "unbound-retire-6/1": "d6c5087f0c9d8daf54d59e0e9ff662b9d0835b910b527e7657d77c1694ecbf58",
    "rebind-quiet-6/1": "93bce8df885902d1929c07ba340fbce1bde6fe6cdf057d190beeebb88108b0ce",
    "rebind-leave-6/1": "b299bf1123c6da851dff249f512cfcaea75b416bc68dab3aa81a3da5bad3f702",
    "rebind-enter-6/1": "d3b4011634e7d8e6c03ad14a17393f493d52f83cdc1faf3569f2f6f0fa0600a1",
    "rebind-final-leave-6/1": "396e87cfd53fd512081d24adcf4f5dd8a36c861112f6076f1c5be5079e261ef6",
    "unbound-retire-9/1": "b3780096e68e9b2ecc251c6f7143ad950a1010ac29c52822084c8104aabd76ce",
    "rebind-quiet-9/1": "ec356e87dfe46c7deddbe130e3329fd08022eea566414724919e360a6b18b87f",
    "rebind-leave-9/1": "71ba717549b357fb45030c35a9aacf1969b79406be5c5837c865a45cb35625cf",
    "rebind-enter-9/1": "7e58a90ff507ae8233ea6aad7c2e3cb7ec2c2004c1f9a3d5fbc25a934c8e4812",
    "rebind-final-leave-9/1": "95d42963b6c729e0f9892bf122b665cc65d3a691bee8ba764d9716f3c5c3e118",
    "unbound-retire-396/131": "7658c18c019e521a4a42c993fbacda1371af5ed58e5143f230c5541163abc354",
    "rebind-quiet-396/131": "5bce5252b247ff9786d2264168c17f8cd25d02099bafc70d1447c18bb7640481",
    "rebind-leave-396/131": "5882abb0310e853868444edfa72296ad292e7359b02d6a1ce3f24cba17643c2a",
    "rebind-enter-396/131": "02756a58a9f18b329df9d7aa8bf7bc7769c2c54014c4eb0d32ed8199e253de49",
    "rebind-final-leave-396/131": "942c70affecabb4a6e17a02402a1c9cdbd9661eeb9cd239beb0384017a4e6677",
}
INSTALLED = {
    "com.unity.burst": ("builtin", "2.0.0", "com.unity.burst@c3ed5b778d56"),
    "com.unity.collections": ("builtin", "7.0.0", "com.unity.collections@17da8af265b0"),
    "com.unity.entities": ("builtin", "7.0.0", "com.unity.entities@1cc6ef24b04f"),
    "com.unity.ext.nunit": ("builtin", "2.1.2", "com.unity.ext.nunit@d225f2ff438c"),
    "com.unity.modules.accessibility": ("builtin", "1.0.0", "com.unity.modules.accessibility"),
    "com.unity.modules.animation": ("builtin", "1.0.0", "com.unity.modules.animation"),
    "com.unity.modules.assetbundle": ("builtin", "1.0.0", "com.unity.modules.assetbundle"),
    "com.unity.modules.audio": ("builtin", "1.0.0", "com.unity.modules.audio"),
    "com.unity.modules.director": ("builtin", "1.0.0", "com.unity.modules.director"),
    "com.unity.modules.hierarchy": ("builtin", "1.0.0", "com.unity.modules.hierarchy"),
    "com.unity.modules.hierarchycore": ("builtin", "1.0.0", "com.unity.modules.hierarchycore"),
    "com.unity.modules.imgui": ("builtin", "1.0.0", "com.unity.modules.imgui"),
    "com.unity.modules.jsonserialize": ("builtin", "1.0.0", "com.unity.modules.jsonserialize"),
    "com.unity.modules.particlesystem": ("builtin", "1.0.0", "com.unity.modules.particlesystem"),
    "com.unity.modules.physics": ("builtin", "1.0.0", "com.unity.modules.physics"),
    "com.unity.modules.ui": ("builtin", "1.0.0", "com.unity.modules.ui"),
    "com.unity.modules.uielements": ("builtin", "1.0.0", "com.unity.modules.uielements"),
    "com.unity.modules.uielementscontrols": ("builtin", "1.0.0", "com.unity.modules.uielementscontrols"),
    "com.unity.modules.unityanalytics": ("builtin", "1.0.0", "com.unity.modules.unityanalytics"),
    "com.unity.modules.unitywebrequest": ("builtin", "1.0.0", "com.unity.modules.unitywebrequest"),
    "com.unity.nuget.mono-cecil": ("registry", "1.11.6", "com.unity.nuget.mono-cecil@ecb9724e46ff"),
    "com.unity.profiling.core": ("builtin", "1.0.3", "com.unity.profiling.core@971e5e8f6ea9"),
    "com.unity.scriptablebuildpipeline": ("registry", "4.0.4", "com.unity.scriptablebuildpipeline@76c50996de32"),
    "com.unity.test-framework": ("builtin", "1.9.0", "com.unity.test-framework@02f25c5d8817"),
    "com.unity.test-framework.performance": ("builtin", "7.0.0", "com.unity.test-framework.performance@1c4a33d9e49c"),
    "com.unity.timeline": ("builtin", "7.0.0", "com.unity.timeline@554ebc7710a6"),
}
COMMENT_PROOF_SHA256 = "161fa52e3785c614a4a159c7ebddc5ea2dd6a18781a4bf0500abb40742f34938"
COMMENT_TOKEN = b"__SV_CURRENT_PROBE_ROOT__"
COMMENT_MAX_FILE = 4 * 1024 * 1024
COMMENT_MAX_TOTAL = 64 * 1024 * 1024
COMMENT_IDENTITIES = frozenset((
    ("com.unity.burst", "builtin", "2.0.0", "Runtime/Unity.Burst.gen.csproj"),
    ("com.unity.collections", "builtin", "7.0.0", "Unity.Collections/Unity.Collections.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "DocCodeSamples.Tests/DocCodeSamples.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Burst.Tests/Unity.Burst.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Core.Editor/Unity.Core.Editor.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Deformations/Unity.Deformations.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Build/Unity.Entities.Build.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.CodeGen.Tests/Unity.Entities.CodeGen.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.CodeGen/Unity.Entities.CodeGen.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor.PerformanceTests/Unity.Entities.Editor.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor.Tests/Unity.Entities.Editor.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor/ContentProvider/Selection/Unity.Entities.Editor.Properties.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor/Unity.Entities.Editor.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor/Unity.InternalAPIEditorBridge.002/Unity.InternalAPIEditorBridge.002.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Editor/Unity.InternalAPIEngineBridge.002/Unity.InternalAPIEngineBridge.002.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.EndToEnd.Tests/Unity.Entities.Hybrid.EndToEnd.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.HybridComponents/Unity.Entities.Hybrid.HybridComponents.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.PerformanceTests/Unity.Entities.Hybrid.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.Tests/Baking/ExcludedAssemblyTest/Unity.Entities.Hybrid.Tests.ExcludedAssembly.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.Tests/Baking/SeparateAssembly/Unity.Entities.Hybrid.Tests.SeparateAssembly.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid.Tests/Unity.Entities.Hybrid.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Hybrid/Unity.Entities.Hybrid.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.PerformanceTests/Unity.Entities.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.TestComponents/Unity.Entities.TestComponents.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Tests/Content/ContentDeliveryTests/Unity.Entities.ContentDelivery.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Tests/ExplicitlyDisabledSystem/Unity.Entities.Tests.ExplicitlyDisabledSystem.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Tests/InAnotherAssembly/Unity.Entities.Tests.InAnotherAssembly.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Tests/InAnotherEmptyAssembly/Unity.Entities.Tests.InAnotherEmptyAssembly.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.Tests/Unity.Entities.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.UI.Editor/Unity.Entities.UI.Editor.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities.UI/Unity.Entities.UI.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Entities/Unity.Entities.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Mathematics.Extensions.Hybrid/Unity.Mathematics.Extensions.Hybrid.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Mathematics.Extensions.Tests/Unity.Mathematics.Extensions.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Mathematics.Extensions/Unity.Mathematics.Extensions.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Editor.PerformanceTests/Unity.Scenes.Editor.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Editor.Tests/TypeDependencyCacheTestAssembly/TypeDependencyCacheTestAssembly.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Editor.Tests/Unity.Scenes.Editor.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Editor/Unity.Scenes.Editor.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Hybrid.Tests/Editmode/Content/Unity.Scenes.Hybrid.Tests.Editmode.Content.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Hybrid.Tests/Editmode/Unity.Scenes.Hybrid.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Hybrid.Tests/Playmode/Unity.Scenes.Hybrid.Tests.Playmode.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.PerformanceTests/Unity.Scenes.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes.Tests/Unity.Scenes.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Scenes/Unity.Scenes.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms.Hybrid.Tests/Unity.Transforms.Hybrid.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms.Hybrid/Unity.Transforms.Hybrid.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms.PerformanceTests/Unity.Transforms.PerformanceTests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms.Tests/Jobs/Unity.Transforms.Tests.Jobs.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms.Tests/Unity.Transforms.Tests.gen.csproj"),
    ("com.unity.entities", "builtin", "7.0.0", "Unity.Transforms/Unity.Transforms.gen.csproj"),
    ("com.unity.nuget.mono-cecil", "registry", "1.11.6", "Tests/Editor/Unity.Nuget.Mono-Cecil.gen.csproj"),
    ("com.unity.profiling.core", "builtin", "1.0.3", "Runtime/Unity.Profiling.Core.gen.csproj"),
    ("com.unity.scriptablebuildpipeline", "registry", "4.0.4", "Editor/Unity.ScriptableBuildPipeline.Editor.gen.csproj"),
    ("com.unity.scriptablebuildpipeline", "registry", "4.0.4", "Runtime/Unity.ScriptableBuildPipeline.gen.csproj"),
    ("com.unity.scriptablebuildpipeline", "registry", "4.0.4", "Tests/Editor/Unity.ScriptableBuildPipeline.Editor.Tests.gen.csproj"),
    ("com.unity.scriptablebuildpipeline", "registry", "4.0.4", "Tests/Runtime/TestAssets/Unity.ScriptableBuildPipelineTests.Runtime.Tests.gen.csproj"),
    ("com.unity.scriptablebuildpipeline", "registry", "4.0.4", "Tests/Runtime/Unity.ScriptableBuildPipeline.Tests.gen.csproj"),
    ("com.unity.test-framework", "builtin", "1.9.0", "UnityEditor.TestRunner/UnityEditor.TestRunner.gen.csproj"),
    ("com.unity.test-framework", "builtin", "1.9.0", "UnityEngine.TestRunner/UnityEngine.TestRunner.gen.csproj"),
    ("com.unity.test-framework.performance", "builtin", "7.0.0", "Editor/Unity.PerformanceTesting.Editor.gen.csproj"),
    ("com.unity.test-framework.performance", "builtin", "7.0.0", "Runtime/Unity.PerformanceTesting.gen.csproj"),
    ("com.unity.timeline", "builtin", "7.0.0", "Editor/Unity.Timeline.Editor.gen.csproj"),
    ("com.unity.timeline", "builtin", "7.0.0", "Runtime/Unity.Timeline.gen.csproj"),
))

UNITY_REGISTRY = "https://packages.unity.com"
LOCAL_DECLARED = {
    "com.sv.columns": "file:<SV>/packages/com.sv.columns",
    "com.sv.columns.entities": "file:<SV>/packages/com.sv.columns.entities",
    "com.tl.unity": "file:<TL>/unity/com.tl.unity",
}
DIRECT_DECLARED = {
    **LOCAL_DECLARED,
    "com.unity.entities": "7.0.0",
    "com.unity.test-framework": "1.6.0",
    "com.unity.modules.jsonserialize": "1.0.0",
    "com.unity.modules.imgui": "1.0.0",
    "com.unity.modules.physics": "1.0.0",
    "com.unity.modules.ui": "1.0.0",
    "com.unity.modules.uielements": "1.0.0",
}
DIAGNOSTIC = re.compile(r"\b(?:error|warning)\s*(?:CS|BC)\d+", re.I)
GIB = 1024 ** 3
CANCEL_SIGNAL = None

def cancel(signum, _):
    global CANCEL_SIGNAL
    CANCEL_SIGNAL = signum

def check_cancel():
    if CANCEL_SIGNAL is not None:
        raise RuntimeError(f"workflow cancelled (signal {CANCEL_SIGNAL})")

HELPERS = ("Unity.Licensing.Client", "VBCSCompiler", "UnityAutoQuitter")
COMPETING = re.compile(r"^(Unity$|Unity Main Thre|UnityAutoQuitte|UnityShaderComp|bee_backend|dotnet$|testhost|VBCSCompiler|MSBuild)", re.I)

def competing_process(row):
    if COMPETING.match(row["comm"]):
        return True
    if row["comm"] == "MainThread":
        # Actual prior UnityPackageManager used this generic comm. Inspect only
        # executable identity, not command lines or process data.
        try:
            exe = os.readlink(Path("/proc") / str(row["pid"]) / "exe")
        except (FileNotFoundError, ProcessLookupError, PermissionError):
            return False
        return Path(exe).name == "UnityPackageManager"
    return False

def proc_row(pid):
    try:
        raw = (Path("/proc") / str(pid) / "stat").read_text()
    except (FileNotFoundError, ProcessLookupError, PermissionError):
        return None
    end = raw.rfind(")")
    if end < 0:
        return None
    fields = raw[end+2:].split()
    if len(fields) < 20:
        return None
    return {"pid": int(raw.split(" ", 1)[0]), "comm": raw[raw.index("(")+1:end],
            "state": fields[0], "ppid": int(fields[1]), "pgid": int(fields[2]),
            "sid": int(fields[3]), "start": int(fields[19]),
            "cpu_ticks": int(fields[11]) + int(fields[12])}

def process_table():
    rows = {}
    for p in Path("/proc").iterdir():
        if p.name.isdecimal():
            row = proc_row(int(p.name))
            if row is not None:
                rows[row["pid"]] = row
    return rows

def proc_uid(pid):
    try:
        status = (Path("/proc") / str(pid) / "status").read_text()
    except (FileNotFoundError, ProcessLookupError):
        return None
    except PermissionError:
        return ()
    line = next((x for x in status.splitlines() if x.startswith("Uid:")), "")
    return tuple(map(int, line.split()[1:])) if line else ()

def proc_identity(expected):
    pid = expected["pid"]
    p = Path("/proc") / str(pid)
    row = proc_row(pid)
    if row is None:
        return None
    keys = ("pid", "pgid", "sid", "start", "comm")
    need(all(row[k] == expected[k] for k in keys), "process identity changed before inspection")
    uid = proc_uid(pid)
    if uid is None:
        return None
    need(len(uid) >= 2 and uid[0] == uid[1] == os.geteuid(), "unverified process UID")
    try:
        executable = os.readlink(p / "exe")
        st = (p / "exe").stat()
    except (FileNotFoundError, ProcessLookupError):
        if proc_row(pid) is None or row["state"] == "Z":
            return None
        raise RuntimeError("own process executable not verifiable")
    need(not executable.endswith(" (deleted)") and Path(executable).is_absolute(),
         "unknown/deleted process executable")
    again = proc_row(pid)
    if again is None:
        return None
    need(all(again[k] == row[k] for k in keys) and proc_uid(pid) == uid, "process changed during inspection")
    return {**row, "uid": list(uid), "exe": executable, "exe_dev": st.st_dev, "exe_ino": st.st_ino}

def comm_is(comm, name):
    return comm == name or comm == name[:15]

def path_in(path, root):
    try:
        Path(path).resolve().relative_to(Path(root).resolve())
        return True
    except (ValueError, OSError):
        return False

class OwnSession:
    IDENTITY = ("pid", "pgid", "sid", "start", "comm", "uid", "exe", "exe_dev", "exe_ino")
    ROOT_STABLE = ("pid", "pgid", "sid", "start", "uid", "exe", "exe_dev", "exe_ino")

    def __init__(self, proc, executable, unity, unity_identity, root, scratch, evidence, label):
        self.proc = proc
        self.gid = proc.pid
        self.expected_executable = Path(shutil.which(str(executable)) or str(executable)).resolve()
        self.unity = Path(unity).resolve()
        self.unity_identity = unity_identity
        self.unity_root = self.unity.parent
        self.root = root
        self.scratch = scratch
        self.evidence = evidence
        self.label = label
        self.observed = {}
        self.frozen_membership = False
        self.sessions = {}
        self.session_fds = {}
        self.root_identity = None
        self.initial_issue = None
        self.proc.poll()
        first = proc_row(proc.pid) if self.proc.returncode is None else None
        if first is not None:
            fd = None
            try:
                fd, ident = self.open_verified(first)
                need(ident["sid"] == ident["pgid"] == self.gid and ident["pid"] == self.gid and
                     Path(ident["exe"]).resolve() == self.expected_executable,
                     "spawn is not the expected same-session own executable")
                if self.expected_executable == self.unity:
                    need(self.exact_editor(ident), "direct Editor executable identity changed")
                self.root_identity = ident
                self.sessions[self.gid] = ident
                self.session_fds[self.gid] = fd
                fd = None
                self.observed[ident["pid"]] = (ident["start"], ident["sid"], ident["pgid"])
                self.record("spawn", ident)
            except ProcessLookupError:
                pass
            except Exception as e:
                self.initial_issue = str(e)
            finally:
                if fd is not None:
                    os.close(fd)
        if self.root_identity is None and self.proc.poll() is not None:
            self.record("spawn-exited-before-inspection", {"expected_pid_and_session": self.gid,
                                                           "returncode": self.proc.returncode})
        self.previous_cpu = None

    def record(self, action, data):
        with self.evidence.open("a", encoding="utf-8") as f:
            f.write(json.dumps({"label": self.label, "action": action, "time_utc": time.time(),
                                "detail": data}, sort_keys=True) + "\n")

    def close(self):
        for fd in self.session_fds.values():
            os.close(fd)
        self.session_fds.clear()

    def exact_editor(self, ident):
        return ((Path(ident["exe"]).resolve(), ident["exe_dev"], ident["exe_ino"]) ==
                self.unity_identity)

    def same_recorded_root(self, old, now):
        stable = all(now[k] == old[k] for k in self.ROOT_STABLE)
        unity_names = ("Unity", "Unity Main Thre", "Unity Main Thread")
        comm_ok = now["comm"] == old["comm"] or (self.exact_editor(old) and self.exact_editor(now) and
                   old["comm"] in unity_names and now["comm"] in unity_names)
        return stable and comm_ok

    def recorded_root_now(self, row):
        old = self.sessions[row["pid"]]
        now = proc_identity(row)
        if now is None:
            raise ProcessLookupError("recorded root exited")
        need(self.same_recorded_root(old, now), "recorded session root changed executable/UID/start/comm")
        now = self.repeat_verified(self.session_fds[row["pid"]], now)
        need(self.same_recorded_root(old, now), "recorded root lost retained PIDFD identity")
        return now

    def repeat_verified(self, fd, old):
        now = proc_identity(old)
        if now is None:
            raise ProcessLookupError("recorded process exited")
        need(all(now[k] == old[k] for k in self.IDENTITY) and now["state"] != "Z",
             "PIDFD process identity changed or zombie")
        signal.pidfd_send_signal(fd, 0, None, 0)
        latest = proc_identity(now)
        if latest is None:
            raise ProcessLookupError("recorded process exited after PIDFD check")
        need(all(latest[k] == now[k] for k in self.IDENTITY) and latest["state"] != "Z",
             "PIDFD process identity changed after live check")
        return latest

    def open_verified(self, row):
        before = proc_identity(row)
        if before is None or before["state"] == "Z":
            raise ProcessLookupError("process not live for verification")
        fd = os.pidfd_open(before["pid"], 0)
        try:
            return fd, self.repeat_verified(fd, before)
        except BaseException:
            os.close(fd)
            raise

    def members(self, table):
        known_ids = set(self.sessions) | {self.gid}
        candidates = {pid: row for pid, row in table.items()
                      if row["pgid"] in known_ids or row["sid"] in known_ids}
        own, issues = {}, []
        invalid_sessions = set()
        live_sessions = set()
        for sid, leader in self.sessions.items():
            current = table.get(sid)
            if current is None or current["state"] == "Z":
                continue
            try:
                self.recorded_root_now(current)
                live_sessions.add(sid)
            except ProcessLookupError:
                latest = proc_row(sid)
                if latest is not None and latest["state"] != "Z":
                    invalid_sessions.add(sid)
                    issues.append(f"recorded root live but unverifiable: {sid}")
            except Exception as e:
                invalid_sessions.add(sid)
                issues.append(f"recorded root identity changed: {sid}: {e}")
                self.record("refuse-recorded-root", current)
        if self.root_identity is None and candidates:
            issues.append("own session leader identity was never observed")
        for pid, row in candidates.items():
            uid = proc_uid(pid)
            if uid is None:
                table.pop(pid, None)
                continue
            leader = self.sessions.get(row["sid"])
            previous = self.observed.get(pid)
            observed_exact = previous == (row["start"], row["sid"], row["pgid"])
            moved = previous is not None and previous[0] == row["start"] and previous[1:] != (row["sid"], row["pgid"])
            adopted_leader = leader is not None and pid == leader["pid"] and row["start"] == leader["start"]
            if (leader is None or row["sid"] in invalid_sessions or
                ((self.frozen_membership or row["sid"] not in live_sessions) and not observed_exact) or
                row["pgid"] != row["sid"] or row["start"] < leader["start"] or
                (pid == row["sid"] and not adopted_leader) or
                (moved and not adopted_leader) or len(uid) < 2 or uid[0] != os.geteuid() or uid[1] != os.geteuid()):
                issues.append(f"unverified same-session process {pid}:{row['comm']}")
                self.record("unverified-member", {**row, "uid": list(uid)})
                continue
            own[pid] = row
        return own, issues

    def adopt_editor(self, row, own):
        need(self.root_identity is not None and row["pid"] == row["sid"] == row["pgid"] and
             row["pid"] not in self.sessions and row["start"] >= self.root_identity["start"],
             "not a novel own-descended Editor session root")
        chain = []
        parent = own.get(row["ppid"])
        visited = {row["pid"]}
        # Require a still-live PPID chain in already verified own membership
        # all the way to a previously recorded session leader.
        while parent is not None:
            need(parent["pid"] not in visited and parent["state"] != "Z", "invalid live parent chain")
            visited.add(parent["pid"])
            chain.append(parent)
            leader = self.sessions.get(parent["pid"])
            if leader is not None and leader["start"] == parent["start"] and parent["pid"] == parent["sid"] == parent["pgid"]:
                break
            parent = own.get(parent["ppid"])
        need(chain and chain[-1]["pid"] in self.sessions and
             self.sessions[chain[-1]["pid"]]["start"] == chain[-1]["start"] and
             row["start"] >= chain[0]["start"], "new Editor has no live recorded parent-session chain")
        temporary = []
        child_fd = None
        try:
            verified_parents = []
            for ancestor in chain:
                if ancestor["pid"] in self.session_fds and ancestor["pid"] == ancestor["sid"]:
                    fd = self.session_fds[ancestor["pid"]]
                    ident = self.recorded_root_now(ancestor)
                    need(ident["start"] == ancestor["start"], "recorded parent leader start changed")
                else:
                    fd, ident = self.open_verified(ancestor)
                    temporary.append(fd)
                need(ident["sid"] == ident["pgid"] == ancestor["sid"] and
                     ident["start"] == ancestor["start"], "parent identity left its owned session")
                verified_parents.append((fd, ident))
            child_fd, child = self.open_verified(row)
            need(self.exact_editor(child), "new session child is not the exact approved Unity executable")
            # Repeat all parent/child PIDFD and identity checks; verify current
            # PPID links from child through every live parent to the registered root.
            verified_parents = [(fd, self.repeat_verified(fd, ident)) for fd, ident in verified_parents]
            child = self.repeat_verified(child_fd, child)
            need(self.exact_editor(child) and child["pid"] == child["sid"] == child["pgid"] and
                 child["start"] >= verified_parents[0][1]["start"] and child["ppid"] == verified_parents[0][1]["pid"],
                 "child PPID/Editor identity changed during registration")
            for (_, a), (_, b) in zip(verified_parents, verified_parents[1:]):
                need(a["ppid"] == b["pid"] and a["start"] >= b["start"], "parent chain changed during registration")
            root = verified_parents[-1][1]
            need(root["pid"] in self.sessions and self.same_recorded_root(self.sessions[root["pid"]], root),
                 "parent-chain root changed")
            # Final live parent and child checks directly before recording.
            verified_parents = [(fd, self.repeat_verified(fd, ident)) for fd, ident in verified_parents]
            immediate = verified_parents[0][1]
            for (_, a), (_, b) in zip(verified_parents, verified_parents[1:]):
                need(a["ppid"] == b["pid"], "final live parent chain changed")
            need(self.same_recorded_root(self.sessions[verified_parents[-1][1]["pid"]], verified_parents[-1][1]),
                 "final recorded root identity changed")
            child = self.repeat_verified(child_fd, child)
            need(child["ppid"] == immediate["pid"] and child["start"] >= immediate["start"] and
                 self.exact_editor(child), "direct child relation lost before registration")
            self.record("register-owned-editor-session", {"child": child, "parent_chain":
                        [immediate] + [x[1] for x in verified_parents[1:]], "retained_pidfd": True})
            self.sessions[child["pid"]] = child
            self.session_fds[child["pid"]] = child_fd
            child_fd = None
            self.observed[child["pid"]] = (child["start"], child["sid"], child["pgid"])
            return True
        finally:
            if child_fd is not None:
                os.close(child_fd)
            for fd in temporary:
                os.close(fd)

    def scan(self):
        table = process_table()
        failures = {}
        issues = [self.initial_issue] if self.initial_issue else []
        # Only exact Unity Editor session roots can be registered, and only
        # while the already recorded own parent chain is still observed alive.
        while True:
            own, member_issues = self.members(table)
            if self.frozen_membership:
                break
            added = False
            for pid, row in list(table.items()):
                if pid in own or row["state"] == "Z" or row["ppid"] not in own or pid in failures:
                    continue
                if row["pid"] == row["sid"] == row["pgid"] and pid not in self.sessions:
                    try:
                        added |= self.adopt_editor(row, own)
                    except Exception as e:
                        still = proc_row(pid)
                        if still is None or still["start"] != row["start"]:
                            table.pop(pid, None)
                            continue
                        failures[pid] = str(e)
                        self.record("refuse-new-session", {**row, "error": str(e)})
            if not added:
                break
            table = process_table()
        own, member_issues = self.members(table)
        issues.extend(member_issues)
        for pid, row in table.items():
            seen = self.observed.get(pid)
            current = (row["start"], row["sid"], row["pgid"])
            if seen is not None and row["start"] == seen[0] and current != seen and pid not in own:
                issues.append(f"observed descendant escaped owned sessions: {pid}:{row['comm']}")
                self.record("escaped-observed", row)
            if row["ppid"] in own and pid not in own and row["state"] != "Z":
                issues.append(f"direct child outside verified owned sessions: {pid}:{row['comm']}")
                self.record("escaped-child", {**row, "registration_error": failures.get(pid)})
        for pid, row in own.items():
            self.observed[pid] = (row["start"], row["sid"], row["pgid"])
        return own, issues, table

    def external_quiet(self, out, root, periodic, snapshot=None):
        own, issues, table = self.scan() if snapshot is None else snapshot
        need(not issues, "; ".join(issues))
        external = [row for pid, row in table.items() if pid not in own and pid != os.getpid()]
        competing = sorted({r["comm"] for r in external if r["state"] != "Z" and competing_process(r)})
        info = capacities(out, root, enforce=False)
        total, _ = cpu_ticks()
        current = {(row["pid"], row["start"]): row["cpu_ticks"] for row in external}
        observed_fraction = None
        if self.previous_cpu is not None:
            prior_total, prior = self.previous_cpu
            if total > prior_total:
                observed = sum(max(0, ticks - prior.get(key, 0)) for key, ticks in current.items())
                observed_fraction = observed / (total - prior_total)
        self.previous_cpu = (total, current)
        info.update(label=self.label, own_session=self.gid, registered_sessions=sorted(self.sessions), own_processes=len(own),
                    competing=competing, observed_external_cpu_fraction=observed_fraction,
                    periodic=periodic, time_utc=time.time())
        with (out / "quiet.jsonl").open("a", encoding="utf-8") as f:
            f.write(json.dumps(info, sort_keys=True) + "\n")
        require_capacity(info)
        need(not competing, f"external competing process during {self.label}: {competing}")
        if observed_fraction is not None:
            need(observed_fraction <= 0.05, f"observed external CPU busy during {self.label}: {observed_fraction:.3f}")

    def helper(self, ident):
        name = Path(ident["exe"]).name
        for expected in HELPERS:
            if not comm_is(ident["comm"], expected):
                continue
            if expected == "VBCSCompiler":
                dotnet = shutil.which("dotnet")
                trusted_host = name == "dotnet" and (path_in(ident["exe"], self.unity_root) or
                    (dotnet is not None and Path(ident["exe"]).resolve() == Path(dotnet).resolve()))
                return name == expected or trusted_host
            return name == expected
        return False

    def abort_member(self, ident):
        exe = Path(ident["exe"]).resolve()
        name = exe.name
        if ident["pid"] == self.gid and self.root_identity and ident["start"] == self.root_identity["start"]:
            return exe == self.expected_executable or self.exact_editor(ident)
        if self.helper(ident):
            return True
        if self.exact_editor(ident):
            return True
        for tool in ("bash", "python3"):
            exact = shutil.which(tool)
            if exact is not None and exe == Path(exact).resolve() and comm_is(ident["comm"], name):
                return True
        dotnet = shutil.which("dotnet")
        if dotnet is not None and exe == Path(dotnet).resolve() and comm_is(ident["comm"], "dotnet"):
            return True
        # Compilation and test descendants are allowed on actual abort only, and
        # only when their real executable lives in the pinned Editor or owned probe.
        return (name in ("dotnet", "testhost", "bee_backend", "UnityShaderCompiler") and
                comm_is(ident["comm"], name) and
                (path_in(exe, self.unity_root) or path_in(exe, self.scratch) or path_in(exe, self.root)))

    def eligible(self, rows, abort):
        result = []
        issues = []
        for row in rows.values():
            if row["state"] == "Z":
                continue
            try:
                ident = proc_identity(row)
                if ident is None:
                    continue
                allowed = self.abort_member(ident) if abort else self.helper(ident)
                if not allowed:
                    self.record("refuse-unknown-or-active", ident)
                    issues.append(f"not an approved own {'abort member' if abort else 'lingering helper'}: "
                                  f"{ident['pid']}:{ident['comm']}")
                    continue
                result.append(ident)
            except Exception as e:
                self.record("refuse-unverified-identity", {**row, "error": str(e)})
                issues.append(str(e))
        return result, issues

    def signal_one(self, ident, sig, abort):
        pid = ident["pid"]
        leader = self.sessions.get(ident["sid"])
        need(leader is not None and ident["pgid"] == ident["sid"] and ident["start"] >= leader["start"],
             "signal candidate has no recorded owned session")
        retained = pid == leader["pid"] and ident["start"] == leader["start"]
        fd = None
        try:
            if retained:
                fd = self.session_fds[pid]
                now = self.recorded_root_now(ident)
                need(self.same_recorded_root(leader, now), "signal root executable changed")
            else:
                current_leader = proc_row(leader["pid"])
                if current_leader is not None and current_leader["state"] != "Z":
                    self.recorded_root_now(current_leader)
                else:
                    need(self.observed.get(pid) == (ident["start"], ident["sid"], ident["pgid"]),
                         "dead session leader cannot authenticate an unobserved numeric member")
                fd, now = self.open_verified(ident)
            need(all(now[k] == ident[k] for k in self.IDENTITY) and now["sid"] == now["pgid"] == leader["sid"] and
                 now["start"] >= leader["start"], "PIDFD target lost exact recorded own session identity")
            need(self.abort_member(now) if abort else self.helper(now), "PIDFD target not eligible")
            self.record("signal-before", {**now, "signal": sig.name, "abort": abort,
                                           "recorded_session_root": leader["pid"], "retained_pidfd": retained})
            try:
                signal.pidfd_send_signal(fd, sig, None, 0)
                self.record("signal-sent", {**now, "signal": sig.name, "abort": abort})
                return True
            except ProcessLookupError:
                self.record("exited-before-signal", now)
                return False
        except ProcessLookupError:
            return False
        finally:
            if fd is not None and not retained:
                os.close(fd)

    def cleanup(self, abort, grace):
        self.proc.poll()
        rows, issues, table = self.scan()
        external_competing = sorted({r["comm"] for pid, r in table.items()
                                     if pid not in rows and r["state"] != "Z" and competing_process(r)})
        if not abort:
            # No action toward a potentially shared licensing/compiler helper
            # while any foreign Unity/build/test process is active.
            need(not issues and not external_competing,
                 "unverified own group or external workload; no normal helper signals")
        candidates, unknown = self.eligible(rows, abort)
        possible_shared = set()
        def exclude_shared(items, competing_names):
            permitted = []
            for ident in items:
                key = (ident["pid"], ident["start"])
                sensitive = comm_is(ident["comm"], "Unity.Licensing.Client") or comm_is(ident["comm"], "VBCSCompiler")
                if abort and sensitive and (competing_names or key in possible_shared):
                    possible_shared.add(key)
                    self.record("refuse-possibly-shared-helper", ident)
                    continue
                permitted.append(ident)
            return sorted(permitted, key=lambda x: self.helper(x))
        if not abort:
            need(not unknown, "; ".join(unknown))
        term_sent = set()
        def signal_key(ident):
            return (ident["pid"], ident["start"], ident["sid"], ident["pgid"], ident["comm"],
                    tuple(ident["uid"]), ident["exe"], ident["exe_dev"], ident["exe_ino"])
        for ident in exclude_shared(candidates, external_competing):
            if self.signal_one(ident, signal.SIGTERM, abort):
                term_sent.add(signal_key(ident))
        end = time.monotonic() + grace
        while time.monotonic() < end:
            self.proc.poll()
            rows, scan_issues, _ = self.scan()
            if not rows:
                need(not issues and not unknown and not scan_issues and not possible_shared, "unresolved process identity or possibly shared helper")
                return
            time.sleep(0.1)
        self.proc.poll()
        rows, scan_issues, table = self.scan()
        candidates, more_unknown = self.eligible(rows, abort)
        external_competing = sorted({r["comm"] for pid, r in table.items()
                                     if pid not in rows and r["state"] != "Z" and competing_process(r)})
        if not abort:
            need(not scan_issues and not more_unknown and not external_competing,
                 "identity/quiet check changed; no further normal helper signals")
        for ident in exclude_shared(candidates, external_competing):
            if signal_key(ident) in term_sent:
                self.signal_one(ident, signal.SIGKILL, abort)
            else:
                self.record("late-residual-term-only", ident)
                self.signal_one(ident, signal.SIGTERM, abort)
        end = time.monotonic() + 2
        while time.monotonic() < end:
            self.proc.poll()
            rows, final_issues, _ = self.scan()
            if not rows:
                need(not issues and not unknown and not scan_issues and not more_unknown and not final_issues and not possible_shared,
                     "unresolved process identity or possibly shared helper")
                return
            time.sleep(0.1)
        rows, final_issues, _ = self.scan()
        for row in rows.values():
            self.record("remaining-owned-session-process", row)
        need(not rows and not issues and not unknown and not scan_issues and not more_unknown and not final_issues and not possible_shared,
             "own session not demonstrably clean; HOLD, no unknown/escaped/foreign/shared signals")

def need(value, msg):
    if not value:
        raise RuntimeError(msg)

def sha(path):
    h = hashlib.sha256()
    with path.open("rb") as f:
        for block in iter(lambda: f.read(1024 * 1024), b""):
            check_cancel()
            h.update(block)
    return h.hexdigest()

def git(root, *args):
    check_cancel()
    return subprocess.check_output(["git", "--no-optional-locks", "-C", str(root), *args], text=True)

def blob(root, path):
    return git(root, "hash-object", str(path)).strip()

def require_checkout(root, head, tree=None):
    need(root.is_dir() and root.resolve() == root and root.stat().st_uid == os.geteuid(),
         f"checkout missing, foreign or noncanonical: {root.name}")
    need(git(root, "rev-parse", "HEAD").strip() == head, f"wrong head: {root.name}")
    actual_tree = git(root, "rev-parse", "HEAD^{tree}").strip()
    need(tree is None or actual_tree == tree, f"wrong tree: {root.name}")
    need(not git(root, "status", "--porcelain", "--untracked-files=all"), f"dirty checkout: {root.name}")
    return actual_tree

def entries(root):
    lines = git(root, "ls-tree", "-r", "-z", "HEAD").split("\0")
    return dict(item.split("\t", 1)[::-1] for item in lines if item)

def write_json(path, value):
    path.write_text(json.dumps(value, indent=2, sort_keys=True) + "\n", encoding="utf-8")

def read_json(path):
    return json.loads(path.read_text(encoding="utf-8"))

def require_new(path):
    need(not path.exists() and not path.is_symlink(), f"scratch path already exists: {path.name}")

def no_diagnostics(path):
    need(path.is_file() and path.resolve() == path and path.stat().st_size > 0,
         f"missing/noncanonical log: {path.name}")
    text = path.read_text(encoding="utf-8", errors="replace")
    need(not DIAGNOSTIC.search(text), f"C#/Burst diagnostic: {path.name}")
    need(re.search(r"(?m)^Unity Editor version:\s+7000\.0\.0b2 \(60b2a45256de\)\s*$", text) and
         re.search(r"(?m)^Batch mode:\s+YES\s*$", text) and
         re.search(r"(?m)^Architecture:\s+x86_64\s*$", text), "actual native Editor header mismatch")

def require_capacity(info):
    remaining = min(info["disk_free"].values())
    need(remaining >= info["disk_floor"], f"disk prerequisite failed; remaining={remaining}")
    need(info["memory_available"] >= info["memory_floor"],
         f"memory prerequisite failed; available={info['memory_available']}")

def capacities(out, root, initial=False, enforce=True):
    limit = 20 * GIB if initial else 8 * GIB
    disks = {str(p): shutil.disk_usage(p).free for p in (out, root)}
    avail = next(int(line.split()[1]) * 1024 for line in Path("/proc/meminfo").read_text().splitlines()
                 if line.startswith("MemAvailable:"))
    info = {"disk_free": disks, "memory_available": avail, "disk_floor": limit, "memory_floor": 8 * GIB}
    if enforce:
        require_capacity(info)
    return info

def cpu_ticks():
    values = list(map(int, Path("/proc/stat").read_text().splitlines()[0].split()[1:9]))
    return sum(values), values[3] + values[4]

def quiet(out, root, label):
    check_cancel()
    info = capacities(out, root)
    competing = sorted({row["comm"] for row in process_table().values()
                        if row["pid"] != os.getpid() and row["state"] != "Z" and competing_process(row)})
    a, ai = cpu_ticks()
    time.sleep(3)
    check_cancel()
    b, bi = cpu_ticks()
    busy = 1 - (bi - ai) / max(1, b - a)
    info.update(label=label, cpu_busy_fraction=busy, competing=competing, time_utc=time.time())
    with (out / "quiet.jsonl").open("a", encoding="utf-8") as f:
        f.write(json.dumps(info, sort_keys=True) + "\n")
    need(not competing, f"competing process before {label}: {competing}")
    need(busy <= 0.05, f"not quiet before {label}: CPU busy {busy:.3f}")

def normalized(value, sv, tl):
    if isinstance(value, dict):
        return {k: normalized(v, sv, tl) for k, v in value.items()}
    if isinstance(value, list):
        return [normalized(v, sv, tl) for v in value]
    if isinstance(value, str):
        for path, token in ((str(sv), "<SV>"), (str(tl), "<TL>")):
            if value == path or value.startswith(path + "/"):
                return token + value[len(path):]
            if value == "file:" + path or value.startswith("file:" + path + "/"):
                return "file:" + token + value[len(path)+5:]
    return value

def validate_locked_graph(manifest, lock):
    expected_manifest = {"dependencies": DIRECT_DECLARED, "testables": ["com.sv.columns", "com.sv.columns.entities"]}
    need(manifest == expected_manifest, "original declared direct manifest changed")
    deps = lock.get("dependencies")
    need(isinstance(deps, dict) and set(deps) == set(INSTALLED) | set(LOCAL_DECLARED) and len(deps) == 29,
         "actual resolved lock is not the accepted observed 29-package graph")
    for name, row in deps.items():
        need(isinstance(row, dict) and type(row.get("depth")) is int and
             (row["depth"] == 0 if name in DIRECT_DECLARED else row["depth"] > 0),
             f"actual direct/indirect package depth mismatch: {name}")
        if name in LOCAL_DECLARED:
            need(row.get("source") == "local" and row.get("version") == LOCAL_DECLARED[name] and
                 not row.get("url"), f"unexpected local package path/source: {name}")
        else:
            source, version, _ = INSTALLED[name]
            need(row.get("source") == source and row.get("version") == version and
                 (row.get("url") == UNITY_REGISTRY if source == "registry" else not row.get("url")),
                 f"actual resolved source/version differs: {name}")
        children = row.get("dependencies")
        need(isinstance(children, dict) and all(k in deps for k in children),
             f"actual lock dependency graph is incomplete: {name}")

def validate_registration(log, probe, sv, tl):
    expected = {name: (source, version, str(probe / "Library/PackageCache" / folder))
                for name, (source, version, folder) in INSTALLED.items()}
    for name, package in (("com.sv.columns", sv/"packages/com.sv.columns"),
                          ("com.sv.columns.entities", sv/"packages/com.sv.columns.entities"),
                          ("com.tl.unity", tl/"unity/com.tl.unity")):
        need(package.is_dir() and package.resolve() == package, f"noncanonical pinned local package: {name}")
        expected[name] = ("local", "file:" + str(package), str(package))
    lines = log.read_text(encoding="utf-8", errors="replace").splitlines()
    registrations = [i for i, line in enumerate(lines) if re.fullmatch(r"\[Package Manager\] Registered \d+ packages:", line)]
    need(registrations, "actual UPM registration receipt missing")
    index = registrations[-1]
    count = int(re.search(r"\d+", lines[index]).group())
    source = None
    actual = {}
    for line in lines[index+1:]:
        if line == "  Built-in packages:":
            source = "builtin"
        elif line == "  Local packages:":
            source = "local"
        elif line == "  Packages from [https://packages.unity.com]:":
            source = "registry"
        else:
            match = re.fullmatch(r"    (com\.[^@\s]+)@(\S+) \(location: (.+)\)", line)
            if match is None:
                break
            name, version, location = match.groups()
            need(source is not None and name not in actual, "unrecognized or duplicate actual UPM registration")
            actual[name] = (source, version, location)
    need(count == len(actual) == 29 and actual == expected,
         "actual final UPM registration differs from accepted observed graph/source/locations")
    return actual

def raw_manifest_digest(value):
    return hashlib.sha256((json.dumps(value, indent=2, sort_keys=True) + "\n").encode("utf-8")).hexdigest()

def package_tree_digest(file_sha256):
    h = hashlib.sha256()
    for rel, digest in sorted(file_sha256.items(), key=lambda row: PurePosixPath(row[0]).parts):
        relative = PurePosixPath(rel)
        need(not relative.is_absolute() and ".." not in relative.parts and str(relative) == rel and
             re.fullmatch(r"[0-9a-f]{64}", digest) is not None, "noncanonical package manifest path/hash")
        h.update(rel.encode("utf-8") + b"\0")
        h.update(bytes.fromhex(digest))
    return h.hexdigest()

def package_fingerprints(probe):
    found = {}
    cache = probe / "Library/PackageCache"
    need(cache.is_dir() and cache.resolve() == cache, "noncanonical installed package cache")
    for name, (source, version, folder_name) in INSTALLED.items():
        matches = sorted(p for p in cache.iterdir() if p.is_dir() and
                         (p.name == name or p.name.startswith(name + "@")))
        need(len(matches) == 1 and matches[0].name == folder_name, f"wrong actual installed package directory: {name}")
        folder = matches[0]
        need(folder.resolve() == folder and (folder / "package.json").is_file() and
             not (folder / "package.json").is_symlink(), "noncanonical installed package")
        meta = read_json(folder / "package.json")
        need(meta.get("name") == name and meta.get("version") == version,
             f"wrong actual installed package metadata: {name}")
        file_sha256 = {}
        for p in sorted(folder.rglob("*")):
            need(not p.is_symlink(), f"unexpected official package symlink: {name}")
            if p.is_file():
                file_sha256[p.relative_to(folder).as_posix()] = sha(p)
        need(file_sha256, f"empty installed package: {name}")
        found[name] = {"source": source, "version": version, "folder": folder_name,
                       "files": len(file_sha256), "tree_sha256": package_tree_digest(file_sha256),
                       "file_sha256": file_sha256}
    return found

def comment_only_bytes(data, prefix):
    need(prefix.startswith(b"/") and COMMENT_TOKEN not in data and data.count(prefix) == 1,
         "expected exactly one current owned probe-root comment prefix")
    found = data.index(prefix)
    after = found + len(prefix)
    parser = expat.ParserCreate(namespace_separator="|")
    depth, matches = 0, []

    def reject(*_):
        raise RuntimeError("unexpected XML document type or external entity")

    def start(_name, _attrs):
        nonlocal depth
        depth += 1

    def end(_name):
        nonlocal depth
        depth -= 1

    def comment(_):
        pos = parser.CurrentByteIndex
        stop = data.find(b"-->", pos + 4)
        need(data[pos:pos + 4] == b"<!--" and stop >= 0, "unexpected XML comment span")
        if pos + 4 <= found and after <= stop:
            matches.append((depth, pos + 4, stop))

    parser.StartDoctypeDeclHandler = reject
    parser.ExternalEntityRefHandler = reject
    parser.EntityDeclHandler = reject
    parser.StartElementHandler = start
    parser.EndElementHandler = end
    parser.CommentHandler = comment
    parser.Parse(data, True)
    need(depth == 0 and len(matches) == 1 and matches[0][0] == 0,
         "current probe prefix not in the exact observed top-level XML comment context")
    _, start_pos, stop = matches[0]
    left = found == start_pos or data[found - 1:found] in (b" ", b";", b"\t", b"\r", b"\n") or data[start_pos:found] == b"file://"
    right = after == stop or data[after:after + 1] in (b"/", b";", b" ", b"\t", b"\r", b"\n")
    need((left, right) == (False, True), "current comment prefix boundary differs from prior actual TL observation")
    result = data[:found] + COMMENT_TOKEN + data[after:]
    need(result.count(COMMENT_TOKEN) == 1 and len(result) == len(data) - len(prefix) + len(COMMENT_TOKEN),
         "unexpected single comment-prefix replacement")
    return result

def read_owned_regular(path, limit, expected=None):
    check_cancel()
    parent = path.parent
    need(parent.is_dir() and parent.resolve() == parent and parent.stat().st_uid == os.geteuid(),
         "noncanonical or foreign file parent")
    st = path.lstat()
    need(stat.S_ISREG(st.st_mode) and st.st_uid == os.geteuid() and st.st_nlink == 1 and
         0 <= st.st_size <= limit and path.resolve(strict=True) == path,
         "nonregular, linked, foreign, noncanonical or oversized evidence file")
    def identity(info):
        return (info.st_dev, info.st_ino, info.st_mode, info.st_uid, info.st_nlink,
                info.st_size, info.st_mtime_ns, info.st_ctime_ns)
    fd = os.open(path, os.O_RDONLY | os.O_NOFOLLOW)
    with os.fdopen(fd, "rb") as handle:
        need(identity(os.fstat(handle.fileno())) == identity(st), "file identity changed before reading")
        data = handle.read(limit + 1)
        need(len(data) == st.st_size and identity(os.fstat(handle.fileno())) == identity(st),
             "file changed during reading")
    need(identity(path.lstat()) == identity(st), "file identity changed after reading")
    digest = hashlib.sha256(data).hexdigest()
    need(expected is None or digest == expected, "current file hash differs from its raw manifest")
    return data, digest

def read_comment_file(probe, name, relative, expected):
    rel = PurePosixPath(relative)
    need(not rel.is_absolute() and ".." not in rel.parts and str(rel) == relative,
         "invalid previously proven generated file path")
    cache = probe / "Library/PackageCache"
    folder = cache / INSTALLED[name][2]
    need(probe.is_dir() and probe.resolve() == probe and probe.stat().st_uid == os.geteuid() and
         cache.is_dir() and cache.resolve() == cache and cache.stat().st_uid == os.geteuid() and
         folder.is_dir() and folder.resolve() == folder and folder.stat().st_uid == os.geteuid(),
         "noncanonical or foreign installed package path")
    return read_owned_regular(folder / relative, COMMENT_MAX_FILE, expected)[0]

def package_pair_differences(stock, current):
    need(set(stock) == set(current) == set(INSTALLED) and len(COMMENT_IDENTITIES) == 64,
         "resolved package identities differ from exact SV graph")
    differences = []
    raw_equal = 0
    for name, (source, version, folder) in INSTALLED.items():
        a, b = stock[name], current[name]
        fields = {"source", "version", "folder", "files", "tree_sha256", "file_sha256"}
        for row in (a, b):
            need(set(row) == fields and (row["source"], row["version"], row["folder"]) == (source, version, folder) and
                 row["files"] == len(row["file_sha256"]) and row["files"] > 0 and
                 row["tree_sha256"] == package_tree_digest(row["file_sha256"]),
                 "actual raw installed-byte manifest identity or aggregate differs")
        need(a["files"] == b["files"] and set(a["file_sha256"]) == set(b["file_sha256"]),
             "resolved package file inventory differs between arms")
        for rel in a["file_sha256"]:
            if a["file_sha256"][rel] == b["file_sha256"][rel]:
                raw_equal += 1
                continue
            identity = (name, source, version, rel)
            need(identity in COMMENT_IDENTITIES, "unproven raw package file difference: " + name + "/" + rel)
            differences.append(identity)
    return sorted(differences), raw_equal

def comment_pair_proof(stock, current, stock_probe, current_probe):
    differences, raw_equal = package_pair_differences(stock, current)
    rows, total = [], 0
    for name, source, version, rel in differences:
        a_sha = stock[name]["file_sha256"][rel]
        b_sha = current[name]["file_sha256"][rel]
        a = read_comment_file(stock_probe, name, rel, a_sha)
        b = read_comment_file(current_probe, name, rel, b_sha)
        total += len(a) + len(b)
        need(total <= COMMENT_MAX_TOTAL, "current comment proof exceeded byte bound")
        normalized_a = comment_only_bytes(a, str(stock_probe).encode("utf-8"))
        normalized_b = comment_only_bytes(b, str(current_probe).encode("utf-8"))
        need(normalized_a == normalized_b,
             "current generated file differs beyond its exact comment prefix: " + name + "/" + rel)
        rows.append({"package": name, "source": source, "version": version, "relative": rel,
                     "raw_stock_sha256": a_sha, "raw_current_sha256": b_sha,
                     "raw_stock_bytes": len(a), "raw_current_bytes": len(b),
                     "normalized_sha256": hashlib.sha256(normalized_a).hexdigest(),
                     "normalized_bytes": len(normalized_a), "replacements_per_arm": 1,
                     "context": "comment-noncontent", "left_boundary": False, "right_boundary": True})
    return {"prior_actual_TL_proof_sha256": COMMENT_PROOF_SHA256,
            "previously_proven_SV_intersection_count": len(COMMENT_IDENTITIES),
            "actual_comment_rows": rows, "actual_raw_equal_files": raw_equal,
            "actual_raw_bytes_reread": total, "status": "CURRENT_PAIR_COMMENT_PREFIX_ONLY" if rows else "RAW_IDENTICAL"}


LOCAL_PACKAGES = {
    "com.sv.columns": ("sv", "packages/com.sv.columns", 82),
    "com.sv.columns.entities": ("sv", "packages/com.sv.columns.entities", 145),
    "com.tl.unity": ("tl", "unity/com.tl.unity", 1041),
}
LOCAL_MAX_FILES = 4096
LOCAL_MAX_DIRS = 1024
LOCAL_MAX_FILE = 8 * 1024 * 1024
LOCAL_MAX_TOTAL = 64 * 1024 * 1024
LOCAL_TRACKED_EXTENSIONS = frozenset(("md", "meta", "cs", "asmdef", "rsp", "dll", "json", "tlib", "bytes",
                                     "csproj", "stamp", "sha256sums", "uxml"))
LOCAL_UNTRACKED_TEXT_EXTENSIONS = frozenset(("md", "meta", "cs", "asmdef", "rsp", "json", "csproj", "props",
                                            "targets", "stamp", "sha256sums", "uxml", "xml", "txt"))
LOCAL_SENSITIVE_PARTS = frozenset((".git", ".ssh", ".gnupg", ".aws", ".azure", ".kube", ".secrets", "secrets",
                                   "credentials", "credentials.json", "secrets.json", "passwords", "passwords.txt",
                                   "id_rsa", "id_ed25519", "id_ecdsa", ".netrc", ".npmrc", ".pypirc",
                                   ".git-credentials", "weights", "models", "model-weights", "audio",
                                   "recordings", "private-keys"))
LOCAL_SENSITIVE_EXTENSIONS = frozenset(("pem", "key", "pfx", "p12", "kdbx", "jks", "ovpn", "creds", "token",
                                        "safetensors", "onnx", "gguf", "pt", "pth", "ckpt", "tflite",
                                        "wav", "mp3", "flac", "ogg", "m4a", "aac", "opus", "mid",
                                        "midi", "aiff", "mp4", "mov"))

def safe_local_rel(relative):
    if not isinstance(relative, str) or len(relative) > 512 or not relative or "\\" in relative or any(ord(c) < 32 for c in relative):
        return False
    rel = PurePosixPath(relative)
    if rel.is_absolute() or ".." in rel.parts or str(rel) != relative:
        return False
    for part in rel.parts:
        lower = part.casefold()
        if (lower in LOCAL_SENSITIVE_PARTS or lower == ".env" or lower.startswith(".env.") or
            re.search(r"(?:^|[._-])(?:password|secret|credentials?|private[_-]key|access[_-]token|api[_-]key)(?:[._-]|$)", lower) or
            lower.rsplit(".", 1)[-1] in LOCAL_SENSITIVE_EXTENSIONS):
            return False
    return True

def owned_local_dir(path):
    return path.is_dir() and path.resolve() == path and path.stat().st_uid == os.geteuid()

def read_local_regular(root, relative, limit, expected=None, expected_size=None, expected_mode=None):
    check_cancel()
    need(safe_local_rel(relative) and owned_local_dir(root), "invalid owned local source path")
    parts = PurePosixPath(relative).parts
    base = root.lstat()
    need(stat.S_ISDIR(base.st_mode) and base.st_uid == os.geteuid(), "invalid local source root")
    fd = os.open(root, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
    def ident(info):
        return (info.st_dev, info.st_ino, info.st_mode, info.st_uid, info.st_nlink,
                info.st_size, info.st_mtime_ns, info.st_ctime_ns)
    try:
        opened = os.fstat(fd)
        need((opened.st_dev, opened.st_ino, opened.st_uid) == (base.st_dev, base.st_ino, base.st_uid),
             "local source root identity changed")
        for name in parts[:-1]:
            before = os.stat(name, dir_fd=fd, follow_symlinks=False)
            need(stat.S_ISDIR(before.st_mode) and before.st_uid == os.geteuid() and before.st_dev == base.st_dev,
                 "linked, foreign or different-device local source directory")
            child = os.open(name, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW, dir_fd=fd)
            try:
                after = os.fstat(child)
                live = os.stat(name, dir_fd=fd, follow_symlinks=False)
                need((before.st_dev, before.st_ino, before.st_uid, before.st_mode) ==
                     (after.st_dev, after.st_ino, after.st_uid, after.st_mode) ==
                     (live.st_dev, live.st_ino, live.st_uid, live.st_mode),
                     "local source ancestor identity changed")
            except BaseException:
                os.close(child)
                raise
            os.close(fd)
            fd = child
        name = parts[-1]
        st = os.stat(name, dir_fd=fd, follow_symlinks=False)
        mode = stat.S_IMODE(st.st_mode)
        need(stat.S_ISREG(st.st_mode) and st.st_uid == os.geteuid() and st.st_dev == base.st_dev and
             st.st_nlink == 1 and 0 <= st.st_size <= limit and
             (expected_size is None or st.st_size == expected_size) and
             (expected_mode is None or mode == expected_mode), "invalid local source regular file, size or mode")
        value = os.open(name, os.O_RDONLY | os.O_NOFOLLOW | os.O_NONBLOCK, dir_fd=fd)
        with os.fdopen(value, "rb") as handle:
            need(ident(os.fstat(handle.fileno())) == ident(st), "local source identity changed before read")
            data = handle.read(limit+1)
            need(len(data) == st.st_size and ident(os.fstat(handle.fileno())) == ident(st),
                 "local source identity changed during read")
        need(ident(os.stat(name, dir_fd=fd, follow_symlinks=False)) == ident(st),
             "local source identity changed after read")
        digest = hashlib.sha256(data).hexdigest()
        need(expected is None or digest == expected, "current local source hash differs from receipt")
        return data, digest, mode
    finally:
        os.close(fd)

def local_inventory(repo, relative, expected_count):
    report = {"package_path": relative, "expected_tracked_files": expected_count,
              "tracked_paths": [], "tracked_index": {}, "untracked_paths": [],
              "directories": [], "files": {}, "missing_tracked_paths": [], "extra_paths": [],
              "blocked": [], "sensitive_or_invalid_paths_rejected": 0, "bytes_hashed": 0}
    root = repo / relative
    if not owned_local_dir(repo) or not owned_local_dir(root):
        report["blocked"].append({"reason": "missing or noncanonical local package root"})
        return report

    root_device = root.lstat().st_dev
    try:
        values = git(repo, "ls-files", "-z", "--stage", "--cached", "--", relative).split("\0")
        values = [value for value in values if value]
    except (OSError, subprocess.SubprocessError, UnicodeError):
        report["blocked"].append({"reason": "could not obtain tracked index inventory"})
        return report
    if len(values) > LOCAL_MAX_FILES:
        report["blocked"].append({"reason": "bounded tracked inventory exceeded"})
        return report
    tracked = set()
    for value in values:
        parts = value.split("\t", 1)
        if len(parts) != 2 or not parts[1].startswith(relative + "/"):
            report["sensitive_or_invalid_paths_rejected"] += 1
            continue
        header, full = parts
        rel = full[len(relative)+1:]
        if not safe_local_rel(rel):
            report["sensitive_or_invalid_paths_rejected"] += 1
            continue
        header_match = re.fullmatch(r"(100644|100755) ([a-f0-9]{40}) 0", header)
        if header_match is None:
            report["blocked"].append({"relative": rel, "reason": "unsupported index mode or stage"})
            continue
        if rel in tracked:
            report["blocked"].append({"relative": rel, "reason": "duplicate inventory path"})
            continue
        tracked.add(rel)
        report["tracked_index"][rel] = {"mode": header_match[1], "blob": header_match[2]}
    report["tracked_paths"] = sorted(tracked)
    expected_dirs = {p.as_posix() for rel in tracked for p in PurePosixPath(rel).parents if p.as_posix() != "."}
    if len(tracked) != expected_count:
        report["blocked"].append({"reason": "tracked count differs"})
    visited = 0
    total = 0
    actual_dirs = set()
    pending = [root]
    exceeded = False

    # The exact repository control directory is outside these three package roots.
    # A nested .git or other sensitive-looking entry is unexpected and must not be opened.
    try:
        while pending and not exceeded:
            check_cancel()
            base = pending.pop()
            if not owned_local_dir(base):
                report["blocked"].append({"reason": "noncanonical local package directory"})
                continue
            fd = os.open(base, os.O_RDONLY | os.O_DIRECTORY | os.O_NOFOLLOW)
            try:
                info = os.fstat(fd)
                live = base.lstat()
                if (not stat.S_ISDIR(info.st_mode) or info.st_uid != os.geteuid() or info.st_dev != root_device or
                    (info.st_dev, info.st_ino) != (live.st_dev, live.st_ino) or base.resolve() != base):
                    report["blocked"].append({"reason": "local directory identity changed before listing"})
                    continue
                with os.scandir(fd) as entries:
                    for entry in entries:
                        check_cancel()
                        visited += 1
                        if visited > LOCAL_MAX_FILES + LOCAL_MAX_DIRS:
                            report["blocked"].append({"reason": "local package entry bound exceeded"})
                            exceeded = True
                            break
                        name = entry.name
                        path = base / name
                        rel = path.relative_to(root).as_posix()
                        if not safe_local_rel(rel):
                            report["sensitive_or_invalid_paths_rejected"] += 1
                            continue
                        try:
                            st = path.lstat()
                        except OSError:
                            report["blocked"].append({"relative": rel, "reason": "local entry disappeared or is unreadable"})
                            continue
                        if stat.S_ISDIR(st.st_mode):
                            if st.st_dev != root_device or not owned_local_dir(path):
                                report["blocked"].append({"relative": rel, "reason": "linked, foreign or different-device directory"})
                                continue
                            if len(actual_dirs) >= LOCAL_MAX_DIRS:
                                report["blocked"].append({"reason": "local directory bound exceeded"})
                                exceeded = True
                                break
                            actual_dirs.add(rel)
                            pending.append(path)
                            continue
                        if len(report["files"]) >= LOCAL_MAX_FILES:
                            report["blocked"].append({"reason": "local file count bound exceeded"})
                            exceeded = True
                            break
                        kind = "tracked" if rel in tracked else "untracked"
                        ex = name.casefold().rsplit(".", 1)[-1]
                        allowed = LOCAL_TRACKED_EXTENSIONS if kind == "tracked" else LOCAL_UNTRACKED_TEXT_EXTENSIONS
                        if ex not in allowed:
                            report["files"][rel] = {"classification": kind, "sha256": None}
                            report["blocked"].append({"relative": rel, "reason": "unapproved file type, not read"})
                            continue
                        try:
                            if total + st.st_size > LOCAL_MAX_TOTAL:
                                report["blocked"].append({"relative": rel, "reason": "bounded local source bytes exceeded"})
                                report["files"][rel] = {"classification": kind, "sha256": None}
                                continue
                            data, digest, mode = read_local_regular(root, rel, LOCAL_MAX_FILE)
                            if kind == "tracked":
                                need(bool(mode & 0o111) == (report["tracked_index"][rel]["mode"] == "100755"),
                                     "tracked executable mode differs from index")
                            total += len(data)
                            report["files"][rel] = {"classification": kind, "bytes": len(data), "sha256": digest, "mode": mode}
                        except (OSError, RuntimeError):
                            check_cancel()
                            report["files"][rel] = {"classification": kind, "sha256": None}
                            report["blocked"].append({"relative": rel, "reason": "nonregular, changed or unreadable file"})
            finally:
                os.close(fd)
    except (OSError, RuntimeError):
        check_cancel()
        report["blocked"].append({"reason": "local package traversal aborted"})
    report["directories"] = sorted(actual_dirs)
    report["expected_directories"] = sorted(expected_dirs)
    report["bytes_hashed"] = total
    report["missing_tracked_paths"] = sorted(tracked - set(report["files"]))
    report["extra_paths"] = sorted(set(report["files"]) - tracked)
    report["untracked_paths"] = report["extra_paths"].copy()
    return report

def local_inventory_diff(before, after):
    changes = {}
    good = set(before) == set(after) == set(LOCAL_PACKAGES)
    for name, current in after.items():
        old = before.get(name, current)
        a, b = old["files"], current["files"]
        changed = {p: {"before": a[p], "after": b[p]} for p in sorted(set(a) & set(b)) if a[p] != b[p]}
        added = {p: b[p] for p in sorted(set(b) - set(a))}
        missing = {p: a[p] for p in sorted(set(a) - set(b))}
        ai, bi = old["tracked_index"], current["tracked_index"]
        index_changed = {p: {"before": ai.get(p), "after": bi.get(p)}
                         for p in sorted(set(ai) | set(bi)) if ai.get(p) != bi.get(p)}
        row = {"added": added, "missing": missing, "changed": changed, "tracked_index_changed": index_changed,
               "additional_directories": sorted(set(current["directories"]) - set(old["directories"])),
               "missing_directories": sorted(set(old["directories"]) - set(current["directories"])),
               "actual_extra_paths": current["extra_paths"],
               "actual_missing_tracked_paths": current["missing_tracked_paths"],
               "actual_untracked_paths": current["untracked_paths"],
               "initial_untracked_directories": sorted(set(current["directories"]) - set(current.get("expected_directories", ()))),
               "blocked": current["blocked"], "sensitive_or_invalid_paths_rejected": current["sensitive_or_invalid_paths_rejected"]}
        changes[name] = row
        good = good and not any(row.values()) and len(b) == current["expected_tracked_files"] and old == current
    return good, changes

LOCAL_GENERATED_ARCHIVE_SHA256 = "31954ade1d484e591eaab0a62cb20b6cc5859fe555309004c039080a77ebb996"
LOCAL_GENERATED_STRUCTURAL_SHA256 = "bf1a2f60cfaeee426fa6298ed997e922addd8c708bbc6af18fcede9227352b98"
LOCAL_GENERATED_LIMIT = 64 * 1024
LOCAL_GENERATED_TOTAL_LIMIT = 8 * 1024 * 1024
LOCAL_GENERATED_RULES = json.loads(r'''{"com.sv.columns":{"Sv.Columns.Unity.Tests/Sv.Columns.Unity.Tests.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Unity.Tests","asmdef":"Sv.Columns.Unity.Tests/Sv.Columns.Unity.Tests.asmdef","asmdef_git":"e9a2b9db333d959beaaf883a14c09501dd22d0d5","prefix":"stock-package","old_bytes":2275,"old_sha256":"8a4dd6a82256f1263868d75b8349e6469907933a9b7b3a43ce7a208bf571d60d"},"Sv.Columns.Unity/Sv.Columns.Unity.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Unity","asmdef":"Sv.Columns.Unity/Sv.Columns.Unity.asmdef","asmdef_git":"25f07b698a17f6b75f4c8e818edce7452e6f9bf8","prefix":"stock-package","old_bytes":2109,"old_sha256":"868c791837085c0401edb7fbbea315007f1792e2b820a1ffac5d1bda66db0957"},"Sv.Columns/Sv.Columns.gen.csproj":{"kind":"project","assembly":"Sv.Columns","asmdef":"Sv.Columns/Sv.Columns.asmdef","asmdef_git":"4c7e95b061c26e4b72bf8533e2490d20f56c4390","prefix":"stock-package","old_bytes":1823,"old_sha256":"b6bc6c3b3d18308bafdffe1df858f7f7005a98f7364628d60746815d7cd8c7f6"}},"com.sv.columns.entities":{"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Authoring","asmdef":"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.asmdef","asmdef_git":"4f9ac051440c2d6642db0c86acacccaa59bfda8a","prefix":"stock-package","old_bytes":2883,"old_sha256":"4e3978e805018534f768a4c6b385f8c8c00ac4b21f6036db74e651b672720691"},"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Authoring","asmdef":"Sv.Columns.Entities.Authoring/Sv.Columns.Entities.Authoring.asmdef","asmdef_git":"4f9ac051440c2d6642db0c86acacccaa59bfda8a","prefix":"none","old_bytes":1531,"old_sha256":"b5c13fb3b3db00af5bfcc0290fe0ca07f6e6d737967fc247c5e13ef057e1ca7f"},"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Editor.Studio","asmdef":"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.asmdef","asmdef_git":"2d2bf2e3527e41dba6cae43e1a4afe7903539170","prefix":"stock-package","old_bytes":3079,"old_sha256":"3784df81009d798d2fef72ee7423d3ee425c6183bc6442219b24a7b9c8261645"},"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Editor.Studio","asmdef":"Sv.Columns.Entities.Editor.Studio/Sv.Columns.Entities.Editor.Studio.asmdef","asmdef_git":"2d2bf2e3527e41dba6cae43e1a4afe7903539170","prefix":"none","old_bytes":1535,"old_sha256":"1d456ca4e2a213036d366ea7d6355f705c977a855beb905b698ccdd40718d59a"},"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Editor","asmdef":"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.asmdef","asmdef_git":"8c9cdb6cea75e4bdaa215216968b6d47eeeeecb2","prefix":"stock-package","old_bytes":3019,"old_sha256":"15f09c614257e3ec3a986988be16b6d8556a1962427f8eb6b42f3fec127685ed"},"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Editor","asmdef":"Sv.Columns.Entities.Editor/Sv.Columns.Entities.Editor.asmdef","asmdef_git":"8c9cdb6cea75e4bdaa215216968b6d47eeeeecb2","prefix":"none","old_bytes":1528,"old_sha256":"7490280e328dcdc9cc0324f930dc79e8de8013f5302c46b12d4de98076c7fffd"},"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.TestGlue","asmdef":"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.asmdef","asmdef_git":"7034e623f7dcde0b9f305e43eeda71e9affe1945","prefix":"stock-package","old_bytes":3604,"old_sha256":"d2d1faf02707d6e966b3f5dde227c691e6b6502b731289ab8c3f5372633ba944"},"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.TestGlue","asmdef":"Sv.Columns.Entities.TestGlue/Sv.Columns.Entities.TestGlue.asmdef","asmdef_git":"7034e623f7dcde0b9f305e43eeda71e9affe1945","prefix":"none","old_bytes":1530,"old_sha256":"9bae0a74ab65848ffc13a3756764dbb0fde3a11217586e8131a6c75c68a9b11d"},"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.TestHud","asmdef":"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.asmdef","asmdef_git":"b7e2c34ba5531925808b47d3c47cdf076a444eab","prefix":"stock-package","old_bytes":3601,"old_sha256":"b40c6a6f0e9c63e25f2e01192a1655d4d09fe573cb325a9077a74ee210852d81"},"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.TestHud","asmdef":"Sv.Columns.Entities.TestHud/Sv.Columns.Entities.TestHud.asmdef","asmdef_git":"b7e2c34ba5531925808b47d3c47cdf076a444eab","prefix":"none","old_bytes":1529,"old_sha256":"77777406da37d4e6b7c56b43e34a357ff8e1a53a6d62cc66b4bfec7a0ba64720"},"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Tests","asmdef":"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.asmdef","asmdef_git":"1aa373901bfdb502d578bcb36462d225018cd169","prefix":"stock-package","old_bytes":3516,"old_sha256":"4dd56fb5e1c41cbeff2015ac533be71240ab48eae9d3eefe313471019326d2db"},"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Tests","asmdef":"Sv.Columns.Entities.Tests/Sv.Columns.Entities.Tests.asmdef","asmdef_git":"1aa373901bfdb502d578bcb36462d225018cd169","prefix":"none","old_bytes":1527,"old_sha256":"a5b3bc054d0a64121cab5b03a462048e3ff315dc2b397172f9f0997b8ee3d4a6"},"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Tl.Editor","asmdef":"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.asmdef","asmdef_git":"836453b85452653bd9a4267596465583c6ec0c69","prefix":"stock-package","old_bytes":3825,"old_sha256":"8784f817f2ddbe8fd1887f1db3a3ef0cd09ebdfaf482df141d80db664d7a5069"},"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Tl.Editor","asmdef":"Sv.Columns.Entities.Tl.Editor/Sv.Columns.Entities.Tl.Editor.asmdef","asmdef_git":"836453b85452653bd9a4267596465583c6ec0c69","prefix":"tl-source","old_bytes":1646,"old_sha256":"fcd3e8655e17abc44e511993dc6d6fa193bb89de6aacc85e5284758980491d1e"},"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.Tl","asmdef":"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.asmdef","asmdef_git":"54da4c89181c003158a6b99c433134f27d1fbe1d","prefix":"stock-package","old_bytes":3376,"old_sha256":"cb29f2449f4c9eca0e88536ee4ca2e250547a9f6667b1791f89a2aa57f37ece7"},"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.Tl","asmdef":"Sv.Columns.Entities.Tl/Sv.Columns.Entities.Tl.asmdef","asmdef_git":"54da4c89181c003158a6b99c433134f27d1fbe1d","prefix":"tl-source","old_bytes":1639,"old_sha256":"fc5e91d83b735e40ade86c393409f4a9a1b10e4e6bb95c9de3d19383ddbcce7f"},"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.TlTestGlue","asmdef":"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.asmdef","asmdef_git":"11f7c9d461077e7297ec8694a9d929c98107d90a","prefix":"stock-package","old_bytes":3689,"old_sha256":"8c27a1be94ffa5913b885ecd56b95216eb09fbbfa09f7037acebb11c81e41fae"},"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.TlTestGlue","asmdef":"Sv.Columns.Entities.TlTestGlue/Sv.Columns.Entities.TlTestGlue.asmdef","asmdef_git":"11f7c9d461077e7297ec8694a9d929c98107d90a","prefix":"tl-source","old_bytes":1647,"old_sha256":"d64d69da5d4d389ffc794f6504d266bfc5b880eef341fd49f19eede70e080d45"},"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities.TlTests","asmdef":"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.asmdef","asmdef_git":"2bb90b9656014153dbe19e6123664d7b71b6aaf5","prefix":"stock-package","old_bytes":4729,"old_sha256":"9337c6070af04b967591b21ef715463e05012ba189f3ceb0eed777079c28cf6b"},"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities.TlTests","asmdef":"Sv.Columns.Entities.TlTests/Sv.Columns.Entities.TlTests.asmdef","asmdef_git":"2bb90b9656014153dbe19e6123664d7b71b6aaf5","prefix":"tl-source","old_bytes":1644,"old_sha256":"f9c125268e009e2b4e560c50c40c82bfacd9da5732907be30ac048920d9dd778"},"Sv.Columns.Entities/Sv.Columns.Entities.gen.csproj":{"kind":"project","assembly":"Sv.Columns.Entities","asmdef":"Sv.Columns.Entities/Sv.Columns.Entities.asmdef","asmdef_git":"087133243eb6e23f3b5ffe7d01aded1ed62000ea","prefix":"stock-package","old_bytes":2724,"old_sha256":"91a76238b2cf7ca35e5d06c84fc603de58588ab1e1b2ff79c29a8c90346924fc"},"Sv.Columns.Entities/Sv.Columns.Entities.Analyzers.gen.props":{"kind":"analyzers","assembly":"Sv.Columns.Entities","asmdef":"Sv.Columns.Entities/Sv.Columns.Entities.asmdef","asmdef_git":"087133243eb6e23f3b5ffe7d01aded1ed62000ea","prefix":"none","old_bytes":1521,"old_sha256":"d5c6dd1551f694dd87a48f5800c8a51dc5dd08c4bc67116fe310e3716e19418f"}},"com.tl.unity":{"Tl.Core/Tl.Core.gen.csproj":{"kind":"project","assembly":"Tl.Core","asmdef":"Tl.Core/Tl.Core.asmdef","asmdef_git":"8315e7b58b64e2fa987190271130f0b050a3b869","prefix":"tl-source","old_bytes":1795,"old_sha256":"868b89672424e5a9ba0313005efb96e44f5b913515bb4a3620838d55550177e4"},"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.gen.csproj":{"kind":"project","assembly":"Tl.Unity.AutoKinds","asmdef":"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.asmdef","asmdef_git":"aa51ee25c545dbf6ec1d4bdd9ba4433d78692c43","prefix":"tl-source","old_bytes":3236,"old_sha256":"9b298b75dabe821f02b32ab489e8bbd030d26ac08f773a3ac3e5ea8bbadb09c0"},"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.AutoKinds","asmdef":"Tl.Unity.AutoKinds/Tl.Unity.AutoKinds.asmdef","asmdef_git":"aa51ee25c545dbf6ec1d4bdd9ba4433d78692c43","prefix":"tl-source","old_bytes":1635,"old_sha256":"e49e49d9f868d1741ce5e7868d6546ec54dd8df595e8839f05bb2aea7c2df255"},"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Bake.Tests","asmdef":"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.asmdef","asmdef_git":"e29fe236be4e9bcfd85e998306abe341789efb52","prefix":"tl-source","old_bytes":3119,"old_sha256":"bdb8d622372989ffdc24d831470c13af1a033567888bb48a51262cf8bbbceaf9"},"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Bake.Tests","asmdef":"Tl.Unity.Bake.Tests/Tl.Unity.Bake.Tests.asmdef","asmdef_git":"e29fe236be4e9bcfd85e998306abe341789efb52","prefix":"tl-source","old_bytes":1636,"old_sha256":"e03bcd26567e118d0a4e2c85034c21b4536f15ad52004cb4b4346d8af47d12dd"},"Tl.Unity.Bake/Tl.Unity.Bake.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Bake","asmdef":"Tl.Unity.Bake/Tl.Unity.Bake.asmdef","asmdef_git":"14a9c6159cb3d821c78df820671f621c11f1af65","prefix":"tl-source","old_bytes":2200,"old_sha256":"a0e90a523b88397fe17da0a0a6f58dd56e0521b9150b2b1d30da3df5f1cca90d"},"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.CombineLaw.Tests","asmdef":"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.asmdef","asmdef_git":"d1081224f3c573e1670ce6eeadc716d01fa3196e","prefix":"tl-source","old_bytes":3108,"old_sha256":"79955860883d7e0ddd653a1d10c54e96fc1d894958bc49e39d9b4bb94ad93b32"},"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.CombineLaw.Tests","asmdef":"Tl.Unity.CombineLaw.Tests/Tl.Unity.CombineLaw.Tests.asmdef","asmdef_git":"d1081224f3c573e1670ce6eeadc716d01fa3196e","prefix":"tl-source","old_bytes":1642,"old_sha256":"e0a9b1cb79cbdb404f8ba99c0aea47d62100d400670a959cbdf432a68331eb9a"},"Tl.Unity.Control/Tl.Unity.Control.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Control","asmdef":"Tl.Unity.Control/Tl.Unity.Control.asmdef","asmdef_git":"4c71f7a9c96d9829293e746a4c234039b8d7cc2c","prefix":"tl-source","old_bytes":3233,"old_sha256":"0ca7da9f388fd2e59c64904a5b81b90183c7e61f21d2b4b33ac3533225af3b3f"},"Tl.Unity.Control/Tl.Unity.Control.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Control","asmdef":"Tl.Unity.Control/Tl.Unity.Control.asmdef","asmdef_git":"4c71f7a9c96d9829293e746a4c234039b8d7cc2c","prefix":"tl-source","old_bytes":1633,"old_sha256":"632971c197b55486487f4afe7f0e7f53804de67989ac27c28ef0c2c31295c973"},"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Direct.Bench","asmdef":"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.asmdef","asmdef_git":"6077893c16c65f0cc4bdfb18c4a588b89534520a","prefix":"tl-source","old_bytes":3113,"old_sha256":"6d28dfdf34d5923243b86b8a7cb29ec29e478a8fa0d166b807cf6ac010f2489f"},"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Direct.Bench","asmdef":"Tl.Unity.Direct.Bench/Tl.Unity.Direct.Bench.asmdef","asmdef_git":"6077893c16c65f0cc4bdfb18c4a588b89534520a","prefix":"tl-source","old_bytes":1638,"old_sha256":"7e338929871d7597edefd7d5f42158035cc25670ef4af9c57c6a94e489b78d66"},"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Direct.Tests","asmdef":"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.asmdef","asmdef_git":"d0a3e048fbd37a4b1113a04c174eeb0cc0353bd9","prefix":"tl-source","old_bytes":2897,"old_sha256":"6293f873dbe2c236b77c2a1d9340a2d1fa3a9aa120557bfaf500e52d84eec915"},"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Direct.Tests","asmdef":"Tl.Unity.Direct.Tests/Tl.Unity.Direct.Tests.asmdef","asmdef_git":"d0a3e048fbd37a4b1113a04c174eeb0cc0353bd9","prefix":"tl-source","old_bytes":1638,"old_sha256":"ad88f13333258a7fc05526636e43b772c4049ace22d15f5f641ee0ef330691a6"},"Tl.Unity.Direct/Tl.Unity.Direct.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Direct","asmdef":"Tl.Unity.Direct/Tl.Unity.Direct.asmdef","asmdef_git":"163aa141d0799e5f5e7fc80a6a102a6ad9bf3d4b","prefix":"tl-source","old_bytes":3208,"old_sha256":"524badd3b2573fb21268a18517b063747ab9a52bbffe0d3822abffb975be8ea9"},"Tl.Unity.Direct/Tl.Unity.Direct.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Direct","asmdef":"Tl.Unity.Direct/Tl.Unity.Direct.asmdef","asmdef_git":"163aa141d0799e5f5e7fc80a6a102a6ad9bf3d4b","prefix":"tl-source","old_bytes":1632,"old_sha256":"852d451773034ad22912fa5790e0cd7c50e870384addbd4561472ac1c54b2976"},"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Director.Editor.Tests","asmdef":"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.asmdef","asmdef_git":"66f863c1e2360a9b7b242ad6d63efac798caaa84","prefix":"tl-source","old_bytes":2867,"old_sha256":"50a4346c47cceb31559edaacf2f694d716d15cf6d3c13e34e25b901045c9dc77"},"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Director.Editor.Tests","asmdef":"Tl.Unity.Director.Editor.Tests/Tl.Unity.Director.Editor.Tests.asmdef","asmdef_git":"66f863c1e2360a9b7b242ad6d63efac798caaa84","prefix":"tl-source","old_bytes":1647,"old_sha256":"3f4dd8f6cec25d0e5db9efea4aaf1d265361a522ded82b7da0398f907eeb7223"},"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Director.Tests","asmdef":"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.asmdef","asmdef_git":"25e6ec70e17072c92ba0d7f85e9f77c8b3f3132f","prefix":"tl-source","old_bytes":2602,"old_sha256":"c4559c783a9034e199f8651c3640f6877ee23d1c49c9f7ced9d39e9b7a31701b"},"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Director.Tests","asmdef":"Tl.Unity.Director.Tests/Tl.Unity.Director.Tests.asmdef","asmdef_git":"25e6ec70e17072c92ba0d7f85e9f77c8b3f3132f","prefix":"tl-source","old_bytes":1640,"old_sha256":"992e8b4b6649d9599f89ab5fd1627b5522e7ca3c8a854b989934980e5615cca4"},"Tl.Unity.Editor/Tl.Unity.Editor.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Editor","asmdef":"Tl.Unity.Editor/Tl.Unity.Editor.asmdef","asmdef_git":"f1045a611574b78b8f0afe60afedc8ae971574d9","prefix":"tl-source","old_bytes":3333,"old_sha256":"3abe8de2fda088ab7e8a4d0ed22681806f80e99d39706ec0eb06843303b25faa"},"Tl.Unity.Editor/Tl.Unity.Editor.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Editor","asmdef":"Tl.Unity.Editor/Tl.Unity.Editor.asmdef","asmdef_git":"f1045a611574b78b8f0afe60afedc8ae971574d9","prefix":"tl-source","old_bytes":1632,"old_sha256":"86a44b0414b19734f94eede819dcfed3ae1873d7bc223fb6f248c9bbf37a429a"},"Tl.Unity.ForceContract/Tl.Unity.ForceContract.gen.csproj":{"kind":"project","assembly":"Tl.Unity.ForceContract","asmdef":"Tl.Unity.ForceContract/Tl.Unity.ForceContract.asmdef","asmdef_git":"db9bae08af8cf3f28f78f3c5273f1f624a36fe43","prefix":"tl-source","old_bytes":3072,"old_sha256":"719f625da81385d8ccd04391721c24e1350c9adfcad18033f1fd1912d6223ac8"},"Tl.Unity.ForceContract/Tl.Unity.ForceContract.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.ForceContract","asmdef":"Tl.Unity.ForceContract/Tl.Unity.ForceContract.asmdef","asmdef_git":"db9bae08af8cf3f28f78f3c5273f1f624a36fe43","prefix":"tl-source","old_bytes":1639,"old_sha256":"0a38435796caa46771d429d0075157aa9becd1d5f3ff598d78ff85a5977337f0"},"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Generate.Plain","asmdef":"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.asmdef","asmdef_git":"61605d408330050afe50f5425e933120d5512120","prefix":"tl-source","old_bytes":2578,"old_sha256":"2b7db641c260ba00506d0a501ee52a8a2b6ea9ee9b7e3c9e0c4a0a4d9af95505"},"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Generate.Plain","asmdef":"Tl.Unity.Generate.Plain/Tl.Unity.Generate.Plain.asmdef","asmdef_git":"61605d408330050afe50f5425e933120d5512120","prefix":"tl-source","old_bytes":265,"old_sha256":"85ce5d111c3346dcf6f92cda35814818d4dbd7d76b76a63739d7b59a77c6ccdf"},"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Generated.Tests","asmdef":"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.asmdef","asmdef_git":"cf7aa2303b4edd94b8a6c903a5d7f90181dcd1f6","prefix":"tl-source","old_bytes":3804,"old_sha256":"b63c904f3f2b9a4e332658a428f978b911f64856ee5b0b63ce7d70a6275eb2eb"},"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Generated.Tests","asmdef":"Tl.Unity.Generated.Tests/Tl.Unity.Generated.Tests.asmdef","asmdef_git":"cf7aa2303b4edd94b8a6c903a5d7f90181dcd1f6","prefix":"tl-source","old_bytes":1641,"old_sha256":"038871af62e4c167e2c0a524a3603bc718b98aac08d235908f86a0dd738ad79b"},"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.GoesBack.Tests","asmdef":"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.asmdef","asmdef_git":"45064080180932ed90e02893467a1138ff436283","prefix":"tl-source","old_bytes":3090,"old_sha256":"35805340b116ed0b3df22c7a3b94657567e70b1763c27818b1d671eff356f291"},"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.GoesBack.Tests","asmdef":"Tl.Unity.GoesBack.Tests/Tl.Unity.GoesBack.Tests.asmdef","asmdef_git":"45064080180932ed90e02893467a1138ff436283","prefix":"tl-source","old_bytes":1640,"old_sha256":"46ff0679c9eb4c0c2ea114ee1a019863fc14e5666a54bc10bcb850bfcb79ec7c"},"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.gen.csproj":{"kind":"project","assembly":"Tl.Unity.GoesBackSample","asmdef":"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.asmdef","asmdef_git":"ede571cb16f440a5bcd603026107cbfc213ebdf8","prefix":"tl-source","old_bytes":3185,"old_sha256":"08c8d64a5c084d2e65747a7060199cdfb2d931de179d7a7528bc75fa8af9623d"},"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.GoesBackSample","asmdef":"Tl.Unity.GoesBackSample/Tl.Unity.GoesBackSample.asmdef","asmdef_git":"ede571cb16f440a5bcd603026107cbfc213ebdf8","prefix":"tl-source","old_bytes":1640,"old_sha256":"474b6464ff37f30473506c40b4177d85ca73a2964a00aed7096657fa9e1025ab"},"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Kinds.Bench","asmdef":"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.asmdef","asmdef_git":"352c0e3d97ff70618c32ef269ae87b8301260bf3","prefix":"tl-source","old_bytes":3286,"old_sha256":"3bc53ebc94991b02409256e263b028c8725c615e84357613cbe5377e00f0fc96"},"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Kinds.Bench","asmdef":"Tl.Unity.Kinds.Bench/Tl.Unity.Kinds.Bench.asmdef","asmdef_git":"352c0e3d97ff70618c32ef269ae87b8301260bf3","prefix":"tl-source","old_bytes":1637,"old_sha256":"a06f5e068b2296cdaf114bb7098561e32d712487c60a53a91a5259ea7fa941ee"},"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Kinds.Tests","asmdef":"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.asmdef","asmdef_git":"84e998b99b24d3b99e6d8be71982687b3734221a","prefix":"tl-source","old_bytes":3045,"old_sha256":"7a365101189f05e434e1a7d3f23d2484330c986fb6c3c481701316ea164b068b"},"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Kinds.Tests","asmdef":"Tl.Unity.Kinds.Tests/Tl.Unity.Kinds.Tests.asmdef","asmdef_git":"84e998b99b24d3b99e6d8be71982687b3734221a","prefix":"tl-source","old_bytes":1637,"old_sha256":"68caece9515cd2e6aa6b267286bcbbda204e9f2c01560217caa42a47224cf9e7"},"Tl.Unity.Kinds/Tl.Unity.Kinds.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Kinds","asmdef":"Tl.Unity.Kinds/Tl.Unity.Kinds.asmdef","asmdef_git":"2da092d9aff1996bc8ca8ef7418031ac9fedcc74","prefix":"tl-source","old_bytes":4382,"old_sha256":"e43ced675204cfbe405c54f1ba8741f7b3aa352b2b17a4f1f9ce7a5f89148111"},"Tl.Unity.Kinds/Tl.Unity.Kinds.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Kinds","asmdef":"Tl.Unity.Kinds/Tl.Unity.Kinds.asmdef","asmdef_git":"2da092d9aff1996bc8ca8ef7418031ac9fedcc74","prefix":"tl-source","old_bytes":1631,"old_sha256":"a9ba9c11ec7dbd6ea5b26e33d022378d478205c4f45d44d161aa9a6b2d75998b"},"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.gen.csproj":{"kind":"project","assembly":"Tl.Unity.KindsPure.Bench","asmdef":"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.asmdef","asmdef_git":"fdf5861ba261216f9a1d4d822277fd34cecc39eb","prefix":"tl-source","old_bytes":3314,"old_sha256":"a4ac53f521764e35757f9fc1f5c10a76817fa5758ce1dec422375bde02b260db"},"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.KindsPure.Bench","asmdef":"Tl.Unity.KindsPure.Bench/Tl.Unity.KindsPure.Bench.asmdef","asmdef_git":"fdf5861ba261216f9a1d4d822277fd34cecc39eb","prefix":"tl-source","old_bytes":1641,"old_sha256":"7ab03cb3d1aa474e5798532be5e2e9eb2c5328c3e21009765d133c38a6aa76f6"},"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.KindsPure.Tests","asmdef":"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.asmdef","asmdef_git":"da45dd8dd4df0323c018e495d6b120fc58fffe82","prefix":"tl-source","old_bytes":3015,"old_sha256":"f2a70767bd6de9e664b955c1ff2c94c9d7a073bb0c2accac97673874891c2d91"},"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.KindsPure.Tests","asmdef":"Tl.Unity.KindsPure.Tests/Tl.Unity.KindsPure.Tests.asmdef","asmdef_git":"da45dd8dd4df0323c018e495d6b120fc58fffe82","prefix":"tl-source","old_bytes":1641,"old_sha256":"b5a13f5fa343fc47271f07a4b70995ac2d0fadd2cc2efe73312106ad6aa869e9"},"Tl.Unity.KindsPure/Tl.Unity.KindsPure.gen.csproj":{"kind":"project","assembly":"Tl.Unity.KindsPure","asmdef":"Tl.Unity.KindsPure/Tl.Unity.KindsPure.asmdef","asmdef_git":"bc3fc643b7da04cd948668bef25c0c5b1729316f","prefix":"tl-source","old_bytes":3221,"old_sha256":"b87b0e3645808525a238e768dde84c2dbdda9f65a216f3ad5edd340d22203fbe"},"Tl.Unity.KindsPure/Tl.Unity.KindsPure.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.KindsPure","asmdef":"Tl.Unity.KindsPure/Tl.Unity.KindsPure.asmdef","asmdef_git":"bc3fc643b7da04cd948668bef25c0c5b1729316f","prefix":"tl-source","old_bytes":1635,"old_sha256":"b9c1476e0ee1871c33eeb9b50b0d9ba87f6e4ca04fb388a837d7be3e4da69694"},"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Library.Tests","asmdef":"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.asmdef","asmdef_git":"f12ef791c6b195cfd66f6fba381c4ecd7050b6da","prefix":"tl-source","old_bytes":3347,"old_sha256":"59ffd9453863b2b501d3cf2d0dafc94be34526fe6fd2dcc48fa11baeeddf2460"},"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Library.Tests","asmdef":"Tl.Unity.Library.Tests/Tl.Unity.Library.Tests.asmdef","asmdef_git":"f12ef791c6b195cfd66f6fba381c4ecd7050b6da","prefix":"tl-source","old_bytes":1639,"old_sha256":"63e719347411f26c69813699e7acb93aa477d0a690ec92ddf3123d2a62495117"},"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.gen.csproj":{"kind":"project","assembly":"Tl.Unity.MenuEntries","asmdef":"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.asmdef","asmdef_git":"7aab1a58ecb69c1d10bb2cf167bfeb3bc0aad6cc","prefix":"tl-source","old_bytes":3133,"old_sha256":"64e857b1f1cd7de6251eeb3ff15eb4b616cf2a146af8ec695f0836ebbf253a23"},"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.MenuEntries","asmdef":"Tl.Unity.MenuEntries/Tl.Unity.MenuEntries.asmdef","asmdef_git":"7aab1a58ecb69c1d10bb2cf167bfeb3bc0aad6cc","prefix":"tl-source","old_bytes":1637,"old_sha256":"bb322bbfd7d05f78c0523f7ddc44c4e423542a00d2db01550bc483058c858cb0"},"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.PackedRows.Tests","asmdef":"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.asmdef","asmdef_git":"70ece025b999fa347a8ceeff763fee4e8122e6c4","prefix":"tl-source","old_bytes":3108,"old_sha256":"6b59d154b364d56c22672b45ff95a700672fbf495d61763d39e592d545642fb7"},"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.PackedRows.Tests","asmdef":"Tl.Unity.PackedRows.Tests/Tl.Unity.PackedRows.Tests.asmdef","asmdef_git":"70ece025b999fa347a8ceeff763fee4e8122e6c4","prefix":"tl-source","old_bytes":1642,"old_sha256":"ee8089697c6411cabbc8f71b123cfcc60ed54e126edb94cea0f09bc4a32ec915"},"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Packs.Tests","asmdef":"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.asmdef","asmdef_git":"63359c7d5fd3065beab6cf77eb5ddfd1c89152f3","prefix":"tl-source","old_bytes":4621,"old_sha256":"754ca606f7ff3d770dde56976c5af6332d05a6faa8c2eb83470e2b055f591b2e"},"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Packs.Tests","asmdef":"Tl.Unity.Packs.Tests/Tl.Unity.Packs.Tests.asmdef","asmdef_git":"63359c7d5fd3065beab6cf77eb5ddfd1c89152f3","prefix":"tl-source","old_bytes":1637,"old_sha256":"d4105c9d0011c4fae7e2cda2d7198467051825a851befb0f3c97caed2aaf0803"},"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Params.Tests","asmdef":"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.asmdef","asmdef_git":"434281922168123043d3298c4aaf9a3a07aaea3e","prefix":"tl-source","old_bytes":3409,"old_sha256":"1925d077c2da804893c66b3ac3ed6811a5d442f5022a2f765c16ff0fa7b125e9"},"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Params.Tests","asmdef":"Tl.Unity.Params.Tests/Tl.Unity.Params.Tests.asmdef","asmdef_git":"434281922168123043d3298c4aaf9a3a07aaea3e","prefix":"tl-source","old_bytes":1638,"old_sha256":"335f79ef9f0cef7ec7c95940603bbb2c74265ebb39e9cf0e2d1c7169111840ba"},"Tl.Unity.ParityGame/Tl.Unity.ParityGame.gen.csproj":{"kind":"project","assembly":"Tl.Unity.ParityGame","asmdef":"Tl.Unity.ParityGame/Tl.Unity.ParityGame.asmdef","asmdef_git":"2e5281ebb882ad69961edb7f3d5a15e051767a4e","prefix":"tl-source","old_bytes":3317,"old_sha256":"2cf69ba88a52e7725356b38d9c7984cded068202ba2468480038ca9b2755d2f1"},"Tl.Unity.ParityGame/Tl.Unity.ParityGame.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.ParityGame","asmdef":"Tl.Unity.ParityGame/Tl.Unity.ParityGame.asmdef","asmdef_git":"2e5281ebb882ad69961edb7f3d5a15e051767a4e","prefix":"tl-source","old_bytes":1636,"old_sha256":"b10775962158204e20b2da15ffb727c6f42b688a86205a29117d7beb061ccb48"},"Tl.Unity.ParityPack/Tl.Unity.ParityPack.gen.csproj":{"kind":"project","assembly":"Tl.Unity.ParityPack","asmdef":"Tl.Unity.ParityPack/Tl.Unity.ParityPack.asmdef","asmdef_git":"3127da8e3b973aff3eb88115c624d6cea0a77261","prefix":"tl-source","old_bytes":3228,"old_sha256":"d3e894d23c4825df11030127b251bac9ab7e0047f80245b0a356f48d592d2f6a"},"Tl.Unity.ParityPack/Tl.Unity.ParityPack.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.ParityPack","asmdef":"Tl.Unity.ParityPack/Tl.Unity.ParityPack.asmdef","asmdef_git":"3127da8e3b973aff3eb88115c624d6cea0a77261","prefix":"tl-source","old_bytes":1636,"old_sha256":"1728f1181cd2f911d0a62d36a628059d4b085d361942a1320e2fb3bc64ea11e5"},"Tl.Unity.ParityTests/Tl.Unity.ParityTests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.ParityTests","asmdef":"Tl.Unity.ParityTests/Tl.Unity.ParityTests.asmdef","asmdef_git":"7346647fb0ee0c25087aa6a4f6d29b80d3caec5d","prefix":"tl-source","old_bytes":3147,"old_sha256":"9df96d8240a1f8d8f022cdefae7352e775785048ff3e1f55e9b13b4c0c15ccd4"},"Tl.Unity.ParityTests/Tl.Unity.ParityTests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.ParityTests","asmdef":"Tl.Unity.ParityTests/Tl.Unity.ParityTests.asmdef","asmdef_git":"7346647fb0ee0c25087aa6a4f6d29b80d3caec5d","prefix":"tl-source","old_bytes":1637,"old_sha256":"21a3a908a335083f5db23c7e39521b5d9452da87cde0ff754117843341647a5a"},"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Plain.Tests","asmdef":"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.asmdef","asmdef_git":"5e050fdef68c37b6a4086068c2a715d0f9a31e84","prefix":"tl-source","old_bytes":2587,"old_sha256":"3df59f4bfb127feda5812b3ddf8062a9c7cd707e3c07ebe7a4b1734d7a9177e3"},"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Plain.Tests","asmdef":"Tl.Unity.Plain.Tests/Tl.Unity.Plain.Tests.asmdef","asmdef_git":"5e050fdef68c37b6a4086068c2a715d0f9a31e84","prefix":"tl-source","old_bytes":262,"old_sha256":"f8dff59ab9ca78b6d95d051c87ef11b37967424b15b67a270210ffe681afe7cd"},"Tl.Unity.Plain/Tl.Unity.Plain.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Plain","asmdef":"Tl.Unity.Plain/Tl.Unity.Plain.asmdef","asmdef_git":"8a9960b5d6bbdd51488a2038745b85ca1e8bef7e","prefix":"tl-source","old_bytes":2828,"old_sha256":"53c75178e5953e2b6dba6c699217ae363395f06d7dac909ccd8179bb16143377"},"Tl.Unity.Plain/Tl.Unity.Plain.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Plain","asmdef":"Tl.Unity.Plain/Tl.Unity.Plain.asmdef","asmdef_git":"8a9960b5d6bbdd51488a2038745b85ca1e8bef7e","prefix":"tl-source","old_bytes":256,"old_sha256":"2318dc32ee122001f72ee1297b0a8976b4f53bb6b129e7bb8e8ea05edc08be75"},"Tl.Unity.PushGame/Tl.Unity.PushGame.gen.csproj":{"kind":"project","assembly":"Tl.Unity.PushGame","asmdef":"Tl.Unity.PushGame/Tl.Unity.PushGame.asmdef","asmdef_git":"621896d586243cce358b351bc9ab602c3efc7a63","prefix":"tl-source","old_bytes":3301,"old_sha256":"8fe84badc94b30d2d4ba93a7add38f0396800bbf9b71303d937b443e2d86e08f"},"Tl.Unity.PushGame/Tl.Unity.PushGame.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.PushGame","asmdef":"Tl.Unity.PushGame/Tl.Unity.PushGame.asmdef","asmdef_git":"621896d586243cce358b351bc9ab602c3efc7a63","prefix":"tl-source","old_bytes":1634,"old_sha256":"a3d6dcf843b24db7dd66828e9b2bc839f8ce2fc4195ae320b437a4a16973f046"},"Tl.Unity.PushPack/Tl.Unity.PushPack.gen.csproj":{"kind":"project","assembly":"Tl.Unity.PushPack","asmdef":"Tl.Unity.PushPack/Tl.Unity.PushPack.asmdef","asmdef_git":"fae69bf2daad35e3e20de399a0d1fd5393a468d0","prefix":"tl-source","old_bytes":3216,"old_sha256":"37c3a24ad560325d53acdf1057fec4212c18b22667d81677abc3baa8019ac75a"},"Tl.Unity.PushPack/Tl.Unity.PushPack.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.PushPack","asmdef":"Tl.Unity.PushPack/Tl.Unity.PushPack.asmdef","asmdef_git":"fae69bf2daad35e3e20de399a0d1fd5393a468d0","prefix":"tl-source","old_bytes":1634,"old_sha256":"def250cfbf5569d2336a997ca76f32cc7ec6cb26e5c4830b9250fde319d9e2af"},"Tl.Unity.PushTests/Tl.Unity.PushTests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.PushTests","asmdef":"Tl.Unity.PushTests/Tl.Unity.PushTests.asmdef","asmdef_git":"ec006ab7668859830cf68417dd791e84f249d3aa","prefix":"tl-source","old_bytes":3037,"old_sha256":"517b6dfd9c79892b19cb296ef8aa09cec337762eb9f59801824d17afad7a0987"},"Tl.Unity.PushTests/Tl.Unity.PushTests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.PushTests","asmdef":"Tl.Unity.PushTests/Tl.Unity.PushTests.asmdef","asmdef_git":"ec006ab7668859830cf68417dd791e84f249d3aa","prefix":"tl-source","old_bytes":1635,"old_sha256":"ee3e82515978c4bb744e34d980bb00ab47be50afd041b02bc2afe0aff002e7f3"},"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Record.Tests","asmdef":"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.asmdef","asmdef_git":"6f7883a105d23d68b665382120c02166037e654d","prefix":"tl-source","old_bytes":3714,"old_sha256":"2b8c773c9cd8d50b425211f083514a9964fa29e426e6ace510cd39ca048cf2b8"},"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Record.Tests","asmdef":"Tl.Unity.Record.Tests/Tl.Unity.Record.Tests.asmdef","asmdef_git":"6f7883a105d23d68b665382120c02166037e654d","prefix":"tl-source","old_bytes":1638,"old_sha256":"02bce1ff932efe172cfe943176047825388e15b4e95d845973dfab9fbbb97bee"},"Tl.Unity.StartByCode/Tl.Unity.StartByCode.gen.csproj":{"kind":"project","assembly":"Tl.Unity.StartByCode","asmdef":"Tl.Unity.StartByCode/Tl.Unity.StartByCode.asmdef","asmdef_git":"76c492fa8e2d9033d4db2e65a55b5342a6aa48c0","prefix":"tl-source","old_bytes":3174,"old_sha256":"ff08a45880bc34210e2c928ac146a4b2bc21fc83886637c4d4d37a6279487952"},"Tl.Unity.StartByCode/Tl.Unity.StartByCode.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.StartByCode","asmdef":"Tl.Unity.StartByCode/Tl.Unity.StartByCode.asmdef","asmdef_git":"76c492fa8e2d9033d4db2e65a55b5342a6aa48c0","prefix":"tl-source","old_bytes":1637,"old_sha256":"e406e46300d39dcc0043b838a99e3b92a9e56c82e9bc53c54b6fab365d4f1683"},"Tl.Unity.Testing/Tl.Unity.Testing.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Testing","asmdef":"Tl.Unity.Testing/Tl.Unity.Testing.asmdef","asmdef_git":"d6bb04e87a3eb486990d579fb966833ea4096b99","prefix":"tl-source","old_bytes":3195,"old_sha256":"256e8dbd215c24c8f85b06e60e2348703b7cef81c4b57ab5100e1b8f07e0d2a8"},"Tl.Unity.Testing/Tl.Unity.Testing.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Testing","asmdef":"Tl.Unity.Testing/Tl.Unity.Testing.asmdef","asmdef_git":"d6bb04e87a3eb486990d579fb966833ea4096b99","prefix":"tl-source","old_bytes":1633,"old_sha256":"b1904f36ba8abc5e3f0b1ac17e8c9b417ba0f9cc04fc62c9851f64195024ad2c"},"Tl.Unity.Tests/Tl.Unity.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Tests","asmdef":"Tl.Unity.Tests/Tl.Unity.Tests.asmdef","asmdef_git":"14551901899f6691d454be59520d0d787b6df370","prefix":"tl-source","old_bytes":3218,"old_sha256":"5f818b2ad3acfa8953b95311f20cc16abc01c0a332e7e9b90af0fbc786cb0321"},"Tl.Unity.Tests/Tl.Unity.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Tests","asmdef":"Tl.Unity.Tests/Tl.Unity.Tests.asmdef","asmdef_git":"14551901899f6691d454be59520d0d787b6df370","prefix":"tl-source","old_bytes":1631,"old_sha256":"a4f45f9118ce63cdec3c86c5a66d1c46bb8300b3e834564ccb7af11bb9e442b3"},"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Tracks.Editor.Studio","asmdef":"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.asmdef","asmdef_git":"657fc24b462351abc76839dada4e0ddaa0866939","prefix":"tl-source","old_bytes":3034,"old_sha256":"a9bed4b59dff256821ed977541bf3c686f37b92fe9b255ef5676901697db68d9"},"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Tracks.Editor.Studio","asmdef":"Tl.Unity.Tracks.Editor.Studio/Tl.Unity.Tracks.Editor.Studio.asmdef","asmdef_git":"657fc24b462351abc76839dada4e0ddaa0866939","prefix":"tl-source","old_bytes":1646,"old_sha256":"362ebaa8d8ae8b3d48c3975115f3437da15d46bab3bbb62e0842b4c317ee5e94"},"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Tracks.Editor","asmdef":"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.asmdef","asmdef_git":"9194d110002514a78d986b2f3b383aafe42184c7","prefix":"tl-source","old_bytes":3892,"old_sha256":"592732c9c75cc9cb12d14f509fcd067fcd08a826596c445ed19f6f456a1ce26f"},"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Tracks.Editor","asmdef":"Tl.Unity.Tracks.Editor/Tl.Unity.Tracks.Editor.asmdef","asmdef_git":"9194d110002514a78d986b2f3b383aafe42184c7","prefix":"tl-source","old_bytes":1639,"old_sha256":"c71a48acb93220d72d61afe5afe3bb0b52dc71a05e6d9968bfc40ab057b4f37b"},"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Tracks.Tests","asmdef":"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.asmdef","asmdef_git":"ac492184c9a36d10efd0f9a2da5bb23de647f499","prefix":"tl-source","old_bytes":4074,"old_sha256":"61cdae26773324a1f924e2486f1f9317c04e34dfdf04f6b7f444be8123c37129"},"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Tracks.Tests","asmdef":"Tl.Unity.Tracks.Tests/Tl.Unity.Tracks.Tests.asmdef","asmdef_git":"ac492184c9a36d10efd0f9a2da5bb23de647f499","prefix":"tl-source","old_bytes":1638,"old_sha256":"710ea9f183bcb8f4fd954d96942f398a2f8c1f9d63b0fab55ac2cf8199db77f6"},"Tl.Unity.Tracks/Tl.Unity.Tracks.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Tracks","asmdef":"Tl.Unity.Tracks/Tl.Unity.Tracks.asmdef","asmdef_git":"22bc93c5839ccf12faef2a203c2722a33077a484","prefix":"tl-source","old_bytes":2842,"old_sha256":"b454147893730f8b64cc82c561958036ee38ca98308ca164a9d6ce1be1c773a6"},"Tl.Unity.Tracks/Tl.Unity.Tracks.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Tracks","asmdef":"Tl.Unity.Tracks/Tl.Unity.Tracks.asmdef","asmdef_git":"22bc93c5839ccf12faef2a203c2722a33077a484","prefix":"tl-source","old_bytes":1632,"old_sha256":"a0df47871b3caad2be572ec190b5a5975654a1b696db277b617eac72c393a06a"},"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Visibility.Tests","asmdef":"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.asmdef","asmdef_git":"02cf4b4301df7c4c3324b512707fa203728e75a8","prefix":"tl-source","old_bytes":3203,"old_sha256":"422f05ab7a6ef1054923a1a04d6eb272056a16d6876dcc23d2c81084222ed108"},"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Visibility.Tests","asmdef":"Tl.Unity.Visibility.Tests/Tl.Unity.Visibility.Tests.asmdef","asmdef_git":"02cf4b4301df7c4c3324b512707fa203728e75a8","prefix":"tl-source","old_bytes":1642,"old_sha256":"d946b7dea4225a1de9dbb5b8d8abb04a9cfd38161b05f04b7585e8b0dbfb85fd"},"Tl.Unity.Visibility/Tl.Unity.Visibility.gen.csproj":{"kind":"project","assembly":"Tl.Unity.Visibility","asmdef":"Tl.Unity.Visibility/Tl.Unity.Visibility.asmdef","asmdef_git":"378e94b438bdcef7d0b3027f7a263dcf7253a89b","prefix":"tl-source","old_bytes":3209,"old_sha256":"2f8b2953bdfedcd5f29ab596d038bcdf57064480a256e39be710fd8e638eba48"},"Tl.Unity.Visibility/Tl.Unity.Visibility.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity.Visibility","asmdef":"Tl.Unity.Visibility/Tl.Unity.Visibility.asmdef","asmdef_git":"378e94b438bdcef7d0b3027f7a263dcf7253a89b","prefix":"tl-source","old_bytes":1636,"old_sha256":"96d4cfcb2a1c43d9fb8ade4f542661507c5ca79ea6f476ecd7172c6fefcdfab0"},"Tl.Unity/Tl.Unity.gen.csproj":{"kind":"project","assembly":"Tl.Unity","asmdef":"Tl.Unity/Tl.Unity.asmdef","asmdef_git":"3e46cfe95224a75aeed6ee0e39357d79ac5220a1","prefix":"tl-source","old_bytes":2920,"old_sha256":"ae81643f902ee61f73afdbb72565339dca6934e79a8a2d28ec2cf7a518949aec"},"Tl.Unity/Tl.Unity.Analyzers.gen.props":{"kind":"analyzers","assembly":"Tl.Unity","asmdef":"Tl.Unity/Tl.Unity.asmdef","asmdef_git":"3e46cfe95224a75aeed6ee0e39357d79ac5220a1","prefix":"tl-source","old_bytes":1625,"old_sha256":"e2c4372f64c3e00f406b8f50e4bd451f727755649673dd223e34027ab21d859f"},"Unity.Tl.CodeGen/Unity.Tl.CodeGen.gen.csproj":{"kind":"project","assembly":"Unity.Tl.CodeGen","asmdef":"Unity.Tl.CodeGen/Unity.Tl.CodeGen.asmdef","asmdef_git":"0ea6bf2198f0b0b465297b181ea28ef7d9979dd0","prefix":"tl-source","old_bytes":2108,"old_sha256":"45b5f70b3e0740d6d0269251a5406b6ee5c1e982915d4863e9c04eceb8c548a2"}}}''')
LOCAL_SOURCE_MARKERS = {"stock-package": b"__SV223_LOCAL_SV_SOURCE__", "tl-source": b"__SV223_LOCAL_TL_SOURCE__"}
LOCAL_XML_BOUNDARY = frozenset((b"/", b" ", b"\t", b"\r", b"\n", b";", b'"', b"'"))
LOCAL_XML_ATTRIBUTE = re.compile(rb'([A-Za-z_:][A-Za-z0-9_:.-]*)\s*=\s*([\x22\x27])(.*?)\2', re.DOTALL)

def local_generated_rule_check():
    rules = LOCAL_GENERATED_RULES
    need(set(rules) == set(LOCAL_PACKAGES) and [len(rules[name]) for name in LOCAL_PACKAGES] == [3, 22, 93],
         "wrong actual observed local generated identities")
    all_rules = [row for package in rules.values() for row in package.values()]
    need(len(all_rules) == 118 and sum(row["kind"] == "project" for row in all_rules) == 62 and
         sum(row["kind"] == "analyzers" for row in all_rules) == 56 and
         sum(row["kind"] == "project" and row["prefix"] == "stock-package" for row in all_rules) == 14 and
         sum(row["kind"] == "project" and row["prefix"] == "tl-source" for row in all_rules) == 48 and
         sum(row["kind"] == "analyzers" and row["prefix"] == "tl-source" for row in all_rules) == 49 and
         sum(row["kind"] == "analyzers" and row["prefix"] == "none" for row in all_rules) == 7,
         "old actual project/Analyzer context denominator differs")
    for package, rows in rules.items():
        for path, rule in rows.items():
            need(safe_local_rel(path) and safe_local_rel(rule["asmdef"]) and
                 rule["asmdef"].endswith("/" + rule["assembly"] + ".asmdef") and
                 path == rule["asmdef"].removesuffix(".asmdef") +
                     (".gen.csproj" if rule["kind"] == "project" else ".Analyzers.gen.props") and
                 re.fullmatch(r"[a-f0-9]{40}", rule["asmdef_git"]) and
                 re.fullmatch(r"[a-f0-9]{64}", rule["old_sha256"]),
                 "invalid sealed old local generated identity")

def local_tracked_projection(before, reports, generated):
    raw_good, differences = local_inventory_diff(before, reports)
    if not generated:
        return raw_good, differences
    local_generated_rule_check()
    projected = {}
    valid = set(before) == set(reports) == set(LOCAL_PACKAGES)
    for name, report in reports.items():
        known = set(LOCAL_GENERATED_RULES[name])
        files = report["files"]
        extras = set(report["extra_paths"])
        valid = (valid and extras == known == set(report["untracked_paths"]) and
                 not (known & set(report["tracked_paths"])) and known <= set(files) and
                 all(files[path].get("classification") == "untracked" and
                     type(files[path].get("bytes")) is int and files[path].get("sha256") is not None and
                     type(files[path].get("mode")) is int for path in known))
        view = dict(report)
        observed = known & set(files)
        view["files"] = {path: row for path, row in files.items() if path not in known}
        view["extra_paths"] = [path for path in report["extra_paths"] if path not in known]
        view["untracked_paths"] = [path for path in report["untracked_paths"] if path not in known]
        view["bytes_hashed"] = report["bytes_hashed"] - sum(files[p].get("bytes") or 0 for p in observed)
        projected[name] = view
    tracked_good, _ = local_inventory_diff(before, projected)
    return bool(valid and tracked_good), differences

def local_generated_normalized_bytes(data, rule, sv, tl, run_root):
    need(0 < len(data) <= LOCAL_GENERATED_LIMIT and all(marker not in data for marker in LOCAL_SOURCE_MARKERS.values()),
         "generated file size or normalization marker differs")
    prefix_class = rule["prefix"]
    count = 0 if prefix_class == "none" else 1
    root = str(run_root).encode("utf-8")
    needle = (str(sv) if prefix_class == "stock-package" else str(tl)).encode("utf-8") if count else b""
    need(root.startswith(b"/") and data.count(root) == count and
         (not count or (needle.startswith(root+b"/") and data.count(needle) == 1)),
         "owned source prefix count or selected exact arm differs")
    found = data.index(needle) if count else -1
    after = found + len(needle) if count else -1
    parser = expat.ParserCreate(namespace_separator="|")
    stack, roots, names, spans = [], [], [], []

    def reject(*_):
        raise RuntimeError("unexpected generated XML document type or external entity")

    def start(name, attrs):
        parent = stack[-1]["name"] if stack else ""
        if not stack:
            roots.append(name)
        else:
            need(stack[-1]["name"] != "AssemblyName", "nested markup in generated AssemblyName")
        if count and rule["kind"] == "analyzers" and name == "Analyzer" and parent == "ItemGroup":
            pos = parser.CurrentByteIndex
            stop, quote = pos, None
            while stop < len(data):
                char = data[stop]
                if quote is not None:
                    if char == quote:
                        quote = None
                elif char in (34, 39):
                    quote = char
                elif char == 62:
                    break
                stop += 1
            need(stop < len(data), "unexpected generated Analyzer start tag span")
            for occurrence in LOCAL_XML_ATTRIBUTE.finditer(data[pos:stop+1]):
                if occurrence[1] != b"Include":
                    continue
                left, right = pos+occurrence.start(3), pos+occurrence.end(3)
                if left <= found and after <= right:
                    need("Include" in attrs and attrs["Include"].encode("utf-8").count(needle) == 1,
                         "parser Analyzer value does not bind exact raw prefix")
                    spans.append((left, right, "attribute-value", "Analyzer", "Include", "ItemGroup"))
        stack.append({"name":name,"text":[]})

    def text(value):
        if stack and stack[-1]["name"] == "AssemblyName":
            stack[-1]["text"].append(value)

    def end(name):
        item = stack.pop()
        need(item["name"] == name, "generated XML element mismatch")
        if name == "AssemblyName":
            names.append("".join(item["text"]).strip())

    def comment(_value):
        if not count or rule["kind"] != "project":
            return
        pos = parser.CurrentByteIndex
        stop = data.find(b"-->",pos+4)
        need(data[pos:pos+4] == b"<!--" and stop >= 0, "unexpected generated comment span")
        if pos+4 <= found and after <= stop:
            need(not stack, "current source prefix is not in a top-level XML comment")
            spans.append((pos+4,stop,"comment-noncontent","","",""))

    parser.StartDoctypeDeclHandler = reject
    parser.ExternalEntityRefHandler = reject
    parser.EntityDeclHandler = reject
    parser.StartElementHandler = start
    parser.CharacterDataHandler = text
    parser.EndElementHandler = end
    parser.CommentHandler = comment
    parser.Parse(data, True)
    need(not stack and roots == ["Project"] and
         names == ([rule["assembly"]] if rule["kind"] == "project" else []),
         "actual generated project XML root/assembly identity differs")
    if not count:
        need(rule["kind"] == "analyzers" and not spans, "zero-prefix kind differs")
        return data, []
    need(len(spans) == 1, "exact current owned source prefix not in observed XML context")
    left, right, kind, tag, attr, parent = spans[0]
    lbound = found == left or data[found-1:found] in LOCAL_XML_BOUNDARY or data[left:found] == b"file://"
    rbound = after == right or data[after:after+1] in LOCAL_XML_BOUNDARY
    expected_context = ("comment-noncontent","","","") if rule["kind"] == "project" else (
        "attribute-value","Analyzer","Include","ItemGroup")
    need((kind,tag,attr,parent) == expected_context and lbound and rbound,
         "current source prefix context or boundaries differ from actual old evidence")
    marker = LOCAL_SOURCE_MARKERS[prefix_class]
    normalized = data[:found] + marker + data[after:]
    need(normalized.count(marker) == 1 and len(normalized) == len(data) - len(needle) + len(marker),
         "unexpected single source-prefix replacement")
    return normalized, [{"prefix_class":prefix_class,"kind":kind,"tag":tag,"attribute":attr,"parent":parent,
                         "left_boundary":True,"right_boundary":True,"count":1}]

def local_source_status(raw, expected_tracked, permitted_generated):
    rows = raw.splitlines()
    tracked = set(expected_tracked)
    seen = set(rows)
    return len(rows)==len(seen) and tracked <= seen and (seen-tracked) <= permitted_generated

def capture_local_generated(reports, sv, tl, run_root):
    local_generated_rule_check()
    repos = {"sv":sv,"tl":tl}
    facts, normalized, asmdefs = {}, {}, {}
    total, normalized_total = 0, 0
    for package, rules in LOCAL_GENERATED_RULES.items():
        which, relative, _ = LOCAL_PACKAGES[package]
        local_root = repos[which] / relative
        report = reports[package]
        need(set(report["untracked_paths"]) == set(rules), "expected exact generated set not captured")
        for path, rule in sorted(rules.items()):
            check_cancel()
            asmdef = rule["asmdef"]
            asmkey = package+"/"+asmdef
            if asmkey not in asmdefs:
                entry = report["files"][asmdef]
                need(entry["classification"] == "tracked" and report["tracked_index"][asmdef]["blob"] == rule["asmdef_git"],
                     "generated file is not bound to exact pinned tracked asmdef")
                raw, digest, mode = read_local_regular(local_root,asmdef,LOCAL_GENERATED_LIMIT,
                                                         entry["sha256"],entry["bytes"],entry["mode"])
                git_id = hashlib.sha1(("blob %d\0" % len(raw)).encode()+raw).hexdigest()
                need(git_id == rule["asmdef_git"] and json.loads(raw.decode("utf-8-sig"))["name"] == rule["assembly"],
                     "actual current pinned asmdef identity or assembly name differs")
                asmdefs[asmkey] = {"sha256":digest,"git_blob":git_id,"mode":mode,"bytes":len(raw),
                                   "assembly":rule["assembly"]}
            entry = report["files"][path]
            need(entry["classification"] == "untracked", "generated file must be exact new local sidecar")
            raw, digest, mode = read_local_regular(local_root,path,LOCAL_GENERATED_LIMIT,
                                                    entry["sha256"],entry["bytes"],entry["mode"])
            out, contexts = local_generated_normalized_bytes(raw,rule,sv,tl,run_root)
            key = package+"/"+path
            need(key not in facts, "duplicate current local generated file")
            total += len(raw)
            normalized_total += len(out)
            need(total <= LOCAL_GENERATED_TOTAL_LIMIT and normalized_total <= LOCAL_GENERATED_TOTAL_LIMIT,
                 "bounded generated source bytes exceeded")
            facts[key] = {"package":package,"relative":path,"kind":rule["kind"],"assembly":rule["assembly"],
                          "asmdef_git":rule["asmdef_git"],"bytes":len(raw),"sha256":digest,"mode":mode,
                          "normalized_bytes":len(out),"normalized_sha256":hashlib.sha256(out).hexdigest(),
                          "contexts":contexts,"old_raw_bytes":rule["old_bytes"],"old_raw_sha256":rule["old_sha256"]}
            normalized[key] = out
    need(len(facts) == 118 and len(asmdefs) == 62, "current generated asmdef/file denominator differs")
    return {"files":facts,"asmdefs":asmdefs,"raw_bytes":total,"normalized_bytes":normalized_total,
            "prior_actual_archive_sha256":LOCAL_GENERATED_ARCHIVE_SHA256,
            "prior_actual_structural_sha256":LOCAL_GENERATED_STRUCTURAL_SHA256}, normalized

def phase_set(case):
    if case == "bound96":
        return 96, ["bound-steady-96", "bound-leave-96", "bound-enter-96"]
    if case == "zero3":
        return 3, ["unbound-zero-3"]
    if case == "zero96":
        return 96, ["unbound-zero-96"]
    if case == "active96":
        return 96, ["unbound-active-96"]
    n = int(case.removeprefix("mixed").split("-")[0])
    retired = 1 if n < 384 else 131
    tail = f"{n}/{retired}"
    return n, [p + tail for p in ("unbound-retire-", "rebind-quiet-", "rebind-leave-",
                                  "rebind-enter-", "rebind-final-leave-")]

def xml_cases(path, expected_pass, expected_fail):
    need(path.is_file(), f"missing test XML: {path.name}")
    doc = ET.parse(path).getroot()
    need(doc.tag == "test-run", "wrong XML root")
    total = expected_pass + expected_fail
    for attr, expected in (("total", total), ("passed", expected_pass), ("failed", expected_fail),
                           ("skipped", 0), ("inconclusive", 0)):
        need(doc.get(attr) == str(expected), f"XML {attr}: {doc.get(attr)} expected {expected}")
    cases = list(doc.iter("test-case"))
    need(len(cases) == total and len({c.get("fullname") for c in cases}) == total,
         "unexpected test cases or duplicate names")
    return {c.get("fullname"): c for c in cases}

def stock_red_and_controls(path, exitcode):
    return stock_red_control_cases(xml_cases(path, 2, 2), exitcode)

def stock_red_control_cases(cases, exitcode):
    need(exitcode > 0, "stock expected-red aggregate did not have a normal test-failure exit")
    reds = {TEST_PREFIX + RED + "(False)", TEST_PREFIX + RED + "(True)"}
    controls = {TEST_PREFIX + x for x in CONTROLS}
    need(set(cases) == reds | controls, "wrong combined stock cases")
    for name in reds:
        node = cases[name]
        msg = node.findtext("failure/message", "")
        output = node.findtext("output", "")
        stack = node.findtext("failure/stack-trace", "")
        reverse = "False" if name.endswith("(False)") else "True"
        need(node.get("result") == "Failed" and
             "only a real leave at the rebind tick may stop the rebound timeline" in msg and
             "Stop:8" in msg and "RunNormalRebind" in stack and
             f"variant=0 reverse={reverse}" in output and
             "reboundRequests='Stop:8'/'' started=2 stopped=1" in output,
             "stock red is not the expected actual rebound request")
    need(all(cases[name].get("result") == "Passed" for name in controls),
         "wrong stock positive controls")
    return {"actual_expected_red": sorted(reds), "actual_positive": sorted(controls)}

def fields(line, kind):
    parts = line.split()
    need(parts[:2] == ["SV-REQUEST-COST", kind], "wrong record prefix")
    pairs = [x.split("=", 1) for x in parts[2:]]
    need(all(len(p) == 2 for p in pairs) and len({p[0] for p in pairs}) == len(pairs),
         "bad record fields")
    return dict(pairs)

def numeric_fraction(s):
    numerator, denominator = map(int, s.split("/"))
    need(denominator > 0 and 0 <= numerator <= denominator, "invalid stamp count")
    return numerator, denominator

def parse_cost_case(lines, variant, case, mode, assemblies):
    n, phases = phase_set(case)
    setups = [fields(line, "SETUP") for line in lines if line.startswith("SV-REQUEST-COST SETUP ")]
    need(len(setups) == 1, "missing/duplicate setup receipt")
    setup = setups[0]
    for k, v in (("variant", variant), ("case", case), ("mode", mode)):
        need(setup[k] == v, "setup selection mismatch")
    need(setup["tl"] == TL and setup["unity"] == "7000.0.0b2" and
         int(setup["jobWorkers"]) == 31 and int(setup["processors"]) == 32 and
         setup["runtime"] == ".NET_10.0.17-dev" and setup["cpu"] == "Intel(R)_Core(TM)_i9-14900K" and
         int(setup["frequency"]) > 0, "actual host/runtime/worker receipt mismatch")
    need(int(setup["threadId"]) > 0 and int(setup["threadResolutionNs"]) > 0 and
         int(setup["processResolutionNs"]) > 0, "native CPU clock receipt absent")
    need(setup["productSha"] == assemblies["Sv.Columns.Entities.Tl.dll"] and
         setup["fixtureSha"] == assemblies["Sv.Columns.Entities.TlTests.dll"],
         "actual loaded product/fixture assembly bytes differ")
    occupancy = list(map(int, setup["occupancy"].split(",")))
    need(int(setup["actors"]) == n and int(setup["chunks"]) == len(occupancy) and
         occupancy == sorted(occupancy) and min(occupancy) > 0 and sum(occupancy) == n,
         "actual occupancy mismatch")
    need(case != "zero3" or occupancy == [1, 1, 1], "sparse occupancy is not 1,1,1")
    descriptor = int(setup["descriptorSize"])
    entity = int(setup["entitySize"])
    held = int(setup["heldSize"])
    slot = int(setup["slotSize"])
    need(descriptor > 0 and entity > 0 and held == slot == 4, "unexpected native sizeof")
    samples = {p: {} for p in phases}
    results = {}
    stamps = {}
    for line in lines:
        if line.startswith("SV-REQUEST-COST SETUP "):
            continue
        kind = line.split()[1]
        need(kind in ("SAMPLE", "RESULT", "STAMPS"), f"unexpected cost record {kind}")
        row = fields(line, kind)
        need(row["variant"] == variant and row["case"] == case, "wrong receipt selection")
        if kind == "STAMPS":
            cycle = int(row["cycle"])
            need(case.startswith("mixed") and cycle in (0, 64, 159) and cycle not in stamps,
                 "unexpected stamps")
            zero, _ = numeric_fraction(row["zeroChanged"])
            active, _ = numeric_fraction(row["activeChanged"])
            retire, total = numeric_fraction(row["retireChanged"])
            expected = int(row["expectedRetire"])
            need(0 < expected <= total, "invalid retiring occupancy")
            if variant == "direct":
                need(zero == active == 0 and retire == expected, "direct stamp mismatch")
            stamps[cycle] = row
            continue
        p = row["phase"]
        need(row["mode"] == mode and p in samples and row["digest"] == PINS[p],
             "mode/phase/digest mismatch")
        if kind == "RESULT":
            need(p not in results, "duplicate phase result")
            results[p] = row
            continue
        i = int(row["cycle"])
        need(0 <= i < 160 and i not in samples[p], "duplicate or invalid sample")
        before, after, ticks, gc = map(int, (row["beforeTicks"], row["afterTicks"], row["ticks"], row["managed"]))
        need(after >= before and ticks == after - before and gc >= 0 and
             int(row["warm"]) == int(i < 64) and
             int(row["window"]) == (-1 if i < 64 else (i - 64)//32), "sample shape mismatch")
        need(i < 64 or gc == 0, "strict measured managed allocation")
        tb, ta, td, pb, pa, pd = map(int, (row["threadBeforeNs"], row["threadAfterNs"], row["threadCpuNs"],
                                          row["processBeforeNs"], row["processAfterNs"], row["processCpuNs"]))
        need(0 <= tb <= ta and 0 <= pb <= pa and ta - tb == td and pa - pb == pd,
             "invalid native CPU time receipt")
        samples[p][i] = (ticks, gc, td, pd, tb, ta, pb, pa)
    need(set(stamps) == ({0, 64, 159} if case.startswith("mixed") else set()), "missing stamps")
    need(set(results) == set(phases), "missing result phases")
    measured = {}
    for p in phases:
        need(set(samples[p]) == set(range(160)), "missing phase samples")
        row = results[p]
        values = [samples[p][i][0] for i in range(64, 160)]
        sorted_values = sorted(values)
        payload = n * (entity + held + slot) if not p.startswith("unbound-") else (
            0 if variant == "stock" else len(occupancy) * descriptor if variant == "direct" else
            n * (held + (0 if p.startswith("unbound-zero-") else slot)))
        need(int(row["warm"]) == 64 and int(row["windows"]) == 3 and int(row["window"]) == 32 and
             int(row["calls"]) == 96 and int(row["managed"]) == 0 and
             int(row["explicitPayloadBytes"]) == payload and
             int(row["minTicks"]) == sorted_values[0] and
             float(row["medianTicks"]) == statistics.median(values) and
             int(row["p90Ticks"]) == sorted_values[math.ceil(96*0.9)-1], "phase aggregate mismatch")
        rows = [samples[p][i] for i in range(160)]
        need(all(rows[i][5] <= rows[i+1][4] and rows[i][7] <= rows[i+1][6]
                 for i in range(159)), "CPU clock went backward between same-phase ticks")
        thread = [samples[p][i][2] for i in range(64, 160)]
        process = [samples[p][i][3] for i in range(64, 160)]
        need(any(x > 0 for x in thread) and any(x > 0 for x in process),
             "CPU clock did not resolve measured interval")
        measured[p] = {"ticks": values, "threadCpuNs": thread, "processCpuNs": process,
                       "payload": payload, "digest": PINS[p]}
    return setup, measured

def parse_cost_batch(xml, variant, code, assemblies):
    need(code == 0, "cost fixture exit failed")
    cases = xml_cases(xml, 1, 0)
    name = TEST_PREFIX + "PrivateMatchedRequestCost"
    need(set(cases) == {name} and cases[name].get("result") == "Passed", "wrong cost case")
    lines = [s.strip() for s in cases[name].findtext("output", "").splitlines()
             if s.strip().startswith("SV-REQUEST-COST ")]
    wanted = CASES[:4] if variant == "stock" else CASES
    by_case = {}
    active = None
    for line in lines:
        kind = line.split()[1]
        need(kind in ("SETUP", "SAMPLE", "RESULT", "STAMPS"), "unexpected cost record")
        row = fields(line, kind)
        case = row.get("case")
        if kind == "SETUP":
            need(case not in by_case and case in wanted, "unexpected or duplicate batch case")
            active = case
            by_case[case] = []
        need(active == case and active in by_case, "case chronology drift")
        by_case[case].append(line)
    need(tuple(by_case) == wanted, "incomplete or reordered batch cases")
    return {case: {"setup": setup, "measured": measured}
            for case, part in by_case.items()
            for setup, measured in [parse_cost_case(part, variant, case, "timing", assemblies)]}


PHASES = (
    ("01-stock-create", "stock", "create"),
    ("02-stock-compile", "stock", "compile"),
    ("03-stock-generate", "stock", "generate"),
    ("04-stock-ready", "stock", "ready"),
    ("06-snapshot-create", "snapshot", "create"),
    ("07-snapshot-compile", "snapshot", "compile"),
    ("08-snapshot-generate", "snapshot", "generate"),
    ("09-snapshot-ready", "snapshot", "ready"),
    ("10-direct-create", "direct", "create"),
    ("11-direct-compile", "direct", "compile"),
    ("12-direct-generate", "direct", "generate"),
    ("13-direct-ready", "direct", "ready"),
    ("14-timing-stock-a", "stock", "timing"),
    ("15-timing-snapshot-a", "snapshot", "timing"),
    ("16-timing-direct-a", "direct", "timing"),
    ("17-timing-direct-b", "direct", "timing"),
    ("18-timing-snapshot-b", "snapshot", "timing"),
    ("19-timing-stock-b", "stock", "timing"),
    ("20-seal", None, "seal"),
)
PARENT = "964bf0aad3232428ac32db7bd1fb626f74535aa0"
PARENT_TREE = "b90a80c34931e357f22a05987a95edb0be2c1f91"
FOURTH = "7b3338cb609633ef0c957887c0d95616bc78d7ee"
FOURTH_TREE = "de536bf067dd0ae00feae8fdf003b0560d8bb179"
THIRD = "6876f7b4b128e25d999f7ace35d2af58f201a3b1"
THIRD_TREE = "501ca08d475f12214e8d64051ba48925a0dad9f6"
SECOND = "3c1f5adfd8bbd8c4e6d927987d1ec7669ec4f229"
SECOND_TREE = "c1ea494d7cb26986c3e3ae266b6f279ff2253faf"
FIRST = "d0e4834c327d9b166fa2584a8a1ae344869d63bf"
FIRST_TREE = "3b1b131be4d6f5978d8ca0eeb2de40a6f0a6d42b"
BRANCH = "dot/sv223-native-request-cost"
WORKFLOW = ".github/workflows/sv223-native-request-cost.yml"
VALIDATOR = "eng/sv223-validation/validate.py"
OVERLAY_PATH = "eng/sv223-validation/ColumnsTimelineStartTests.cs"
ACTIONS = (WORKFLOW, VALIDATOR, OVERLAY_PATH)
RUN_WALL_SECONDS = 6 * 60 * 60
ACTIVE_NS = 300 * 60 * 10**9
FINALIZE_RESERVE_NS = 10 * 10**9
PRODUCT_DLL = "Sv.Columns.Entities.Tl.dll"
FIXTURE_DLL = "Sv.Columns.Entities.TlTests.dll"

def output(key, value):
    need(re.fullmatch(r"[A-Za-z0-9_-]+", key) is not None and
         re.fullmatch(r"[A-Za-z0-9_.-]+", str(value)) is not None, "invalid job output")
    with open(os.environ["GITHUB_OUTPUT"], "a", encoding="utf-8") as f:
        f.write(f"{key}={value}\n")

def owner_context():
    env = os.environ
    need(env.get("GITHUB_REPOSITORY") == "IAFahim/sv" and
         env.get("GITHUB_REPOSITORY_ID") == "1393621634" and
         env.get("GITHUB_EVENT_NAME") == "push" and
         env.get("GITHUB_REF") == "refs/heads/" + BRANCH and
         env.get("GITHUB_ACTOR") == env.get("GITHUB_TRIGGERING_ACTOR") == "IAFahim" and
         env.get("GITHUB_RUN_ATTEMPT") == "1" and
         re.fullmatch(r"\d+", env.get("GITHUB_RUN_ID", "")) is not None,
         "not exact owner repair push")
    event = read_json(Path(env["GITHUB_EVENT_PATH"]))
    need(event.get("before") == PARENT and event.get("after") == env.get("GITHUB_SHA") and
         event.get("ref") == "refs/heads/" + BRANCH and
         event.get("created") is False and event.get("forced") is False and event.get("deleted") is False and
         event.get("sender", {}).get("login") == "IAFahim" and
         event.get("repository", {}).get("id") == 1393621634,
         "wrong actual push event")
    return env["GITHUB_SHA"]

def controller():
    head = owner_context()
    ctrl = Path(os.environ["GITHUB_WORKSPACE"]) / ("sv223-input-" + os.environ["GITHUB_RUN_ID"] + "-1") / "controller"
    tree = require_checkout(ctrl, head)
    for rev, prior, prior_tree in (("HEAD", PARENT, PARENT_TREE), ("HEAD^", FOURTH, FOURTH_TREE),
                                  ("HEAD~2", THIRD, THIRD_TREE), ("HEAD~3", SECOND, SECOND_TREE),
                                  ("HEAD~4", FIRST, FIRST_TREE), ("HEAD~5", BASE, BASE_TREE)):
        need(git(ctrl, "show", "-s", "--format=%P", rev).strip() == prior and
             git(ctrl, "rev-parse", rev + "^1^{tree}").strip() == prior_tree,
             "controller exact accepted/failed ancestry mismatch")
    immediate = sorted(git(ctrl, "diff", "--name-status", "HEAD^", "HEAD").splitlines())
    overall = sorted(git(ctrl, "diff", "--name-status", "HEAD~6", "HEAD").splitlines())
    need(immediate == sorted("M\t" + p for p in (WORKFLOW,VALIDATOR)) and
         overall == sorted("A\t" + p for p in ACTIONS), "unexpected validation paths")
    need(blob(ctrl, ctrl / OVERLAY_PATH) == OVERLAY and sha(ctrl / OVERLAY_PATH) == OVERLAY_SHA,
         "controller fixture hash mismatch")
    return ctrl, head, tree

HISTORICAL_STOCK = {"artifact_id":18303083346,"name":"sv223-native-05-stock-red-controls",
    "run_id":52899826815,"head_sha":"7b3338cb609633ef0c957887c0d95616bc78d7ee","head_branch":"dot/sv223-native-request-cost",
    "archive_bytes":1008634,"archive_sha256":"65b959c1e5c75bbd3b554a228be26988d1d8318aa5b5765f6e7ea0dab643cb47",
    "xml_bytes":10858,"xml_sha256":"5f2dbcc1b9fafbcd0e2d156aea87c603debbf076e26cc1b7cd9e6580116c99e8",
    "status_sha256":"a7a02c75dc5c9d7fafcd7d522dd2a6d860bf23cfd861c840ed8fec85bcd71b8d",
    "exit_sha256":"53c234e5e8472b6ac51c1ae1cab3fe06fad053beb8ebfd8977b010655bfdd3c3",
    "process_sha256":"ed35eea714255fedad4a2e1c57a57f1a5ede1dd48b0967af0c57a4b585f4f3c9",
    "prior_phase_status":"HOLD_INCOMPLETE","prior_phase_failure":"unverified same-session process 520447:dotnet"}
HISTORICAL_CANDIDATE = {"artifact_id":18279824939,"name":"sv-columns-unity-logs",
    "run_id":52846783809,"head_sha":"16095ae190825b29088b05c00cd498c4cbf79b24","head_branch":"dot/retire-unbound-held-event-215",
    "archive_bytes":104020,"archive_sha256":"23b5ea391b6092df2425ba96928240d850a3d5f43c49c1018b7569499e0631d7",
    "xml_bytes":154639,"xml_sha256":"225fa64c5547ed763b725ad700603db7f462f014e44aa496e3afdc97e222b7bc"}
HISTORICAL_FIXTURE = {"candidate_git_blob":"7d9e3e4403f4e26dd6b33637bd6a406c6b7e6a6c","candidate_bytes":44199,
    "candidate_sha256":"2827bd893d61b23134e0d8b72f40c547cf0b4a24d88da925047d8693e1347016",
    "overlay_git_blob":OVERLAY,"overlay_bytes":74225,"overlay_sha256":OVERLAY_SHA,"insertion_offset":42261,
    "insertion_bytes":30026,"insertion_sha256":"59215eb6376ab1ed9fbb509c769a6e18c140f5a3e8bdfb4c6073463cb9924316"}

def expected_historical_functional_proof():
    reds = sorted(TEST_PREFIX + RED + "(" + rev + ")" for rev in ("False","True"))
    controls = sorted(TEST_PREFIX + name for name in CONTROLS)
    return {
        "scope":"authenticated historical native functional evidence only; stock prior custody HOLD, no prior timing or successful phase receipt and no current functional invocation",
        "accepted_stock":BASE,"accepted_stock_tree":BASE_TREE,"candidate":DIRECT,"candidate_tree":DIRECT_TREE,
        "stock":{**HISTORICAL_STOCK,"total":4,"failed":2,"passed":2,"skipped":0,"inconclusive":0,
                 "cli_exit":2,"actual_expected_red":reds,"actual_positive":controls,"prior_phase_receipt":False,
                 "prior_post_boundary_receipt":False},
        "candidate_normal":{**HISTORICAL_CANDIDATE,"total":133,"passed":133,"failed":0,"skipped":0,
                            "inconclusive":0,"actual_targeted_pass":sorted(reds+controls)},
        "fixture_literal_insertion_only":dict(HISTORICAL_FIXTURE),
    }

def archived_xml_cases(data, expected_pass, expected_fail):
    need(b"<!DOCTYPE" not in data and b"<!ENTITY" not in data, "unexpected archived XML DTD/entity")
    doc = ET.fromstring(data)
    need(doc.tag == "test-run", "wrong historical XML root")
    total = expected_pass + expected_fail
    for attr, expected in (("total",total),("passed",expected_pass),("failed",expected_fail),("skipped",0),("inconclusive",0)):
        need(doc.get(attr) == str(expected), "archived actual XML denominator differs")
    cases = list(doc.iter("test-case"))
    need(len(cases) == total and len({c.get("fullname") for c in cases}) == total,
         "unexpected archived test cases or duplicate names")
    return {c.get("fullname"):c for c in cases}

def historical_api_request(token, url):
    import urllib.request
    base="https://api.github.com/repos/IAFahim/sv/"
    allowed={base+"git/blobs/"+HISTORICAL_FIXTURE["candidate_git_blob"]}
    for spec in (HISTORICAL_STOCK,HISTORICAL_CANDIDATE):
        path=base+"actions/artifacts/"+str(spec["artifact_id"])
        allowed.update((path,path+"/zip"))
    need(url in allowed,"unexpected historical API endpoint")
    request = urllib.request.Request(url,method="GET",headers={"Accept":"application/vnd.github+json",
             "User-Agent":"sv223-native-validation","X-GitHub-Api-Version":"2022-11-28"})
    request.add_unredirected_header("Authorization","Bearer "+token)
    return request

def historical_json(opener, token, url, limit=1024*1024):
    with opener.open(historical_api_request(token,url),timeout=20) as response:
        need(response.status==200 and response.geturl()==url,"historical API response identity mismatch")
        body=response.read(limit+1)
    need(len(body)<=limit,"historical API metadata exceeds bound")
    return json.loads(body)

def sealed_historical_archive(opener, token, spec):
    import urllib.request
    import urllib.parse
    import urllib.error
    api="https://api.github.com/repos/IAFahim/sv/actions/artifacts/"+str(spec["artifact_id"])
    meta=historical_json(opener,token,api)
    run=meta.get("workflow_run",{})
    need(meta.get("id")==spec["artifact_id"] and meta.get("name")==spec["name"] and
         meta.get("size_in_bytes")==spec["archive_bytes"] and meta.get("digest")=="sha256:"+spec["archive_sha256"] and
         meta.get("expired") is False and meta.get("archive_download_url")==api+"/zip" and
         run.get("id")==spec["run_id"] and run.get("repository_id")==1393621634 and
         run.get("head_repository_id")==1393621634 and run.get("head_sha")==spec["head_sha"] and
         run.get("head_branch")==spec["head_branch"],"exact historical artifact metadata differs")
    request=historical_api_request(token,api+"/zip")
    try:
        with opener.open(request,timeout=20):
            raise RuntimeError("expected single official historical archive redirect")
    except urllib.error.HTTPError as exc:
        need(exc.code==302 and exc.geturl()==api+"/zip","historical archive redirect identity mismatch")
        location=exc.headers.get("Location","")
        exc.close()
    parsed=urllib.parse.urlparse(location)
    host=parsed.hostname or ""
    need(parsed.scheme=="https" and (host=="results-receiver.actions.githubusercontent.com" or host.endswith(".blob.core.windows.net")) and
         not parsed.username and not parsed.password and parsed.port in (None,443) and not parsed.fragment and
         len(location)<=16384,"historical artifact redirect is not the documented HTTPS artifact service")
    with opener.open(urllib.request.Request(location,method="GET"),timeout=30) as response:
        need(response.status==200 and response.geturl()==location,"historical archive signed response identity mismatch")
        data=response.read(spec["archive_bytes"]+1)
    need(len(data)==spec["archive_bytes"] and hashlib.sha256(data).hexdigest()==spec["archive_sha256"],
         "exact historical archive bytes differ")
    return data

def historical_member(archive, name, expected_sha, expected_size=None, unique_basename=False):
    need(len(archive.namelist())<=100 and len(archive.namelist())==len(set(archive.namelist())),
         "unexpected archived file names or duplicates")
    matches=[p for p in archive.namelist() if p==name or (unique_basename and PurePosixPath(p).name==name)]
    need(len(matches)==1,"exact historical archive member unavailable")
    relative=PurePosixPath(matches[0])
    need(not relative.is_absolute() and ".." not in relative.parts and relative.as_posix()==matches[0] and
         "\\" not in matches[0],"invalid historical member path")
    info=archive.getinfo(matches[0])
    need(not info.is_dir() and 0<=info.file_size<=2*1024*1024 and
         (expected_size is None or info.file_size==expected_size),"historical member exceeds exact size")
    with archive.open(info) as file:
        data=file.read(info.file_size+1)
    need(len(data)==info.file_size and hashlib.sha256(data).hexdigest()==expected_sha,
         "historical archive member bytes differ")
    return data

def verify_historical_archives(opener, token, ctrl):
    import io
    import zipfile
    import base64
    proof=expected_historical_functional_proof()
    stock_spec=HISTORICAL_STOCK
    with zipfile.ZipFile(io.BytesIO(sealed_historical_archive(opener,token,stock_spec))) as archive:
        xml=historical_member(archive,"results.xml",stock_spec["xml_sha256"],stock_spec["xml_bytes"])
        prior=json.loads(historical_member(archive,"status.json",stock_spec["status_sha256"],200))
        exit_bytes=historical_member(archive,"cli.log.exit",stock_spec["exit_sha256"],2)
        historical_member(archive,"process-ownership.jsonl",stock_spec["process_sha256"],890)
        need(prior.get("phase")=="05-stock-red-controls" and prior.get("status")==stock_spec["prior_phase_status"] and
             prior.get("failure")==stock_spec["prior_phase_failure"] and exit_bytes==b"2\n" and
             not any(PurePosixPath(p).name in ("receipt.json","post-boundary.json") for p in archive.namelist()),
             "actual historical stock phase HOLD or exit identity differs")
        actual=stock_red_control_cases(archived_xml_cases(xml,2,2),2)
        need(actual["actual_expected_red"]==proof["stock"]["actual_expected_red"] and
             actual["actual_positive"]==proof["stock"]["actual_positive"],
             "exact archived stock expected-red/control names differ")
    candidate_spec=HISTORICAL_CANDIDATE
    with zipfile.ZipFile(io.BytesIO(sealed_historical_archive(opener,token,candidate_spec))) as archive:
        xml=historical_member(archive,"EditMode.xml",candidate_spec["xml_sha256"],candidate_spec["xml_bytes"],True)
        cases=archived_xml_cases(xml,133,0)
        need(all(cases.get(name) is not None and cases[name].get("result")=="Passed"
                 for name in proof["candidate_normal"]["actual_targeted_pass"]),
             "exact archived candidate targeted functional tests did not all pass")
    source=HISTORICAL_FIXTURE
    url="https://api.github.com/repos/IAFahim/sv/git/blobs/"+source["candidate_git_blob"]
    source_json=historical_json(opener,token,url,256*1024)
    need(source_json.get("sha")==source["candidate_git_blob"] and source_json.get("size")==source["candidate_bytes"] and
         source_json.get("encoding")=="base64" and isinstance(source_json.get("content"),str),
         "historical candidate fixture blob metadata differs")
    candidate=base64.b64decode(source_json["content"].replace("\n","").replace("\r",""),validate=True)
    actual_blob=hashlib.sha1(("blob %d\0"%len(candidate)).encode()+candidate).hexdigest()
    overlay,overlay_sha=read_owned_regular(ctrl/OVERLAY_PATH,source["overlay_bytes"],source["overlay_sha256"])
    offset=source["insertion_offset"]
    end=offset+source["insertion_bytes"]
    need(len(candidate)==source["candidate_bytes"] and hashlib.sha256(candidate).hexdigest()==source["candidate_sha256"] and
         actual_blob==source["candidate_git_blob"] and len(overlay)==source["overlay_bytes"] and overlay_sha==OVERLAY_SHA and
         hashlib.sha256(overlay[offset:end]).hexdigest()==source["insertion_sha256"] and
         overlay[:offset]+overlay[end:]==candidate,"current validation fixture differs beyond exact cost-only insertion")
    return proof

def hosted_guard():
    import datetime
    import urllib.request
    token = os.environ.pop("SV_COST_ACTIONS_TOKEN", "")
    need(bool(token) and "\r" not in token and "\n" not in token, "hosted Actions read token unavailable")
    ctrl, head, tree = controller()
    run_id = os.environ["GITHUB_RUN_ID"]
    need(re.fullmatch(r"[1-9][0-9]{0,19}", run_id) is not None, "invalid numeric workflow run ID")
    url = "https://api.github.com/repos/IAFahim/sv/actions/runs/" + run_id

    class NoRedirect(urllib.request.HTTPRedirectHandler):
        def redirect_request(self, req, fp, code, msg, headers, newurl):
            return None

    request = urllib.request.Request(url, method="GET", headers={"Accept": "application/vnd.github+json",
                                                               "User-Agent": "sv223-native-validation",
                                                               "X-GitHub-Api-Version": "2022-11-28"})
    request.add_unredirected_header("Authorization", "Bearer " + token)
    opener = urllib.request.build_opener(urllib.request.ProxyHandler({}), NoRedirect())
    try:
        with opener.open(request, timeout=20) as response:
            need(response.geturl() == url and response.status == 200, "workflow metadata response identity mismatch")
            body = response.read(1024 * 1024 + 1)
            need(len(body) <= 1024 * 1024, "workflow metadata response exceeds bound")
            raw = json.loads(body)
    except (OSError, ValueError):
        raise RuntimeError("authenticated workflow metadata GET failed") from None
    need(str(raw.get("id")) == run_id and raw.get("head_sha") == head and
         raw.get("head_branch") == BRANCH and raw.get("event") == "push" and
         raw.get("run_attempt") == 1 and raw.get("actor", {}).get("login") == "IAFahim" and
         raw.get("repository", {}).get("id") == 1393621634 and
         raw.get("path", "").split("@")[0] == WORKFLOW,
         "actual hosted workflow run metadata mismatch")
    created = datetime.datetime.fromisoformat(raw["created_at"].replace("Z", "+00:00"))
    anchor = int(created.timestamp())
    need(0 <= time.time() - anchor < RUN_WALL_SECONDS, "workflow wall budget already expired")
    try:
        historical = verify_historical_archives(opener,token,ctrl)
    except RuntimeError:
        raise
    except Exception:
        raise RuntimeError("authenticated exact historical functional artifact/fixture verification failed") from None
    finally:
        del token
    historical_sha = raw_manifest_digest(historical)
    need(historical == expected_historical_functional_proof() and
         0 <= time.time()-anchor < RUN_WALL_SECONDS, "historical proof or workflow wall budget differs")
    print(json.dumps({"historical_functional_proof":historical,"historical_functional_sha256":historical_sha},sort_keys=True))
    print(json.dumps({"run_id": run_id, "created_at": raw["created_at"], "actual_head": head,
                      "actual_tree": tree, "event": raw["event"], "workflow": raw["path"],
                      "native_jobs": len(PHASES), "wall_seconds": RUN_WALL_SECONDS,
                      "active_seconds": ACTIVE_NS // 10**9}, sort_keys=True))
    output("anchor", anchor)
    output("tree", tree)
    output("functional", historical_sha)

def boundary_quiet(out, root, label, prior=None, initial=False):
    # Deliberately no retry or helper wait. These are three independent
    # consecutive quiet observations after the actual authorized start hook.
    for sample in range(3):
        check_cancel()
        info = capacities(out, root, initial=initial)
        before = process_table()
        a, ai = cpu_ticks()
        time.sleep(3)
        check_cancel()
        after = process_table()
        b, bi = cpu_ticks()
        busy = 1 - (bi - ai) / max(1, b-a)
        names = sorted({row["comm"] for table in (before, after) for row in table.values()
                        if row["pid"] != os.getpid() and row["state"] != "Z" and competing_process(row)})
        outstanding = []
        for old in prior or []:
            for table in (before, after):
                row = table.get(old["pid"])
                if row is not None and row["state"] != "Z" and row["start"] == old["start"]:
                    outstanding.append({"pid": row["pid"], "comm": row["comm"], "start": row["start"]})
        info.update(label=label, sample=sample, competing=names,
                    prior_job_still_live=outstanding, cpu_busy_fraction=busy, time_utc=time.time())
        with (out / "boundary-quiet.jsonl").open("a", encoding="utf-8") as f:
            f.write(json.dumps(info, sort_keys=True) + "\n")
        need(not names and not outstanding and 0 <= busy <= 0.05,
             f"strict inter-job quiet failed at {label}/{sample}: competing={names}, prior_live={outstanding}, CPU={busy:.3f}")

def cached_assemblies(probe):
    folder = probe / "Library/ScriptAssemblies"
    need(folder.is_dir() and folder.resolve() == folder, "compiled script assembly directory absent or noncanonical")
    paths = sorted(p for p in folder.glob("*.dll") if p.name.startswith(("Sv.", "Tl.")))
    need({PRODUCT_DLL, FIXTURE_DLL} <= {p.name for p in paths}, "expected compiled product/test DLL absent")
    need(all(p.is_file() and not p.is_symlink() for p in paths), "unexpected assembly path")
    return {p.name: sha(p) for p in paths}

def stats(values):
    ordered = sorted(values)
    need(len(values) > 0, "empty measured population")
    return {"n": len(values), "min": ordered[0], "median": statistics.median(values),
            "p90": ordered[math.ceil(len(values) * 0.9) - 1]}

class CrossJob:
    def __init__(self, phase):
        self.start_ns = time.monotonic_ns()
        self.ctrl, self.head, self.tree = controller()
        need(self.tree == os.environ.get("SV_COST_TREE"), "hosted controller tree mismatch")
        self.historical_functional_sha256 = os.environ.get("SV_COST_FUNCTIONAL", "")
        self.historical_functional = expected_historical_functional_proof()
        need(self.historical_functional_sha256 == raw_manifest_digest(self.historical_functional),
             "authenticated historical functional output absent or differs")
        self.historical_reference = {"scope":"historical archived functional proof authenticated by hosted guard, not current functional invocation",
                                     "historical_functional_sha256":self.historical_functional_sha256,
                                     "proof":self.historical_functional}
        self.historical_reference_sha256 = raw_manifest_digest(self.historical_reference)
        self.phase = phase
        phase_list = [x[0] for x in PHASES]
        need(phase in phase_list, "unrecognized validation phase")
        self.index = phase_list.index(phase)
        _, self.variant, self.kind = PHASES[self.index]
        need(os.environ.get("SV_COST_PHASE") == phase, "phase selection mismatch")
        self.anchor = int(os.environ["SV_COST_ANCHOR"])
        self.wall_deadline = self.anchor + RUN_WALL_SECONDS
        self.name = "sv223-cost-" + os.environ["GITHUB_RUN_ID"] + "-1"
        self.root = Path.home() / ".cache" / self.name
        self.scratch = self.root / "arms"
        self.out = Path(os.environ["RUNNER_TEMP"]) / (self.name + "-" + self.phase)
        self.arms = {x: self.scratch / x for x in ("stock", "snapshot", "direct")}
        self.sources = {x: arm / "sv" for x, arm in self.arms.items()}
        self.tls = {x: arm / "tl" for x, arm in self.arms.items()}
        self.probes = {x: arm / "probe" for x, arm in self.arms.items()}
        self.receipts = self.root / "receipts"
        self.local_baselines = self.root / "local-baselines"
        self.local_baseline_sha256 = {}
        self.local_counter = 0
        self.generated_current = {}
        self.latest_generated = {}
        self.unity = Path("/home/i/Unity/Hub/Editor/7000.0.0b2/Editor/Unity")
        self.unity_identity = None
        self.host = None
        self.history = []
        self.prior_sha = os.environ.get("SV_COST_PREV", "")
        self.active_before_ns = 0
        self.actual_before_ns = 0
        self.leftovers = []
        self.invocations = 0
        self.graph_counter = 0
        self.output_verified = False

    def state(self, status, **extra):
        need(self.output_verified, "unverified output directory")
        write_json(self.out / "status.json", {"phase": self.phase, "status": status,
                                            "scope": "licensed validation evidence only; no automatic merge",
                                            **extra})

    def preflight(self):
        need(os.environ.get("RUNNER_NAME") == "sv-unity-local-linux" and
             os.environ.get("RUNNER_OS") == "Linux" and os.environ.get("RUNNER_ARCH") == "X64",
             "not the verified runner route")
        need(os.environ.get("ACTIONS_RUNNER_HOOK_JOB_STARTED") == "/home/i/actions-runners/hooks/job-started.sh" and
             os.environ.get("ACTIONS_RUNNER_HOOK_JOB_COMPLETED") == "/home/i/actions-runners/hooks/job-completed.sh",
             "approved administrator hook route unavailable; do not read or invoke hooks")
        need(hasattr(os, "pidfd_open") and hasattr(signal, "pidfd_send_signal"), "Linux PIDFD API unavailable")
        fd = os.pidfd_open(os.getpid(), 0)
        try:
            signal.pidfd_send_signal(fd, 0, None, 0)
        finally:
            os.close(fd)
        need(len(os.sched_getaffinity(0)) == 32 and Path.home() == Path("/home/i"),
             "not verified host user/processor count")
        need(self.out.is_dir() and not self.out.is_symlink() and self.out.resolve() == self.out and
             self.out.stat().st_uid == os.geteuid(), "invalid owned output root")
        self.output_verified = True
        self.state("STARTED")
        need(self.unity.is_file() and os.access(self.unity, os.X_OK), "exact b2 executable unavailable")
        editor_sha = sha(self.unity)
        need(editor_sha == "ba421d3d57c0ab685058cada8675e8685f3a678f76e29df07f1fee0bd101b4d0",
             "actual previously verified b2 executable SHA changed")
        editor_st = self.unity.stat()
        self.unity_identity = (self.unity.resolve(), editor_st.st_dev, editor_st.st_ino)
        home_cache = self.root.parent
        need(home_cache.is_dir() and home_cache.resolve() == home_cache and
             home_cache.stat().st_uid == os.geteuid(), "unverified owned cache parent")
        if self.index == 0:
            need(self.prior_sha == "GENESIS", "incorrect initial chain")
            capacities(self.out, home_cache, initial=True)
            require_new(self.root)
            self.root.mkdir(mode=0o700)
            self.receipts.mkdir()
            self.scratch.mkdir()
            self.local_baselines.mkdir(mode=0o700)
        need(self.root.is_dir() and not self.root.is_symlink() and self.root.resolve() == self.root and
             self.root.stat().st_uid == os.geteuid() and self.receipts.is_dir() and
             self.receipts.resolve() == self.receipts and self.receipts.stat().st_uid == os.geteuid() and
             self.scratch.is_dir() and self.scratch.resolve() == self.scratch and
             self.scratch.stat().st_uid == os.geteuid() and self.local_baselines.is_dir() and
             self.local_baselines.resolve() == self.local_baselines and
             self.local_baselines.stat().st_uid == os.geteuid(), "persistent owned root missing/changed")
        root_stat = self.root.stat()
        cpu_models = sorted({x.split(":", 1)[1].strip() for x in Path("/proc/cpuinfo").read_text().splitlines()
                             if x.startswith("model name")})
        need(cpu_models == ["Intel(R) Core(TM) i9-14900K"], "not verified CPU")
        libc = os.confstr("CS_GNU_LIBC_VERSION")
        need(libc and re.fullmatch(r"glibc \d+\.\d+(?:\.\d+)?", libc), "unverified Linux glibc ABI")
        glibc_major_minor = tuple(map(int, libc.split()[1].split(".")[:2]))
        need(glibc_major_minor >= (2, 17), "unsupported glibc clock API")
        self.host = {
            "runner": os.environ["RUNNER_NAME"], "os": os.environ["RUNNER_OS"], "arch": os.environ["RUNNER_ARCH"],
            "hook_route": "matches prior administrator hooks; invocation verified from actual job logs",
            "uid": os.geteuid(), "root": str(self.root), "root_dev": root_stat.st_dev, "root_inode": root_stat.st_ino,
            "boot_sha256": sha(Path("/proc/sys/kernel/random/boot_id")),
            "kernel": os.uname().release, "glibc": libc, "processor_count": len(os.sched_getaffinity(0)), "cpu": cpu_models[0],
            "unity_binary_sha256": editor_sha, "unity_real_path": str(self.unity_identity[0]),
            "unity_executable_dev": editor_st.st_dev, "unity_executable_inode": editor_st.st_ino,
            "controller": self.head, "controller_tree": self.tree, "wall_anchor": self.anchor,
            "historical_functional_sha256":self.historical_functional_sha256,
        }
        write_json(self.out / "preflight.json", {**self.host, "resources": capacities(self.out, self.root)})
        reference = self.out / "historical-functional-reference.json"
        require_new(reference)
        write_json(reference,self.historical_reference)
        need(sha(reference)==self.historical_reference_sha256,"historical functional reference bytes differ")
        if self.index == 0:
            need(not list(self.local_baselines.iterdir()), "unexpected initial local source baselines")
        else:
            need(sorted(p.name for p in self.local_baselines.iterdir()) == sorted(x + ".json" for x in self.sources),
                 "missing/extra local source baselines")
            for variant in self.sources:
                path = self.local_baselines / (variant + ".json")
                _, digest = read_owned_regular(path, LOCAL_MAX_FILE)
                self.local_baseline_sha256[variant] = digest
        prior = "GENESIS"
        expected_files = [f"{n[0]}.json" for n in PHASES[:self.index]]
        need(sorted(p.name for p in self.receipts.iterdir()) == expected_files,
             "missing, duplicate, or unexpected persistent receipt")
        for i, item in enumerate(PHASES[:self.index]):
            path = self.receipts / (item[0] + ".json")
            need(path.is_file() and path.resolve() == path, "invalid chain receipt path")
            receipt_sha = sha(path)
            rec = read_json(path)
            need(sha(path) == receipt_sha, "chain receipt changed during inspection")
            need(rec["phase"] == item[0] and rec["index"] == i and rec["previous"] == prior and
                 rec["host"] == self.host and rec["status"] == "PHASE_VERIFIED_PENDING_NEXT_HOOK" and
                 rec["local_baseline_sha256"] == self.local_baseline_sha256 and
                 rec["raw_file_sha256"].get("historical-functional-reference.json")==self.historical_reference_sha256 and
                 rec["invocations"] == 1 and rec["start_ns"] <= rec["end_ns"] and
                 rec["active_ns"] == rec["end_ns"] - rec["start_ns"] and rec["active_ns"] > 0 and
                 rec["active_total_ns"] == self.actual_before_ns + rec["active_ns"] and
                 rec["active_charge_ns"] == rec["active_ns"] + FINALIZE_RESERVE_NS and
                 rec["active_charged_total_ns"] == self.active_before_ns + rec["active_charge_ns"] and
                 (not self.history or rec["start_ns"] >= self.history[-1]["end_ns"]),
                 "persistent receipt identity or elapsed accounting mismatch")
            prior = receipt_sha
            self.actual_before_ns += rec["active_ns"]
            self.active_before_ns += rec["active_charge_ns"]
            self.history.append(rec)
        need(prior == self.prior_sha, "previous job output hash does not bind persistent receipt")
        need(0 <= time.time() - self.anchor < RUN_WALL_SECONDS, "wall budget exceeded")
        self.budget(45 if self.kind == "timing" else 15)
        boundary_quiet(self.out, self.root, "job-start",
                       self.history[-1]["post_leftovers"] if self.history else [], initial=self.index == 0)
        if self.index == 0:
            self.install()

    def budget(self, max_minutes):
        check_cancel()
        active_remaining = (ACTIVE_NS - self.active_before_ns - (time.monotonic_ns() - self.start_ns)) / 10**9
        wall_remaining = self.wall_deadline - time.time()
        available = min(active_remaining, wall_remaining)
        need(available > 60, "bounded active or wall time exhausted")
        return min(max_minutes * 60, available - 30)

    def clean_env(self, **values):
        env = {k: v for k, v in os.environ.items() if not k.startswith(("SV_", "TL_ROOT", "TL_UNITY_ROOT"))}
        env.update(values)
        return env

    def install(self):
        stage = self.ctrl.parent / "inputs"
        inputs = {x: stage / x for x in self.sources}
        info = {
            "stock_tree": require_checkout(inputs["stock"], BASE, BASE_TREE),
            "snapshot_tree": require_checkout(inputs["snapshot"], BASE, BASE_TREE),
            "direct_tree": require_checkout(inputs["direct"], DIRECT, DIRECT_TREE),
            "history_tree": require_checkout(stage / "history", HISTORY),
            "tl_tree": require_checkout(stage / "tl", TL, "4f51581e40a2e1433ed3ad2a577550fa7d6207b9"),
        }
        old, new = entries(inputs["stock"]), entries(inputs["direct"])
        need({p for p in old.keys() | new.keys() if old.get(p) != new.get(p)} == {PRODUCT, FIXTURE} and
             entries(inputs["snapshot"]) == old, "input trees differ beyond reviewed two paths")
        overlay = self.ctrl / OVERLAY_PATH
        historical = stage / "history" / PRODUCT
        need(blob(stage / "history", historical) == BLOBS["snapshot"], "wrong historical source blob")
        for variant, src in inputs.items():
            need(blob(src, src / PRODUCT) == (BLOBS["direct"] if variant == "direct" else BLOBS["stock"]),
                 "wrong original product")
            if variant == "direct":
                need(blob(src, src / FIXTURE) == "7d9e3e4403f4e26dd6b33637bd6a406c6b7e6a6c",
                     "wrong original permanent native fixture")
            arm = self.arms[variant]
            require_new(arm)
            arm.mkdir(mode=0o700)
            require_new(self.sources[variant])
            require_new(self.tls[variant])
            capacities(self.out,self.root)
            shutil.copytree(src, self.sources[variant], symlinks=True)
            capacities(self.out,self.root)
            shutil.copytree(stage / "tl", self.tls[variant], symlinks=True)
            require_checkout(self.tls[variant], TL, info["tl_tree"])
            capacities(self.out,self.root)
            info[variant + "_tl_tree"] = info["tl_tree"]
        info["identical_relative_arm_layout"] = ["sv","tl","probe"]
        need(len({str(p) for p in self.tls.values()}) == 3, "TL sources must be isolated per arm")
        for variant, sv in self.sources.items():
            require_checkout(sv, DIRECT if variant == "direct" else BASE,
                             DIRECT_TREE if variant == "direct" else BASE_TREE)
            if variant == "snapshot":
                shutil.copyfile(historical, sv / PRODUCT)
            shutil.copyfile(overlay, sv / FIXTURE)
            self.source_check(variant, initialize_local=True)
            info[variant + "_product"] = blob(sv, sv / PRODUCT)
            info[variant + "_fixture"] = blob(sv, sv / FIXTURE)
        self.check_local_baseline_alignment()
        info["local_baseline_sha256"] = dict(self.local_baseline_sha256)
        capacities(self.out, self.root)
        write_json(self.out / "source-identities.json", info)

    def read_local_baseline(self, variant):
        path = self.local_baselines / (variant + ".json")
        need(variant in self.local_baseline_sha256, "local source baseline receipt missing")
        data, digest = read_owned_regular(path, LOCAL_MAX_FILE, self.local_baseline_sha256[variant])
        result = json.loads(data.decode("utf-8"))
        need(raw_manifest_digest(result) == digest and set(result) == set(LOCAL_PACKAGES),
             "local source baseline manifest identity differs")
        return result

    def generated_prior(self, variant):
        if variant in self.generated_current:
            return self.generated_current[variant]
        rows = [r for r in self.history if r["variant"] == variant and r["kind"] == "compile"]
        need(len(rows) <= 1, "duplicate compile generated baseline")
        if not rows:
            return None
        rec = rows[0]
        state = rec["result"]["local_generated"]
        digest = rec["result"]["local_generated_sha256"]
        need(state["variant"] == variant and state["tracked_baseline_sha256"] == self.local_baseline_sha256[variant] and
             raw_manifest_digest(state) == digest == rec["raw_file_sha256"].get("local-generated-sealed.json") and
             any(re.fullmatch(r"local-inventory-\d+-"+variant+r"\.json", path) and
                 value == state["raw_inventory_sha256"] for path,value in rec["raw_file_sha256"].items()),
             "prior exact generated source baseline not bound to compile receipt")
        return state

    def check_local_sources(self, variant, initialize=False, generated_transition=False):
        self.local_counter += 1
        repos = {"sv": self.sources[variant], "tl": self.tls[variant]}
        reports = {name: local_inventory(repos[which], relative, count)
                   for name, (which, relative, count) in LOCAL_PACKAGES.items()}
        stem = self.out / f"local-inventory-{self.local_counter:03d}-{variant}"
        manifest_path = stem.with_suffix(".json")
        diff_path = stem.with_name(stem.name + "-diff.json")
        require_new(manifest_path)
        require_new(diff_path)
        write_json(manifest_path, reports)
        before = reports if initialize else self.read_local_baseline(variant)
        expected = None if initialize else self.generated_prior(variant)
        need(not generated_transition or (not initialize and expected is None and
             self.kind == "compile" and self.variant == variant and self.invocations == 1),
             "unexpected sidecar baseline transition")
        generated = generated_transition or expected is not None
        raw_good, _ = local_inventory_diff(before, reports)
        good, differences = local_tracked_projection(before, reports, generated)
        inventory_sha = sha(manifest_path)
        write_json(diff_path, {"comparison": "initial-tracked-only" if initialize else (
                                   "exact-tracked-plus-observed-sidecars" if generated else "exact-initial-local-source"),
                               "raw_inventory_sha256": inventory_sha, "raw_unchanged": raw_good,
                               "tracked_and_exact_sidecars_valid": good,
                               "packages": differences})
        need(good, "local tracked source, exact sidecar set, index, mode, directory or sensitive/unsupported inventory differs")
        if initialize:
            need(self.index == 0 and variant not in self.local_baseline_sha256, "duplicate local source initialization")
            dest = self.local_baselines / (variant + ".json")
            require_new(dest)
            shutil.copyfile(manifest_path, dest)
            digest = sha(dest)
            need(digest == inventory_sha == raw_manifest_digest(reports), "copied local source baseline differs")
            self.local_baseline_sha256[variant] = digest
        if generated:
            state, normalized_bytes = capture_local_generated(reports, self.sources[variant],self.tls[variant],self.root)
            state.update(variant=variant,tracked_baseline_sha256=self.local_baseline_sha256[variant],
                         raw_inventory_sha256=inventory_sha)
            proof_path = self.out / f"local-generated-current-{self.local_counter:03d}-{variant}.json"
            require_new(proof_path)
            write_json(proof_path,state)
            digest = sha(proof_path)
            need(digest == raw_manifest_digest(state) and sha(manifest_path) == inventory_sha,
                 "generated manifest or raw inventory drift before receipt")
            if generated_transition:
                sealed = self.out / "local-generated-sealed.json"
                require_new(sealed)
                write_json(sealed,state)
                need(sha(sealed) == digest, "generated compile baseline copy differs")
                self.generated_current[variant] = state
            else:
                need(state == expected, "same-arm raw generated bytes, mode, context or source drift after compile")
            self.latest_generated[variant] = (state,normalized_bytes,proof_path,manifest_path)

    def check_local_baseline_alignment(self):
        need(set(self.local_baseline_sha256) == set(self.sources), "incomplete initial local source manifests")
        stock = self.read_local_baseline("stock")
        prefix = "packages/com.sv.columns.entities/"
        relative_product = PRODUCT.removeprefix(prefix)
        relative_fixture = FIXTURE.removeprefix(prefix)
        for variant in ("snapshot", "direct"):
            other = self.read_local_baseline(variant)
            for name in ("com.sv.columns", "com.tl.unity"):
                need(stock[name] == other[name], "initial unchanged local package bytes/index/modes differ across arms")
            a, b = stock["com.sv.columns.entities"], other["com.sv.columns.entities"]
            need({k: v for k, v in a.items() if k not in ("files", "bytes_hashed","tracked_index")} ==
                 {k: v for k, v in b.items() if k not in ("files", "bytes_hashed","tracked_index")} and
                 set(a["files"]) == set(b["files"]) and relative_product in a["files"],
                 "initial local Columns.Entities inventory differs across arms")
            need({p: row for p, row in a["files"].items() if p != relative_product} ==
                 {p: row for p, row in b["files"].items() if p != relative_product},
                 "initial local package bytes or modes differ beyond exact reviewed request source")
            need(a["files"][relative_product]["sha256"] != b["files"][relative_product]["sha256"] and
                 a["files"][relative_product]["mode"] == b["files"][relative_product]["mode"],
                 "initial local request product did not differ as reviewed or changed mode")
            ia, ib = a["tracked_index"], b["tracked_index"]
            permitted = {relative_product,relative_fixture} if variant == "direct" else set()
            need(set(ia) == set(ib) and {p for p in ia if ia[p] != ib[p]} == permitted and
                 all(ia[p]["mode"] == ib[p]["mode"] for p in ia) and
                 ia[relative_product]["blob"] == BLOBS["stock"] and
                 ib[relative_product]["blob"] == BLOBS["direct" if variant == "direct" else "stock"] and
                 ia[relative_fixture]["blob"] == "b1cf93774153c5a5e3c68291117e1b96f74f47b8" and
                 ib[relative_fixture]["blob"] == ("7d9e3e4403f4e26dd6b33637bd6a406c6b7e6a6c" if variant == "direct" else
                                                  "b1cf93774153c5a5e3c68291117e1b96f74f47b8"),
                 "initial local tracked index identity differs beyond exact product and fixture")

    def source_check(self, variant, initialize_local=False, generated_transition=False):
        sv, tl = self.sources[variant], self.tls[variant]
        arm = self.arms[variant]
        need(arm.is_dir() and arm.resolve() == arm and arm.stat().st_uid == os.geteuid() and
             sv.parent == tl.parent == self.probes[variant].parent == arm and
             sv.is_dir() and sv.resolve() == sv and sv.stat().st_uid == os.geteuid() and
             tl.is_dir() and tl.resolve() == tl and tl.stat().st_uid == os.geteuid(),
             "source/TL checkout escaped exact isolated persistent arm")
        head, tree = (DIRECT, DIRECT_TREE) if variant == "direct" else (BASE, BASE_TREE)
        need(git(sv, "rev-parse", "HEAD").strip() == head and
             git(sv, "rev-parse", "HEAD^{tree}").strip() == tree and
             git(tl, "rev-parse", "HEAD").strip() == TL and
             git(tl, "rev-parse", "HEAD^{tree}").strip() == "4f51581e40a2e1433ed3ad2a577550fa7d6207b9",
             "source/TL head/tree drift")
        self.check_local_sources(variant,initialize=initialize_local,generated_transition=generated_transition)
        generated = self.generated_prior(variant) is not None
        visible = {"sv":set(),"tl":set()}
        if generated:
            for package, paths in LOCAL_GENERATED_RULES.items():
                which, relative, _ = LOCAL_PACKAGES[package]
                visible[which].update("?? "+relative+"/"+p for p in paths)
        expected = [" M " + FIXTURE] + ([" M " + PRODUCT] if variant == "snapshot" else [])
        need(local_source_status(git(sv,"status","--porcelain=v1","--untracked-files=all"),expected,visible["sv"]),
             f"unexpected source changes: {variant}")
        need(blob(sv, sv / PRODUCT) == BLOBS[variant] and blob(sv, sv / FIXTURE) == OVERLAY and
             sha(sv / FIXTURE) == OVERLAY_SHA, f"source bytes drift: {variant}")
        need(blob(sv, sv / "eng/unity-columns-ci.sh") == "13f83a339588b277277cbee457068f63ae9852aa" and
             blob(sv, sv / "eng/tl-package.sh") == "c2387074ea38d862a42e156d45faed868c07716a" and
             blob(sv, sv / "eng/tl-plain.stamp") == "2eecfea2fe5e2fcc79a08f6abdbcdcfba65ffed7" and
             blob(sv, sv / "eng/unity-columns/SvColumnsMenuProbe.cs") == "b367aa4ae5089cb2c429121f6e40a27bff9f7397",
             "harness/menu/TL stamp drift")
        need(local_source_status(git(tl,"status","--porcelain=v1","--untracked-files=all"),[],visible["tl"]) and
             git(tl, "rev-parse", "HEAD").strip() == TL, "TL source drift")

    def compare_local_generated(self, variant):
        need(variant in ("snapshot","direct"), "invalid local generated cross-arm comparison")
        self.source_check("stock")
        self.source_check(variant)
        a, na, pa, ia = self.latest_generated["stock"]
        b, nb, pb, ib = self.latest_generated[variant]
        need(a["asmdefs"] == b["asmdefs"] and set(na) == set(nb) == set(a["files"]) == set(b["files"]) and len(na)==118,
             "cross-arm actual asmdef or generated file identity differs")
        rows = {}
        for key in sorted(na):
            check_cancel()
            x,y = a["files"][key],b["files"][key]
            need(x["mode"] == y["mode"] and x["contexts"] == y["contexts"] and
                 na[key] == nb[key] and x["normalized_sha256"] == y["normalized_sha256"],
                 "full remaining local generated bytes or exact mode/context differ between arms")
            rows[key] = {"stock_raw_sha256":x["sha256"],"stock_raw_bytes":x["bytes"],
                         "current_raw_sha256":y["sha256"],"current_raw_bytes":y["bytes"],
                         "normalized_sha256":x["normalized_sha256"],"normalized_bytes":len(na[key]),
                         "mode":x["mode"],"contexts":x["contexts"]}
        for which, previous, previous_bytes, proof_path, inventory_path in (
            ("stock",a,na,pa,ia),(variant,b,nb,pb,ib)):
            inventory_data,_ = read_owned_regular(inventory_path,LOCAL_MAX_FILE,previous["raw_inventory_sha256"])
            reports = json.loads(inventory_data.decode("utf-8"))
            final, final_bytes = capture_local_generated(reports,self.sources[which],self.tls[which],self.root)
            final.update(variant=which,tracked_baseline_sha256=self.local_baseline_sha256[which],
                         raw_inventory_sha256=previous["raw_inventory_sha256"])
            need(final == previous and final_bytes == previous_bytes and
                 sha(proof_path) == raw_manifest_digest(previous) and sha(inventory_path)==previous["raw_inventory_sha256"],
                 "current raw generated source or inventory changed during paired comparison")
        proof = {"status":"FULL_REMAINING_BYTES_EQUAL","current_variant":variant,"files":rows,
                 "stock_actual_generated_manifest_sha256":raw_manifest_digest(a),
                 "current_actual_generated_manifest_sha256":raw_manifest_digest(b),
                 "stock_raw_inventory_sha256":a["raw_inventory_sha256"],
                 "current_raw_inventory_sha256":b["raw_inventory_sha256"],
                 "prior_actual_structural_sha256":LOCAL_GENERATED_STRUCTURAL_SHA256,
                 "prior_actual_archive_sha256":LOCAL_GENERATED_ARCHIVE_SHA256}
        path = self.out / ("local-generated-pair-"+variant+".json")
        require_new(path)
        write_json(path,proof)
        return sha(path)

    def command(self, args, log, env=None, cwd=None):
        need(self.invocations == 0, "more than one Editor/harness invocation in a phase")
        self.invocations += 1
        require_new(log)
        boundary_quiet(self.out, self.root, "immediate-pre-editor")
        timeout = self.budget(45 if self.kind == "timing" else 15)
        with log.open("wb") as f:
            proc = subprocess.Popen([str(x) for x in args], cwd=cwd, env=env,
                                    stdout=f, stderr=subprocess.STDOUT, start_new_session=True)
            session = OwnSession(proc, args[0], self.unity, self.unity_identity, self.root, self.scratch,
                                 self.out / "process-ownership.jsonl", self.phase)
            limit = time.monotonic() + timeout
            next_monitor = time.monotonic()
            try:
                try:
                    while True:
                        check_cancel()
                        code = proc.poll()
                        if code is not None:
                            break
                        remaining = limit - time.monotonic()
                        if remaining <= 0 or time.time() >= self.wall_deadline:
                            raise RuntimeError("bounded own phase timeout")
                        if time.monotonic() >= next_monitor:
                            session.external_quiet(self.out, self.root, periodic=True)
                            next_monitor = time.monotonic() + 10
                        else:
                            _, issues, _ = session.scan()
                            need(not issues, "; ".join(issues))
                        try:
                            code = proc.wait(timeout=min(0.05 if self.kind in ("create", "compile", "generate", "ready") else 1, remaining))
                            break
                        except subprocess.TimeoutExpired:
                            pass
                    check_cancel()
                except BaseException:
                    # The previously reviewed PIDFD-only abort policy is unchanged.
                    session.cleanup(abort=True, grace=3 if CANCEL_SIGNAL is not None else 30)
                    raise
                # Actual Editor/harness returned: no in-job waiting or helper
                # signals. Capture verified leftovers for the NEXT authorized
                # job-boundary preflight; never treat them as benign/clean here.
                log.with_suffix(log.suffix + ".exit").write_text(str(code) + "\n")
                session.frozen_membership = True
                own, issues, table = session.scan()
                need(not issues, "; ".join(issues))
                need(session.root_identity is not None and
                     len(session.sessions) == (2 if str(args[0]) == "bash" else 1),
                     "single Editor invocation not verified")
                session.external_quiet(self.out, self.root, periodic=True, snapshot=(own, issues, table))
                for pid, row in own.items():
                    if row["state"] == "Z":
                        self.leftovers.append(row)
                        continue
                    fd = None
                    try:
                        if pid == row["sid"] and pid in session.session_fds:
                            ident = session.recorded_root_now(row)
                        else:
                            fd, ident = session.open_verified(row)
                        exe = Path(ident["exe"]).resolve()
                        sdk = self.unity.parent / "Data/DotNetSdk/dotnet"
                        known_observed = (session.helper(ident) or
                            (exe == sdk.resolve() and comm_is(ident["comm"], "dotnet")) or
                            (exe.name == "UnityPackageManager" and path_in(exe, self.unity.parent) and
                             ident["comm"] == "MainThread"))
                        need(known_observed and not session.exact_editor(ident),
                             "active Editor/testhost or unknown survivor; HOLD, no signal")
                        self.leftovers.append(ident)
                    except ProcessLookupError:
                        session.record("departed-before-boundary-receipt", row)
                    finally:
                        if fd is not None:
                            os.close(fd)
                session.record("pending-authorized-job-end-cleanup", {"leftovers": self.leftovers,
                               "policy": "no validator signal or wait; next job must prove actual strict quiet"})
                write_json(self.out / "post-boundary.json", {"leftovers": self.leftovers,
                           "status": "not clean until next actual boundary preflight"})
                check_cancel()
            finally:
                session.close()
        return code

    def identity_graph(self, variant):
        self.source_check(variant)
        sv, tl, probe = self.sources[variant], self.tls[variant], self.probes[variant]
        state = probe / "sv-ci.state"
        library = probe / "Library"
        need(probe.is_dir() and probe.resolve() == probe and probe.stat().st_uid == os.geteuid() and
             state.is_file() and state.resolve() == state and library.is_dir() and library.resolve() == library,
             "prepared official probe path drift")
        need(state.read_text().strip() == TL + " done", "prepared official probe state drift")
        packages = probe / "Packages"
        need(packages.is_dir() and packages.resolve() == packages, "noncanonical Packages directory")
        manifest, lock = [packages / x for x in ("manifest.json", "packages-lock.json")]
        self.graph_counter += 1
        graph_dir = self.out / f"graph-{self.graph_counter:02d}-{variant}"
        require_new(graph_dir)
        graph_dir.mkdir()
        originals = (manifest, lock)
        copies = tuple(graph_dir / p.name for p in originals)
        need(all(p.is_file() and p.resolve() == p for p in originals), "raw manifest/lock missing or noncanonical")
        before = tuple(sha(p) for p in originals)
        for source, captured in zip(originals, copies):
            shutil.copyfile(source, captured)
        captured_hashes = tuple(sha(p) for p in copies)
        need(captured_hashes == before, "manifest/lock changed during raw capture")
        records = [normalized(read_json(p), sv, tl) for p in copies]
        validate_locked_graph(*records)
        installed = package_fingerprints(probe)
        installed_file = graph_dir / "installed-files.json"
        write_json(installed_file, installed)
        installed_sha = sha(installed_file)
        need(installed_sha == raw_manifest_digest(installed), "raw installed-file manifest serialization mismatch")
        graph = {"manifest_lock": records, "installed": installed}
        need(tuple(sha(p) for p in originals) == captured_hashes == tuple(sha(p) for p in copies),
             "manifest/lock changed between raw capture, parse and receipt")
        need(sha(installed_file) == installed_sha, "raw installed-file manifest changed before receipt")
        receipt = {"graph": graph, "raw_manifest": captured_hashes[0], "raw_lock": captured_hashes[1],
                   "installed_manifest_sha256": installed_sha}
        write_json(graph_dir / "graph.json", receipt)
        return receipt

    def compare_stock_graph(self, variant, receipt):
        need(variant in ("snapshot", "direct"), "invalid cross-arm graph comparison")
        stock_rows = [r for r in self.history if r["variant"] == "stock" and r["kind"] == "ready"]
        need(len(stock_rows) == 1, "missing unique raw stock-ready graph receipt")
        stock_record = stock_rows[0]
        old = stock_record["result"]["graph_receipt"]
        a, b = old["graph"], receipt["graph"]
        need(a["manifest_lock"] == b["manifest_lock"],
             "resolved package lock or normalized manifest differs between arms")
        stock_sha = old["installed_manifest_sha256"]
        current_sha = receipt["installed_manifest_sha256"]
        need(stock_sha == raw_manifest_digest(a["installed"]) and current_sha == raw_manifest_digest(b["installed"]),
             "embedded installed-file manifest bytes differ from raw hash")
        stock_files = stock_record["raw_file_sha256"]
        need(any(re.fullmatch(r"graph-\d+-stock/installed-files\.json", path) and value == stock_sha
                 for path, value in stock_files.items()), "stock-ready receipt lacks bound raw installed-file manifest")
        current_path = self.out / f"graph-{self.graph_counter:02d}-{variant}" / "installed-files.json"
        need(current_path.is_file() and current_path.resolve() == current_path and sha(current_path) == current_sha,
             "current raw installed-file manifest absent or changed")
        # Read actual mismatched files only; raw-identical package bytes require no normalization.
        if a["installed"] == b["installed"]:
            proof = {"status": "RAW_IDENTICAL", "actual_comment_rows": [],
                     "actual_raw_equal_files": sum(row["files"] for row in a["installed"].values()),
                     "actual_raw_bytes_reread": 0, "previously_proven_SV_intersection_count": 64,
                     "prior_actual_TL_proof_sha256": COMMENT_PROOF_SHA256}
        else:
            proof = comment_pair_proof(a["installed"], b["installed"], self.probes["stock"], self.probes[variant])
            need(proof["actual_comment_rows"], "installed graph differs without any proved file difference")
        need(sha(current_path) == current_sha, "current raw manifest changed during paired proof")
        proof.update(stock_ready_raw_manifest_sha256=stock_sha, current_raw_manifest_sha256=current_sha,
                     current_variant=variant, exact_normalized_package_graph=True)
        name = self.out / "package-comparison.json"
        require_new(name)
        write_json(name, proof)
        return sha(name)


    def record_for(self, variant, kind):
        items = [r for r in self.history if r["variant"] == variant and r["kind"] == kind]
        need(len(items) == 1, f"missing unique {variant}/{kind} receipt")
        return items[0]["result"]

    def check_ready(self, variant, allow_stock_updated=True):
        expected = self.record_for(variant, "ready")
        graph = self.identity_graph(variant)
        need(graph == expected["graph_receipt"], "prepared raw/normalized graph or package bytes drift")
        probe = self.probes[variant]
        menu = probe / "Assets/SvColumnsMenuProbe/Editor/SvColumnsMenuProbe.cs"
        need(menu.is_file() and menu.resolve() == menu and sha(menu) == expected["menu_sha"], "menu helper drift")
        assemblies = cached_assemblies(probe)
        if allow_stock_updated and variant == "stock" and any(r["kind"] == "red-controls" for r in self.history):
            # Red/control execution itself must preserve the same compiled bytes.
            need(self.record_for("stock", "red-controls")["assemblies"] == expected["assemblies"],
                 "stock functional phase changed assembled input")
        need(assemblies == expected["assemblies"], "prepared script assemblies drift")
        return assemblies

    def editor(self, args, log, **env):
        return self.command([self.unity, "-batchmode", "-nographics", *args, "-logFile", log],
                            self.out / "cli.log", env=self.clean_env(**env))

    def run_phase(self):
        if self.kind == "seal":
            return self.seal()
        variant = self.variant
        sv, tl, probe = self.sources[variant], self.tls[variant], self.probes[variant]
        self.source_check(variant)
        if self.kind == "create":
            require_new(probe)
            log = self.out / "create.log"
            code = self.editor(["-quit", "-createProject", probe], log)
            self.source_check(variant)
            no_diagnostics(log)
            need(code == 0 and probe.is_dir() and probe.resolve() == probe and
                 re.search(r"(?m)^m_EditorVersion: 7000\.0\.0b2\s*$",
                           (probe / "ProjectSettings/ProjectVersion.txt").read_text()),
                 "actual fresh project creation mismatch")
            return {"project_version_sha": sha(probe / "ProjectSettings/ProjectVersion.txt")}
        version = probe / "ProjectSettings/ProjectVersion.txt"
        need(version.is_file() and version.resolve() == version and
             sha(version) == self.record_for(variant, "create")["project_version_sha"],
             "prepared project/version changed")
        if self.kind == "compile":
            env = self.clean_env(TL_UNITY_ROOT=str(tl), UNITY=str(self.unity), SV_WITH_TL="1",
                                 SV_COLUMNS_PROBE=str(probe), SV_UNITY_OUT=str(self.out / "prepare"),
                                 SV_UNITY_STEPS="compile")
            code = self.command(["bash", "eng/unity-columns-ci.sh"], self.out / "setup.log", env=env, cwd=sv)
            self.source_check(variant, generated_transition=True)
            need(code == 0 and "compile exit=0 errorCS=0 warningCS=0 errorBC=0" in
                 (self.out / "setup.log").read_text() and not (self.out / "prepare/create.log").exists(),
                 "official single Editor compile failed or attempted extra project create")
            no_diagnostics(self.out / "prepare/compile.log")
            graph = self.identity_graph(variant)
            registration = validate_registration(self.out / "prepare/compile.log", probe, sv, tl)
            write_json(self.out / "observed-UPM-registration.json", registration)
            generated = self.generated_current[variant]
            local_pair = self.compare_local_generated(variant) if variant != "stock" else None
            return {"graph_receipt": graph, "assemblies": cached_assemblies(probe), "registration_count": len(registration),
                    "local_generated": generated, "local_generated_sha256": raw_manifest_digest(generated),
                    "cross_arm_local_generated_sha256": local_pair}
        if self.kind in ("generate", "ready"):
            need(self.identity_graph(variant) == self.record_for(variant, "compile")["graph_receipt"],
                 "graph drift after compile")
            menu_dir = probe / "Assets/SvColumnsMenuProbe"
            target = menu_dir / "Editor/SvColumnsMenuProbe.cs"
            desired = sv / "eng/unity-columns/SvColumnsMenuProbe.cs"
            if self.kind == "generate":
                require_new(menu_dir)
                target.parent.mkdir(parents=True)
                shutil.copyfile(desired, target)
            need(target.is_file() and target.resolve() == target and sha(target) == sha(desired), "menu helper drift")
            status, method = ("generated", "Generate") if self.kind == "generate" else ("ready", "RequireReady")
            log = self.out / ("menu-" + status + ".log")
            code = self.editor(["-quit", "-projectPath", probe, "-executeMethod", "SvColumnsMenuProbe." + method], log)
            self.source_check(variant)
            no_diagnostics(log)
            need(code == 0 and re.search(r"SV-MENU-PROBE " + status + r" count=2\b", log.read_text()),
                 "actual native menu prepare/ready failed")
            graph = self.identity_graph(variant)
            need(graph == self.record_for(variant, "compile")["graph_receipt"], "menu phase changed graph")
            paired = self.compare_stock_graph(variant, graph) if variant != "stock" else None
            local_pair = self.compare_local_generated(variant) if variant != "stock" else None
            return {"graph_receipt": graph, "menu_sha": sha(target), "assemblies": cached_assemblies(probe),
                    "cross_arm_package_proof_sha256": paired, "cross_arm_local_generated_sha256": local_pair}
        assemblies = self.check_ready(variant)
        log, xml = self.out / "editor.log", self.out / "results.xml"
        need(self.kind == "timing", "unknown native operation")
        selector = ".*PrivateMatchedRequestCost$"
        env = {"SV_REQUEST_COST_VARIANT": variant, "SV_REQUEST_COST_CASE": "representative",
               "SV_REQUEST_COST_MODE": "timing"}
        code = self.editor(["-projectPath", probe, "-runTests", "-testPlatform", "EditMode",
                            "-testFilter", selector, "-testResults", xml], log, **env)
        no_diagnostics(log)
        need(self.check_ready(variant) == assemblies, "test process changed exact script assemblies")
        need("[ScriptCompilation] Requested script compilation because:" not in log.read_text(errors="replace"),
             "timed phase requested new script compilation")
        result = parse_cost_batch(xml, variant, code, assemblies)
        return {"assemblies": assemblies, "actual": result}

    def seal(self):
        need(len(self.history) == 18 and self.invocations == 0,
             "incomplete or duplicate native phase schedule")
        for variant in self.sources:
            self.check_ready(variant)
        for variant in ("snapshot", "direct"):
            for kind in ("generate", "ready"):
                rows = [r for r in self.history if r["variant"] == variant and r["kind"] == kind]
                need(len(rows) == 1 and rows[0]["result"]["cross_arm_package_proof_sha256"] ==
                     rows[0]["raw_file_sha256"].get("package-comparison.json"),
                     "missing bound current cross-arm package proof")
        for variant in ("snapshot", "direct"):
            for kind in ("compile", "generate", "ready"):
                rows = [r for r in self.history if r["variant"] == variant and r["kind"] == kind]
                need(len(rows) == 1 and rows[0]["result"]["cross_arm_local_generated_sha256"] ==
                     rows[0]["raw_file_sha256"].get("local-generated-pair-"+variant+".json"),
                     "missing bound paired local generated proof")
            self.compare_local_generated(variant)
        timings = [r for r in self.history if r["kind"] == "timing"]
        need([r["variant"] for r in timings] == ["stock", "snapshot", "direct", "direct", "snapshot", "stock"],
             "paired session order mismatch")
        need(self.historical_functional_sha256 == raw_manifest_digest(expected_historical_functional_proof()),
             "exact authenticated historical functional witness not bound to measured run")
        fixed_host = None
        occupancy = {}
        phase_sessions = 0
        for r in timings:
            cases = r["result"]["actual"]
            need(tuple(cases.keys()) == tuple(sorted(CASES[:4] if r["variant"] == "stock" else CASES)),
                 "wrong persistent case set")
            for case, rec in cases.items():
                setup = rec["setup"]
                stable = {k: setup[k] for k in ("descriptorSize", "entitySize", "heldSize", "slotSize",
                            "frequency", "jobWorkers", "processors", "unity", "runtime", "cpu", "tl",
                            "threadResolutionNs", "processResolutionNs")}
                if fixed_host is None:
                    fixed_host = stable
                need(stable == fixed_host, "actual cost host/CPU clock/runtime/sizeof changed")
                occ = (setup["chunks"], setup["occupancy"])
                if case not in occupancy:
                    occupancy[case] = occ
                need(occ == occupancy[case], "physical occupancy differs across arms")
                phase_sessions += len(rec["measured"])
        need(phase_sessions == 156, "wrong actual per-phase matched observation count")
        result = {}
        for arm, indexes, cases in (("stock", (0, 2, 3, 5), CASES[:4]),
                                    ("snapshot", (1, 2, 3, 4), CASES)):
            comparisons = {}
            for case in cases:
                phases = {}
                rows = [timings[i]["result"]["actual"][case]["measured"] for i in indexes]
                need(all(set(row) == set(rows[0]) for row in rows), "incomplete matched phases")
                for phase in sorted(rows[0]):
                    a0, b0, b1, a1 = [row[phase] for row in rows]
                    need(a0["payload"] == a1["payload"] and b0["payload"] == b1["payload"] and
                         all(rec["digest"] == PINS[phase] for rec in (a0, b0, b1, a1)), "cost semantic/payload drift")
                    metrics = {}
                    for metric in ("ticks", "threadCpuNs", "processCpuNs"):
                        a_first, b_first, b_second, a_second = [r[metric] for r in (a0, b0, b1, a1)]
                        metrics[metric] = {name: stats(data) for name, data in
                            (("a0", a_first), ("b0", b_first), ("b1", b_second), ("a1", a_second),
                             ("a_pooled", a_first + a_second), ("b_pooled", b_first + b_second))}
                    phases[phase] = {"metrics": metrics, "baseline_payload": a0["payload"],
                                     "direct_payload": b0["payload"], "digest": PINS[phase],
                                     "strict_managed_bytes": 0}
                comparisons[case] = phases
            result[arm] = comparisons
        write_json(self.out / "matched-comparisons.json", result)
        write_json(self.out / "measured-host.json", fixed_host)
        return {"phase_sessions": phase_sessions, "measured_calls": phase_sessions * 96,
                "warm_calls": phase_sessions * 64, "comparison_sha": sha(self.out / "matched-comparisons.json"),
                "metrics": "wall Stopwatch ticks, calling-thread CPU ns, whole Editor process CPU ns (including concurrent work)",
                "temp": "explicit logical requested array bytes only; not native allocator peak",
                "observed_strict_managed_bytes": 0,
                "historical_functional_sha256":self.historical_functional_sha256,
                "conclusion": "evidence complete for human matched-cost review; historical functional witness separate; no automatic speed/merge or allocator peak claim"}

    def complete(self, result):
        check_cancel()
        if self.kind == "seal":
            need(self.invocations == 0 and not self.leftovers, "unexpected seal workload")
        else:
            need(self.invocations == 1, "not exactly one Editor command")
        raw_files = {}
        for raw in sorted(self.out.rglob("*")):
            need(raw.resolve() == raw, "noncanonical raw evidence path")
            if raw.is_file() and raw.name not in ("status.json", "receipt.json"):
                raw_files[raw.relative_to(self.out).as_posix()] = sha(raw)
        need(raw_files and raw_files.get("historical-functional-reference.json")==self.historical_reference_sha256,
             "missing raw evidence or authenticated historical functional reference")
        capacities(self.out, self.root)
        end = time.monotonic_ns()
        active = end - self.start_ns
        # Charge a conservative explicit ten-second bound for final receipt,
        # status and job-output serialization. Actual work duration is separate.
        charge = active + FINALIZE_RESERVE_NS
        need(self.active_before_ns + charge <= ACTIVE_NS and
             time.time() + FINALIZE_RESERVE_NS / 10**9 <= self.wall_deadline,
             "actual cumulative active or wall budget including finalization exceeded")
        prior = self.prior_sha
        status = "EVIDENCE_COMPLETE_REVIEW_REQUIRED" if self.kind == "seal" else "PHASE_VERIFIED_PENDING_NEXT_HOOK"
        receipt = {
            "phase": self.phase, "index": self.index, "variant": self.variant, "kind": self.kind,
            "host": self.host, "previous": prior, "status": status, "start_ns": self.start_ns,
            "end_ns": end, "active_ns": active, "active_total_ns": self.actual_before_ns + active,
            "active_charge_ns": charge, "active_charged_total_ns": self.active_before_ns + charge,
            "invocations": self.invocations, "post_leftovers": self.leftovers, "result": result,
            "raw_file_sha256": raw_files, "local_baseline_sha256": dict(self.local_baseline_sha256),
        }
        need(set(self.local_baseline_sha256) == set(self.sources), "missing local source receipt bindings")
        path = self.receipts / (self.phase + ".json")
        require_new(path)
        write_json(path, receipt)
        shutil.copyfile(path, self.out / "receipt.json")
        proof = sha(path)
        need(proof == sha(self.out / "receipt.json"), "copied receipt bytes differ")
        self.state(status, result_summary={k: v for k, v in result.items() if k != "actual"},
                   receipt_sha=proof, actual_elapsed_before_finalization_ns=self.actual_before_ns + active,
                   conservative_active_charge_ns=self.active_before_ns + charge)
        output("receipt_sha", proof)
        need(time.monotonic_ns() <= end + FINALIZE_RESERVE_NS - 10**9 and
             time.time() + 1 <= self.wall_deadline,
             "finalization exceeded its charged time bound")
        print("SV223", self.phase, status, "receipt", proof)

if __name__ == "__main__":
    signal.signal(signal.SIGINT, cancel)
    signal.signal(signal.SIGTERM, cancel)
    if len(sys.argv) == 2 and sys.argv[1] == "--guard":
        hosted_guard()
    else:
        gate = None
        try:
            need(len(sys.argv) == 2, "expected one exact phase")
            gate = CrossJob(sys.argv[1])
            gate.preflight()
            gate.complete(gate.run_phase())
        except Exception as e:
            if gate is not None and gate.output_verified:
                gate.state("HOLD_INCOMPLETE", failure=str(e))
            print("SV223 HOLD:", str(e), file=sys.stderr)
            sys.exit(1)
