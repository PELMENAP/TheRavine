#!/usr/bin/env python3
"""Compares two results.json files from bench_run.py against tools/benchmarks/budgets.json.

    python3 tools/bench_compare.py BASELINE.json CURRENT.json [--strict-timing] [--hardware-label LABEL] [--json OUT]
    python3 tools/bench_compare.py --update-baseline CURRENT.json --label LABEL     # a deliberate act, see docs/BENCHMARKS.md

Exit status: 0 no failure, 1 a hard or allocation failure (or a timing failure with --strict-timing), 3 bad input.
Timing is never a failure by default: shared runners are noisy and the numbers depend on the machine.
"""
import argparse
import fnmatch
import shutil
import sys
from pathlib import Path

import benchlib

ROOT = Path(__file__).resolve().parent.parent
BUDGETS = ROOT / "tools" / "benchmarks" / "budgets.json"
BASELINES = ROOT / "tools" / "benchmarks" / "baselines"
COMPARABLE = ["unity_version", "cpu", "gpu", "os", "burst", "scripting_backend", "build_configuration", "jobs_debugger", "leak_detection"]


def comparable(base_meta, cur_meta):
    """The metadata keys that differ between the runs. Timing from different ones is not compared."""
    return [k for k in COMPARABLE if base_meta.get(k) != cur_meta.get(k)]


def metric_limit(budget, name):
    """(direction, percent): 'up' fails when the value rises, 'down' when it falls."""
    entry = None
    for pattern, value in budget["metrics"].items():
        if pattern == name or fnmatch.fnmatch(name, pattern):
            entry = value
            break
    if isinstance(entry, dict):
        return "down", float(entry["max_decrease_pct"])
    return "up", float(entry if entry is not None else budget["default_max_increase_pct"])


def is_timing(name):
    return name.startswith(("tick_", "frame_", "system.", "render.", "throughput.")) or name.startswith("rows.")


def compare(baseline, current, budgets, strict_timing, hardware_label):
    findings = []  # (severity, case, metric, text); severity: FAIL, WARN, NOTE, ok
    base_cases = {c["id"]: c for c in baseline["cases"]}
    differing = comparable(baseline["metadata"], current["metadata"])
    if differing:
        findings.append(("WARN", "-", "-", "runs are not comparable, differing: " + ", ".join(differing) + "; timing is listed but not judged"))
    rel, alloc, hard = budgets["relative"], budgets["allocation"], budgets["hard"]

    for case in current["cases"]:
        cid = case["id"]
        base = base_cases.get(cid)
        ok_replicates = [r for r in case["replicates"] if r["status"] == "ok"]
        if len(ok_replicates) < hard["min_replicates_ok"]:
            findings.append(("FAIL", cid, "-", f"only {len(ok_replicates)} replicate(s) ran"))
            continue
        pop = case["metrics"].get("population.mean", {}).get("median")
        if pop is not None and pop < hard["min_population_share"] * case["population_target"]:
            findings.append(("FAIL", cid, "population.mean", f"{pop:.0f} of {case['population_target']} agents: the workload did not run"))
        for column in hard.get("require_perf_columns", []):
            if case["workload"] != "diag_off" and case["group"] == "headless" and not any(
                    column in r.get("availability", {}) and r["availability"][column]["samples"] > 0 for r in ok_replicates):
                findings.append(("FAIL", cid, column, "no samples: the recorder is missing or perf columns were off"))
        if case["group"] == "headless":
            findings.append(("NOTE", cid, "gpu", "not measured in a headless run"))
        elif not any(r.get("gpu", {}).get("available") for r in ok_replicates):
            findings.append(("NOTE", cid, "gpu", "GPU frame time not reported by the platform"))
        if base is None:
            findings.append(("NOTE", cid, "-", "no baseline for this case"))
            continue

        for name, now in sorted(case["metrics"].items()):
            was = base["metrics"].get(name)
            if was is None or now["median"] is None or was["median"] is None:
                if (was is not None and was["median"] is not None) and now["median"] is None:
                    findings.append(("WARN", cid, name, "measured in the baseline, missing now"))
                continue
            before, after = was["median"], now["median"]
            delta = (after - before) / abs(before) * 100.0 if before else (0.0 if after == 0 else float("inf"))
            text = f"{before:.4g} -> {after:.4g} ({delta:+.1f}%)"
            if name == alloc["metric"]:
                grew = after - before
                if delta > alloc["max_increase_pct"] and grew > alloc["min_increase_bytes_per_sim_s"]:
                    findings.append(("FAIL", cid, name, "allocation regression " + text))
                continue
            if differing or not is_timing(name) or name.endswith((".max", ".p99")):
                continue
            direction, limit = metric_limit(rel, name)
            bad = delta > limit if direction == "up" else -delta > limit
            if not bad:
                continue
            noisy = max(now.get("spread_pct") or 0.0, was.get("spread_pct") or 0.0) > rel["noise_spread_pct"]
            if noisy:
                findings.append(("WARN", cid, name, f"{text}, replicates spread over {rel['noise_spread_pct']:.0f}%: noisy, not judged"))
            else:
                findings.append(("FAIL" if strict_timing else "WARN", cid, name, f"{text}, over {limit:.0f}%"))

        caps = budgets["absolute"]["hardware"].get(hardware_label, {}).get(cid, {})
        for name, cap in caps.items():
            value = case["metrics"].get(name, {}).get("median")
            if value is None:
                findings.append(("WARN", cid, name, "absolute limit set but the metric is missing"))
            elif value > cap:
                findings.append(("FAIL" if strict_timing else "WARN", cid, name, f"{value:.4g} over the limit {cap:.4g} for '{hardware_label}'"))
    return findings


