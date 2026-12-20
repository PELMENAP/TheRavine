# Performance diagnostics and benchmarks

What each tool measures, what it cannot say, and how to compare runs. No baseline number is stored in git until someone records one deliberately (see "Baselines").

## Four kinds of requirement

| Kind | Where it is checked | Fails CI |
|---|---|---|
| Hard correctness (scheduling rows, active rows, no inactive writes, sample validity) | EditMode tests | yes |
| Zero allocation on hot paths | `AllocationAssert.Zero` in EditMode tests; `gc_alloc_bytes_per_sim_s` in `tools/bench_compare.py` | yes (tests); the comparison fails on an allocation rise |
| Relative timing regression against a baseline from comparable hardware | `tools/bench_compare.py` | no, unless `--strict-timing` |
| Hardware-specific absolute limits | `tools/benchmarks/budgets.json`, section `absolute`, per hardware label; empty by default | no, unless `--strict-timing` |

Timing on shared runners is noise. `tools/benchmarks/budgets.json` is policy (limits in percent, noise guard), not measurement.

## Frame bottleneck classifier

`FrameBottleneckClassifier` reads `FrameTimingManager` once per frame into a `FrameBottleneckAnalyzer` (60-frame rolling window, preallocated, no allocation per sample). It is a hint for what to profile next. It is not a substitute for the Unity Profiler or a GPU capture.

- Samples: total frame time (`cpuFrameTime`), main thread (`cpuMainThreadFrameTime`), render thread (`cpuRenderThreadFrameTime`), GPU (`gpuFrameTime`). The main-thread present wait (`cpuMainThreadPresentWaitTime`) is subtracted: a wait is not productive work. `FrameTiming` reports no separate present wait for the render thread.
- A reading that is not finite, negative or beyond `FrameSample.MaxFrameMs` rejects the whole sample (counted in `Rejected`). A zero GPU or render-thread time means "not reported", never "fast".
- The manager returns frames a few frames late and sometimes none; frames already seen are skipped by `cpuTimeFrameComplete`. The state is `Warming` until the first frame arrives.
- States: `CpuMain`, `CpuRender`, `Gpu` (a stage busy for at least 80% of the frame), `Mixed` (two such stages within 10% of the frame), `FrameLimited` (no stage saturated and the main thread mostly waiting), `Unknown`.
- `Unknown` is also the answer when the GPU time is not reported and no CPU stage is saturated: a wait on the GPU and a wait on the presentation interval look the same.
- The published state changes only after the same candidate repeats three evaluations in a row; fewer than 20 valid samples give `Unknown`.
- Availability is explicit: `State` (`Disabled`, `Unsupported`, `Warming`, `Active`), `GpuAvailable`, `RenderThreadAvailable`. Batch mode, a null graphics device and a player without Frame Timing Stats report `Unsupported` and nothing else changes.
- Frame Timing Stats is enabled for development builds only (`FrameTimingBuildSetup`, restored after the build). In the editor, enable it in Player Settings.

## Performance window

`SimulationDebugDashboard` owns `PerfDiagnosticsPanel`. Toggle: `<Keyboard>/f4` (field `perfToggleBinding`); F1 is the control hints and F3 the FPS overlay. It opens only while the gameplay input map is active, like the F3 overlay.

- Debug tooling only: `Debug.isDebugBuild` and `WorldAuthority.IsSoloAuthority` (docs/SECURITY.md, section 3). A release build or a shared session never shows the window, and the existing dashboard follows the same gate.
- Shows: bottleneck and availability, frame mean and P50/P95/P99, main-thread, render-thread and GPU time, agents, active agents of the last tick batch, scheduled instinct/utility/survey rows (dense or sparse), the render scale, and the last comparison.
- Hidden, it polls no frame timings, observes no scheduling counters and builds no strings.

## Render scale comparison

The button in the window runs 1.0, then 0.5: 2 s warm-up and 6 s measurement each. The scale goes through `IRenderScaleControl` on `ClientGraphics`: only the runtime pipeline instance is changed, saved settings and the shared URP asset are not written, and the previous scale returns when the run ends, is cancelled, the window closes, the dashboard is disabled, or the pipeline is rebuilt by a settings change. In batch mode or without a device the request is refused.

