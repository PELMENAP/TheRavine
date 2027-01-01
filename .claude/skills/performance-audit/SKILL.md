---
name: performance-audit
description: Check or improve the performance of simulation code; find whether a change is on a hot path, choose an existing data structure, verify complexity, Burst compatibility and zero allocation, and measure before and after. Use when a task mentions speed, allocations, GC, frame time, tick time, a Job or Burst change, or touches a file listed in docs/map/HOT_PATHS.md.
---

# Performance audit

Canonical rules: `docs/OPTIMIZATION.md` (mandatory), `docs/map/HOT_PATHS.md` (the list), `docs/BENCHMARKS.md` (tools and policy). `docs/ALGORITHMS.md` is an optional reference: open it only when no existing structure answers a symptom.

## Workflow

1. Identify the path: `python3 tools/verify.py hot --base HEAD` lists changed files named in `HOT_PATHS.md` and prints allocation hints in their added lines. A hint is a place to look, not a verdict.
   A method added to a tick but missing from `HOT_PATHS.md` is added there.
2. Classify with `docs/OPTIMIZATION.md` section 2 (hot) and section 9 (not worth optimizing). State which one applies.
3. Complexity at the design target (section 1), in the number of active rows, not the population.
4. Reuse before writing: the table of section 5 (spatial grid, chunk indices, per-colony caches, Top-K, `NativeColumn<T>`). A per-agent array follows `add-agent-soa`.
5. Jobs and Burst (section 7): unmanaged data only, no managed calls, no resize while a job runs, unique writable indices in parallel jobs, no extra `Complete`.
6. Allocation: every changed hot method gets an `AllocationAssert.Zero` test over repeated calls after warm-up. Existing tests: `BrainAllocationTests`, `FoodLookupAllocationTests`, `TickWindowBudgetTests`.
7. Keep a naive reference version for a non-trivial optimization and compare outputs on random inputs (section 10).
8. Constants of agent simulation go to `SimulationRules`; time comes from `SimulationClock`.

## Required checks (no Unity)

```bash
python3 tools/verify.py hot --base HEAD
python3 tools/verify.py docs
```

Static reasoning about complexity is reported as a static conclusion.

## Measurement (needs Unity; optional profiling, required before claiming a gain)

```bash
python3 tools/bench_run.py --list
python3 tools/bench_run.py --out build/bench --populations p200,p2000
python3 tools/bench_compare.py BASELINE.json build/bench/results.json
```

Record the marker time or log column before and after, the scene and the population. Compare only runs from the same hardware; a baseline is recorded deliberately (`docs/BENCHMARKS.md`, "Baselines").
Without Unity: report "not measured", claim no gain, say what to run. Timing differences below the noise guard in `tools/benchmarks/budgets.json` are not a result.
