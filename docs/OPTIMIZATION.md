# TheRavine Optimization Guide

The scale of life is the world's main resource. Every millisecond saved becomes one more creature, one more connection, one more step of adaptation.

This file is the contract for hot-path code: budgets, constraints, the structures to reuse, the SoA registry, jobs, verification and the procedure at the end.
General algorithmic techniques (invariants, pruning, closed forms, a symptom → technique catalog) are in [ALGORITHMS.md](ALGORITHMS.md);
open it only when the procedure sends you there.

---

## 1. Budget Before Code

A frame is 16.6 ms. The world tick is shared by all creatures, so before writing code, estimate how much of that budget one creature gets.

- Estimate complexity against the creature count before implementing: O(N²) on 10⁴ agents is 10⁸ operations, and the frame is already lost.
- Two population numbers. The configured ceiling is `EntityManager.maxPopulation` (200 by default) plus `SimulationRules.PredatorCount`. The design target for complexity estimates is 10⁴ agents. An estimate must fit at the design target; a measurement is taken at the configured ceiling.
- Rule of thumb: about 10⁸ simple operations per second per core; Burst with SIMD gives several times more.
- If the estimate does not fit, change the algorithm instead of micro-optimizing.
- Measure on the worst-case scenario: maximum creatures, maximum events, worst density.
- A small brute force is fine when its size is bounded and known: depth 4 with branching 12 is ~2·10⁴ calls. Compute the bound, do not guess it.
- Budgets that already exist in code are the law. The agent tick is paced by `TickWindowBudget` with `SimulationRules.AgentTickInterval`; world generation and world commands run against a `FrameBudget` deadline. New per-frame work on those paths takes the deadline and stops when it expires; it does not process "everything that is pending".
- Per-system budgets in milliseconds are not fixed in the repository yet. Until they are, a change must not increase the `ProfilerMarker` time of its system at the configured ceiling, and the measured values are stated with the change (section 10).

## 2. The Hot Path Is Sacred

The hot paths are listed in `docs/map/HOT_PATHS.md`.

- Zero allocations: no LINQ, `new[]`, `ToArray()`, `List`, closures, or boxing.
- Unity.Mathematics instead of Mathf.
- Buffers are allocated once and reused.
- `NativeArray` / `NativeList`: explicit `Dispose` and an `IsCreated` check.
- Virtual calls and interfaces in the tick only where unavoidable.
- Prefer branchless code in Burst loops: `math.select`, masks, and arithmetic instead of unpredictable `if`.
- No `Transform` and no other UnityEngine object access in the tick. A position is read from SoA data written by the system that moves the agent; transforms are only written, in an `IJobParallelForTransform`.
- No managed object dereference in an inner loop over neighbours or cells. The fields a loop filters by (colony, alive flag, kind) live in the same SoA as the positions it scans.
- One pass per query: a second scan of the same cells for a different predicate is merged into the first.
- No string building, `SetText`, or notification with work behind it per agent per tick. Views update on change (section 4).
- Every hot system has a `ProfilerMarker`, so its cost is visible without a code change.

## 3. Data Shaped by Computation

A data structure is defined by how it is traversed, not by how it is thought about.

- Mass per-agent computations (instincts, boids, colony fields): SoA `NativeArray` by ManagerIndex + Burst job.
- Dense indices instead of dictionaries keyed by id. On removal: swap-back and index synchronization across every SoA array (section 6).
- Flags and sets are bitmasks (`uint`, `ulong`); count with `math.countbits`, intersect with `&`.
- Hot fields separate from cold ones: only what the tick reads goes into the cache line. A job that reads one field of a large struct gets that field as its own array.
- Neural networks: weights in one contiguous buffer per layer, no per-neuron objects; batch many agents' ForwardPass into one job.
- Group by key with a counting sort (e.g. agents by grid cell) instead of a hash map of lists.
- A hash lookup is paid per query, not per sample: resolve the chunk or bucket once and index into it for the neighbouring cells.
- For consecutive samples in one chunk, keep the last key and lookup result (including a miss) within the pass. Measure key changes per sample before sorting. Preserve write order when later samples read earlier updates.
- For a sparse grid rebuilt each batch, `AgentSnapshotStream.IndexPositions` uses epoch tags and linear probing. It reserves at least two slots per possible entry, compares both coordinates on collisions and clears tags on epoch wrap. Test colliding keys, negative coordinates and a smaller second batch.

