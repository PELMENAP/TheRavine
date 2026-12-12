#!/usr/bin/env python3
"""Stage D lighting experiment: statistics over `~gfx gi trace` CSV files.

  stage_d_stats.py summary RUN.csv [RUN.csv ...] [--warmup 30]
  stage_d_stats.py compare BASE_DIR OTHER_DIR [--warmup 30]
  stage_d_stats.py sectors RUN.csv [--window 30]
  stage_d_stats.py selftest

A scenario is a directory with one CSV per run. `compare` prints OTHER minus BASE for the median of per-run
medians, p95 and p99 frame time, and marks a difference inconclusive when it is not larger than the run-to-run
spread of either side. Reports shorter than the target protocol (30 s warm-up, five 120 s runs) are flagged.
Measurements and captures stay outside git; only this tool is tracked.
"""
import csv
import statistics
import sys
from pathlib import Path

TARGET_RUNS, TARGET_SECONDS = 5, 120.0


def percentile(values, q):
    ordered = sorted(values)
    if not ordered:
        return float("nan")
    k = (len(ordered) - 1) * q
    lo = int(k)
    hi = min(lo + 1, len(ordered) - 1)
    return ordered[lo] + (ordered[hi] - ordered[lo]) * (k - lo)


def load(path):
    with open(path, newline="") as handle:
        return [row for row in csv.DictReader(handle)]


def frames(rows, warmup):
    kept = [r for r in rows if float(r["t"]) >= warmup]
    return kept, [float(r["dt_ms"]) for r in kept]


def run_stats(path, warmup):
    rows = load(path)
    kept, dt = frames(rows, warmup)
    if not dt:
        return None
    duration = float(kept[-1]["t"]) - float(kept[0]["t"])
    return {
        "file": str(path), "frames": len(dt), "seconds": duration,
        "median": statistics.median(dt), "p95": percentile(dt, 0.95), "p99": percentile(dt, 0.99),
        "max": max(dt), "mean": statistics.fmean(dt),
        "built": sum(max(0, int(r["built_delta"])) for r in kept),
        "mode": kept[-1].get("effective", ""), "fallback": kept[-1].get("fallback", ""),
    }


def spread(values):
    return (max(values) - min(values)) if len(values) > 1 else 0.0


def scenario(directory, warmup):
    runs = [run_stats(p, warmup) for p in sorted(Path(directory).glob("*.csv"))]
    return [r for r in runs if r]


def summarize(runs):
    out = {"runs": len(runs)}
    for key in ("median", "p95", "p99"):
        values = [r[key] for r in runs]
        out[key] = statistics.median(values)
        out[key + "_spread"] = spread(values)
    out["short"] = len(runs) < TARGET_RUNS or any(r["seconds"] < TARGET_SECONDS for r in runs)
    return out


def verdict(delta, spread_a, spread_b):
    return "inconclusive" if abs(delta) <= max(spread_a, spread_b) else ("slower" if delta > 0 else "faster")


def cmd_summary(paths, warmup):
    print("file,frames,seconds,median_ms,p95_ms,p99_ms,max_ms,built_blocks,effective,fallback")
    for path in paths:
        s = run_stats(path, warmup)
        if s:
            print(f"{s['file']},{s['frames']},{s['seconds']:.1f},{s['median']:.3f},{s['p95']:.3f},{s['p99']:.3f},"
                  f"{s['max']:.3f},{s['built']},{s['mode']},{s['fallback']}")


def cmd_compare(base_dir, other_dir, warmup):
    a, b = summarize(scenario(base_dir, warmup)), summarize(scenario(other_dir, warmup))
    if not a["runs"] or not b["runs"]:
        print("no runs found")
        return 1
    print(f"base {base_dir}: {a['runs']} runs   other {other_dir}: {b['runs']} runs")
    if a["short"] or b["short"]:
        print(f"SHORT: protocol is {TARGET_RUNS} runs of {TARGET_SECONDS:.0f} s after the warm-up; this report is shorter")
    print("metric,base,base_spread,other,other_spread,delta,verdict")
    for key in ("median", "p95", "p99"):
        delta = b[key] - a[key]
        print(f"{key}_ms,{a[key]:.3f},{a[key + '_spread']:.3f},{b[key]:.3f},{b[key + '_spread']:.3f},{delta:+.3f},"
              f"{verdict(delta, a[key + '_spread'], b[key + '_spread'])}")
    return 0


def sector_events(rows, window):
    """Frames where the sector index changed, with the worst frame and built blocks in the window that follows."""
    events = []
    previous = None
    for i, row in enumerate(rows):
        sector = int(row["sector"])
        if previous is not None and sector != previous:
            tail = rows[i:i + window]
            events.append({
                "t": float(row["t"]), "from": previous, "to": sector, "active": int(row["active_blocks"]),
                "worst_ms": max(float(r["dt_ms"]) for r in tail),
                "built": sum(max(0, int(r["built_delta"])) for r in tail),
            })
        previous = sector
    return events


def cmd_sectors(path, window):
    rows = load(path)
    base = statistics.median([float(r["dt_ms"]) for r in rows]) if rows else 0.0
    print(f"median frame {base:.3f} ms, window {window} frames")
    print("t,from,to,active_blocks,worst_ms,spike_x,built_blocks")
    for e in sector_events(rows, window):
        print(f"{e['t']:.2f},{e['from']},{e['to']},{e['active']},{e['worst_ms']:.2f},{e['worst_ms'] / base if base else 0:.1f},{e['built']}")


def selftest():
    assert abs(percentile([1, 2, 3, 4, 5], 0.5) - 3) < 1e-9
    assert abs(percentile([1, 2, 3, 4, 5], 0.99) - 4.96) < 1e-9
    assert verdict(0.2, 0.5, 0.1) == "inconclusive" and verdict(2.0, 0.5, 0.1) == "slower" and verdict(-2.0, 0.5, 0.1) == "faster"
    rows = [{"t": str(i * 0.01), "dt_ms": "10" if i != 5 else "40", "sector": "0" if i < 4 else "1",
             "active_blocks": "9", "built_delta": "0" if i != 5 else "2"} for i in range(10)]
    events = sector_events(rows, 5)
    assert len(events) == 1 and events[0]["worst_ms"] == 40 and events[0]["built"] == 2
    assert summarize([{"median": 1, "p95": 2, "p99": 3, "seconds": 10}])["short"]
    print("selftest ok")


def main(argv):
    warmup, window = 30.0, 30
    args = []
    it = iter(argv[1:])
    for token in it:
        if token == "--warmup":
            warmup = float(next(it))
        elif token == "--window":
            window = int(next(it))
        else:
            args.append(token)
    if not args:
        print(__doc__)
        return 2
    command, rest = args[0], args[1:]
    if command == "selftest":
        selftest()
        return 0
    if command == "summary" and rest:
        cmd_summary(rest, warmup)
        return 0
    if command == "compare" and len(rest) == 2:
        return cmd_compare(rest[0], rest[1], warmup)
    if command == "sectors" and len(rest) == 1:
        cmd_sectors(rest[0], window)
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    sys.exit(main(sys.argv))
