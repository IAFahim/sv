#!/usr/bin/env python3
import argparse
import base64
import collections
import hashlib
import json
import os
import pathlib
import platform
import re
import shlex
import shutil
import signal
import stat
import subprocess
import sys
import tarfile
import time
import uuid
import xml.etree.ElementTree as ET
import zipfile

MANIFEST_SHA = "bf5d3ef7ad225595a6e0adbaddf96358db676a59bfd27172153c875491ac249d"
GIB = 1024 ** 3
STAGE_CAP = 2 * GIB
DISK_FLOOR = 8 * GIB
RECEIPT_MARGIN = 4 * 1024 ** 2
MAX_SAMPLE_GAP_NS = 2_000_000_000
LOG_MAX = 8 * 1024 ** 2
INTERRUPTED = []
MEM_FLOOR = 4718592
MEM_MARGIN = 131072
NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}
GENERATED_PINS = {
  "Frent.Native/release_net10.0/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "Frent.Native/release_net10.0/Frent.Native.AssemblyInfo.cs": "77174db6fe31a1df917d7923274d74e6f5c876fa53b181d999746ce976b7adb9",
  "Frent.Native.Entities/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "Frent.Native.Entities/release/Frent.Native.Entities.AssemblyInfo.cs": "f242c670211d5f2ea74c4d3aa9c46f71e0844a5dbeabe652c069dbab39ecad9e",
  "Frent.Native.Entities.Generator/release/.NETStandard,Version=v2.0.AssemblyAttributes.cs": "7300a46b63ecd250f168f446b4864848453c4b655fb6f317d1530d7ca963ebc5",
  "Frent.Native.Entities.Generator/release/Frent.Native.Entities.Generator.AssemblyInfo.cs": "c5e511fe60152ca6bc8a0962df54bff171894d668966cf04ece4ff06b3470116",
  "HeldTests/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "HeldTests/release/HeldTests.AssemblyInfo.cs": "0682a6508c340dcf1109b0cdcb765d587ae7da46acdbe0e97fa6d6b0f2681aab",
  "RequestFixed/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "RequestFixed/release/RequestFixed.AssemblyInfo.cs": "122a9a46b8491ca69863cf67ece75e34d90b6ab169a1f9a9bb9886b642d2762f",
  "RequestStock/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "RequestStock/release/RequestStock.AssemblyInfo.cs": "122a9a46b8491ca69863cf67ece75e34d90b6ab169a1f9a9bb9886b642d2762f",
  "StudioSvColumns/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "StudioSvColumns/release/StudioSvColumns.AssemblyInfo.cs": "63c4032f9700799b57785004071a1fc9b0f55532dceb7ba52de7f37f6217d910",
  "StudioTl/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "StudioTl/release/StudioTl.AssemblyInfo.cs": "4ef7d8ac590172d658fd250238c47ad94a1fa1ace08ff856565e135414b2b2b5",
  "StudioTl/release/StudioTl.GlobalUsings.g.cs": "8f86a2cbf00ff3eee0bda2bc0eb5e1fc19c8544d5dc650c53d0132325956b592",
  "StudioTlCore/release/.NETCoreApp,Version=v10.0.AssemblyAttributes.cs": "f79c1ad9a9fc76110b3655f5bfb5ff4e3168e9addceff05b937c0796f0ec34eb",
  "StudioTlCore/release/StudioTlCore.AssemblyInfo.cs": "ab75831072121cd36496973994adc0b9ed1fb9243a1162d9ce504bb178fe8534",
  "StudioTlCore/release/StudioTlCore.GlobalUsings.g.cs": "8f86a2cbf00ff3eee0bda2bc0eb5e1fc19c8544d5dc650c53d0132325956b592"
}
EXTRACTED_CACHE = {
  "microsoft.aspnetcore.app.ref/8.0.33": [
    330,
    "7969434c211c641b51c1ffa2cd66ded25ba20d20f984bc6ad21e35de642d9e57"
  ],
  "microsoft.codeanalysis.analyzers/3.3.4": [
    593,
    "f606731154a83188840d05f2372be3f5f416f6db1dcc4af5d9ef3774dcf8fc95"
  ],
  "microsoft.codeanalysis.common/4.3.0": [
    38,
    "62a0b11b300469b41e7b9d8caed28f09f15bf26681eeb01e366323202407fadb"
  ],
  "microsoft.codeanalysis.csharp/4.3.0": [
    38,
    "502b53e78a1cabeb4bf4c3c91feef1f7dd4a6901d1a106aa81989360ed8272bd"
  ],
  "microsoft.codecoverage/17.8.0": [
    59,
    "f66e9fbf920699b91dd1a33846550937aee79dbaffa3ae843d9b852929a3db71"
  ],
  "microsoft.net.illink.tasks/10.0.14": [
    42,
    "1eb4b4349d199f972bbe8d8c9eb90891df913ec0d59b7675d0d3062756d907ff"
  ],
  "microsoft.net.illink.tasks/8.0.33": [
    43,
    "c1713240469f3a8e17e2eb025dc3350dbb8008923212a87c1e74b2c1194d6e05"
  ],
  "microsoft.net.test.sdk/17.8.0": [
    16,
    "962eb46f1a849fb74c03f02ba04e37021f65f0f0ce2c29a2ae46f03800db7bb9"
  ],
  "microsoft.netcore.app.ref/8.0.33": [
    350,
    "4c256e1d430fe7904c4828be2d44c049a215194e62bc92a36778d7da081ba78e"
  ],
  "microsoft.netcore.platforms/1.1.0": [
    8,
    "130874d15b41109defd3ef5f994bfce03194e10517fb1d2a9739edfb8de22608"
  ],
  "microsoft.testplatform.objectmodel/17.8.0": [
    93,
    "6aef31e7d51a00b461a47f7513e2c47aca471981a03eddb4a5de264de9289d9c"
  ],
  "microsoft.testplatform.testhost/17.8.0": [
    63,
    "3ff76124d6e05898b7a6b15b27a5d1322e7f720668b3c1ffd8ea25045aea7796"
  ],
  "netstandard.library/2.0.0": [
    123,
    "18a637b798709d258968b4a186da5f26342281487898ae9489da9dd9209431a5"
  ],
  "netstandard.library/2.0.3": [
    122,
    "26b3c3d3168d53e25478f02137e7e58058e06c2124381d46be27bcfef56f5284"
  ],
  "netstandard.library.ref/2.1.0": [
    130,
    "02c53cef3159e97cf30668fc76348e332043f0549821178f7e77c2001e89c48d"
  ],
  "newtonsoft.json/13.0.1": [
    20,
    "335a170cf3096cd6a44f30383d9332be0d01c69c7eb84a006d0a0d907e60d025"
  ],
  "nuget.frameworks/6.5.0": [
    8,
    "f98c4daccbfab6e11a58035049457b3edaeb3682ddc65f5ba16008b4b3df0d43"
  ],
  "nunit/3.14.0": [
    18,
    "d0577b198796ceec953b9c314e5128b11eba88dc2a470d7ec29bb10055b9e5bb"
  ],
  "nunit3testadapter/4.5.0": [
    20,
    "e43ea5f0f92a69717b269ed50dbc94aabea82f1cd0109223752aadf3bc68f2b2"
  ],
  "system.buffers/4.5.1": [
    24,
    "f26bf10959f0dc7437142d6dd0a292b678399b6e620317948520bae6bd1236b1"
  ],
  "system.collections.immutable/6.0.0": [
    16,
    "c1a5c125abdb3edbd3e59be323907f5842e4671e62650228a67a95eeb4b042a0"
  ],
  "system.memory/4.5.4": [
    16,
    "e75a663b391295c1adb07397d41afc897e15020ff54f7cbd6eec7db55c83b350"
  ],
  "system.numerics.vectors/4.4.0": [
    36,
    "0f489bbe17634a1d9c3b52e5861c17afd22249ada6858548f049a9e34e8373c6"
  ],
  "system.reflection.metadata/5.0.0": [
    17,
    "3e547d50261f4ea5afa6fd10ddf6f6e21302876a5c5c6c936d8c85c5db608844"
  ],
  "system.runtime.compilerservices.unsafe/6.0.0": [
    18,
    "e7f56e430335ac148a5364ee43277e2a8dfc2cdb9988216f688f99668c61e091"
  ],
  "system.text.encoding.codepages/6.0.0": [
    32,
    "ac5bad41bee78eae32dd1addc624a48b5a2c3dcd0917647659b2152a151b6efc"
  ],
  "system.threading.tasks.extensions/4.5.4": [
    30,
    "5cc05f02fc2d578efe2cdad5b6e49652c7e1013e83d7ec95f5e23c7abaae47b7"
  ]
}
TEST_ASM = "Sv223.CurrentFrentAuthored.Tests.dll"
PRODUCT = "Sv.Columns.Entities.Tl"
COMMON_ASMS = {
    "Frent.Native": ("Frent.Native", "release_net10.0", "SV223_NATIVE_SHA"),
    "Frent.Native.Entities": ("Frent.Native.Entities", "release", "SV223_FRENT_SHA"),
    "StudioSvColumns": ("StudioSvColumns", "release", "SV223_COLUMNS_SHA"),
    "StudioTlCore": ("StudioTlCore", "release", "SV223_TLCORE_SHA"),
    "Tl.Unity": ("StudioTl", "release", "SV223_TL_SHA"),
}
class Hold(RuntimeError):
    pass

def interrupt(signum, _frame):
    if not INTERRUPTED:
        INTERRUPTED.append(signum)

def not_interrupted():
    need(not INTERRUPTED, "INTERRUPTED")

def need(condition, code):
    if not condition:
        raise Hold(code)

def digest(path, algorithm="sha256"):
    h = hashlib.new(algorithm)
    with path.open("rb") as f:
        for b in iter(lambda: f.read(1024 * 1024), b""):
            h.update(b)
    return h.hexdigest()

def git_blob(data):
    return hashlib.sha1(b"blob " + str(len(data)).encode() + b"\0" + data).hexdigest()

