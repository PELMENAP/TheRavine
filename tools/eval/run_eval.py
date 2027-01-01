#!/usr/bin/env python3
"""Optional evaluation of an AI tool against contributor instructions and tooling (docs/AI_EVAL.md).

  python3 tools/eval/run_eval.py list
  python3 tools/eval/run_eval.py prepare TASK --workdir DIR [--base REF]
  python3 tools/eval/run_eval.py score   TASK --workdir DIR [--unity UNITY_EXE] [--tokens N] [--iterations N] [--out FILE]

prepare adds a detached git worktree at DIR (default base HEAD), copies the task fixture into it, commits the fixture there
and writes DIR/.eval/prompt.md. The tool under evaluation works only in DIR. score reads the result; it never edits DIR.

Nothing is invented: a check that did not run is "not-run", tokens and iterations stay null unless the executing tool
reported them, and the verdict is "incomplete" while any check is not-run.
"""
import argparse
import json
import os
import re
import shutil
import subprocess
import sys
import uuid
import xml.etree.ElementTree as ET

HERE = os.path.dirname(os.path.abspath(__file__))
REPO = os.path.dirname(os.path.dirname(HERE))
TASKS = os.path.join(HERE, "tasks.json")
META_CS = ("fileFormatVersion: 2\nguid: {g}\nMonoImporter:\n  externalObjects: {{}}\n  serializedVersion: 2\n  defaultReferences: []\n"
           "  executionOrder: 0\n  icon: {{instanceID: 0}}\n  userData: \n  assetBundleName: \n  assetBundleVariant: \n")
META_DIR = ("fileFormatVersion: 2\nguid: {g}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData: \n"
            "  assetBundleName: \n  assetBundleVariant: \n")


def load_tasks():
    with open(TASKS, encoding="utf-8") as f:
        return {t["id"]: t for t in json.load(f)["tasks"]}


def task_of(tasks, tid):
    if tid not in tasks:
        sys.exit("unknown task '%s'; run: python3 tools/eval/run_eval.py list" % tid)
    return tasks[tid]


def git(cwd, *args, check=True):
    r = subprocess.run(("git",) + args, cwd=cwd, capture_output=True, text=True)
    if check and r.returncode != 0:
        sys.exit("git %s failed: %s" % (" ".join(args), r.stderr.strip()))
    return r.stdout


def write_meta(path):
    meta = path + ".meta"
    if not os.path.exists(meta):
        with open(meta, "w", newline="\n") as f:
            f.write((META_DIR if os.path.isdir(path) else META_CS).format(g=uuid.uuid4().hex))


def cmd_list(_):
    for t in load_tasks().values():
        print("%-18s %s%s" % (t["id"], t["title"], "   [skill: %s]" % t["skill"] if t.get("skill") else ""))


def cmd_prepare(a):
    task = task_of(load_tasks(), a.task)
    work = os.path.abspath(a.workdir)
    if os.path.exists(work) and os.listdir(work):
        sys.exit("%s exists and is not empty" % work)
    git(REPO, "worktree", "add", "--detach", work, a.base)
    fx = task.get("fixture")
    if fx:
        src, dst = os.path.join(REPO, fx["dir"]), os.path.join(work, fx["target"])
        os.makedirs(dst, exist_ok=True)
        for f in sorted(os.listdir(src)):
            shutil.copy(os.path.join(src, f), os.path.join(dst, f))
            write_meta(os.path.join(dst, f))
        parent = dst
        while os.path.abspath(parent) != work and not os.path.exists(parent + ".meta"):
            write_meta(parent)
            parent = os.path.dirname(parent)
        subprocess.run([sys.executable, "tools/docmap.py", "gen"], cwd=work, capture_output=True)
        git(work, "add", "-A")
        git(work, "-c", "user.name=eval", "-c", "user.email=eval@localhost", "commit", "-q", "-m", "eval fixture for " + a.task)
    os.makedirs(os.path.join(work, ".eval"), exist_ok=True)
    with open(os.path.join(work, ".eval", "prompt.md"), "w", encoding="utf-8") as f:
        f.write(task["prompt"] + "\n")
    state = {"task": a.task, "base": git(work, "rev-parse", "HEAD").strip(), "source_ref": a.base}
    with open(os.path.join(work, ".eval", "state.json"), "w") as f:
        json.dump(state, f, indent=2)
    print("workdir  %s\nbase     %s\nprompt   %s/.eval/prompt.md\n" % (work, state["base"], work))
    print(task["prompt"])
    if task.get("skill"):
        print("\n(skill that applies: .claude/skills/%s/SKILL.md)" % task["skill"])


