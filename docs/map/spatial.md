# Personal geography and navigation

Root: `Assets/Scripts/EntitySystem/AI/`. Tests: `Assets/Tests/EditMode/SpatialMemoryTests.cs`, `PopulationCheckpointTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `EntityModel` | `Assets/Scripts/EntitySystem/AI/Entity/EntityModel.Spatial.cs` | Observations, needs and travel hints |
| `SpatialMemory` | `Assets/Scripts/EntitySystem/AI/Perception/SpatialMemory.cs` | Model-owned region index, recent arrivals, directed failures and frontier choice |
| `SpatialMemory` | `Assets/Scripts/EntitySystem/AI/Perception/SpatialMemory.Places.cs` | Volatile resource and refuge expectations |
| `SpatialMemory` | `Assets/Scripts/EntitySystem/AI/Perception/SpatialMemory.Routes.cs` | Weighted A* with an indexed heap, reusable search generations and cached paths |
| `SimulationRules` | `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Spatial.cs` | Lifetimes in simulation seconds, costs, budget and exploration |

## Data flow

1. `ComputeDirections` uses terrain underfoot, danger, local warmth, shelter and nearest sightings. Region keys floor world x,z by cell size, including negative positions.
2. Entries record actual positions. A visit can reinforce an adjacent transition. A stationary sample updates terrain without another traversal.
3. `Select` scores expected yield, needs, danger and outbound and return costs. A closer missing sighting reduces availability independently of the surrounding terrain.
4. `PlanHint` separates remembered targets from visible and reachable objects. Eating and taking still require the ordinary sensor and collection checks.
5. `PlannedMoveCommand` resumes search through the command tick and sends each leg to `MovePlanner`. The heuristic is Euclidean distance in regions. Each step costs at least its length.
6. Diagonals require both side routes. Shortcutting requires a witnessed edge. `MotionSystem` still resolves swept collisions. A stalled physical collision outlasts an unexplained slow leg.
7. `SpatialMemory.Checkpoint.cs` stores ages on the population record. Older records start empty. A changed resolution drops indexed geography and retains world-space landmarks.

## Invariants

- Colony boards and messages can supply targets. Only direct observations and movement populate the personal graph. Birth creates new storage even for a shared brain.
- General confidence halves every 600 seconds by default. Route reinforcement uses a longer decay. Access evaluates age against `SimulationClock`.
- Model ownership survives slot swaps. Buffers are allocated at agent creation. Search is sliced by `SpatialExpansions` within the normal tick window.
- `NestDebugView.SampleMembers` sums living members’ navigation counters for the inspector. No member receives another member’s records.
- Diagnostics on `EntityModel.Memory` include record count, familiarity, discoveries, misses, failed moves, evictions, searches, expansions, partial routes and remaining waypoints.

## Hot paths

See `docs/map/HOT_PATHS.md`. Profiler markers cover observation and routing.
