#!/usr/bin/env python3
"""Runs the benchmark suite (tools/benchmarks/suite.json) through tools/headless_run.sh and writes results.json.

Headless cases measure the CPU simulation. The rendered case measures frame timing and the render scale 1.0 / 0.5
comparison and needs a display and a GPU; it is never mixed into the headless numbers.

    python3 tools/bench_run.py --out build/bench --populations p200,p2000
    python3 tools/bench_run.py --out build/bench --analyze-only      # re-read an existing output directory
    python3 tools/bench_run.py --list
"""
import argparse
import csv
import datetime
import glob
import math
import os
import platform
import shutil
import subprocess
import sys
from pathlib import Path

import benchlib

ROOT = Path(__file__).resolve().parent.parent
SUITE = ROOT / "tools" / "benchmarks" / "suite.json"

TICK_WINDOW = "perf_entity_manager_run_tick_batch_ms"
TICK_AGENTS = "perf_entity_manager_tick_agents_ms"
SCHED = ["sched_batches", "sched_active_agents", "sched_instinct_rows", "sched_utility_rows", "sched_survey_rows", "sched_range_rows",
         "sched_batches_dense", "sched_batches_sparse"]
HEADLESS_GPU = "a headless run has no graphics device: GPU and render thread times are not measured"


def num(text):
    try:
        return float(text)
    except (TypeError, ValueError):
        return math.nan


def git(*args):
    try:
        return subprocess.run(["git", *args], cwd=ROOT, capture_output=True, text=True, check=True).stdout.strip()
    except (OSError, subprocess.CalledProcessError):
        return ""


def unity_version():
    path = ROOT / "ProjectSettings" / "ProjectVersion.txt"
    if path.exists():
        for line in path.read_text(encoding="utf-8").splitlines():
            if line.startswith("m_EditorVersion:"):
                return line.split(":", 1)[1].strip()
    return ""


def expand(suite, workloads, populations, group, include_stress):
    """The cases of the matrix as dicts. Stress populations only with include_stress."""
    cases = []
    defaults = suite.get("defaults", {})
    for workload in suite["workloads"]:
        if workloads and workload["id"] not in workloads:
            continue
        if group and workload["group"] != group:
            continue
        for population in suite["populations"]:
            if populations and population["id"] not in populations:
                continue
            if population.get("stress") and not (include_stress or (populations and population["id"] in populations)):
                continue
            if workload["group"] == "rendered" and population["agents"] > 2000 and not populations:
                continue
            overrides = list(defaults.get("set", []))
            for item in workload.get("set", []):
                key = item.split("=", 1)[0]
                overrides = [o for o in overrides if o.split("=", 1)[0] != key]
                overrides.append(item)
            agents = population["agents"]
            colonies = next((int(o.split("=", 1)[1]) for o in overrides if o.startswith("scenario.colonyCount=")), 0)
            if colonies:
                overrides.append(f"scenario.foundersPerColony={max(1, agents // colonies)}")
            overrides += [f"manager.initialCount={agents}", f"manager.maxPopulation={agents}"]
            cases.append({
                "id": f"{workload['id']}/{population['id']}",
                "workload": workload["id"],
                "population": population["id"],
                "population_target": agents,
                "stress": bool(population.get("stress")),
                "group": workload["group"],
                "about": workload.get("about", ""),
                "set": overrides,
                "warmup_s": workload.get("warmup_s", defaults.get("warmup_s", 0)),
                "measure_s": workload.get("measure_s", defaults.get("measure_s", 60)),
                "replicates": workload.get("replicates", defaults.get("replicates", 1)),
                "wall_s": workload.get("wall_s", defaults.get("wall_s", 0)),
            })
    return cases


def find_windows_bash():
    for candidate in (r"C:\Program Files\Git\bin\bash.exe", r"C:\Program Files (x86)\Git\bin\bash.exe"):
        if os.path.isfile(candidate):
            return candidate
    found = shutil.which("bash")
    if found and "\\system32\\bash.exe" not in found.lower():
        return found
    return None


