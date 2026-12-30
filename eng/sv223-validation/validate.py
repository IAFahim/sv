#!/usr/bin/env python3
import hashlib
import json
import math
import os
from pathlib import Path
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
OVERLAY = "cf61c7f1e7df4e2d12b6fb7fe1b4cc2c28e9e629"
OVERLAY_SHA = "73e9d41e6cc5cb399b1b8fc8781bad6c0e599fa87e45825c4b62fb4b519e95bd"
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
REGISTRY = {"com.unity.entities": "7.0.0", "com.unity.burst": "2.0.0",
            "com.unity.collections": "7.0.0"}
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
                (row["sid"] not in live_sessions and not observed_exact) or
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

    def external_quiet(self, out, root, periodic):
        own, issues, table = self.scan()
        need(not issues, "; ".join(issues))
        external = [row for pid, row in table.items() if pid not in own and pid != os.getpid()]
        competing = sorted({r["comm"] for r in external if r["state"] != "Z" and COMPETING.match(r["comm"])})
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
                                     if pid not in rows and r["state"] != "Z" and COMPETING.match(r["comm"])})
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
                                     if pid not in rows and r["state"] != "Z" and COMPETING.match(r["comm"])})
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
    need(root.is_dir() and not root.is_symlink(), f"checkout missing: {root.name}")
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
    need(path.is_file() and path.stat().st_size > 0, f"missing log: {path.name}")
    need(not DIAGNOSTIC.search(path.read_text(encoding="utf-8", errors="replace")),
         f"C#/Burst diagnostic: {path.name}")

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
                        if row["pid"] != os.getpid() and row["state"] != "Z" and COMPETING.match(row["comm"])})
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

def package_fingerprints(probe):
    found = {}
    cache = probe / "Library/PackageCache"
    for name, version in REGISTRY.items():
        matches = sorted(p for p in cache.glob(name + "@*") if p.is_dir())
        need(len(matches) == 1, f"wrong resolved package count: {name}")
        folder = matches[0]
        meta = read_json(folder / "package.json")
        need(meta.get("name") == name and meta.get("version") == version,
             f"wrong resolved package version: {name}")
        h = hashlib.sha256()
        count = 0
        for p in sorted(folder.rglob("*")):
            need(not p.is_symlink(), f"unexpected package symlink: {name}")
            if p.is_file():
                h.update(p.relative_to(folder).as_posix().encode("utf-8") + b"\0")
                h.update(bytes.fromhex(sha(p)))
                count += 1
        need(count > 0, f"empty installed package: {name}")
        found[name] = {"version": version, "files": count, "tree_sha256": h.hexdigest()}
    return found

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

def stock_red(path, exitcode):
    need(exitcode != 0, "stock red exit was successful")
    cases = xml_cases(path, 0, 2)
    expected = {TEST_PREFIX + RED + "(False)", TEST_PREFIX + RED + "(True)"}
    need(set(cases) == expected, "wrong stock red cases")
    for name, node in cases.items():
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
    return sorted(cases)

def positive(path, exitcode):
    need(exitcode == 0, "stock positive control exit failed")
    cases = xml_cases(path, 2, 0)
    need(set(cases) == {TEST_PREFIX + x for x in CONTROLS} and
         all(c.get("result") == "Passed" for c in cases.values()), "wrong stock positive controls")
    return sorted(cases)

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

def parse_cost(xml, variant, case, mode, code):
    need(code == 0, "cost fixture exit failed")
    cases = xml_cases(xml, 1, 0)
    name = TEST_PREFIX + "PrivateMatchedRequestCost"
    need(set(cases) == {name} and cases[name].get("result") == "Passed", "wrong cost case")
    lines = [s.strip() for s in cases[name].findtext("output", "").splitlines()
             if s.strip().startswith("SV-REQUEST-COST ")]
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
        samples[p][i] = (ticks, gc)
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
        measured[p] = {"ticks": values, "payload": payload, "digest": PINS[p]}
    return setup, measured