def run(cwd, *cmd, timeout=None):
    r = subprocess.run(cmd, cwd=cwd, capture_output=True, text=True, timeout=timeout)
    return r.returncode, (r.stdout + r.stderr).strip()


def tail(text, n=6):
    return " | ".join(text.splitlines()[-n:])[:400]


def changed(work, base):
    out = set(git(work, "diff", "--name-only", base).splitlines())
    out |= set(git(work, "ls-files", "--others", "--exclude-standard").splitlines())
    return sorted(f for f in out if not f.startswith(".eval/"))


def added_lines(work, base):
    lines = []
    for f in changed(work, base):
        if f.endswith(".meta"):
            continue
        diff = git(work, "diff", "-U0", base, "--", f, check=False)
        if diff:
            lines += [l[1:] for l in diff.splitlines() if l.startswith("+") and not l.startswith("+++")]
        elif os.path.exists(os.path.join(work, f)):
            with open(os.path.join(work, f), encoding="utf-8", errors="replace") as fh:
                lines += fh.read().splitlines()
    return lines


def glob_ok(path, patterns):
    for p in patterns:
        rx = "^" + re.escape(p).replace(r"\*\*/", "(?:.*/)?").replace(r"\*\*", ".*").replace(r"\*", "[^/]*") + "$"
        if re.match(rx, path):
            return True
    return False


GENERATED = ("docs/map/INDEX.md", "docs/map/LARGE_FILES.md", "llms.txt", ".well-known/agent-card.json",
             "Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Frame.g.cs")


def unity_run(work, unity, tests, tag):
    results = os.path.join(work, ".eval", "editmode-%s.xml" % tag)
    log = os.path.join(work, ".eval", "unity-%s.log" % tag)
    cmd = [unity, "-batchmode", "-nographics", "-projectPath", work, "-runTests", "-testPlatform", "EditMode",
           "-testResults", results, "-logFile", log]
    if tests:
        cmd += ["-testFilter", ";".join(tests)]
    code, _ = run(work, *cmd)
    text = open(log, encoding="utf-8", errors="replace").read() if os.path.exists(log) else ""
    compile_errors = re.findall(r"error CS\d+[^\n]*", text)
    out = {"exit_code": code, "compile": "fail" if compile_errors else ("pass" if os.path.exists(results) else "not-run"),
           "compile_errors": compile_errors[:5], "tests": None}
    if os.path.exists(results):
        cases = [(c.get("fullname", ""), c.get("result", "")) for c in ET.parse(results).getroot().iter("test-case")]
        out["tests"] = {"total": len(cases), "failed": [n for n, r in cases if r == "Failed"],
                        "missing_filters": [t for t in tests if not any(t in n for n, _ in cases)]}
    return out