def run_case(case, suite, out_dir, args):
    case_dir = out_dir / case["id"].replace("/", "_")
    case_dir.mkdir(parents=True, exist_ok=True)
    shell = find_windows_bash() if os.name == "nt" else None
    if os.name == "nt" and not shell:
        print("bench_run: Git Bash not found; install Git for Windows or run tools/headless_run.sh under bash", file=sys.stderr)
        return 3
    script = (ROOT / "tools" / "headless_run.sh").as_posix() if shell else str(ROOT / "tools" / "headless_run.sh")
    out_arg = case_dir.as_posix() if shell else str(case_dir)
    prefix = [shell, script] if shell else [script]
    command = prefix + ["--out", out_arg, "--no-analyze", "--meta",
               "--seconds", str(case["warmup_s"] + case["measure_s"]), "--fps", str(suite.get("fps", 30)),
               "--replicates", str(args.replicates or case["replicates"]), "--set", ";".join(case["set"])]
    if suite.get("scene"):
        command += ["--scene", suite["scene"]]
    if case["wall_s"]:
        command += ["--wall", str(case["wall_s"])]
    if case["group"] == "rendered":
        render_arg = (case_dir / "render.json").as_posix() if shell else str(case_dir / "render.json")
        command += ["--rendered", render_arg, "--render-warmup", str(case["warmup_s"])]
    print("bench_run: " + " ".join(command))
    if args.dry_run:
        return None
    env = os.environ.copy()
    if shell and env.get("UNITY_PATH"):
        env["UNITY_PATH"] = env["UNITY_PATH"].replace("\\", "/")
    return subprocess.run(command, cwd=ROOT, env=env).returncode


def replicate_files(case_dir):
    """Replicate tag -> its simulation log, meta file and rendered report."""
    found = {}
    for log in sorted(glob.glob(str(case_dir / "r*_simulation_log_*.csv"))):
        tag = os.path.basename(log).split("_", 1)[0]
        found.setdefault(tag, {})["log"] = log
    for tag, files in found.items():
        for key, name in (("meta", f"{tag}_bench_meta.json"), ("render", f"{tag}_render.json")):
            path = case_dir / name
            if path.exists():
                files[key] = str(path)
    return found


def analyse_log(path, warmup_s):
    with open(path, newline="", encoding="utf-8") as handle:
        reader = csv.DictReader(handle)
        columns = reader.fieldnames or []
        rows = [r for r in reader if r.get("scope") == "world" and num(r.get("time_s")) >= warmup_s]
    perf = [c for c in columns if c.startswith("perf_")]
    result = {"rows": len(rows), "perf_columns_present": bool(perf), "sched_columns_present": "sched_batches" in columns}
    if not rows:
        return result, {}

    def col(name):
        return [num(r.get(name)) for r in rows] if name in columns else []

    def present(name):
        return [v for v in col(name) if not math.isnan(v)]

    times = col("time_s")
    result["window_start_s"], result["window_end_s"] = times[0], times[-1]
    flat = {}
    alive = present("alive")
    if alive:
        flat["population.mean"] = sum(alive) / len(alive)
        flat["population.max"] = max(alive)
        flat["population.last"] = alive[-1]
    batches = sum(present("sched_batches"))
    if batches > 0:
        flat["active_per_batch"] = sum(present("sched_active_agents")) / batches
        flat["rows.instinct_per_batch"] = sum(present("sched_instinct_rows")) / batches
        flat["rows.utility_per_batch"] = sum(present("sched_utility_rows")) / batches
        flat["rows.survey_per_batch"] = sum(present("sched_survey_rows")) / batches
        flat["rows.range_per_batch"] = sum(present("sched_range_rows")) / batches
        active = sum(present("sched_active_agents"))
        if active > 0:
            flat["rows.per_active"] = (sum(present("sched_instinct_rows")) + sum(present("sched_utility_rows"))) / (2 * active)
        dense, sparse = sum(present("sched_batches_dense")), sum(present("sched_batches_sparse"))
        flat["batches.sparse_share"] = sparse / (dense + sparse) if dense + sparse else math.nan
    availability = {}
    for name in perf:
        values = present(name)
        availability[name] = {"samples": len(values), "windows": len(rows)}
        if not values or name in ("perf_gc_alloc_bytes", TICK_WINDOW, TICK_AGENTS, "perf_frame_ms_p95", "perf_frame_ms_max"):
            continue
        for stat, value in benchlib.distribution(values).items():
            if stat != "n":
                flat[f"system.{name[5:]}.{stat}"] = value
    for alias, name in (("tick_window_ms", TICK_WINDOW), ("tick_agents_ms", TICK_AGENTS)):
        for stat, value in benchlib.distribution(present(name)).items():
            if stat != "n":
                flat[f"{alias}.{stat}"] = value
    for alias, name in (("frame_ms_p95", "perf_frame_ms_p95"), ("frame_ms_max", "perf_frame_ms_max")):
        for stat, value in benchlib.distribution(present(name)).items():
            if stat != "n":
                flat[f"{alias}.{stat}"] = value
    gc = present("perf_gc_alloc_bytes")
    span = times[-1] - times[0] if len(times) > 1 else math.nan
    if gc and span > 0:
        flat["gc_alloc_bytes_per_sim_s"] = sum(gc[1:]) / span if len(gc) > 1 else math.nan
        result["gc_alloc_bytes_total"] = sum(gc)
    result["availability"] = availability
    return result, flat