def update_baseline(current_path, label):
    data = benchlib.load(current_path)
    problems = [c["id"] for c in data["cases"] if c["status"] != "ok"]
    if problems:
        print("bench_compare: refusing to record a baseline with failed cases: " + ", ".join(problems), file=sys.stderr)
        return 3
    if data["metadata"].get("git_dirty"):
        print("bench_compare: refusing to record a baseline from a dirty working tree", file=sys.stderr)
        return 3
    BASELINES.mkdir(parents=True, exist_ok=True)
    target = BASELINES / f"{label}.json"
    shutil.copyfile(current_path, target)
    print(f"bench_compare: baseline {target} recorded for revision {data['metadata'].get('git_revision', '?')[:12]}; commit it with the reason")
    return 0


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("files", nargs="*", help="BASELINE.json CURRENT.json")
    parser.add_argument("--budgets", default=str(BUDGETS))
    parser.add_argument("--strict-timing", action="store_true", help="a timing regression beyond its limit fails")
    parser.add_argument("--hardware-label", default="", help="selects the absolute limits of that machine")
    parser.add_argument("--json", default="", help="also write the findings here")
    parser.add_argument("--update-baseline", metavar="CURRENT", default="", help="record CURRENT as tools/benchmarks/baselines/<label>.json")
    parser.add_argument("--label", default="", help="baseline name, for example the hardware label")
    args = parser.parse_args()

    if args.update_baseline:
        if not args.label:
            parser.error("--update-baseline needs --label")
        return update_baseline(args.update_baseline, args.label)
    if len(args.files) != 2:
        parser.error("give BASELINE.json and CURRENT.json")
    try:
        baseline, current, budgets = benchlib.load(args.files[0]), benchlib.load(args.files[1]), benchlib.load(args.budgets)
    except (OSError, ValueError) as error:
        print(f"bench_compare: {error}", file=sys.stderr)
        return 3

    findings = compare(baseline, current, budgets, args.strict_timing, args.hardware_label)
    order = {"FAIL": 0, "WARN": 1, "NOTE": 2}
    for severity, case, metric, text in sorted(findings, key=lambda f: (order[f[0]], f[1], f[2])):
        print(f"{severity:4} {case:30} {metric:42} {text}")
    failures = sum(1 for f in findings if f[0] == "FAIL")
    print(f"bench_compare: {failures} failure(s), {sum(1 for f in findings if f[0] == 'WARN')} warning(s), "
          f"{baseline['metadata'].get('git_revision', '?')[:10]} -> {current['metadata'].get('git_revision', '?')[:10]}")
    if args.json:
        benchlib.dump(args.json, [{"severity": s, "case": c, "metric": m, "text": t} for s, c, m, t in findings])
    return 1 if failures else 0


if __name__ == "__main__":
    sys.exit(main())
