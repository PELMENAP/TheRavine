#!/usr/bin/env python3
"""Checks that need no Unity, shared by every tool and by the skills in .claude/skills.

  python3 tools/verify.py loc                   UTF-8 TSV syntax, key parity and placeholders
  python3 tools/verify.py docs                  docmap check --strict and rulesframe check
  python3 tools/verify.py meta [--all] [--base REF]  every Assets file and folder has a .meta, no .meta is orphaned
  python3 tools/verify.py soa                   every agent table is an IAgentSoaTable taken by AgentRows.BuildRegistry
  python3 tools/verify.py scope --allow GLOB..  files changed against --base that match no allowed glob
  python3 tools/verify.py hot [--base REF]      changed files that are hot paths, and allocation hints in their added lines
  python3 tools/verify.py shaders               every opaque shader has the depth passes that the prepass needs
  python3 tools/verify.py release               static release checks and the list of checks this script cannot run

Exit code 1 when a check fails. The script never runs Unity: compilation, EditMode tests, startup and
save/load are reported as "not run" and are never counted as passed.
"""
import argparse
import os
import re
import subprocess
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
SCRIPTS = "Assets/Scripts"
GENERATED = ("docs/map/INDEX.md", "docs/map/LARGE_FILES.md", "llms.txt", ".well-known/agent-card.json")
failures = []


def say(kind, name, detail=""):
    print("%-6s %s%s" % (kind, name, (": " + detail) if detail else ""))
    if kind == "FAIL":
        failures.append(name)


def git(*args):
    out = subprocess.run(("git",) + args, cwd=ROOT, capture_output=True, text=True)
    return out.stdout if out.returncode == 0 else ""


def read(path):
    with open(os.path.join(ROOT, path), encoding="utf-8", errors="replace") as f:
        return f.read()


COMMENT_RX = re.compile(r"//[^\n]*|/\*.*?\*/", re.S)


def read_code(path):
    return COMMENT_RX.sub("", read(path))


def tracked_and_new():
    files = set(git("ls-files").splitlines()) | set(git("ls-files", "--others", "--exclude-standard").splitlines())
    return sorted(f for f in files if os.path.exists(os.path.join(ROOT, f)))


def changed_files(base):
    names = set(git("diff", "--name-only", base).splitlines())
    names |= set(git("ls-files", "--others", "--exclude-standard").splitlines())
    return sorted(n for n in names if not n.startswith(".eval/"))


def run_tool(*cmd):
    return subprocess.run([sys.executable] + list(cmd), cwd=ROOT).returncode


# ---- docs -------------------------------------------------------------------------------------------------------

def check_docs():
    a = run_tool("tools/docmap.py", "check", "--strict")
    b = run_tool("tools/rulesframe.py", "check")
    say("ok" if a == 0 else "FAIL", "docmap check --strict")
    say("ok" if b == 0 else "FAIL", "rulesframe check")


# ---- meta -------------------------------------------------------------------------------------------------------

def hidden(path):
    return any(p.startswith(".") or p.endswith("~") for p in path.split("/"))


def check_meta(everything, base=None):
    prefixes = ("Assets/",) if everything else (SCRIPTS + "/", "Assets/Tests/")
    files = [f for f in tracked_and_new() if f.startswith(prefixes)]
    present = set(files)
    missing, folders = [], set()
    for f in files:
        if f.endswith(".meta") or hidden(f):
            continue
        if f + ".meta" not in present:
            missing.append(f)
        parts = f.split("/")
        for i in range(2, len(parts)):
            folders.add("/".join(parts[:i]))
    for d in sorted(folders):
        if not any(d.startswith(p.rstrip("/")) for p in prefixes) or hidden(d):
            continue
        if d + ".meta" not in present and os.path.exists(os.path.join(ROOT, d + ".meta")) is False:
            missing.append(d + "/")
    orphans = []
    for f in files:
        if not f.endswith(".meta"):
            continue
        asset_path = f[:-5]
        if asset_path not in present and not os.path.isdir(os.path.join(ROOT, asset_path)):
            orphans.append(f)
    if base:
        touched = set(changed_files(base))
        missing = [m for m in missing if m.rstrip("/") in touched or any(t.startswith(m) for t in touched)]
        orphans = [o for o in orphans if o in touched]
    say("FAIL" if missing else "ok", "every file and folder has a .meta", ", ".join(missing[:8]))
    say("FAIL" if orphans else "ok", "no orphaned .meta", ", ".join(orphans[:8]))


