# Performance diagnostics and benchmarks
Root: `Assets/Scripts/EntitySystem/AI/Debug/`. Assembly: `EntitySystem`. Tests: `Assets/Tests/EditMode/`, `Assets/Tests/Performance/`. Long form: `docs/BENCHMARKS.md`.

## Entry points
- `FrameSample.Create` drops waits from thread times and rejects non-finite readings; thresholds are `BottleneckThresholds.Default`.
- `FrameBottleneckAnalyzer` (`Assets/Scripts/EntitySystem/AI/Debug/FrameBottleneckAnalyzer.cs`): rolling window, `Classify`, three-in-a-row publication, percentiles; no engine calls.
- `FrameSample.Create` drops waits from thread times and rejects non-finite readings; thresholds in `BottleneckThresholds.Default`.
- `RenderScaleComparison` (`Assets/Scripts/EntitySystem/AI/Debug/RenderScaleComparison.cs`): 1.0 then 0.5 through `IRenderScaleControl`; `Cancel` and `Dispose` restore the previous scale.
- `IRenderScaleControl` (`Assets/Scripts/Core/Settings/GraphicsOptions.cs`): implemented by `ClientGraphics` on its runtime pipeline copy only, never on a shared asset or saved settings.
- `SchedulingCounters.Observed` keeps the `Last*` values of the newest batch for the window; the window sums stay with `Enabled`.
- `FrameTimingBuildSetup` (`Assets/Scripts/Editor/FrameTimingBuildSetup.cs`): Frame Timing Stats on for development builds only, restored after the build.

## Benchmarks
- `tools/bench_run.py` runs `tools/headless_run.sh` per case (`--set`, `--meta`, `--rendered`) and writes the results file; `tools/bench_compare.py` compares two files; `tools/benchlib.py` is shared.
- `HeadlessSimulation` applies `-simSet` to the `EntityManager`, a temporary rules copy and a temporary scenario, and writes `r<replicate>_bench_meta.json` with `-simMeta 1`.
- Rendered runs: `-benchRenderOut`, `-benchRenderWarmup`, `-benchVisMode`, `-benchVisScenario` are read by `RenderedBenchmark`; reports include `"visibility"` and `ShouldEvaluateHiZ`.
- `Assets/Tests/Performance/` (`EntitySystem.Tests.Performance`, category `Performance`) records helper timings with `Unity.PerformanceTesting` and asserts none; CI excludes the category.
- Tests: `FrameBottleneckTests`, `RenderScaleComparisonTests`, `HelperPerformanceTests`.
- Biosphere density (`biosphereMaxCellsPerChunk` 1024): run the 100k load of `docs/simulation_log.md` with the old and the new cap; compare `tick_ms_mean`, `cell_count` and `gc_alloc_bytes`.
  A chunk holds about 124 bytes per cell slot.
