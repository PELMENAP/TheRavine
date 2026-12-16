#!/usr/bin/env python3
"""Stage D lighting experiment: statistics over `~gfx gi trace` CSV files.

  stage_d_stats.py summary RUN.csv [RUN.csv ...] [--warmup 30]
  stage_d_stats.py compare BASE_DIR OTHER_DIR BASE_MODE OTHER_MODE [--warmup 30]
  stage_d_stats.py sectors RUN.csv [--window 30]
  stage_d_stats.py selftest

Modes are Existing, SurfaceCache and Probes. A scenario is a directory with one CSV per run. `compare` prints OTHER minus BASE for the median of per-run
medians, p95 and p99 frame time, and marks a difference inconclusive when it is not larger than the run-to-run
spread of either side. Reports shorter than the target protocol (30 s warm-up, five 120 s runs) are flagged.
Measurements and captures stay outside git; only this tool is tracked.
"""
import csv
import math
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
    with open(path, newline="", encoding="utf-8-sig") as handle:
        reader = csv.DictReader(handle, strict=True)
        required = {"t", "dt_ms", "sector", "active_blocks", "built_delta", "requested", "effective", "fallback"}
        fields = reader.fieldnames or []
        if not required.issubset(fields) or len(fields) != len(set(fields)):
            raise ValueError(f"{path}: invalid trace header")
        rows = []
        previous = -1.0
        for row in reader:
            if None in row or None in row.values():
                raise ValueError(f"{path}:{reader.line_num}: wrong column count")
            t, dt = float(row["t"]), float(row["dt_ms"])
            if not math.isfinite(t) or not math.isfinite(dt) or t < previous or dt < 0:
                raise ValueError(f"{path}:{reader.line_num}: invalid frame timing")
            previous = t
            rows.append(row)
        return rows


def frames(rows, warmup):
    kept = [r for r in rows if float(r["t"]) >= warmup]
    return kept, [float(r["dt_ms"]) for r in kept]


def run_stats(path, warmup, expected=None):
    rows = load(path)
    kept, dt = frames(rows, warmup)
    if not dt:
        raise ValueError(f"{path}: no frames after warm-up")
    states = {(r["requested"], r["effective"], r["fallback"]) for r in kept}
    if expected is not None and states != {(expected, expected, "None")}:
        raise ValueError(f"{path}: expected {expected} without fallback, got {sorted(states)}")
    duration = float(kept[-1]["t"]) - float(kept[0]["t"])
    return {
        "file": str(path), "frames": len(dt), "seconds": duration,
        "median": statistics.median(dt), "p95": percentile(dt, 0.95), "p99": percentile(dt, 0.99),
        "max": max(dt), "mean": statistics.fmean(dt),
        "built": sum(max(0, int(r["built_delta"])) for r in kept),
        "mode": kept[-1]["effective"] if len(states) == 1 else "mixed",
        "fallback": kept[-1]["fallback"] if len(states) == 1 else "mixed",
    }


def spread(values):
    return (max(values) - min(values)) if len(values) > 1 else 0.0


def scenario(directory, warmup, expected):
    if expected not in ("Existing", "SurfaceCache", "Probes"):
        raise ValueError(f"unknown mode {expected}")
    runs = [run_stats(p, warmup, expected) for p in sorted(Path(directory).glob("*.csv"))]
    if not runs:
        raise ValueError(f"{directory}: no runs found")
    return runs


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


def cmd_compare(base_dir, other_dir, base_mode, other_mode, warmup):
    a = summarize(scenario(base_dir, warmup, base_mode))
    b = summarize(scenario(other_dir, warmup, other_mode))
    print(f"base {base_dir}: {a['runs']} runs   other {other_dir}: {b['runs']} runs")
    if a["short"] or b["short"] or warmup < 30:
        print(f"SHORT: protocol is {TARGET_RUNS} runs of {TARGET_SECONDS:.0f} s after 30 s warm-up")
        return 1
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
    if not math.isfinite(warmup) or warmup < 0 or window < 1:
        raise ValueError("invalid warm-up or window")
    command, rest = args[0], args[1:]
    if command == "selftest":
        selftest()
        return 0
    if command == "summary" and rest:
        cmd_summary(rest, warmup)
        return 0
    if command == "compare" and len(rest) == 4:
        return cmd_compare(*rest, warmup)
    if command == "sectors" and len(rest) == 1:
        cmd_sectors(rest[0], window)
        return 0
    print(__doc__)
    return 2


if __name__ == "__main__":
    try:
        sys.exit(main(sys.argv))
    except (ValueError, OSError, csv.Error, StopIteration) as error:
        print(f"invalid input: {error or 'missing option value'}", file=sys.stderr)
        sys.exit(2)