The verdict `Sensitive` (GPU frame time, or the total frame time when the GPU time is missing, at most 85% of the native one) is supporting evidence of a GPU limit. It is not proof: a lower scale also shrinks render-thread work and fill-bound post-processing. `Insensitive` does not exclude the GPU either.

## Benchmark suite

`tools/benchmarks/suite.json` lists populations (200, 2000, and the stress targets 5000 and 10000, run only with `--include-stress` or by naming them) and workloads: `normal`, `diag_off`, `density`, `urgent_sparse`, `mass_death`, `colonies4`, `colonies12`, `nest_fields_active`, `nest_fields_settled`, `labels_visible`, `labels_hidden` (headless, CPU) and `render_scales` (rendered, GPU). Populations live in this file; no runtime code knows them. Nothing says the project sustains the stress targets; run them to find out.

Overrides reach the run through `HeadlessSimulation` (`-simSet "scope.property=value;..."`, scopes `manager`, `rules`, `scenario`): the scene's `EntityManager`, a temporary rules copy and a temporary scenario. Committed assets and gameplay defaults are untouched. `scenario.colonyCount` resizes the colony list and spreads the nests.

```bash
export UNITY_PATH=/path/to/Unity
python3 tools/bench_run.py --list
python3 tools/bench_run.py --out build/bench --populations p200,p2000 --hardware-label my-desktop
python3 tools/bench_run.py --out build/bench --populations p5000 --workloads normal    # a stress target
python3 tools/bench_run.py --out build/bench --analyze-only                            # re-read an output directory
```

Headless cases measure CPU simulation: `ProfilerRecorder` markers from the simulation log with `perfColumnsEnabled` (docs/simulation_log.md), the `sched_*` columns, throughput (simulated seconds per wall second) and memory read just before the run ends. GPU and render-thread time are marked as not measured there. The rendered case needs a display and a GPU, runs the editor without `-batchmode`, and records frame percentiles for both render scales and the GPU time where the platform reports it.

Percentiles over a headless run are over the windows of the log (one window per `sampleInterval`): `tick_window_ms.p95` is the 95th percentile of the per-window mean time of one `RunTickBatch`. Frame-level maxima come from `perf_frame_ms_p95` and `perf_frame_ms_max`. Each case runs several independent replicates (no shared seed); the case value is the median of the replicates and `spread_pct` shows how far they differ.

Nothing is "diagnostics off" without a cost to compare: `diag_off` runs without perf columns, so compare its `throughput.*` with `normal`.

## Results file

`results.json`: `metadata` (git revision and dirty flag, Unity version, build configuration, scripting backend, Burst, jobs debugger and leak detection, OS, CPU, GPU, graphics API, rules, scenario, fps, hardware label, creation time), then per case: target and actual population, set overrides, warm-up and measurement seconds, replicates (status, rows, per-column sample counts, GPU availability), and `metrics` (flat names: `population.*`, `active_per_batch`, `rows.*`, `tick_window_ms.*`, `tick_agents_ms.*`, `frame_ms_p95.*`, `system.<marker>.*`, `gc_alloc_bytes_per_sim_s`, `throughput.*`, `memory.*`, `render.*`). A measurement that is missing is `null`, never zero. Resolution and render scale are in the rendered files; a headless run has none.

## Comparing revisions

```bash
python3 tools/bench_compare.py build/base/results.json build/head/results.json --hardware-label my-desktop
python3 tools/bench_compare.py build/base/results.json build/head/results.json --strict-timing
```

- Runs on different Unity version, CPU, GPU, OS, Burst setting, scripting backend or build configuration are listed as not comparable and timing is not judged.
- An allocation rise (`allocation` in the budgets) fails; a timing rise over its limit warns, and fails with `--strict-timing` unless the replicates spread more than `noise_spread_pct`.
- Hard failures: too few replicates, a population under half of its target, no samples of the required marker.
- Exit status: 0 no failure, 1 failure, 3 bad input.

## Baselines

A baseline is a `results.json` recorded on named hardware from a clean working tree:

```bash
python3 tools/bench_compare.py --update-baseline build/bench/results.json --label my-desktop
```

The command refuses a run with failed cases or a dirty tree. Commit the file with the reason (an intended cost, a new workload) in the message. Do not copy a number from one machine into the budgets of another.