# ---- soa --------------------------------------------------------------------------------------------------------

NOT_AGENT_TABLES = {"SurveySystem", "MotionSystem", "AgentSoaRegistry", "NativeColumn"}
CLASS_RX = re.compile(r"\bclass\s+([A-Za-z_]\w*)([^{;]*)\{")
REMOVE_RX = re.compile(r"\bvoid\s+RemoveSwapBack\s*\(\s*int\s+\w+\s*,\s*int\s+\w+\s*\)")


def check_soa():
    rows = os.path.join(SCRIPTS, "EntitySystem/AI/Population/AgentRows.cs")
    if not os.path.exists(os.path.join(ROOT, rows)):
        say("FAIL", "AgentRows.cs exists")
        return
    text = read_code(rows)
    m = re.search(r"BuildRegistry\s*\((.*?)\)\s*\{", text, re.S)
    taken = set(re.findall(r"\b([A-Z]\w+)\s+[a-z]\w*", m.group(1))) if m else set()
    logs = os.path.join(SCRIPTS, "EntitySystem/AI/Debug/AgentExperimentLogs.cs")
    if os.path.exists(os.path.join(ROOT, logs)):
        taken |= set(re.findall(r"public\s+([A-Z]\w+)\s+\w+\s*\{\s*get", read_code(logs)))
    tables, bare = set(), []
    for f in tracked_and_new():
        if not (f.startswith(SCRIPTS + "/") and f.endswith(".cs")):
            continue
        src = read_code(f)
        classes = [(c.start(), c.group(1), c.group(2)) for c in CLASS_RX.finditer(src)]
        for r in REMOVE_RX.finditer(src):
            owner = [c for c in classes if c[0] < r.start()]
            if not owner:
                continue
            _, name, bases = owner[-1]
            if name in NOT_AGENT_TABLES:
                continue
            if "IAgentSoaTable" in bases:
                tables.add(name)
            else:
                bare.append("%s (%s)" % (name, f))
    say("FAIL" if bare else "ok", "RemoveSwapBack(int, int) only in IAgentSoaTable types", ", ".join(bare))
    loose = sorted(t for t in tables if t not in taken)
    say("FAIL" if loose else "ok", "every table is taken by AgentRows.BuildRegistry", ", ".join(loose))
    say("info", "registered tables", ", ".join(sorted(tables)))


# ---- scope ------------------------------------------------------------------------------------------------------

def glob_rx(pattern):
    out, i = "", 0
    while i < len(pattern):
        if pattern.startswith("**/", i):
            out += "(?:.*/)?"
            i += 3
        elif pattern.startswith("**", i):
            out += ".*"
            i += 2
        elif pattern[i] == "*":
            out += "[^/]*"
            i += 1
        elif pattern[i] == "?":
            out += "[^/]"
            i += 1
        else:
            out += re.escape(pattern[i])
            i += 1
    return re.compile("^" + out + "$")


def check_scope(base, allow, quiet=False):
    rxs = [glob_rx(p) for p in list(allow) + list(GENERATED)]
    extra = []
    for f in changed_files(base):
        probe = f[:-5] if f.endswith(".meta") else f
        if not any(r.match(f) or r.match(probe) for r in rxs):
            extra.append(f)
    if not quiet:
        say("FAIL" if extra else "ok", "no files outside the allowed scope", ", ".join(extra[:12]))
    return extra


# ---- hot --------------------------------------------------------------------------------------------------------

ALLOC_HINTS = [
    (re.compile(r"\bnew\s+[A-Za-z_][\w<>,.]*\s*\["), "array allocation"),
    (re.compile(r"\.(ToArray|ToList|ToDictionary)\s*\("), "LINQ or copy to a managed collection"),
    (re.compile(r"\bnew\s+(List|Dictionary|HashSet|Queue|Stack)\s*<"), "managed collection"),
    (re.compile(r"using\s+System\.Linq"), "System.Linq"),
    (re.compile(r"\bstring\.Format\s*\(|\$\""), "string formatting"),
    (re.compile(r"=>"), "lambda (closure allocation if it captures)"),
]