def check_bytes(data, pin, code):
    need(len(data) == pin["size"], code + "_SIZE")
    need(hashlib.sha256(data).hexdigest() == pin["sha256"], code + "_SHA")
    need(git_blob(data) == pin["git"], code + "_GIT")

def plain(path):
    need(path.is_file() and not path.is_symlink() and path.resolve() == path, "NONREGULAR_FILE")
    return path

def safe_relative(text):
    p = pathlib.PurePosixPath(text)
    need(not p.is_absolute() and p.parts and all(x not in ("", ".", "..") for x in p.parts), "UNSAFE_RELATIVE_PATH")
    need(str(p) == text and "\\" not in text and "\x00" not in text, "UNSAFE_RELATIVE_PATH")
    return p

def newfile(path, data):
    path.parent.mkdir(parents=True, exist_ok=True)
    need(path.parent.resolve() == path.parent, "SYMLINK_PARENT")
    with path.open("xb") as f:
        f.write(data)
        f.flush()
        os.fsync(f.fileno())

def json_new(path, obj):
    newfile(path, (json.dumps(obj, sort_keys=True, indent=2) + "\n").encode())

def sync_directory(path):
    fd = os.open(path, os.O_RDONLY | os.O_DIRECTORY)
    try:
        os.fsync(fd)
    finally:
        os.close(fd)

def durable_json(path, obj):
    json_new(path, obj)
    sync_directory(path.parent)

def inventory(root, hash_bytes=True):
    need(root.is_dir() and not root.is_symlink() and root.resolve() == root, "INVENTORY_ROOT")
    result = {}
    for p in sorted(root.rglob("*")):
        need(not p.is_symlink(), "INVENTORY_SYMLINK")
        if p.is_dir():
            continue
        need(p.is_file() and p.resolve() == p, "INVENTORY_SPECIAL")
        rel = p.relative_to(root).as_posix()
        result[rel] = [p.stat().st_size, digest(p)] if hash_bytes else p.stat().st_size
    return result

def allocated(root):
    total = 0
    seen = set()
    for directory, dirs, files in os.walk(root, followlinks=False):
        for name in dirs + files:
            try:
                s = os.lstat(pathlib.Path(directory) / name)
            except FileNotFoundError:
                continue
            key = (s.st_dev, s.st_ino)
            if key not in seen:
                total += s.st_blocks * 512
                seen.add(key)
    return total