def analyse_replicate(files, case):
    result = {"status": "ok"}
    flat = {}
    if "log" not in files:
        return {"status": "failed", "reason": "no simulation log"}, {}
    info, flat = analyse_log(files["log"], case["warmup_s"])
    result.update(info)
    if info["rows"] == 0:
        result.update(status="failed", reason="no sample rows after the warm-up")
    if case["group"] == "headless":
        result["gpu"] = {"available": False, "reason": HEADLESS_GPU}
    if "meta" in files:
        meta = benchlib.load(files["meta"])
        result["meta"] = meta
        runtime = meta.get("runtime") or {}
        if runtime.get("wall_seconds", 0) > 0:
            flat["throughput.sim_s_per_wall_s"] = runtime["sim_seconds"] / runtime["wall_seconds"]
            flat["throughput.frames_per_wall_s"] = runtime["frames"] / runtime["wall_seconds"]
        for key in ("mono_used_bytes", "total_allocated_bytes", "total_reserved_bytes", "gc_total_bytes"):
            if key in runtime:
                flat[f"memory.{key}"] = runtime[key]
    if "render" in files:
        render = benchlib.load(files["render"])
        result["render"] = render
        for run in render.get("runs", []):
            tag = "native" if run["render_scale"] >= 0.99 else "reduced"
            for stat in ("mean", "p50", "p95", "p99"):
                value = run.get(f"frame_ms_{stat}")
                if value is not None:
                    flat[f"render.{tag}.frame_ms.{stat}"] = value
            if run.get("gpu_ms_mean") is not None:
                flat[f"render.{tag}.gpu_ms.mean"] = run["gpu_ms_mean"]
        result["gpu"] = {"available": bool(render.get("gpu_compared")), "reason": "" if render.get("gpu_compared") else "the platform reported no GPU frame time"}
    return result, flat


def summarise(replicates, flats):
    names = sorted({k for flat in flats for k in flat})
    metrics = {}
    for name in names:
        values = [flat.get(name) for flat in flats]
        usable = [v for v in values if v is not None and not math.isnan(v)]
        metrics[name] = {
            "median": benchlib.median(usable), "min": min(usable) if usable else None, "max": max(usable) if usable else None,
            "spread_pct": benchlib.spread_pct(usable), "replicates_with_value": len(usable), "replicates": len(values),
        }
    return metrics