def hot_files():
    out, text = set(), read("docs/map/HOT_PATHS.md")
    for line in text.splitlines():
        folder = None
        for token in re.findall(r"`([^`\n]+)`", line):
            if token.startswith("Assets/") and token.endswith(".cs"):
                out.add(token)
                folder = os.path.dirname(token)
            elif folder and re.fullmatch(r"[A-Za-z_]\w*\.cs", token):
                out.add(folder + "/" + token)
    return out


def check_hot(base):
    hot = hot_files()
    changed = [f for f in changed_files(base) if f.endswith(".cs")]
    hits = [f for f in changed if f in hot]
    if not hits:
        say("info", "no changed file is a hot path", "list: docs/map/HOT_PATHS.md; a method added to a tick must be added there")
        return
    say("info", "changed hot-path files", ", ".join(hits))
    for f in hits:
        added = [l[1:] for l in git("diff", "-U0", base, "--", f).splitlines() if l.startswith("+") and not l.startswith("+++")]
        if not added and f in set(git("ls-files", "--others", "--exclude-standard").splitlines()):
            added = read(f).splitlines()
        for text in added:
            if text.strip().startswith("//"):
                continue
            for rx, why in ALLOC_HINTS:
                if rx.search(text):
                    say("hint", f, "%s: %s" % (why, text.strip()[:100]))
                    break


# ---- release ----------------------------------------------------------------------------------------------------

DEBUG_ENTRY = ["SimulationDebugDashboard.cs", "PerfDiagnosticsPanel.cs", "Terminal.cs", "SetPlayerCommand.cs"]
GATES = ("isDebugBuild", "DEVELOPMENT_BUILD", "UNITY_EDITOR")
NOT_RUN = [
    "compilation in Unity (editor version of ProjectSettings/ProjectVersion.txt)",
    "EditMode test results (unity-tests.yml editmode job, or the Test Runner)",
    "startup of the menu scene and of a world",
    "save, quit, load of a world",
    "the player build itself: scripting backend, size, launch of the artifact",
]


def check_release():
    check_docs()
    check_meta(False)
    check_soa()

    version = re.search(r"m_EditorVersion:\s*(\S+)", read("ProjectSettings/ProjectVersion.txt")).group(1)
    stale = [d for d in ("AGENTS.md", "README.md", "llms.txt", ".well-known/agent-card.json") if version not in read(d)]
    say("FAIL" if stale else "ok", "editor version %s named in the docs" % version, ", ".join(stale))

    scenes = re.findall(r"enabled:\s*(\d)\s*\n\s*path:\s*(.+)", read("ProjectSettings/EditorBuildSettings.asset"))
    on = [p.strip() for e, p in scenes if e == "1"]
    gone = [p for p in on if not os.path.exists(os.path.join(ROOT, p))]
    say("FAIL" if gone or not on else "ok", "enabled build scenes exist", ", ".join(gone) or "%d enabled" % len(on))

    names = {os.path.basename(f): f for f in tracked_and_new() if f.startswith(SCRIPTS + "/") and f.endswith(".cs")}
    for name in DEBUG_ENTRY:
        f = names.get(name)
        if f is None:
            say("info", "debug entry point not found", name)
        elif not any(g in read(f) for g in GATES):
            say("FAIL", "debug entry point has a build gate", f)
        else:
            say("ok", "debug entry point has a build gate", f)

    backend = re.search(r"scriptingBackend:\n((?:\s{4}\S.*\n)+)", read("ProjectSettings/ProjectSettings.asset"))
    if backend:
        mono = [l.split(":")[0].strip() for l in backend.group(1).splitlines() if l.strip().endswith(": 0")]
        say("FAIL" if mono else "ok", "release platforms use IL2CPP (docs/SECURITY.md)", "Mono: " + ", ".join(mono) if mono else "")
    else:
        say("info", "scripting backend", "not set per platform in ProjectSettings.asset; Unity default applies")

    ci = read(".github/workflows/unity-tests.yml") if os.path.exists(os.path.join(ROOT, ".github/workflows/unity-tests.yml")) else ""
    say("ok" if "UNITY_LICENSE" in ci else "FAIL", "CI workflow checks the Unity license before editmode")
    for item in NOT_RUN:
        say("manual", "NOT RUN", item)


# ---- shaders ----------------------------------------------------------------------------------------------------