def memory_kib():
    m = re.search(r"^MemAvailable:\s+(\d+)\s+kB$", pathlib.Path("/proc/meminfo").read_text(), re.M)
    need(m is not None, "MEMORY_PROFILE")
    available = int(m.group(1))
    lines = pathlib.Path("/proc/self/cgroup").read_text().splitlines()
    v2 = [line.split("::", 1)[1] for line in lines if line.startswith("0::")]
    need(len(v2) == 1 and v2[0].startswith("/"), "CGROUP_PROFILE")
    base = pathlib.Path("/sys/fs/cgroup")
    cur = (base / v2[0].lstrip("/")).resolve()
    need((cur == base or base in cur.parents) and cur.is_dir(), "CGROUP_PROFILE")
    while True:
        if (cur / "memory.max").exists():
            maximum = (cur / "memory.max").read_text().strip()
            if maximum != "max":
                used = int((cur / "memory.current").read_text().strip())
                available = min(available, max(0, int(maximum) - used) // 1024)
        if cur == base:
            break
        cur = cur.parent
    return available

def proc_record(pid):
    try:
        data = pathlib.Path(f"/proc/{pid}/stat").read_text()
        rest = data[data.rfind(")") + 2:].split()
        return {"pid": pid, "state": rest[0], "ppid": int(rest[1]), "pgid": int(rest[2]), "sid": int(rest[3]), "start": int(rest[19])}
    except (FileNotFoundError, ProcessLookupError):
        return None

def all_procs():
    out = []
    for path in pathlib.Path("/proc").iterdir():
        if path.name.isdigit():
            rec = proc_record(int(path.name))
            if rec:
                out.append(rec)
    return out

def same_leader(saved):
    cur = proc_record(saved["pid"])
    return cur is not None and all(cur[k] == saved[k] for k in ("pid", "ppid", "pgid", "sid", "start")) and cur["ppid"] == os.getpid()

def session_live(saved):
    return [r for r in all_procs() if r["sid"] == saved["sid"] and r["pid"] != saved["pid"] and r["state"] != "Z"]

def competitors(own_sid=None):
    bad = []
    for p in all_procs():
        if p["sid"] == own_sid or p["state"] == "Z":
            continue
        try:
            name = pathlib.Path(f"/proc/{p['pid']}/exe").readlink().name
        except (FileNotFoundError, ProcessLookupError, PermissionError):
            continue
        if name.lower() in {"dotnet", "csc", "msbuild", "testhost", "unity", "unity.exe"}:
            bad.append([p["pid"], name])
    return bad

def resource(stage, admit=False, own_sid=None, count=False):
    free = shutil.disk_usage(stage).free
    mem = memory_kib()
    size = allocated(stage) if count else None
    not_interrupted()
    need(size is not None, "STAGE_CENSUS_REQUIRED")
    needed = DISK_FLOOR + RECEIPT_MARGIN + max(0, STAGE_CAP - size)
    need(free >= needed, "DISK_FLOOR")
    need(mem >= MEM_FLOOR + MEM_MARGIN, "MEMORY_FLOOR")
    need(size is None or size <= STAGE_CAP, "STAGE_CAP")
    bad = competitors(own_sid)
    need(not bad, "FOREIGN_MANAGED_PROCESS")
    return {"freeBytes": free, "memoryKiB": mem, "stageAllocatedBytes": size, "foreignManaged": bad}

class Controller:
    def __init__(self, inputs, stage, manifest):
        self.inputs, self.s, self.m = inputs, stage, manifest
        self.r = stage / "receipts"
        self.r.mkdir()
        self.work = stage / "work"
        self.work.mkdir()
        self.env = {
            "PATH": "/usr/bin:/bin", "LANG": "C.UTF-8", "LC_ALL": "C.UTF-8",
            "HOME": str(stage / "home"), "TMPDIR": str(stage / "tmp"),
            "DOTNET_CLI_HOME": str(stage / "dotnet-home"),
            "NUGET_PACKAGES": str(stage / "packages"),
            "NUGET_HTTP_CACHE_PATH": str(stage / "http-cache"),
            "NUGET_SCRATCH": str(stage / "nuget-scratch"),
            "DOTNET_CLI_TELEMETRY_OPTOUT": "1", "DOTNET_SKIP_FIRST_TIME_EXPERIENCE": "1",
            "DOTNET_NOLOGO": "1", "DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE": "true",
            "DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER": "1", "MSBUILDDISABLENODEREUSE": "1",
            "UseSharedCompilation": "false", "BuildInParallel": "false", "RestoreBuildInParallel": "false",
            "GIT_CONFIG_NOSYSTEM": "1", "GIT_CONFIG_GLOBAL": "/dev/null",
            "GIT_TERMINAL_PROMPT": "0", "GIT_NO_REPLACE_OBJECTS": "1", "GIT_LFS_SKIP_SMUDGE": "1",
        }
        for x in ("home", "tmp", "dotnet-home", "packages", "http-cache", "nuget-scratch", "feed", "sdk"):
            (stage / x).mkdir()
        self.steps = []
        self.source_expected = {}
        self.sdk = stage / "sdk"
        self.d = self.sdk / "dotnet"
        self.art = stage / "artifacts"
        self.feed = stage / "feed"

    def reap_empty(self, process, saved, before_reap=None):
        for i in range(2):
            need(same_leader(saved), "LOST_SESSION_LEADER")
            lead = proc_record(process.pid)
            members = session_live(saved)
            tail = proc_record(process.pid)
            need(same_leader(saved), "LEADER_CHANGED_DURING_CENSUS")
            status = os.waitid(os.P_PID, process.pid, os.WEXITED | os.WNOHANG | os.WNOWAIT)
            if lead["state"] != "Z" or tail["state"] != "Z" or members or status is None or status.si_pid != process.pid:
                return None
            if i == 0 and before_reap is not None:
                before_reap()
        return process.wait(timeout=1)

    def finish_session(self, process, saved, deadline, log, require_active, started_ns):
        need(signal.getsignal(signal.SIGCHLD) == signal.SIG_DFL, "SIGCHLD_POLICY")
        previous = started_ns
        evidence = {"samples": 0, "activeSamples": 0, "terminalSample": False, "maxGapNs": 0,
                    "gapLimitNs": MAX_SAMPLE_GAP_NS, "minMemoryKiB": None, "minDiskBytes": None, "peakObservedStageBytes": 0}
        def observe(active, terminal=False):
            nonlocal previous
            v = resource(self.s, own_sid=saved["sid"], count=True)
            now = time.monotonic_ns()
            gap = now - previous
            need(0 < gap <= MAX_SAMPLE_GAP_NS, "SAMPLE_GAP")
            previous = now
            evidence["samples"] += 1
            evidence["activeSamples"] += int(active)
            evidence["terminalSample"] |= terminal
            evidence["maxGapNs"] = max(evidence["maxGapNs"], gap)
            for key, value in (("minMemoryKiB", v["memoryKiB"]), ("minDiskBytes", v["freeBytes"])):
                evidence[key] = value if evidence[key] is None else min(evidence[key], value)
            evidence["peakObservedStageBytes"] = max(evidence["peakObservedStageBytes"], v["stageAllocatedBytes"])
            need(log.stat().st_size <= LOG_MAX, "LOG_LIMIT")
            not_interrupted()
            need(time.monotonic() < deadline, "STEP_TIMEOUT")
        while True:
            need(same_leader(saved), "LOST_SESSION_LEADER")
            members = session_live(saved)
            need(all(x["pgid"] == saved["pgid"] for x in members), "UNOWNED_SUBGROUP")
            active = proc_record(process.pid)["state"] != "Z" or bool(members)
            observe(active)
            done = self.reap_empty(process, saved, lambda: observe(False, True))
            if done is not None:
                gap = time.monotonic_ns() - previous
                need(0 < gap <= MAX_SAMPLE_GAP_NS and evidence["terminalSample"], "TERMINAL_SAMPLE_GAP")
                evidence["maxGapNs"] = max(evidence["maxGapNs"], gap)
                need(not require_active or evidence["activeSamples"] > 0, "NO_ACTIVE_MANAGED_SAMPLE")
                not_interrupted()
                need(time.monotonic() < deadline, "STEP_TIMEOUT")
                evidence["emptySessionScans"] = 2
                return done, evidence
            time.sleep(.2)

    def stop_session(self, process, saved):
        try:
            if not same_leader(saved):
                return "LEADER_UNPROVEN_NO_SIGNAL"
            for sig in (signal.SIGTERM, signal.SIGKILL):
                need(same_leader(saved), "LEADER_UNPROVEN_NO_SIGNAL")
                done = self.reap_empty(process, saved)
                if done is not None:
                    return "REAPED_EMPTY_SESSION"
                members = session_live(saved)
                if any(x["pgid"] != saved["pgid"] for x in members):
                    return "SUBGROUP_UNPROVEN_NO_SIGNAL"
                need(same_leader(saved), "LEADER_CHANGED_BEFORE_SIGNAL")
                try:
                    os.killpg(saved["pgid"], sig)
                except ProcessLookupError:
                    pass
                until = time.monotonic() + 5
                while time.monotonic() < until:
                    need(same_leader(saved), "LEADER_UNPROVEN_NO_SIGNAL")
                    done = self.reap_empty(process, saved)
                    if done is not None:
                        return "REAPED_EMPTY_SESSION"
                    members = session_live(saved)
                    if any(x["pgid"] != saved["pgid"] for x in members):
                        return "SUBGROUP_UNPROVEN_NO_SIGNAL"
                    time.sleep(.1)
            done = self.reap_empty(process, saved)
            return "REAPED_EMPTY_SESSION" if done is not None else "SESSION_RETAINED_HOLD"
        except BaseException:
            return "SESSION_CUSTODY_UNKNOWN_NO_RELEASE"

    def run(self, label, args, cwd=None, env=None, timeout=180, output=None):
        need(re.fullmatch(r"[a-zA-Z0-9-]+", label) is not None and label not in self.steps, "STEP_LABEL")
        need(signal.getsignal(signal.SIGCHLD) == signal.SIG_DFL, "SIGCHLD_POLICY")
        self.steps.append(label)
        cwd = cwd or self.s
        need(cwd.resolve() == cwd and (cwd == self.s or self.s in cwd.parents), "STEP_CWD")
        before = resource(self.s, admit=True, count=True)
        log = self.r / (label + ".log")
        argv = [str(a) for a in args]
        command = {"label": label, "argv": argv, "cwd": str(cwd), "before": before}
        durable_json(self.r / (label + ".command.json"), command)
        p = None
        leader = None
        try:
            with log.open("xb") as err:
                out = output.open("xb") if output is not None else err
                try:
                    not_interrupted()
                    launch = resource(self.s, admit=True, count=True)
                    started_ns = time.monotonic_ns()
                    p = subprocess.Popen(argv, cwd=cwd, env=env or self.env, stdin=subprocess.DEVNULL,
                                         stdout=out, stderr=err if output else subprocess.STDOUT,
                                         start_new_session=True)
                    leader = proc_record(p.pid)
                    need(leader is not None and leader["ppid"] == os.getpid() and leader["sid"] == p.pid and leader["pgid"] == p.pid, "SESSION_ADMISSION")
                    durable_json(self.r / (label + ".started.json"), {"leader": leader, "admission": launch, "sampleGapLimitNs": MAX_SAMPLE_GAP_NS})
                    must_observe = label.startswith(("restore-", "build-")) or label in ("eager", "lazy")
                    code, observations = self.finish_session(p, leader, time.monotonic() + timeout, log, must_observe, started_ns)
                finally:
                    if output is not None:
                        out.flush()
                        os.fsync(out.fileno())
                        out.close()
                    err.flush()
                    os.fsync(err.fileno())
            after = resource(self.s, count=True)
            durable_json(self.r / (label + ".post.json"), {"leader": leader, "exit": code, "terminalNoLiveSession": True,
                     "leaderReaped": True, "observations": observations, "after": after,
                     "logSHA256": digest(log), "outputSHA256": digest(output) if output else None})
            print(f"SV223_FRESH_STEP {label} exit={code}", flush=True)
            need(code == 0, "STEP_NONZERO_" + label.upper())
            return log
        except BaseException as e:
            cleanup = "NO_UNREAPED_PROVEN_SESSION"
            if p is not None and p.returncode is None:
                cleanup = self.stop_session(p, leader) if leader is not None else "LEADER_UNPROVEN_NO_SIGNAL"
            unresolved = p is not None and p.returncode is None
            try:
                if not (self.r / (label + ".post.json")).exists():
                    durable_json(self.r / (label + ".post.json"), {"leader": leader, "failure": str(e) if isinstance(e, Hold) else type(e).__name__,
                                 "cleanup": cleanup, "leaderReaped": p is not None and p.returncode is not None,
                                 "signalsReceived": INTERRUPTED, "noAutomaticRelease": unresolved,
                                 "logSHA256": digest(log) if log.is_file() else None})
                if unresolved:
                    durable_json(self.r / "verdict.json", {"status": "HOLD", "reason": "UNRESOLVED_OWNED_SESSION",
                                 "step": label, "leader": leader, "cleanup": cleanup, "signalsReceived": INTERRUPTED,
                                 "noRetry": True, "retainSlotUntilTerminal": True, "noAutomaticRelease": True})
                    print("SV223_FRESH_HOLD UNRESOLVED_OWNED_SESSION", flush=True)
            finally:
                if unresolved:
                    os._exit(79)
            raise

    def input_check(self):
        name = "manifest.json"
        need(digest(plain(self.inputs / name)) == MANIFEST_SHA, "MANIFEST_SHA")
        for name, pin in self.m["inputs"].items():
            check_bytes(plain(self.inputs / name).read_bytes(), pin, "INPUT_" + name.upper())

    def download(self, label, url, output, timeout=300):
        need(url.startswith("https://") and output.parent.resolve() == output.parent and not output.exists() and not output.is_symlink(), "DOWNLOAD_PATH")
        self.run(label, ["curl", "--fail", "--silent", "--show-error", "--location",
                         "--proto", "=https", "--proto-redir", "=https", "--retry", "2",
                         "--max-time", str(timeout), "-o", output, url], timeout=timeout + 60)
        plain(output)

    def sdk_setup(self):
        spec = self.m["sdk"]
        archive = self.work / "sdk.tar.gz"
        self.download("sdk-download", spec["url"], archive)
        need(digest(archive, "sha512") == spec["sha512"], "SDK_ARCHIVE_SHA")
        self.run("sdk-extract", ["tar", "-xzf", archive, "-C", self.sdk, "--no-same-owner"], timeout=180)
        self.sdk_validate()
        self.env["DOTNET_ROOT"] = str(self.sdk)
        self.env["DOTNET_ROOT_X64"] = str(self.sdk)
        self.env["PATH"] = str(self.sdk) + ":/usr/bin:/bin"
        self.env["DOTNET_MULTILEVEL_LOOKUP"] = "0"
        ver = self.run("sdk-version", [self.d, "--version"]).read_text().strip()
        sdks = self.run("sdk-list-sdks", [self.d, "--list-sdks"]).read_text().strip()
        runtimes = self.run("sdk-list-runtimes", [self.d, "--list-runtimes"]).read_text().splitlines()
        self.run("sdk-info", [self.d, "--info"])
        need(ver == spec["version"] and sdks == f"{spec['version']} [{self.sdk / 'sdk'}]", "SDK_SELECTED")
        expected = [f"Microsoft.AspNetCore.App {spec['runtime']} [{self.sdk / 'shared/Microsoft.AspNetCore.App'}]",
                    f"Microsoft.NETCore.App {spec['runtime']} [{self.sdk / 'shared/Microsoft.NETCore.App'}]"]
        need(sorted(runtimes) == sorted(expected), "RUNTIME_SELECTED")

    def sdk_validate(self):
        for rel, h in self.m["sdk"]["files"].items():
            need(digest(plain(self.sdk / safe_relative(rel))) == h, "SDK_FILE_SHA")
        need(os.access(self.d, os.X_OK) and os.access(self.sdk / "sdk/10.0.403/Roslyn/bincore/csc", os.X_OK), "SDK_EXECUTABLE")

    def source_write(self, path, data, pin):
        check_bytes(data, pin, "SOURCE")
        rel = path.relative_to(self.s).as_posix()
        need(rel not in self.source_expected, "DUPLICATE_SOURCE")
        newfile(path, data)
        self.source_expected[rel] = [len(data), hashlib.sha256(data).hexdigest()]

    def git(self, label, repo, args, output=None, timeout=180):
        return self.run(label, ["git", "--git-dir", repo, *args], output=output, timeout=timeout)

    def fetch_repo(self, key, refs):
        repo = self.work / (key + ".git")
        self.run("git-init-" + key, ["git", "init", "--bare", repo])
        first = refs[0][1]
        remote = "https://github.com/" + first["repo"] + ".git"
        self.git("git-remote-" + key, repo, ["remote", "add", "origin", remote])
        maps = {}
        for tag, spec in refs:
            need(spec["repo"] == first["repo"], "GIT_REPO")
            self.git("git-fetch-" + tag, repo, ["fetch", "--depth=1", "--no-tags", "origin", spec["ref"] + ":refs/heads/" + tag], timeout=300)
            commit = self.git("git-commit-" + tag, repo, ["rev-parse", spec["ref"] + "^{commit}"]).read_text().strip()
            tree = self.git("git-tree-" + tag, repo, ["rev-parse", spec["ref"] + "^{tree}"]).read_text().strip()
            need(commit == spec["ref"] and tree == spec["tree"], "GIT_REF_TREE")
            listing = self.work / (tag + ".tree")
            self.git("git-ls-tree-" + tag, repo, ["ls-tree", "-rz", spec["ref"]], output=listing)
            maps[tag] = parse_tree(listing.read_bytes())
        return repo, maps

    def archive_sources(self, tag, repo, spec, rows):
        mapping = {}
        for row in rows:
            mapping[row["path"]] = row
        need(len(mapping) == len(rows), "ARCHIVE_DUPLICATE_PATH")
        archive = self.work / (tag + ".tar")
        self.git("git-archive-" + tag, repo, ["-c", "tar.umask=0022", "archive", "--format=tar", spec["ref"], "--", *mapping], output=archive)
        seen = set()
        with tarfile.open(archive, "r:") as tar:
            for member in tar:
                name = member.name.rstrip("/")
                safe_relative(name)
                if member.isdir():
                    need(any(x.startswith(name + "/") for x in mapping), "ARCHIVE_EXTRA_DIRECTORY")
                    continue
                need(member.isfile() and name in mapping and name not in seen and member.mode & 0o777 == 0o644, "ARCHIVE_MEMBER")
                row = mapping[name]
                need(member.size == row["size"], "ARCHIVE_MEMBER_SIZE")
                self.source_write(self.s / safe_relative(row["dest"]), tar.extractfile(member).read(), row)
                seen.add(name)
        need(seen == set(mapping), "ARCHIVE_CENSUS")

    def prepare_sources(self):
        specs = self.m["refs"]
        fr, fm = self.fetch_repo("frent", [("frent", specs["frent"])])
        sv, sm = self.fetch_repo("sv", [("svAccepted", specs["svAccepted"]), ("svOwner", specs["svOwner"])])
        tl, tm = self.fetch_repo("tl", [("tl", specs["tl"])])
        maps = {**fm, **sm, **tm}
        groups = collections.defaultdict(list)
        for base, path, size, git, sha in self.m["sources"]:
            tag = self.m["sourceRoots"][base]
            pin = {"path": path, "dest": base + "/" + path, "size": size, "git": git, "sha256": sha}
            need(maps[tag].get(path) == ("100644", "blob", git), "PUBLIC_SOURCE_TREE")
            if tag == "svAccepted":
                need(maps["svOwner"].get(path) == maps[tag][path], "SV_COMMON_SOURCE_CHANGED")
            groups[tag].append(pin)
        for tag, repo in (("frent", fr), ("svAccepted", sv), ("tl", tl)):
            self.archive_sources(tag, repo, specs[tag], groups[tag])
        a = self.m["adapter"]
        owner = maps["svOwner"]
        accepted = maps["svAccepted"].copy()
        need(owner[a["sourcePath"]] == ("100644", "blob", a["stock"]["git"]), "SV_OWNER_ADAPTER")
        need(owner[a["startPath"]] == accepted[a["startPath"]] == ("100644", "blob", a["start"]["git"]), "SV_START_PIN")
        native_test_path = "packages/com.sv.columns.entities/Sv.Columns.Entities.TlTests/ColumnsTimelineStartTests.cs"
        need(owner[native_test_path] == ("100644", "blob", "7d9e3e4403f4e26dd6b33637bd6a406c6b7e6a6c"), "SV_OWNER_TEST_PIN")
        accepted[a["sourcePath"]] = owner[a["sourcePath"]]
        accepted[native_test_path] = owner[native_test_path]
        need(tree_hash(accepted) == specs["svEffective"]["tree"], "SV_EFFECTIVE_TREE")
        accepted[a["sourcePath"]] = ("100644", "blob", a["candidate"]["git"])
        need(tree_hash(accepted) == a["candidateProductTree"], "SV_CANDIDATE_TREE")
        self.archive_sources("svOwner", sv, specs["svOwner"], [
            {**a["stock"], "path": a["sourcePath"], "dest": "stock/ColumnsTimelineRequestSystem.cs"},
            {**a["start"], "path": a["startPath"], "dest": "stock/ColumnsTimelineStartSystem.cs"}])
        self.source_write(self.s / "fixed/ColumnsTimelineRequestSystem.cs", (self.inputs / "candidate.cs").read_bytes(), a["candidate"])
        self.source_write(self.s / "fixed/ColumnsTimelineStartSystem.cs", (self.s / "stock/ColumnsTimelineStartSystem.cs").read_bytes(), a["start"])
        for arm, name in (("stock", "RequestStock"), ("fixed", "RequestFixed")):
            self.source_write(self.s / arm / (name + ".csproj"), (self.inputs / "Request.csproj").read_bytes(), self.m["inputs"]["Request.csproj"])
        self.source_write(self.s / "tests/HeldTests.csproj", (self.inputs / "HeldTests.csproj").read_bytes(), self.m["inputs"]["HeldTests.csproj"])
        self.source_write(self.s / "tests/CurrentAuthoredTests.cs", (self.inputs / "fixture.cs").read_bytes(), self.m["inputs"]["fixture.cs"])
        need(len(self.source_expected) == 276, "SOURCE_TOTAL")
        self.source_check()
        json_new(self.r / "source.json", {"verifiedSources": self.source_expected, "refs": specs, "effectiveTree": specs["svEffective"]["tree"],
                                           "candidateTree": a["candidateProductTree"]})

    def source_check(self):
        a = {}
        for base in ("frent", "libs/sv", "libs/tl", "stock", "fixed", "tests"):
            for rel, pin in inventory(self.s / base).items():
                a[base + "/" + rel] = pin
        need(a == self.source_expected, "SOURCE_POSTFLIGHT")
        self.input_check()

    def archives(self):
        for i, package in enumerate(self.m["archives"]):
            f = self.feed / safe_relative(package["file"])
            self.download(f"pkg-{i:02d}", package["url"], f, timeout=180)
            need(f.stat().st_size == package["bytes"] and digest(f) == package["sha256"], "PACKAGE_ARCHIVE_SHA")
            need(base64.b64encode(bytes.fromhex(digest(f, "sha512"))).decode() == package["sha512"], "PACKAGE_RAW_SHA512")
        need(set(inventory(self.feed)) == {p["file"] for p in self.m["archives"]}, "FEED_CENSUS")
        self.pack_case = self.installed_pack()
        config = self.s / "NuGet.Config"
        root = ET.Element("configuration")
        sources = ET.SubElement(root, "packageSources")
        ET.SubElement(sources, "clear")
        ET.SubElement(sources, "add", key="owned-pinned-feed", value=str(self.feed))
        ET.SubElement(ET.SubElement(root, "fallbackPackageFolders"), "clear")
        ET.SubElement(ET.SubElement(root, "auditSources"), "clear")
        ET.SubElement(ET.SubElement(root, "config"), "add", key="updatePackageLastAccessTime", value="false")
        newfile(config, ET.tostring(root, encoding="utf-8", xml_declaration=True))
        self.config_sha = digest(config)

    def installed_pack(self):
        pin = self.m["sdk"]["allowedInstalledNS21RefPack"]
        root = self.sdk / pin["path"]
        if not root.exists() and not root.is_symlink():
            return "downloaded"
        need(root.is_dir() and root.resolve() == root, "NS21_PACK_PATH")
        archive = self.feed / "netstandard.library.ref.2.1.0.nupkg"
        members = []
        with zipfile.ZipFile(archive) as z:
            names = sorted(n for n in z.namelist() if not n.endswith("/") and n.startswith(("ref/", "data/")))
            need(len(names) == len(set(names)) == pin["count"], "NS21_PACK_MEMBER_CENSUS")
            actual = []
            for n in names:
                p = plain(root / safe_relative(n))
                data = z.read(n)
                need(p.stat().st_size == len(data) and digest(p) == hashlib.sha256(data).hexdigest(), "NS21_PACK_MEMBER")
                members.append(f"{n}\t{len(data)}\t{hashlib.sha256(data).hexdigest()}\n")
            for top in ("ref", "data"):
                actual.extend(top + "/" + x for x in inventory(root / top))
            need(sorted(actual) == names, "NS21_PACK_EXTRA")
        need(hashlib.sha256("".join(members).encode()).hexdigest() == pin["manifestSha256"], "NS21_PACK_MANIFEST")
        return "identical-installed"

    def common(self):
        return ["--artifacts-path", self.art, "-p:StudioLibsRoot=" + str(self.s / "libs"), "-p:SvColumnsLayout=asmdef",
                "-p:ExpectedSvCoreSources=25", "-p:ExpectedSvEcsSources=7", "-p:NuGetAudit=false",
                "-m:1", "-nr:false", "-p:UseSharedCompilation=false"]

    def project_path(self, name):
        if name == "RequestStock":
            return self.s / "stock/RequestStock.csproj"
        if name == "RequestFixed":
            return self.s / "fixed/RequestFixed.csproj"
        if name == "HeldTests":
            return self.s / "tests/HeldTests.csproj"
        folder = "Frent.Native.Entities.StudioCompat" if name.startswith("Studio") else name
        return self.s / "frent" / folder / (name + ".csproj")

    def expected_sources(self, name):
        root = self.s
        rows = self.m["sources"]
        if name in ("Frent.Native", "Frent.Native.Entities", "Frent.Native.Entities.Generator"):
            return {root / base / path for base, path, *_ in rows if base == "frent" and path.startswith(name + "/")
                    and path.endswith(".cs") and not (name == "Frent.Native" and path.startswith("Frent.Native/Burst/"))}
        if name == "StudioSvColumns":
            return {root / base / path for base, path, *_ in rows if base == "libs/sv" and path.endswith(".cs")}
        if name == "StudioTlCore":
            return {root / base / path for base, path, *_ in rows if base == "libs/tl" and path.startswith("src/Tl.Core/")
                    and path.endswith(".cs") and not path.endswith("/BurstDiscard.cs")}
        if name == "StudioTl":
            prefix = "unity/com.tl.unity/Tl.Unity/"
            exclude = {"Api/ITlBaker.cs", "Api/TlBaker.cs", "Api/TlBakeReport.cs", "Api/TlBaking.cs", "Api/TlClipData.cs",
                       "Api/TlMarkerData.cs", "Api/TlCurveAuthoring.cs", "TlFrameRecorderHost.cs"}
            return {root / base / path for base, path, *_ in rows if base == "libs/tl" and path.startswith(prefix)
                    and path.endswith(".cs") and path[len(prefix):] not in exclude and not path[len(prefix):].startswith("Panel/")}
        if name == "HeldTests":
            return {root / "tests/CurrentAuthoredTests.cs"}
        arm = "stock" if name == "RequestStock" else "fixed"
        return {root / arm / "ColumnsTimelineRequestSystem.cs", root / arm / "ColumnsTimelineStartSystem.cs"}

    def graph_check(self, all_projects):
        expected_names = set(self.m["graphs"]) if all_projects else set(self.m["graphs"]) - {"RequestFixed"}
        found = {p.parent.name: p for p in (self.art / "obj").glob("*/project.assets.json")}
        need(set(found) == expected_names, "GRAPH_PROJECT_CENSUS")
        records = {}
        for name, p in found.items():
            d = json.loads(plain(p).read_text())
            e = self.m["graphs"][name]
            project = d["project"]
            restore = project["restore"]
            project_name = {"HeldTests": TEST_ASM[:-4], "RequestStock": PRODUCT, "RequestFixed": PRODUCT, "StudioTl": "Tl.Unity"}.get(name, name)
            need(pathlib.Path(restore["projectPath"]) == self.project_path(name) and pathlib.Path(restore["projectUniqueName"]) == self.project_path(name)
                 and restore["projectName"] == project_name, "GRAPH_PROJECT_ID")
            need(pathlib.Path(restore["outputPath"]).resolve() == p.parent, "GRAPH_OUTPUT")
            need(len(d["packageFolders"]) == 1 and {pathlib.Path(x) for x in d["packageFolders"]} == {self.s / "packages"}, "GRAPH_PACKAGE_FOLDERS")
            need(pathlib.Path(restore.get("packagesPath", "")) == self.s / "packages", "GRAPH_PACKAGE_PATH")
            need(restore.get("configFilePaths") == [str(self.s / "NuGet.Config")], "GRAPH_CONFIG")
            need(len(restore.get("sources", {})) == 1 and {pathlib.Path(x) for x in restore["sources"]} == {self.feed}, "GRAPH_RESTORE_SOURCE")
            got = {
                "targets": {k: sorted(v) for k, v in d["targets"].items()},
                "libraries": {k: v.get("sha512") for k, v in d["libraries"].items() if v.get("type") == "package"},
                "projects": {k: v.get("path") for k, v in d["libraries"].items() if v.get("type") == "project"},
                "projectReferences": {k: sorted(pathlib.Path(y).relative_to(self.s).as_posix() for y in v.get("projectReferences", {}))
                                      for k, v in restore["frameworks"].items()},
                "frameworkReferences": {k: v.get("frameworkReferences", {}) for k, v in project["frameworks"].items()},
                "downloadDependencies": {k: v.get("downloadDependencies", []) for k, v in project["frameworks"].items()},
            }
            need(all(v.get("type") in ("package", "project") for v in d["libraries"].values()), "GRAPH_LIBRARY_TYPE")
            want = json.loads(json.dumps(e))
            if name == "Frent.Native" and self.pack_case == "identical-installed":
                want["downloadDependencies"]["netstandard2.1"] = []
            need(got == want, "GRAPH_LOGICAL_" + name.upper())
            records[name] = {"sha256": digest(p), "logical": got}
        return records

    def package_check(self):
        need(digest(self.s / "NuGet.Config") == self.config_sha, "NUGET_CONFIG_CHANGED")
        expected = {p["id"] + "/" + p["version"]: p for p in self.m["archives"]}
        cached = {}
        for directory in sorted((self.s / "packages").glob("*/*")):
            need(directory.is_dir() and not directory.is_symlink(), "PACKAGE_CACHE_DIRECTORY")
            key = directory.relative_to(self.s / "packages").as_posix()
            need(key in expected, "PACKAGE_CACHE_EXTRA")
            p = expected[key]
            f = plain(directory / p["file"])
            need(f.stat().st_size == p["bytes"] and digest(f) == p["sha256"], "PACKAGE_CACHE_ARCHIVE")
            need(plain(directory / (p["file"] + ".sha512")).read_text().strip() == p["sha512"], "PACKAGE_CACHE_RAW_HASH")
            meta = json.loads(plain(directory / ".nupkg.metadata").read_text())
            need(meta["contentHash"] == p["nugetContentHash"], "PACKAGE_CACHE_CONTENT_HASH")
            need(pathlib.Path(meta["source"]).resolve() == self.feed, "PACKAGE_CACHE_SOURCE")
            members = inventory(directory)
            members.pop(".nupkg.metadata")
            canonical = "".join(f"{rel}\t{pin[0]}\t{pin[1]}\n" for rel, pin in sorted(members.items()))
            census = [len(members), hashlib.sha256(canonical.encode()).hexdigest()]
            need(census == EXTRACTED_CACHE[key], "PACKAGE_EXTRACTED_CENSUS")
            cached[key] = {"rawSHA256": digest(f), "contentHash": meta["contentHash"], "extracted": census}
        wanted = set(expected)
        if self.pack_case == "identical-installed":
            wanted.remove("netstandard.library.ref/2.1.0")
        need(set(cached) == wanted, "PACKAGE_CACHE_CENSUS")
        for p in self.m["archives"]:
            need(digest(plain(self.feed / p["file"])) == p["sha256"], "FEED_POSTFLIGHT")
        return cached

    def restore(self):
        for name in ("HeldTests", "RequestFixed"):
            self.run("restore-" + name, [self.d, "restore", self.project_path(name), "--configfile", self.s / "NuGet.Config",
                         "--source", self.feed, "--disable-parallel", *self.common()], timeout=240)
            if name == "HeldTests":
                self.graph_check(False)
        graphs = self.graph_check(True)
        packages = self.package_check()
        json_new(self.r / "graphs.json", {"packCase": self.pack_case, "projects": graphs})
        json_new(self.r / "packages.json", {"archives": self.m["archives"], "cache": packages, "packCase": self.pack_case})
        self.graphs, self.pkgs = graphs, packages

    def compile_check(self, log, names):
        expected = set(names)
        got = {}
        csc = self.sdk / "sdk/10.0.403/Roslyn/bincore/csc"
        analyzer = self.art / "bin/Frent.Native.Entities.Generator/release/Frent.Native.Entities.Generator.dll"
        generated_program = self.s / "packages" / self.m["testSDKProgram"]["package"] / self.m["testSDKProgram"]["path"]
        for line in log.read_text(errors="strict").splitlines():
            if str(csc) not in line or "/out:" not in line:
                continue
            raw = line.strip()
            try:
                tokens = shlex.split(raw)
            except ValueError:
                raise Hold("CSC_ARGV")
            need(tokens and tokens[0] == str(csc) and "/noconfig" in tokens and "/optimize+" in tokens and "/optimize-" not in tokens, "CSC_IDENTITY_FLAGS")
            out = [x[5:] for x in tokens if x.startswith("/out:")]
            need(len(out) == 1, "CSC_OUTPUT")
            rel = pathlib.Path(out[0]).resolve()
            if not rel.is_absolute() or self.art not in rel.parents:
                # Relative csc paths are resolved against the uniquely identified project.
                matches = []
                for name in expected:
                    candidate = (self.project_path(name).parent / out[0]).resolve()
                    if (self.art / "obj" / name) in candidate.parents:
                        matches.append((name, candidate))
                need(len(matches) == 1, "CSC_OUTPUT_PATH")
                name, rel = matches[0]
            else:
                matches = [n for n in expected if (self.art / "obj" / n) in rel.parents]
                need(len(matches) == 1, "CSC_OUTPUT_PATH")
                name = matches[0]
            need(name not in got, "CSC_DUPLICATE_PROJECT")
            define = [x.split(":", 1)[1].split(";") for x in tokens if x.startswith("/define:")]
            need(len(define) == 1 and "RELEASE" in define[0] and "DEBUG" not in define[0], "CSC_DEFINES")
            if name.startswith("Request"):
                need("SV_TL_UNITY" in define[0], "CSC_SV_DEFINE")
            if name == "StudioTl":
                need({"TL_ENTITIES", "UNITY_7000_0_OR_NEWER"} <= set(define[0]), "CSC_TL_DEFINES")
            if name == "Frent.Native":
                need("NET10_0" in define[0] and not {"FRENT_NATIVE_CHECKS", "FRENT_SAFETY", "FRENT_BURST"}.intersection(define[0]), "CSC_FRENT_PROFILE")
            actual = []
            gen = []
            desired = self.expected_sources(name)
            need(len(desired) == self.m["projectSourceCounts"][name], "CSC_EXPECTED_SOURCE_CENSUS")
            cwd = self.project_path(name).parent
            for arg in tokens:
                if not arg.endswith(".cs"):
                    continue
                path = (cwd / arg).resolve()
                if path in desired:
                    actual.append(path)
                elif name == "HeldTests" and path == generated_program:
                    need(digest(plain(path)) == self.m["testSDKProgram"]["sha256"], "CSC_TESTSDK_PROGRAM")
                    gen.append(path)
                else:
                    need((self.art / "obj" / name) in path.parents and path.is_file() and
                         (path.name.endswith(".AssemblyInfo.cs") or path.name.endswith(".AssemblyAttributes.cs") or path.name.endswith(".GlobalUsings.g.cs")),
                         "CSC_UNKNOWN_SOURCE")
                    gen.append(path)
            need(set(actual) == desired and len(actual) == len(desired) and len(gen) == len(set(gen)), "CSC_SOURCE_CENSUS")
            obj = self.art / "obj" / name / ("release_net10.0" if name == "Frent.Native" else "release")
            attrs = ".NETStandard,Version=v2.0.AssemblyAttributes.cs" if name == "Frent.Native.Entities.Generator" else ".NETCoreApp,Version=v10.0.AssemblyAttributes.cs"
            expected_generated = {obj / attrs, obj / (name + ".AssemblyInfo.cs")}
            if name in ("StudioTl", "StudioTlCore"):
                expected_generated.add(obj / (name + ".GlobalUsings.g.cs"))
            if name == "HeldTests":
                expected_generated.add(generated_program)
                need(digest(plain(self.s / "packages" / self.m["testSDKProgram"]["package"] / self.m["testSDKProgram"]["targetsPath"])) ==
                     self.m["testSDKProgram"]["targetsSHA256"], "CSC_TESTSDK_TARGET")
            need(set(gen) == expected_generated and len(gen) == len(expected_generated), "CSC_GENERATED_CENSUS")
            for path in gen:
                if path == generated_program:
                    continue
                key = path.relative_to(self.art / "obj").as_posix()
                need(key in GENERATED_PINS and digest(plain(path)) == GENERATED_PINS[key], "CSC_GENERATED_SHA")
            analyzers = [(cwd / x[len("/analyzer:"):]).resolve() for x in tokens if x.startswith("/analyzer:")]
            needs_f = name in {"StudioSvColumns", "StudioTl", "RequestStock", "RequestFixed", "HeldTests"}
            need(analyzers.count(analyzer) == int(needs_f), "CSC_ANALYZER_CENSUS")
            for path in analyzers:
                need(path.is_file() and (self.sdk in path.parents or self.s / "packages" in path.parents or path == analyzer), "CSC_ANALYZER_CUSTODY")
            for arg in tokens:
                if arg.startswith("/analyzerconfig:"):
                    path = (cwd / arg[len("/analyzerconfig:"):]).resolve()
                    need(path.is_file() and (self.sdk in path.parents or self.s / "packages" in path.parents or self.art in path.parents), "CSC_ANALYZER_CONFIG")
            refs = []
            for arg in tokens:
                if arg.startswith("/reference:") or arg.startswith("/r:"):
                    value = arg.split(":", 1)[1]
                    need("=" not in value, "CSC_REFERENCE_ALIAS")
                    path = (cwd / value).resolve()
                    need(path.is_file() and (self.sdk in path.parents or self.s / "packages" in path.parents or self.art in path.parents), "CSC_REFERENCE_CUSTODY")
                    refs.append(path)
            need(len(refs) == len(set(refs)) and refs, "CSC_REFERENCE_CENSUS")
            common_base = {"Frent.Native", "Frent.Native.Entities"}
            project_deps = {
                "Frent.Native": set(), "Frent.Native.Entities": {"Frent.Native"},
                "Frent.Native.Entities.Generator": set(), "StudioSvColumns": common_base,
                "StudioTlCore": common_base, "StudioTl": common_base | {"StudioTlCore"},
                "RequestStock": common_base | {"StudioSvColumns", "StudioTlCore", "StudioTl"},
                "RequestFixed": common_base | {"StudioSvColumns", "StudioTlCore", "StudioTl"},
                "HeldTests": common_base | {"StudioSvColumns", "StudioTlCore", "StudioTl", "RequestStock"},
            }[name]
            assembly_names = {"StudioTl": "Tl.Unity", "RequestStock": PRODUCT, "RequestFixed": PRODUCT}
            desired_refs = {
                self.art / "obj" / project / ("release_net10.0" if project == "Frent.Native" else "release")
                / "ref" / (assembly_names.get(project, project) + ".dll") for project in project_deps
            }
            need({p for p in refs if self.art in p.parents} == desired_refs, "CSC_PROJECT_REFERENCE_CENSUS")
            got[name] = {"sourceCount": len(actual), "sources": sorted(str(p.relative_to(self.s)) for p in actual),
                         "generated": sorted(str(p.relative_to(self.s)) for p in gen), "argvSHA256": hashlib.sha256(raw.encode()).hexdigest(),
                         "compilerSHA256": digest(csc), "analyzerSHA256": digest(analyzer) if needs_f else None,
                         "projectRefs": {str(p.relative_to(self.s)): digest(p) for p in sorted(desired_refs)}}
        need(set(got) == expected, "CSC_PROJECT_CENSUS")
        raw = log.read_text()
        need("Build succeeded." in raw and re.search(r"^\s*0 Warning\(s\)\s*$", raw, re.M) and re.search(r"^\s*0 Error\(s\)\s*$", raw, re.M), "BUILD_SUMMARY")
        return got

    def build(self):
        first = self.run("build-eager", [self.d, "build", self.project_path("HeldTests"), "-c", "Release", "--no-restore", "--disable-build-servers",
                     "-warnaserror", "-v:normal", *self.common()], timeout=600)
        names = set(self.m["projectSourceCounts"]) - {"RequestFixed"}
        one = self.compile_check(first, names)
        before = self.carrier_hashes()
        second = self.run("build-lazy", [self.d, "build", self.project_path("RequestFixed"), "-c", "Release", "--no-restore", "--disable-build-servers",
                     "-warnaserror", "-v:normal", *self.common()], timeout=300)
        two = self.compile_check(second, {"RequestFixed"})
        after = self.carrier_hashes()
        need(before == after, "COMMON_BINARY_CHANGED")
        json_new(self.r / "compiler.json", {"eager": one, "lazy": two})
        need(self.graph_check(True) == self.graphs and self.package_check() == self.pkgs, "BUILD_GRAPH_CHANGED")
        self.source_check()
        return before

    def carrier_hashes(self):
        values = {}
        for asm, (project, config, _env) in COMMON_ASMS.items():
            for suffix in (".dll", ".pdb"):
                path = self.art / "bin" / project / config / (asm + suffix)
                values[str(path.relative_to(self.s))] = digest(plain(path))
            ref = self.art / "obj" / project / config / "ref" / (asm + ".dll")
            values[str(ref.relative_to(self.s))] = digest(plain(ref))
        for name, path in {
            "generator": self.art / "bin/Frent.Native.Entities.Generator/release/Frent.Native.Entities.Generator.dll",
            "generatorpdb": self.art / "bin/Frent.Native.Entities.Generator/release/Frent.Native.Entities.Generator.pdb",
            "testref": self.art / "obj/HeldTests/release/ref/Sv223.CurrentFrentAuthored.Tests.dll",
            "eagerref": self.art / "obj/RequestStock/release/ref/Sv.Columns.Entities.Tl.dll",
            "test": self.art / "bin/HeldTests/release/Sv223.CurrentFrentAuthored.Tests.dll",
            "testpdb": self.art / "bin/HeldTests/release/Sv223.CurrentFrentAuthored.Tests.pdb",
            "eager": self.art / "bin/RequestStock/release/Sv.Columns.Entities.Tl.dll",
            "eagerpdb": self.art / "bin/RequestStock/release/Sv.Columns.Entities.Tl.pdb",
        }.items():
            values[str(path.relative_to(self.s))] = digest(plain(path))
        return values

    def pair(self, common):
        base = self.art / "bin/HeldTests/release"
        image = inventory(base)
        prod = [PRODUCT + ".dll", PRODUCT + ".pdb"]
        for name in prod:
            need(image[name][1] == digest(plain(self.art / "bin/RequestStock/release" / name)), "TEST_EAGER_CARRIER")
        for asm, (project, config, _) in COMMON_ASMS.items():
            for suffix in (".dll", ".pdb"):
                name = asm + suffix
                need(image[name][1] == digest(plain(self.art / "bin" / project / config / name)), "TEST_COMMON_CARRIER")
        need(TEST_ASM in image and TEST_ASM[:-4] + ".pdb" in image, "TEST_IMAGE_CENSUS")
        test_carriers = {
            "NUnit3.TestAdapter.dll": "nunit3testadapter/4.5.0/build/netcoreapp3.1/NUnit3.TestAdapter.dll",
            "nunit.framework.dll": "nunit/3.14.0/lib/netstandard2.0/nunit.framework.dll",
            "testhost.dll": "microsoft.testplatform.testhost/17.8.0/lib/netcoreapp3.1/testhost.dll",
        }
        for name, path in test_carriers.items():
            need(name in image and image[name][1] == digest(plain(self.s / "packages" / path)), "TESTSDK_ADAPTER_CARRIER")
        need(digest(plain(self.art / "bin/RequestFixed/release" / prod[0])) != image[prod[0]][1], "CANDIDATE_IDENTICAL_DLL")
        candidate_outputs = {name: digest(plain(self.art / "bin/RequestFixed/release" / name)) for name in prod}
        candidate_ref = self.art / "obj/RequestFixed/release/ref" / prod[0]
        candidate_ref_sha = digest(plain(candidate_ref))
        images = {}
        results = {}
        profile = {"affinity": sorted(os.sched_getaffinity(0)), "cpuCount": os.cpu_count(), "machine": platform.machine()}
        for arm in ("eager", "lazy"):
            need(profile == {"affinity": sorted(os.sched_getaffinity(0)), "cpuCount": os.cpu_count(), "machine": platform.machine()}, "HOST_CPU_PROFILE")
            dest = self.s / ("run-" + arm)
            shutil.copytree(base, dest, symlinks=False)
            need(inventory(dest) == image, "FRESH_IMAGE_COPY")
            if arm == "lazy":
                for name in prod:
                    shutil.copyfile(plain(self.art / "bin/RequestFixed/release" / name), plain(dest / name))
            expected = inventory(dest)
            need({k: v for k, v in expected.items() if k not in prod} == {k: v for k, v in image.items() if k not in prod}, "IMAGE_UNEXPECTED_DELTA")
            if arm == "lazy":
                for name in prod:
                    need(expected[name][1] == digest(plain(self.art / "bin/RequestFixed/release" / name)), "LAZY_IMAGE_PRODUCT")
            arm_env = dict(self.env)
            arm_env["SV223_LAZY_ENTITY_SNAPSHOT"] = arm
            arm_env["SV223_REQUEST_SHA"] = expected[prod[0]][1]
            for asm, (_, _, env) in COMMON_ASMS.items():
                arm_env[env] = expected[asm + ".dll"][1]
            trace = self.r / (arm + ".hosttrace")
            arm_env["DOTNET_HOST_TRACE"] = "1"
            arm_env["DOTNET_HOST_TRACEFILE"] = str(trace)
            arm_env["DOTNET_HOST_TRACE_VERBOSITY"] = "4"
            result_dir = self.work / ("trx-" + arm)
            result_dir.mkdir()
            log = self.run(arm, [self.d, "vstest", dest / TEST_ASM, "--Logger:trx;LogFileName=authored.trx",
                             "--ResultsDirectory:" + str(result_dir)], cwd=dest, env=arm_env, timeout=240)
            trx = plain(result_dir / "authored.trx")
            need(set(inventory(result_dir)) == {"authored.trx"}, "TRX_CENSUS")
            saved = self.r / (arm + ".trx")
            newfile(saved, trx.read_bytes())
            result = judge_trx(saved, log, dest, arm, self.m["tests"], arm_env)
            runtime_trace(trace, self.sdk, dest)
            result["traceSHA256"] = digest(trace)
            need(inventory(dest) == expected, "RUNTIME_IMAGE_CHANGED")
            need(self.carrier_hashes() == common, "COMMON_BINARY_POSTFLIGHT")
            images[arm] = expected
            results[arm] = result
        need(results["eager"]["nameIds"] == results["lazy"]["nameIds"], "PAIRED_TEST_IDENTITIES")
        need(results["eager"]["runId"] != results["lazy"]["runId"], "PAIRED_RUN_IDS")
        need(not set(results["eager"]["executionIds"]).intersection(results["lazy"]["executionIds"]), "PAIRED_EXECUTION_IDS")
        for arm in ("eager", "lazy"):
            dest = self.s / ("run-" + arm)
            need(inventory(dest) == images[arm], "FINAL_IMAGE_CHANGED")
            need(digest(self.r / (arm + ".trx")) == results[arm]["trxSHA256"] and digest(self.r / (arm + ".log")) == results[arm]["logSHA256"]
                 and digest(self.r / (arm + ".hosttrace")) == results[arm]["traceSHA256"], "FINAL_RAW_CHANGED")
        need(inventory(base) == image and self.carrier_hashes() == common, "FINAL_COMMON_CHANGED")
        need(candidate_outputs == {name: digest(plain(self.art / "bin/RequestFixed/release" / name)) for name in prod}
             and digest(plain(candidate_ref)) == candidate_ref_sha, "FINAL_CANDIDATE_CHANGED")
        need(profile == {"affinity": sorted(os.sched_getaffinity(0)), "cpuCount": os.cpu_count(), "machine": platform.machine()}, "FINAL_HOST_CPU_PROFILE")
        json_new(self.r / "carriers.json", {"sharedFreshOutputs": common, "baseImage": image, "arms": images,
                                             "candidateOutputs": candidate_outputs, "candidateRefSHA256": candidate_ref_sha, "profile": profile})
        return results

    def execute(self):
        self.input_check()
        self.prepare_sources()
        self.sdk_setup()
        self.archives()
        self.restore()
        common = self.build()
        results = self.pair(common)
        self.source_check()
        self.sdk_validate()
        need(self.installed_pack() == self.pack_case, "FINAL_SDK_PACK_CHANGED")
        need(self.graph_check(True) == self.graphs and self.package_check() == self.pkgs, "FINAL_GRAPH_CHANGED")
        after = resource(self.s, count=True)
        return {"status": "PASS", "scope": "FRent portable source-linked only; no native Unity, timing, leak closure or release",
                "manifestSHA256": MANIFEST_SHA, "packCase": self.pack_case, "tests": results, "steps": self.steps,
                "resources": after, "expectedRetainedDelta": {"eagerBlocks": 15, "eagerBytes": 7680, "lazyBlocks": 12, "lazyBytes": 5376}}

def parse_tree(raw):
    rows = {}
    for row in raw.split(b"\0"):
        if not row:
            continue
        head, path = row.split(b"\t", 1)
        mode, typ, sha = head.decode().split(" ")
        path = path.decode("utf-8")
        safe_relative(path)
        need(path not in rows and re.fullmatch(r"[a-f0-9]{40}", sha) is not None, "GIT_TREE_ROW")
        rows[path] = (mode, typ, sha)
    return rows

def tree_hash(rows):
    root = {}
    for name, row in rows.items():
        cur = root
        parts = name.split("/")
        for part in parts[:-1]:
            cur = cur.setdefault(part, {})
        need(parts[-1] not in cur, "GIT_TREE_DUPLICATE")
        cur[parts[-1]] = row
    def rec(node):
        out = bytearray()
        for name, value in sorted(node.items(), key=lambda x: (x[0] + ("/" if isinstance(x[1], dict) else "")).encode()):
            mode, sha = ("40000", rec(value)) if isinstance(value, dict) else (value[0], value[2])
            out += mode.encode() + b" " + name.encode() + b"\0" + bytes.fromhex(sha)
        return hashlib.sha1(b"tree " + str(len(out)).encode() + b"\0" + out).hexdigest()
    return rec(root)

def test_lines(tests, arm, env):
    lines = {}
    for name in tests["names"][:2]:
        flag = "False" if name.endswith("(False)") else "True"
        lines[name] = [f"SV223_CURRENT_AUTHORED highFirst={flag} scheduled=4 host-and-masks-pass managed-probes-zero"]
    new = ["SV223_LAZY_FRENT_CONTROL 1 28 0 0"]
    for phase, starts, stops, quiet in tests["phases"]:
        blocks, count = (2, 768) if arm == "lazy" and quiet else (3, 1536)
        new.append(f"SV223_LAZY_FRENT_RETAINED arm={arm} phase={phase} actors=96 tailOrdinal=95 blocks={blocks} bytes={count} starts={starts} stops={stops}")
    new.append("SV223_LAZY_FRENT_CASE all-owner-order-and-retained-delta-controls-pass")
    lines[tests["names"][2]] = new
    load = [f"SV223_CURRENT_LOADED {PRODUCT} {env['SV223_REQUEST_SHA']}"] * 2
    load += [f"SV223_CURRENT_LOADED {name} {env[spec[2]]}" for name, spec in COMMON_ASMS.items()]
    return lines, collections.Counter(load)

def strip_setup(lines, allowed):
    used = collections.Counter(x for x in lines if x.startswith("SV223_CURRENT_LOADED "))
    need(not used or used == allowed, "LOADED_MARKER_INCOMPLETE_OR_UNEXPECTED")
    return [x for x in lines if not x.startswith("SV223_CURRENT_LOADED ")]

def judge_trx(path, log, host, arm, tests, env):
    root = ET.parse(path).getroot()
    need(root.tag == "{"+NS["t"]+"}TestRun", "TRX_ROOT")
    runid = root.get("id")
    need(str(uuid.UUID(runid)) == runid and uuid.UUID(runid).int != 0, "TRX_RUN_ID")
    def tags(node):
        return [x.tag for x in node]
    def expanded(names):
        return ["{" + NS["t"] + "}" + x for x in names]
    need(tags(root) == expanded(["Times", "TestSettings", "Results", "TestDefinitions", "TestEntries", "TestLists", "ResultSummary"]), "TRX_ROOT_CHILDREN")
    def many(parent, name):
        return root.findall(f"t:{parent}/t:{name}", NS)
    rs, ds, es = many("Results", "UnitTestResult"), many("TestDefinitions", "UnitTest"), many("TestEntries", "TestEntry")
    need(len(rs) == len(ds) == len(es) == 3, "TRX_ROWS")
    summary = root.find("t:ResultSummary", NS)
    need(summary is not None and summary.get("outcome") == "Completed" and tags(summary) == expanded(["Counters", "Output", "RunInfos"]), "TRX_SUMMARY")
    counters = summary.find("t:Counters", NS)
    counter_keys = {"total", "executed", "passed", "failed", "error", "timeout", "aborted", "inconclusive", "passedButRunAborted",
                    "notRunnable", "notExecuted", "disconnected", "warning", "completed", "inProgress", "pending"}
    need(counters is not None and set(counters.attrib) == counter_keys and all(counters.get(k) == "3" for k in ("total", "executed", "passed"))
         and all(v == "0" for k, v in counters.attrib.items() if k not in ("total", "executed", "passed")), "TRX_COUNTERS")
    expected, setup = test_lines(tests, arm, env)
    observed = {}
    row_blocks = []
    seen_setup = collections.Counter()
    names, ids, executions = set(), set(), set()
    old_ids = {"AuthoredBindingRetirementAndScheduledLaneWritesKeepExactHistory(False)": "c317eb34-6226-b5df-70d4-c14c87195da9",
               "AuthoredBindingRetirementAndScheduledLaneWritesKeepExactHistory(True)": "867efdd7-2835-6eae-58bd-248e006d41a3"}
    def bykey(rows, name):
        pairs = {}
        for e in rows:
            key = e.get(name)
            need(key not in pairs and str(uuid.UUID(key)) == key and uuid.UUID(key).int != 0, "TRX_DUPLICATE_ID")
            pairs[key] = e
        return pairs
    defs, entries = bykey(ds, "id"), bykey(es, "testId")
    lists = many("TestLists", "TestList")
    list_ids = {x.get("id") for x in lists}
    need(len(lists) == len(list_ids) == 2 and all(str(uuid.UUID(x)) == x and uuid.UUID(x).int != 0 for x in list_ids), "TRX_TEST_LISTS")
    for row in rs:
        name, tid, eid = row.get("testName"), row.get("testId"), row.get("executionId")
        need(name in expected and name not in names and tid in defs and tid in entries and tid not in ids
             and eid not in executions and str(uuid.UUID(eid)) == eid and uuid.UUID(eid).int != 0 and row.get("outcome") == "Passed"
             and row.get("relativeResultsDirectory") == eid and row.get("testType") == "13cdc9d9-ddb5-4fa4-a97d-d965ccfc6d4b"
             and tags(row) == expanded(["Output"]), "TRX_CASE")
        need(name not in old_ids or tid == old_ids[name], "TRX_STABLE_OLD_ID")
        names.add(name); ids.add(tid); executions.add(eid)
        d, entry = defs[tid], entries[tid]
        ex = d.find("t:Execution", NS)
        method = d.find("t:TestMethod", NS)
        test_list = row.get("testListId")
        need(d.get("name") == name and tags(d) == expanded(["Execution", "TestMethod"]) and not tags(entry)
             and ex is not None and ex.get("id") == eid and entry.get("executionId") == eid
             and entry.get("testListId") == test_list and test_list in list_ids, "TRX_JOIN")
        need(method is not None and method.get("className") == tests["class"] and method.get("name") == name
             and method.get("adapterTypeName") == tests["adapter"] and pathlib.Path(method.get("codeBase")) == host / TEST_ASM
             and d.get("storage") == str(host / TEST_ASM).lower(), "TRX_TEST_METHOD")
        output = row.find("t:Output", NS)
        need(output is not None and tags(output) == expanded(["StdOut"]), "TRX_OUTPUT_SHAPE")
        stdout = output.findtext("t:StdOut", default="", namespaces=NS)
        whole = [x for x in stdout.splitlines() if x.strip()]
        lines = strip_setup(whole, setup)
        seen_setup.update(x for x in whole if x.startswith("SV223_CURRENT_LOADED "))
        row_blocks.append(tuple(whole))
        need(lines == expected[name], "TRX_CASE_MARKERS")
        observed[name] = tid
    need(names == set(expected) and (not seen_setup or seen_setup == setup), "TRX_NAME_OR_SETUP_CENSUS")
    need(tags(summary.find("t:Output", NS)) == expanded(["StdOut"]), "TRX_SUMMARY_ERROR")
    summary_text = summary.findtext("t:Output/t:StdOut", default="", namespaces=NS)
    need(summary_text.splitlines() == [
        f"NUnit Adapter {tests['adapterVersion']}: Test execution started",
        f"Running all tests in {host / TEST_ASM}",
        "   NUnit3TestExecutor discovered 3 of 3 NUnit test cases using Current Discovery mode, Non-Explicit run",
        f"NUnit Adapter {tests['adapterVersion']}: Test execution complete",
    ], "TRX_ADAPTER_DISCOVERY")
    infos = []
    for info in summary.findall("t:RunInfos/t:RunInfo", NS):
        need(info.get("outcome") == "Warning" and tags(info) == expanded(["Text"]), "TRX_UNEXPECTED_RUNINFO")
        infos.append(tuple(x for x in info.findtext("t:Text", default="", namespaces=NS).splitlines() if x.strip()))
    need(collections.Counter(infos) == collections.Counter(row_blocks), "TRX_RUNINFO_MARKERS")
    raw = log.read_text()
    console = [x for x in raw.splitlines() if x.strip()]
    fixed = {"VSTest version 18.7.0 (x64)", "Starting test execution, please wait...", "A total of 1 test files matched the specified pattern.",
             "Results File: " + str(host.parent / "work" / ("trx-" + arm) / "authored.trx")}
    need(all(console.count(x) == 1 for x in fixed), "VSTEST_SELECTION_AND_RESULT")
    summaries = [x for x in console if re.fullmatch(r"Passed!\s+- Failed:\s+0,\s+Passed:\s+3,\s+Skipped:\s+0,\s+Total:\s+3, Duration: .+ - Sv223\.CurrentFrentAuthored\.Tests\.dll \(net10\.0\)", x)]
    need(len(summaries) == 1, "VSTEST_SUMMARY")
    other = [x for x in console if x not in fixed and x != summaries[0]]
    need(collections.Counter(strip_setup(other, setup)) == collections.Counter(x for v in expected.values() for x in v), "VSTEST_CONSOLE_MARKERS")
    return {"runId": runid, "nameIds": observed, "executionIds": sorted(executions), "passed": 3,
            "trxSHA256": digest(path), "logSHA256": digest(log), "loadedAssertionProfile": "fixture OneTimeSetUp checks exact fresh paths and SHA; no claim that setup stdout is emitted"}

def runtime_trace(path, sdk, host):
    need(plain(path).stat().st_size <= LOG_MAX, "HOSTTRACE_LIMIT")
    text = path.read_text(errors="strict")
    found = set(re.findall(r"Chose FX version \[([^\]\r\n]+)\]", text))
    want = str(sdk / "shared/Microsoft.NETCore.App/10.0.14")
    need(found == {want}, "HOSTTRACE_RUNTIME")
    lines = text.splitlines()
    sdk_dir = sdk / "sdk/10.0.403"
    expected = [(sdk_dir, "dotnet"), (sdk_dir, "vstest.console"), (host, "testhost")]
    launches = [line for line in lines if line.startswith("Launch host:")]
    args = [line for line in lines if line.startswith("-- arguments_t:")]
    need(len(launches) == len(args) == 3, "HOSTTRACE_PROCESS_CENSUS")
    for i, (directory, stem) in enumerate(expected):
        app = str(directory / (stem + ".dll"))
        deps = (TEST_ASM[:-4] if stem == "testhost" else stem) + ".deps.json"
        managed = f"-- arguments_t: app_root='{directory}/' deps='{directory / deps}' mgd_app='{app}'"
        need(args[i] == managed and launches[i].startswith(f"Launch host: {sdk / 'dotnet'}, app: {app}, argc: "), "HOSTTRACE_PROCESS_TARGET")
        need(lines.index(args[i]) < lines.index(launches[i]), "HOSTTRACE_PROCESS_ORDER")
    need(all(str(host / TEST_ASM) + "," in command for command in launches[:2]), "HOSTTRACE_TEST_IMAGE")
    need([line for line in lines if line.startswith("App path:")] == [f"App path: [{sdk / 'dotnet.dll'}]"] * 3, "HOSTTRACE_SDK_ENTRY")
    need([line for line in lines if line.startswith("Chose FX version [")] == [f"Chose FX version [{want}]"] * 3, "HOSTTRACE_FX_CENSUS")
    for name in ("testhost.dll", PRODUCT + ".dll"):
        entries = [line.split(", AssemblyVersion:", 1)[0] for line in lines
                   if line.startswith("Adding tpa entry: ") and line.split(", AssemblyVersion:", 1)[0].endswith("/" + name)]
        need(entries == ["Adding tpa entry: " + str(host / name)], "HOSTTRACE_TESTHOST")

def preflight_inputs(inputs):
    need(inputs.is_dir() and inputs.resolve() == inputs and not inputs.is_symlink(), "INPUT_DIR")
    m = plain(inputs / "manifest.json")
    need(digest(m) == MANIFEST_SHA, "MANIFEST_PIN")
    manifest = json.loads(m.read_text())
    need(manifest["version"] == 1 and len(manifest["sources"]) == 268 and len(manifest["archives"]) == 27, "MANIFEST_CENSUS")
    for name, pin in manifest["inputs"].items():
        check_bytes(plain(inputs / name).read_bytes(), pin, "INPUT")
    return manifest

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--inputs", required=True, type=pathlib.Path)
    parser.add_argument("--stage", required=True, type=pathlib.Path)
    args = parser.parse_args()
    need(platform.system() == "Linux" and platform.machine() == "x86_64" and os.getuid() != 0, "HOST_PROFILE")
    inputs = args.inputs.absolute()
    stage = args.stage.absolute()
    need(inputs.resolve() == inputs and stage.parent.resolve() == stage.parent and stage.parent.is_dir()
         and stage.parent.stat().st_uid == os.getuid() and not stage.exists() and not stage.is_symlink()
         and stage != inputs and inputs not in stage.parents and stage not in inputs.parents, "FRESH_STAGE")
    for parent in (stage.parent, *stage.parent.parents):
        for filename in ("Directory.Build.props", "Directory.Build.targets", "Directory.Packages.props", "global.json", ".editorconfig", ".globalconfig", "MSBuild.rsp"):
            p = parent / filename
            need(not p.exists() and not p.is_symlink(), "ANCESTOR_BUILD_INPUT")
    manifest = preflight_inputs(inputs)
    stage.mkdir(mode=0o700)
    controller = Controller(inputs, stage, manifest)
    try:
        result = controller.execute()
        not_interrupted()
        pending = controller.r / "verdict.pending"
        durable_json(pending, result)
        not_interrupted()
        print("SV223_FRESH_READY eager=3/3 lazy=3/3 quiet=3/1536-to-2/768 each edge=3/1536 both portable-only", flush=True)
        not_interrupted()
        os.replace(pending, controller.r / "verdict.json")
        sync_directory(controller.r)
        not_interrupted()
    except BaseException as e:
        code = str(e) if isinstance(e, Hold) and re.fullmatch(r"[A-Z0-9_.-]+", str(e)) else type(e).__name__
        terminal = controller.r / "verdict.json"
        hold = {"status": "HOLD", "reason": code, "steps": controller.steps, "signalsReceived": INTERRUPTED}
        if not terminal.exists():
            durable_json(terminal, hold)
        else:
            revised = controller.r / "verdict.hold.pending"
            durable_json(revised, hold)
            os.replace(revised, terminal)
            sync_directory(controller.r)
        print("SV223_FRESH_HOLD " + code, flush=True)
        if isinstance(e, KeyboardInterrupt):
            return 130
        return 1
    return 0

if __name__ == "__main__":
    for sig in (signal.SIGINT, signal.SIGTERM):
        signal.signal(sig, interrupt)
    try:
        sys.exit(main())
    except Hold as e:
        print("SV223_FRESH_HOLD " + str(e), flush=True)
        sys.exit(1)