## 4. Do Not Recompute What Did Not Change

The world changes locally. Recomputation must be just as local.

- An aggregate is stored and patched by delta: when a creature leaves, subtract only its contribution.
- Dirty flag instead of recomputing every frame.
- Each object enters and leaves a structure O(1) times; a repeated event is a no-op.
- Rarely changing data is computed rarely: heavy decisions are spread across frames (time-slicing); some agents think this frame, others the next.
- Hysteresis on state switches (two thresholds instead of one) so agents do not thrash between states every frame.
- A lookup structure rebuilt every frame from the same inputs (index of loaded chunks, atlas of heights) is rebuilt only when a key enters or leaves it.
- Deduplicate chunk touches over the current consumers. A persistent atlas can contain older entries. Test moving from A to B while the atlas stays valid and check that A can expire after the idle interval.
- When merging passes, keep separate conditions for reads and writes. A stationary creature can skip adding compaction and still need the current ground speed. Compare moving, stopping and restarting after the ground changes.
- A cached camera must still be the active main camera. Test a handoff with the previous camera disabled and still alive.
- A view (label, mesh, material property) is rewritten only when its state key changed: pack what the view shows into an integer key and compare before building.

---

## 5. Reuse What Exists

Before writing a structure, check this table. A second spatial index or a second budget mechanism is a defect, not a feature. Paths are relative to `Assets/Scripts/`.

| Need | Use | Where |
|---|---|---|
| Neighbours of an agent within a radius | `EntitySpatialGrid`: counting-sort buckets, epoch dedupe; `Survey` (reference), `FindNearest`, `FindInRadius`; the tick uses `SurveySystem` | `EntitySystem/AI/Perception/` |
| Nearest food, food per chunk | `ChunkFoodIndex`: 64-bit row masks, `math.tzcnt` | `EntitySystem/AI/Perception/ChunkFoodIndex.cs` |
| Per-agent Burst computation | `InstinctSystem`, `UtilityPriorSystem` as the template: `Write(index, in input)`, `Schedule(ActiveRowList)` (only the rows written this batch; a range over `lo..hi` also runs the inactive rows between and rewrites their state), `Output(index)`, `RemoveSwapBack` | `EntitySystem/AI/Instinct/`, `EntitySystem/AI/Utility/` |
| Flocking | `BoidSystem`: bucket job + parallel job over 9 cells | `EntitySystem/AI/Flock/BoidSystem.cs` |
| Points of a mobile tier on the terrain lattice (critters) | Bucket = 8×8 food block of `CritterWorld` (counting sort in `CritterGridJob`, no hash); birds keep `PointGrid`; do not add another grid | `EntitySystem/AI/Critters/CritterJobs.cs`, `EntitySystem/AI/Flock/PointGrid.cs` |
| One job over many chunks with their own arrays (biosphere) | `ChunkSlot` table: raw pointers of one chunk plus per-tick scalars, `BiosphereStepJob : IJobParallelFor` writes only its own slot; one schedule call per tick | `EntitySystem/AI/Biosphere/ChunkSlot.cs` |
| Batched inference and training | `SharedHierarchicalBrain.EnqueueDecision` / `RunDecisions`, `PerceptronBatch`, `NeuralJobs` | `EntitySystem/AI/SharedAI/` |
| Per-agent float buffers | `ContextSlabs`, `FloatSlabPool` | `EntitySystem/AI/SharedAI/` |
| Colony fields (food, danger, trail, territory) | `NestState` with `ColonyFieldView`: `Mark`, `MarkPair`, `FieldAt`, decay job | `EntitySystem/AI/Nest/NestState.cs` |
| Scalar field on hashed cells | `WarmthField` | `EntitySystem/AI/Perception/WarmthField.cs` |
| Obstacles for a moving body (trees, blocks) | `ObstacleQuery.Resolve` over `IObstacleLookup`; shapes from `CollisionTable` | `ObjectSystem/Map/WorldGeneration/Collision/` |
| Movement along a curve over terrain | `MotionSystem`, `HeightAtlas`, `MovePlanner` | `EntitySystem/Job/` |
| Time-slicing the agent tick | `TickWindowBudget` | `EntitySystem/AI/TickWindowBudget.cs` |
| A deadline inside the frame | `FrameBudget` (`Now`, `TicksFromMs`, `Expired`) | `ObjectSystem/Map/WorldGeneration/FrameBudget.cs` |
| Rules inside the tick | `SimulationRules.Frame` by `ref readonly`, captured once per window by `CaptureFrame` | `EntitySystem/AI/Rules/` |
| Simulation time | `SimulationClock` | — |
| Random numbers | `RavineRandom` | — |
| Cell or chunk key | `Position2Int.Pack` | `Core/Utilities/Position2Int.cs` |
| Zero-allocation assertion | `AllocationAssert.Zero` | `Assets/Tests/EditMode/AllocationAssert.cs` |