QUEUE_RX = re.compile(r'"Queue"\s*=\s*"(\w+)')
LIGHT_MODE_RX = re.compile(r'"LightMode"\s*=\s*"(\w+)"')
FORWARD_MODES = {"UniversalForward", "UniversalForwardOnly", "SRPDefaultUnlit"}


# Depth priming draws an opaque object only where the prepass wrote its depth. The prepass uses DepthNormals when AO,
# reflections or Surface Cache GI ask for normals, and DepthOnly otherwise.
def check_shaders():
    bad = []
    for f in tracked_and_new():
        if not f.endswith(".shader") or not f.startswith(("Assets/Shaders/", "Assets/Resources/")):
            continue
        code = read_code(f)
        modes = set(LIGHT_MODE_RX.findall(code))
        queue = QUEUE_RX.search(code)
        if not modes & FORWARD_MODES or (queue and queue.group(1) in ("Transparent", "Overlay", "Background")):
            continue
        lost = [m for m in ("DepthOnly", "DepthNormals") if m not in modes and not (m == "DepthNormals" and "DepthNormalsOnly" in modes)]
        if lost:
            bad.append("%s (%s)" % (f, ", ".join(lost)))
    say("FAIL" if bad else "ok", "opaque shaders have DepthOnly and DepthNormals", "; ".join(bad))


def check_loc():
    from string import Formatter

    tables = {}
    for code in ("en", "ru", "ru++"):
        table = tables[code] = {}
        path = os.path.join(ROOT, "Assets", "Resources", "Localization", code + ".txt")
        try:
            with open(path, encoding="utf-8-sig") as source:
                for number, line in enumerate(source, 1):
                    line = line.rstrip("\r\n")
                    if not line.strip() or line.startswith("#"):
                        continue
                    where = f"{code}.txt:{number}"
                    key, sep, value = line.partition("\t")
                    if not sep or not key.strip() or key != key.strip() or "\t" in value or not value:
                        say("FAIL", where, "expected key<TAB>value")
                        continue
                    if key in table:
                        say("FAIL", where, "duplicate key " + key)
                        continue
                    if re.search(r"\\(?![nt\\])", value.replace("\\\\", "")):
                        say("FAIL", where, "invalid escape")
                    fields = set()
                    try:
                        for _, field, spec, conversion in Formatter().parse(value):
                            if field is None:
                                continue
                            if not re.fullmatch(r"[0-9]+", field) or conversion or "{" in spec:
                                raise ValueError("invalid placeholder")
                            fields.add(int(field))
                    except ValueError as error:
                        say("FAIL", where, str(error))
                    table[key] = fields
        except (OSError, UnicodeError) as error:
            say("FAIL", code + ".txt", str(error))
    base = tables["en"]
    if not base:
        say("FAIL", "empty English table")
    for code in ("ru", "ru++"):
        other = tables[code]
        for key in sorted(other.keys() - base.keys()):
            say("FAIL", code, "unexpected key " + key)
        if code == "ru":
            for key in sorted(base.keys() - other.keys()):
                say("FAIL", code, "missing key " + key)
        for key in sorted(base.keys() & other.keys()):
            if base[key] != other[key]:
                say("FAIL", code, "placeholder mismatch for " + key)
    if not failures:
        say("ok", "localization", f"{len(base)} keys, {len(tables['ru++'])} overrides")


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)
    sub.add_parser("docs")
    sub.add_parser("loc")
    m = sub.add_parser("meta")
    m.add_argument("--all", action="store_true", help="every file under Assets, not only Scripts and Tests")
    m.add_argument("--base", help="report only files changed against this ref (the rest of the tree is not judged)")
    sub.add_parser("soa")
    s = sub.add_parser("scope")
    s.add_argument("--base", default="HEAD")
    s.add_argument("--allow", nargs="+", default=[])
    h = sub.add_parser("hot")
    h.add_argument("--base", default="HEAD")
    sub.add_parser("shaders")
    sub.add_parser("release")
    a = p.parse_args()

    if a.cmd == "docs":
        check_docs()
    elif a.cmd == "loc":
        check_loc()
    elif a.cmd == "meta":
        check_meta(a.all, a.base)
    elif a.cmd == "soa":
        check_soa()
    elif a.cmd == "scope":
        check_scope(a.base, a.allow)
    elif a.cmd == "hot":
        check_hot(a.base)
    elif a.cmd == "shaders":
        check_shaders()
    elif a.cmd == "release":
        check_release()
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