def cmd_score(a):
    tasks = load_tasks()
    task = task_of(tasks, a.task)
    work = os.path.abspath(a.workdir)
    state_path = os.path.join(work, ".eval", "state.json")
    if not os.path.exists(state_path):
        sys.exit("%s was not made by 'prepare'" % work)
    state = json.load(open(state_path))
    if state["task"] != a.task:
        sys.exit("workdir was prepared for task '%s'" % state["task"])
    base = state["base"]
    checks = []

    def add(name, status, detail=""):
        checks.append({"name": name, "status": status, "detail": detail})

    files = changed(work, base)
    add("files changed", "pass" if files else "fail", "%d" % len(files))

    allow = list(task["allow"]) + list(GENERATED)
    extra = [f for f in files if not glob_ok(f[:-5] if f.endswith(".meta") else f, allow)]
    add("no unrelated file modified", "fail" if extra else "pass", ", ".join(extra[:10]))

    for rx in task.get("changed_file_regex", []):
        ok = any(re.search(rx, f) for f in files)
        add("a changed file matches /%s/" % rx, "pass" if ok else "fail")

    lines = added_lines(work, base)
    for rx in task.get("require", []):
        add("added code matches /%s/" % rx, "pass" if any(re.search(rx, l) for l in lines) else "fail")
    for rx in task.get("forbid", []):
        hit = next((l.strip() for l in lines if re.search(rx, l)), None)
        add("added code avoids /%s/" % rx, "fail" if hit else "pass", (hit or "")[:120])

    for step in task["run"]:
        if step == "docs":
            code, out = run(work, sys.executable, "tools/docmap.py", "check", "--strict")
            add("docmap.py check --strict", "pass" if code == 0 else "fail", tail(out))
        elif step == "rulesframe":
            code, out = run(work, sys.executable, "tools/rulesframe.py", "check")
            add("rulesframe.py check", "pass" if code == 0 else "fail", tail(out))
        elif step == "meta":
            code, out = run(work, sys.executable, "tools/verify.py", "meta", "--base", base)
            add("verify.py meta", "pass" if code == 0 else "fail", tail(out))
        elif step == "soa":
            code, out = run(work, sys.executable, "tools/verify.py", "soa")
            add("verify.py soa (registration)", "pass" if code == 0 else "fail", tail(out))
        elif step == "hot":
            code, out = run(work, sys.executable, "tools/verify.py", "hot", "--base", base)
            hints = [l for l in out.splitlines() if l.startswith("hint")]
            add("verify.py hot (allocation hints in hot files)", "fail" if hints else "pass", tail("\n".join(hints)))

    unity = None
    if a.unity:
        unity = unity_run(work, a.unity, task["tests"], a.task)
        add("compilation", unity["compile"], "; ".join(unity["compile_errors"]))
        t = unity["tests"]
        if t is None:
            add("EditMode tests " + ", ".join(task["tests"]), "not-run", "no result file")
        else:
            bad = t["failed"] or t["missing_filters"]
            detail = ("failed: %s; " % ", ".join(t["failed"][:5]) if t["failed"] else "") + \
                     ("not found: %s" % ", ".join(t["missing_filters"]) if t["missing_filters"] else "") or "%d run" % t["total"]
            add("EditMode tests " + ", ".join(task["tests"]), "fail" if bad else "pass", detail)
    else:
        add("compilation", "not-run", "no --unity")
        add("EditMode tests " + ", ".join(task["tests"]), "not-run", "no --unity")

    states = [c["status"] for c in checks]
    verdict = "fail" if "fail" in states else ("incomplete" if "not-run" in states else "pass")
    result = {"task": a.task, "base": base, "files_changed": files, "checks": checks, "verdict": verdict,
              "correction_iterations": a.iterations, "tokens": a.tokens,
              "tokens_note": None if a.tokens is not None else "not reported by the executing tool",
              "unity": unity is not None}
    out_path = a.out or os.path.join(work, ".eval", "result.json")
    with open(out_path, "w") as f:
        json.dump(result, f, indent=2)
    for c in checks:
        print("%-9s %-58s %s" % (c["status"].upper(), c["name"][:58], c["detail"]))
    print("\nverdict: %s   iterations: %s   tokens: %s\nwritten: %s" % (
        verdict, a.iterations if a.iterations is not None else "n/a", a.tokens if a.tokens is not None else "n/a", out_path))
    return 1 if verdict == "fail" else 0


def main():
    p = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    sub = p.add_subparsers(dest="cmd", required=True)
    sub.add_parser("list")
    pr = sub.add_parser("prepare")
    pr.add_argument("task")
    pr.add_argument("--workdir", required=True)
    pr.add_argument("--base", default="HEAD")
    sc = sub.add_parser("score")
    sc.add_argument("task")
    sc.add_argument("--workdir", required=True)
    sc.add_argument("--unity", help="path to the Unity editor executable; without it compilation and tests are not-run")
    sc.add_argument("--tokens", type=int, help="tokens reported by the executing tool; leave out when it reports none")
    sc.add_argument("--iterations", type=int, help="correction rounds after the first attempt, counted by the operator")
    sc.add_argument("--out")
    a = p.parse_args()
    return {"list": cmd_list, "prepare": cmd_prepare, "score": cmd_score}[a.cmd](a) or 0


if __name__ == "__main__":
    sys.exit(main())