## 6. SoA Registry

Every persistent per-agent array is indexed by `EntityModel.ManagerIndex` and sized from the capacity `maxPopulation + PredatorCount`. The map is [docs/map/agent-storage.md](map/agent-storage.md).

Contract:

- `AgentRows` is the only code that assigns `ManagerIndex` or changes the entity list (`Append`, `Remove`). Invariant: `entities[model.ManagerIndex] == model`. `RowOf` checks it in constant time; there is no search fallback.
  A removal whose index does not point at the model is refused and counted (`Violations`); it never removes another row.
- A table that follows removal implements `IAgentSoaTable` (`RemoveSwapBack(int index, int last)`: row `last` moves into `index`, then `last` is reset) and is registered in `AgentRows.BuildRegistry`.
  `AgentSoaRegistry` is built once, outside the tick; it throws on a null, a repeated or a late registration. A table that is null (an optional one whose rule is off) is skipped and never allocated.
  The removal loop walks an array and calls the tables in registration order; a table never reads another table. Interface dispatch stays on the managed side, jobs take the native arrays.
- Registered: `InstinctSystem`, `BoidSystem`, `UtilityPriorSystem`, `CasteThresholdSystem`, `SkillGraphStore`, `SpeechBus`; optional `AgentExperimentLogs` (`behaviourDescriptorsEnabled`, `motifTopK`), `NoveltyProgressSystem`, `HelpLog` (`helpLogEnabled`), `KnowledgeSystem` (`knowledgeEnabled`).
- Not registered: `SurveySystem` (batch-local, `BatchIdx`), `MotionSystem` (mover ownership map, moved by `AgentRows.Remove` before the list swaps), colony membership (`RemoveMember`, `RemapMember`),
  `EntitySpatialGrid` (marked stale; `GridSlot` is a snapshot slot, rebuilt at the next tick window), per-colony state, `CritterStore`.
- Plain columns use `NativeColumn<T>`: one owner, explicit reset value (not always default), `EnsureCapacity` by doubling outside a job, `Array` for jobs. Block storage, rings and lattices stay as they are.
- Ownership: whoever allocates a table disposes it once (`EntityManager`; `AgentExperimentLogs` owns its two logs); the registry and `AgentRows` own nothing.
- Index domains: `AgentIdx` is a persistent row, `BatchIdx` a slot in one batch, `GridSlot` a slot of the grid snapshot; none converts to another.

Adding a table: implement `IAgentSoaTable`, add it to `BuildRegistry`, write its spawn reset in `ColonyPopulation.RegisterEntity`, extend `AgentRowsLifecycleTests`.
`AgentSoaRegistryTests` fails for a type with `RemoveSwapBack(int, int)` that is not an `IAgentSoaTable` and for a table type that `BuildRegistry` does not take.

Rules:

- An index into a per-agent array is never cached across a tick window: it changes on any removal.
- Capacity grows by doubling and only outside a job; a job never resizes.

## 7. Jobs and Burst

- Burst attributes follow the existing jobs: `[BurstCompile(FloatPrecision.Low, FloatMode.Fast)]` for steering and instincts, `FloatPrecision.Standard` where positions accumulate.
- Schedule everything for the batch, combine the handles, call `Complete` once. `Complete` inside a per-agent loop is a defect.
- For independent gradient buffers, follow `SharedBrainPool.ApplyPendingGradients`. Schedule each brain's apply jobs, combine their handles, then run diagnostics and bookkeeping after completion. Compare empty, mixed and full batches with the serial path.
- A job that outlives the method stores its handle, and every reader completes it first (as `SharedHierarchicalBrain.CompletePending`).
  The life systems do the same (`BiosphereSystem`, `CritterSystem`, rule `lifeJobsDeferred`): a view may skip a rebuild while the tick is open instead of completing it.