def host_metadata(first_meta, args):
    meta = {
        "git_revision": git("rev-parse", "HEAD"),
        "git_dirty": bool(git("status", "--porcelain", "--untracked-files=no")),
        "unity_version": unity_version(),
        "created_utc": datetime.datetime.now(datetime.timezone.utc).isoformat(timespec="seconds"),
        "host_os": platform.platform(),
        "host_cpu_count": os.cpu_count(),
        "suite": str(SUITE.relative_to(ROOT)),
        "hardware_label": args.hardware_label or "",
    }
    for key in ("build_configuration", "scripting_backend", "burst", "jobs_debugger", "leak_detection", "os", "cpu", "cpu_threads",
                "system_memory_mb", "gpu", "graphics_api", "rules", "scenario", "fps"):
        if key in first_meta:
            meta[key] = first_meta[key]
    return meta


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("--out", help="output directory")
    parser.add_argument("--workloads", default="", help="comma list of workload ids (default: all)")
    parser.add_argument("--populations", default="", help="comma list of population ids; naming a stress population selects it")
    parser.add_argument("--group", choices=["headless", "rendered"], default="", help="only one group")
    parser.add_argument("--include-stress", action="store_true", help="include the stress populations (5000, 10000)")
    parser.add_argument("--replicates", type=int, default=0, help="override the replicate count of the suite")
    parser.add_argument("--analyze-only", action="store_true", help="do not run Unity; read the output directory")
    parser.add_argument("--dry-run", action="store_true", help="print the commands only")
    parser.add_argument("--hardware-label", default="", help="free text naming the machine, used to match absolute budgets")
    parser.add_argument("--list", action="store_true", help="list the cases and exit")
    args = parser.parse_args()

    suite = benchlib.load(SUITE)
    split = lambda text: [t for t in text.split(",") if t]
    cases = expand(suite, split(args.workloads), split(args.populations), args.group, args.include_stress)
    if args.list:
        for case in cases:
            print(f"{case['id']:32} {case['group']:9} agents={case['population_target']:<6} warmup={case['warmup_s']}s measure={case['measure_s']}s x{case['replicates']}"
                  + ("  stress" if case["stress"] else ""))
        return 0
    if not args.out:
        parser.error("--out is required")
    out_dir = Path(args.out).resolve()
    out_dir.mkdir(parents=True, exist_ok=True)
    if not args.analyze_only and not args.dry_run and not os.environ.get("UNITY_PATH"):
        print("bench_run: UNITY_PATH is not set", file=sys.stderr)
        return 3

    results, first_meta, failed = [], {}, False
    for case in cases:
        code = None if args.analyze_only else run_case(case, suite, out_dir, args)
        if args.dry_run:
            continue
        files = replicate_files(out_dir / case["id"].replace("/", "_"))
        replicates, flats = [], []
        for tag in sorted(files):
            replicate, flat = analyse_replicate(files[tag], case)
            replicate["tag"] = tag
            replicates.append(replicate)
            flats.append(flat)
            if "meta" in replicate and not first_meta:
                first_meta = replicate["meta"]
        ok = [r for r in replicates if r["status"] == "ok"]
        status = "ok" if ok and len(ok) == len(replicates) and code in (None, 0) else "failed"
        failed |= status != "ok"
        results.append({
            **{k: case[k] for k in ("id", "workload", "population", "population_target", "stress", "group", "about", "set", "warmup_s", "measure_s")},
            "status": status, "unity_exit_code": code,
            "replicates": [{k: v for k, v in r.items() if k != "meta"} for r in replicates],
            "metrics": summarise(replicates, flats),
        })
    if args.dry_run:
        return 0
    document = benchlib.clean({"schema": benchlib.SCHEMA, "kind": "bench-results", "metadata": host_metadata(first_meta, args), "cases": results})
    benchlib.dump(out_dir / "results.json", document)
    print(f"bench_run: wrote {out_dir / 'results.json'} ({len(results)} cases, {'FAILED cases present' if failed else 'all ok'})")
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main())