def tls_log(log):
    text = log.read_text(encoding="utf-8", errors="replace")
    need("[ALLOC_TEMP_TLS]" in text and "[ALLOC_TEMP_MAIN]" in text, "no actual TLS shutdown report")
    section = text.split("[ALLOC_TEMP_MAIN]", 1)[1]
    section = re.split(r"\n\s*\[ALLOC_", section, maxsplit=1)[0]
    need(all(token in section for token in ("Initial Block Size", "Current Block Size",
                                              "Peak Allocated Bytes", "Overflow Count")),
         "incomplete main TLS shutdown report")
    return "[ALLOC_TEMP_MAIN]" + section

class Gate:
    def __init__(self):
        self.name = os.environ["SV_COST_RUN"]
        need(re.fullmatch(r"sv223-cost-\d+-1", self.name), "wrong run prefix")
        self.root = Path(os.environ["GITHUB_WORKSPACE"]) / self.name
        self.scratch = Path(os.environ["RUNNER_TEMP"]) / self.name
        self.out = self.scratch / "out"
        self.ctrl = self.root / "controller"
        self.tl = self.root / "tl"
        self.sources = {x: self.root / x for x in ("stock", "snapshot", "direct")}
        self.probes = {x: self.scratch / ("probe-" + x) for x in ("stock-red", "stock", "snapshot", "direct")}
        self.unity = Path("/home/i/Unity/Hub/Editor/7000.0.0b2/Editor/Unity")
        self.unity_identity = None
        self.deadline = time.monotonic() + 300 * 60
        self.completed = []
        self.host = None
        self.occupancies = {}
        self.graph = None
        self.prepared = {}
        self.timings = {}
        self.state("STARTED")

    def state(self, status, **extra):
        write_json(self.out / "status.json", {"status": status, "completed": self.completed,
                                            "qualification": "HOLD: no attributable request-native Temp peak",
                                            **extra})

    def budget(self):
        check_cancel()
        seconds = int(self.deadline - time.monotonic())
        need(seconds >= 900, "workload time budget exhausted; partial evidence retained")
        return min(900, seconds - 30)

    def clean_env(self, **values):
        env = {k: v for k, v in os.environ.items() if not k.startswith(("SV_", "TL_ROOT", "TL_UNITY_ROOT"))}
        env.update(values)
        return env

    def command(self, args, log, env=None, cwd=None):
        need(not log.exists(), f"output already exists: {log.name}")
        timeout = self.budget()
        with log.open("wb") as f:
            proc = subprocess.Popen([str(x) for x in args], cwd=cwd, env=env,
                                    stdout=f, stderr=subprocess.STDOUT, start_new_session=True)
            session = OwnSession(proc, args[0], self.unity, self.unity_identity, self.root, self.scratch,
                                 self.out / "process-ownership.jsonl", log.parent.name + "/" + log.name)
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
                        if remaining <= 0:
                            log.with_suffix(".timeout").write_text(f"{timeout} seconds\n")
                            raise RuntimeError(f"bounded own session timeout: {log.name}")
                        # Observe new descendant sessions at the one-second wait cadence,
                        # even while parent is still live; full reserve/quiet every ten.
                        if time.monotonic() >= next_monitor:
                            session.external_quiet(self.out, self.root, periodic=True)
                            next_monitor = time.monotonic() + 10
                        else:
                            _, issues, _ = session.scan()
                            need(not issues, "; ".join(issues))
                        try:
                            code = proc.wait(timeout=min(1, remaining))
                            break
                        except subprocess.TimeoutExpired:
                            pass
                    check_cancel()
                except BaseException:
                    session.cleanup(abort=True, grace=3 if CANCEL_SIGNAL is not None else 30)
                    raise
                session.cleanup(abort=False, grace=5)
                check_cancel()
            finally:
                session.close()
        log.with_suffix(log.suffix + ".exit").write_text(str(code) + "\n")
        return code

    def preflight(self):
        need(os.environ.get("RUNNER_NAME") == "sv-unity-local-linux" and
             os.environ.get("RUNNER_OS") == "Linux" and os.environ.get("RUNNER_ARCH") == "X64",
             "not the verified runner route")
        need(os.environ.get("ACTIONS_RUNNER_HOOK_JOB_STARTED") == "/home/i/actions-runners/hooks/job-started.sh" and
             os.environ.get("ACTIONS_RUNNER_HOOK_JOB_COMPLETED") == "/home/i/actions-runners/hooks/job-completed.sh",
             "admin hook route is not exposed/matching; do not bypass or read hook files")
        need(hasattr(os, "pidfd_open") and hasattr(signal, "pidfd_send_signal"), "Linux PIDFD API unavailable")
        fd = os.pidfd_open(os.getpid(), 0)
        try:
            signal.pidfd_send_signal(fd, 0, None, 0)
        finally:
            os.close(fd)
        need(len(os.sched_getaffinity(0)) == 32, "not the verified processor count")
        need(self.unity.is_file() and os.access(self.unity, os.X_OK), "exact b2 executable unavailable")
        editor_sha = sha(self.unity)
        need(editor_sha == "ba421d3d57c0ab685058cada8675e8685f3a678f76e29df07f1fee0bd101b4d0",
             "actual previously verified b2 executable SHA changed")
        editor_st = self.unity.stat()
        self.unity_identity = (self.unity.resolve(), editor_st.st_dev, editor_st.st_ino)
        need(self.root.is_dir() and self.scratch.is_dir() and self.out.is_dir(), "missing owned roots")
        write_json(self.out / "preflight.json", {
            "runner": os.environ["RUNNER_NAME"], "os": os.environ["RUNNER_OS"],
            "arch": os.environ["RUNNER_ARCH"], "hook_route": "matches prior administrator hooks",
            "unity_binary_sha256": editor_sha, "unity_real_path": str(self.unity_identity[0]),
            "unity_executable_dev": self.unity_identity[1], "unity_executable_inode": self.unity_identity[2],
            "processors": len(os.sched_getaffinity(0)),
            "resources": capacities(self.out, self.root, initial=True)})
        quiet(self.out, self.root, "preflight-version")
        version = self.out / "unity-version.txt"
        code = self.command([self.unity, "-version"], version)
        need(code == 0 and re.search(r"\b7000\.0\.0b2\b", version.read_text()), "wrong actual Editor version")
        info = {}
        info["stock_tree"] = require_checkout(self.sources["stock"], BASE, BASE_TREE)
        info["snapshot_tree"] = require_checkout(self.sources["snapshot"], BASE, BASE_TREE)
        info["direct_tree"] = require_checkout(self.sources["direct"], DIRECT, DIRECT_TREE)
        info["history_tree"] = require_checkout(self.root / "history", HISTORY)
        info["tl_tree"] = require_checkout(self.tl, TL)
        old, new = entries(self.sources["stock"]), entries(self.sources["direct"])
        changed = {p for p in old.keys() | new.keys() if old.get(p) != new.get(p)}
        need(changed == {PRODUCT, FIXTURE}, "source trees differ beyond reviewed product/fixture")
        need(entries(self.sources["snapshot"]) == old, "snapshot checkout is not stock")
        overlay = self.ctrl / "eng/sv223-validation/ColumnsTimelineStartTests.cs"
        need(blob(self.ctrl, overlay) == OVERLAY and sha(overlay) == OVERLAY_SHA, "overlay identity differs")
        source = self.root / "history" / PRODUCT
        need(blob(self.root / "history", source) == BLOBS["snapshot"], "wrong historical source blob")
        for variant, sv in self.sources.items():
            seen = blob(sv, sv / PRODUCT)
            need(seen == (BLOBS["direct"] if variant == "direct" else BLOBS["stock"]), "wrong initial product")
            if variant == "direct":
                need(blob(sv, sv / FIXTURE) == "7d9e3e4403f4e26dd6b33637bd6a406c6b7e6a6c",
                     "wrong permanent fixture")
            if variant == "snapshot":
                shutil.copyfile(source, sv / PRODUCT)
            shutil.copyfile(overlay, sv / FIXTURE)
            self.source_check(variant)
            info[variant + "_product"] = blob(sv, sv / PRODUCT)
            info[variant + "_fixture"] = blob(sv, sv / FIXTURE)
        write_json(self.out / "source-identities.json", info)

    def source_check(self, variant):
        sv = self.sources[variant]
        expected = [" M " + FIXTURE] + ([" M " + PRODUCT] if variant == "snapshot" else [])
        need(sorted(git(sv, "status", "--porcelain=v1", "--untracked-files=all").splitlines()) == sorted(expected),
             f"unexpected source changes: {variant}")
        head, tree = (DIRECT, DIRECT_TREE) if variant == "direct" else (BASE, BASE_TREE)
        need(git(sv, "rev-parse", "HEAD").strip() == head and
             git(sv, "rev-parse", "HEAD^{tree}").strip() == tree, "source head/tree drift")
        need(blob(sv, sv / PRODUCT) == BLOBS[variant] and blob(sv, sv / FIXTURE) == OVERLAY and
             sha(sv / FIXTURE) == OVERLAY_SHA, f"source bytes drift: {variant}")
        need(blob(sv, sv / "eng/unity-columns-ci.sh") == "13f83a339588b277277cbee457068f63ae9852aa" and
             blob(sv, sv / "eng/tl-plain.stamp") == "2eecfea2fe5e2fcc79a08f6abdbcdcfba65ffed7" and
             blob(sv, sv / "eng/unity-columns/SvColumnsMenuProbe.cs") == "b367aa4ae5089cb2c429121f6e40a27bff9f7397",
             "harness/menu/TL stamp drift")
        need(not git(self.tl, "status", "--porcelain", "--untracked-files=all") and
             git(self.tl, "rev-parse", "HEAD").strip() == TL, "TL source drift")

    def prepare(self, key):
        variant = "stock" if key == "stock-red" else key
        sv, probe = self.sources[variant], self.probes[key]
        require_new(probe)
        dest = self.out / ("setup-" + key)
        require_new(dest)
        dest.mkdir()
        self.state("PREPARING", current=key)
        self.source_check(variant)
        quiet(self.out, self.root, "prepare-" + key)
        env = self.clean_env(TL_UNITY_ROOT=str(self.tl), UNITY=str(self.unity),
                             SV_WITH_TL="1", SV_COLUMNS_PROBE=str(probe),
                             SV_UNITY_OUT=str(dest / "prepare"), SV_UNITY_STEPS="compile")
        code = self.command(["bash", "eng/unity-columns-ci.sh"], dest / "setup.log", env=env, cwd=sv)
        need(code == 0 and "compile exit=0 errorCS=0 warningCS=0 errorBC=0" in
             (dest / "setup.log").read_text(), "official isolated compile/setup failed")
        no_diagnostics(dest / "prepare/compile.log")
        need((probe / "ProjectSettings/ProjectVersion.txt").is_file() and
             (probe / "Library").is_dir() and (dest / "prepare/create.log").is_file(),
             "fresh probe was not created")
        menu = probe / "Assets/SvColumnsMenuProbe"
        require_new(menu)
        editor = menu / "Editor"
        editor.mkdir(parents=True)
        desired = sv / "eng/unity-columns/SvColumnsMenuProbe.cs"
        shutil.copyfile(desired, editor / desired.name)
        need(sha(desired) == sha(editor / desired.name), "menu helper differs")
        for method, status in (("Generate", "generated"), ("RequireReady", "ready")):
            log = dest / ("menu-" + status + ".log")
            quiet(self.out, self.root, "menu-" + key + "-" + status)
            code = self.command([self.unity, "-batchmode", "-nographics", "-quit", "-projectPath",
                                 probe, "-executeMethod", "SvColumnsMenuProbe." + method, "-logFile", log],
                                dest / ("menu-" + status + "-cli.log"))
            need(code == 0 and re.search(r"SV-MENU-PROBE " + status + r" count=2\b", log.read_text()),
                 "actual menu helper preflight failed")
            no_diagnostics(log)
        manifest = probe / "Packages/manifest.json"
        lock = probe / "Packages/packages-lock.json"
        norm = [normalized(read_json(p), sv, self.tl) for p in (manifest, lock)]
        need(norm[1]["dependencies"]["com.unity.entities"]["version"] == "7.0.0", "bad Entities lock")
        for name, version in REGISTRY.items():
            need(norm[1]["dependencies"][name]["version"] == version, f"bad package lock: {name}")
        package = package_fingerprints(probe)
        graph = {"manifest_lock": norm, "registry": package}
        if self.graph is None:
            self.graph = graph
        need(graph == self.graph, "installed project dependency graph differs between arms")
        for p in (manifest, lock):
            shutil.copyfile(p, dest / p.name)
        write_json(dest / "graph.json", graph)
        self.prepared[key] = (sha(manifest), sha(lock), sha(editor / desired.name), package)
        self.check_probe(key)
        self.completed.append("prepare-" + key)
        self.state("PREPARED", current=key)

    def check_probe(self, key, thorough=False):
        variant = "stock" if key == "stock-red" else key
        self.source_check(variant)
        probe = self.probes[key]
        manifest, lock, menu, package = self.prepared[key]
        need(sha(probe / "Packages/manifest.json") == manifest and
             sha(probe / "Packages/packages-lock.json") == lock and
             sha(probe / "Assets/SvColumnsMenuProbe/Editor/SvColumnsMenuProbe.cs") == menu and
             (probe / "sv-ci.state").read_text().strip() == TL + " done" and
             (probe / "Library").is_dir(), f"prepared project graph drift: {key}")
        if thorough:
            need(package_fingerprints(probe) == package, f"registry package bytes drift: {key}")

    def filtered(self, key, label, selector, variant=None, case=None, mode=None):
        need(key in self.prepared, "project not prepared")
        self.check_probe(key)
        quiet(self.out, self.root, label)
        folder = self.out / label
        require_new(folder)
        folder.mkdir()
        self.state("RUNNING", current=label)
        log, xml = folder / "editor.log", folder / "results.xml"
        args = [self.unity, "-batchmode", "-nographics"]
        if mode == "profile":
            args += ["-log-memory-performance-stats"]
        args += ["-projectPath", self.probes[key], "-runTests", "-testPlatform", "EditMode",
                 "-testFilter", selector, "-testResults", xml, "-logFile", log]
        env = self.clean_env()
        if variant is not None:
            env.update(SV_REQUEST_COST_VARIANT=variant, SV_REQUEST_COST_CASE=case, SV_REQUEST_COST_MODE=mode)
        code = self.command(args, folder / "cli.log", env=env)
        no_diagnostics(log)
        self.check_probe(key)
        return folder, xml, log, code

    def stock(self):
        self.prepare("stock-red")
        folder, xml, log, code = self.filtered("stock-red", "stock-red", ".*" + RED + ".*")
        write_json(folder / "verified.json", {"actual_expected_red": stock_red(xml, code)})
        self.completed.append("stock-red")
        self.state("STOCK_RED_VERIFIED")
        folder, xml, log, code = self.filtered("stock-red", "stock-controls", ".*(" + "|".join(CONTROLS) + ").*")
        write_json(folder / "verified.json", {"actual_passes": positive(xml, code)})
        self.completed.append("stock-controls")
        self.state("STOCK_CONTROLS_VERIFIED")

    def cost(self, variant, case, mode, label):
        folder, xml, log, code = self.filtered(variant, label, ".*PrivateMatchedRequestCost$",
                                                variant=variant, case=case, mode=mode)
        setup, measured = parse_cost(xml, variant, case, mode, code)
        stable = {k: setup[k] for k in ("descriptorSize", "entitySize", "heldSize", "slotSize",
                                         "frequency", "jobWorkers", "processors", "unity", "runtime", "cpu", "tl")}
        if self.host is None:
            self.host = stable
        need(stable == self.host, "actual match host/worker/runtime/sizeof mismatch")
        occ = (setup["chunks"], setup["occupancy"])
        if case not in self.occupancies:
            self.occupancies[case] = occ
        need(occ == self.occupancies[case], "physical occupancy differs across matched arms")
        if mode == "profile":
            (folder / "tls-main.txt").write_text(tls_log(log))
        write_json(folder / "verified.json", {"setup": setup, "measured": measured,
                                              "metric_scope": "logical requested payload only"})
        self.completed.append(label)
        self.state("VERIFIED", current=label)
        return measured

    def null(self, variant, label):
        self.check_probe(variant)
        quiet(self.out, self.root, label)
        folder = self.out / label
        require_new(folder)
        folder.mkdir()
        self.state("RUNNING", current=label)
        log = folder / "editor.log"
        code = self.command([self.unity, "-batchmode", "-nographics", "-quit", "-log-memory-performance-stats",
                             "-projectPath", self.probes[variant], "-logFile", log], folder / "cli.log",
                            env=self.clean_env())
        need(code == 0, "null Editor exit failed")
        no_diagnostics(log)
        self.check_probe(variant)
        (folder / "tls-main.txt").write_text(tls_log(log))
        self.completed.append(label)
        self.state("VERIFIED", current=label)

    def summarize(self, key, slots):
        phases = set(slots[0][1])
        need(all(set(x[1]) == phases for x in slots), "missing paired phases")
        summaries = {}
        for p in sorted(phases):
            a0, b0, b1, a1 = [x[1][p]["ticks"] for x in slots]
            record = {}
            for name, data in (("a0", a0), ("b0", b0), ("b1", b1), ("a1", a1),
                               ("a_pooled", a0+a1), ("b_pooled", b0+b1)):
                sorted_data = sorted(data)
                record[name] = {"min_ticks": sorted_data[0], "median_ticks": statistics.median(data),
                                "p90_ticks": sorted_data[math.ceil(len(data)*0.9)-1]}
            record["a_requested_payload"] = slots[0][1][p]["payload"]
            record["b_requested_payload"] = slots[1][1][p]["payload"]
            record["digest"] = PINS[p]
            summaries[p] = record
        write_json(self.out / ("pair-" + key + ".json"), summaries)

    def run(self):
        self.preflight()
        self.stock()
        for key in ("stock", "snapshot", "direct"):
            self.prepare(key)
        comparisons = [("stock", "direct", c) for c in CASES[:4]] + [
            ("snapshot", "direct", c) for c in CASES]
        need(len(comparisons) == 14, "wrong comparison count")
        for a, b, case in comparisons:
            key = a + "-" + b + "-" + case
            slots = []
            for i, variant in enumerate((a, b, b, a)):
                label = f"timing-{key}-{i}-{variant}"
                slots.append((variant, self.cost(variant, case, "timing", label)))
            self.summarize(key, slots)
        need(sum(x.startswith("timing-") for x in self.completed) == 56, "incomplete ABBA timing")
        self.state("TIMING_COMPLETE")
        for i, (a, b, case) in enumerate(comparisons):
            key = a + "-" + b + "-" + case
            order = (a, b) if i % 2 == 0 else (b, a)
            for j, variant in enumerate(order):
                label = f"profile-{key}-{j}-{variant}"
                self.cost(variant, case, "profile", label)
                self.null(variant, f"null-{key}-{j}-{variant}")
        need(sum(x.startswith("profile-") for x in self.completed) == 28 and
             sum(x.startswith("null-") for x in self.completed) == 28, "incomplete profiling/null")
        for key in self.prepared:
            self.check_probe(key, thorough=True)
        write_json(self.out / "measured-host.json", self.host)
        self.state("EVIDENCE_COMPLETE_HOLD_REQUEST_TEMP_PEAK",
                   timing=56, profile=28, null=28,
                   note="Whole-session TLS stats and requested array payload only; no per-request native peak, no speed or merge claim.")

if __name__ == "__main__":
    signal.signal(signal.SIGINT, cancel)
    signal.signal(signal.SIGTERM, cancel)
    gate = Gate()
    try:
        gate.run()
    except Exception as e:
        gate.state("HOLD_INCOMPLETE", failure=str(e))
        print("SV223 HOLD:", str(e), file=sys.stderr)
        sys.exit(1)
    print("SV223 paired evidence complete; mandatory attributable request-native Temp peak remains HOLD.")