- Allocators: `Persistent` for system buffers sized from capacity; `TempJob` only for scratch disposed in the same method; nothing is allocated per tick.
- A parallel job writes only its own index. Shared accumulators are per-thread slots summed after the job (as the gradient accumulators of `DelayedPerceptron`).
- Reading neighbours that the same job writes requires double buffering: read the previous state, write the next.
- Batch size starts from a job of similar cost that already exists (16 for per-agent neighbour work, 32 for birds, 8 for per-neuron work) and is changed only with a measurement.
- Managed work between two jobs (collecting inputs, applying outputs) is a plain indexed loop over the batch with no lookups by key.

## 8. Outside the Tick

The frame is also spent outside agents. The same budget applies.

- Rendering: shader properties are set through ids cached with `Shader.PropertyToID`, never by string per frame. Mass geometry is drawn instanced and indirect (as `GrassSystem`, `FarObjectRenderer`). Culling runs before any view update: a hidden label costs nothing.
- Network: one replication channel per piece of state — a `NetworkTransform` or an RPC, not both. State is sent at the server cadence (`sendInterval`), skipped when unchanged, and never broadcast per incoming call.
- Agents are not `NetworkObject`s: `AgentSnapshotStream` sends each client the agents inside its area of interest, `AgentPuppets` draws them (`docs/map/player-net.md`).
- Storage: file and `PlayerPrefs` writes do not run in the tick. Serialization and encryption go to the thread pool; there is no synchronous flush per event; writes are atomic (SECURITY §7).
- World generation: work is resumable and stops at the `FrameBudget` deadline (as `MapGenerator.SupplySimSquare`); dirty keys are collected and flushed once per frame.
- Text: a log or console line is not formatted when it will be dropped; a console redraws once per frame at most, not once per line.

## 9. Where Not to Optimize

Menu, editor tools, loading, one-off UI actions, debug dashboards that are off by default. There the code is written for clarity, and the rules of section 2 do not apply. Two conditions remain: the cost is zero while the feature is off, and everything an outside input controls is still bounded (SECURITY §6).

## 10. Verify the Fast with the Slow

- Every non-trivial optimization has a naive reference version.
- Stress test: random inputs, compare the Burst version against the managed version.
- A dedicated benchmark scenario with worst-case load; regressions are seen in measurements, not by eye.
- Hand-check the edge cases: empty input, a single element, values exactly on thresholds, boundaries of the domain.
- Tests that already guard the hot path live in `Assets/Tests/EditMode`: `AllocationAssert.Zero` (zero GC bytes over N calls), `BrainAllocationTests`, `SoaSwapBackTests`, `AgentRowsLifecycleTests`, `NativeColumnTests`, `TickWindowBudgetTests`. New hot code gets an allocation test through `AllocationAssert.Zero`; a new SoA system gets a swap-back test and a row in `AgentRowsLifecycleTests`.
- Measurement is the `ProfilerMarker` of the changed system, before and after, at the configured ceiling. Both numbers, the scene and the population go into the commit message.
- The benchmark suite, the run and comparison tools and the regression policy are in [BENCHMARKS.md](BENCHMARKS.md). Baselines are measured on the contributor's hardware and are not stored; thresholds in `tools/benchmarks/budgets.json` are policy, not measurements.
- A session without Unity cannot take the measurement: the report says so and claims no gain. An optimization without numbers is a refactoring.

---

## Procedure for the AI

0. Measure first: find or add the `ProfilerMarker` of the system and record its time at the configured ceiling (section 10). Without a measurement there is nothing to optimize.
1. Determine whether the code is on a hot path (section 2). If it is in the list of section 9, the rules of section 2 do not apply; say so in the report.
2. Estimate complexity at the design target (section 1).
3. Check the table of section 5: use the existing structure instead of writing a new one.
4. If the estimate still does not fit and no existing structure answers it, look up the symptom in [ALGORITHMS.md](ALGORITHMS.md).
5. If the code adds or changes a per-agent array, follow the SoA registry (section 6); if it adds a job, follow section 7.
6. If the code is at a trust boundary, validation stays at the boundary and is not repeated in the tick (SECURITY §4).
7. If the optimization is non-trivial, keep the naive version for comparison and add the tests of section 10.
8. Measure again. Done means: the marker time did not grow, `AllocationAssert.Zero` passes for hot code, and both numbers are in the commit message.

---

*Every millisecond the algorithm does not eat goes to life.*
