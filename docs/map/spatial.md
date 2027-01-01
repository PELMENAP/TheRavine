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
7. `SpatialMemory.Checkpoint.cs` stores ages on the population record. Pre-v15 agents start empty. A changed resolution drops indexed geography and retains world-space landmarks.

## Invariants

- Colony boards and messages can supply targets. Only direct observations and movement populate the personal graph. Birth creates new storage even for a shared brain.
- General confidence halves every 600 seconds by default. Route reinforcement uses a longer decay. Access evaluates age against `SimulationClock`.
- Model ownership survives slot swaps. Native arrays grow on demand. Search uses the shared window budget and an individual slice.
- `NestDebugView.SampleMembers` sums living members’ navigation counters for the inspector. No member receives another member’s records.
- Diagnostics on `EntityModel.Memory` include record count, familiarity, discoveries, misses, failed moves, evictions, searches, expansions, partial routes and remaining waypoints.

## Hot paths

See `docs/map/HOT_PATHS.md`. Profiler markers cover observation and routing.

## Ownership and scheduling

- `SpatialMemory.Storage.cs` owns native region, chain head, path and exit buffers. They grow to powers of two. Eviction removes both ends of all affected edges before index reuse.
- `SpatialMemory.Edges.cs` timestamps outgoing observations separately. A reversal clears a disproved obstacle but does not refresh existing exit experience.
- `SpatialMemory.Navigation.cs` provides one queue set and workspace pool per planner. `EntityManager.TickAgents` resets credits once per tick window, across batches.
- 4096 expansions by default. Each active request gets up to 32 per turn. Rotate the active queue and admit up to three urgent requests per ordinary request under contention.
- Queue links belong to the model. `AgentRows.Remove`, command cancellation and restore detach the owner. Disabling memory drains the queues. The planner frees retained workspaces at shutdown.
- `SpatialMemory.Frontier.cs` reviews 16 records and the last choice every two simulation seconds. A local boundary hands control back to exploratory steering.
- Version 16 writes origin, direction, reinforcement, age and traversal cost. Version 15 exits lack independent ages and become speculative. Restore ranks regions and landmarks if space shrank.
- Travel objectives carry a kind and a position. A nearer compatible source must exceed the switch margin. Failed visits, incomplete coverage and a verified arrival have distinct outcomes.

## Memory model

Calculated estimates in MiB for personal spatial state plus the shared pool, excluding the existing simulation, allocator metadata, fragmentation and transient copies during growth or checkpoint IO.

| Population | Empty, cold | 32 regions | 256 regions |
|---:|---:|---:|---:|
| 100 | 0.13 | 0.51 | 2.14 |
| 1,000 | 1.26 | 3.37 | 19.63 |
| 10,000 | 12.52 | 31.93 | 194.59 |
| 50,000 | 62.56 | 158.88 | 972.18 |

- Assume 64-bit managed shell and scalar fields of about 512 B, three 32 B array headers, eight 8 B recent keys, eight 24 B failures and sixteen 28 B landmarks. Fixed estimate 1312 B per agent.
- Add 48 B per reserved region (including chain links), 2 B per bucket, 12 B per reserved directed exit and 4 B per path slot. Buckets equal region capacity.
- The two experienced columns assume respectively 32 and 512 exits, paths of 8 and 32 slots, neutral capacity genes and no larger past reservations.
- Add about 4096 B of scheduler objects per population. Empty agents reserve no search arrays. Both experienced columns include all 32 retained workspaces at 256 nodes of 20 B plus 4 B heap indices.
- Formula in bytes: N × (1312 + 50R + 12E + 4P) + 4096 + 24 × sum of workspace capacities. Each native capacity uses its own high-water power of two.

## Inspection

Select one live `EntityView` GameObject in Play Mode, enable Scene Gizmos and choose Spatial Layers in the Inspector (default off). Labels and lines use only the selected model's records.
`SpatialMemory.Visual.cs` projects x,z at the selected body's height. A green half-edge is witnessed from that end, yellow is uncertain, red is a physical failure and magenta is temporary.
Other layers show confidence, danger spheres, remembered sources, the blue frontier, remaining white waypoints, destination and a state legend.

## Paired experiments

- `python3 tools/navigation_cases.py --out /tmp/navigation` prints 48 commands. Add `--population 100` to restrict the matrix. With UNITY_PATH, `--run` executes the printed cases.
- Each pair changes only spatial memory with the same control arm, founders, population limit, scenario settings and simulation seconds. Replicates draw independent randomness. Compare distributions.
- Cases vary spawn dispersion, persistent food supply, construction and decay, periodic food replenishment stops, chronic shortage and synchronized night-home pressure.
- Check actual living counts, building events and return activity before attributing differences. The settings create opportunities, without forcing a behaviour or spawning guaranteed walls.
- `SimulationLog.Navigation.cs` writes navigation_<stamp>.csv alongside it. Living counts through active and pending are gauges. Slots and bytes describe the pool, peak slots its high water.
- Window used and limit are the current window. Max and violations cover the run. Use expansion and allowance deltas for utilization. Schedule ms includes admission and search with perf logging.
- Queue seconds accrue at admission or cancellation. Waiting seconds include active computation waits. Idle seconds count Idle commands outside Rest as a proxy for inactivity.
- Discoveries, revisits, evictions, searches, replans, cache reuse, failures and resource events include retired models. Blocked legs and consecutive blocks use physical motor results in both arms.
- Arrivals count completed moving commands with displacement. Distance and energy per arrival are cumulative means. Familiar totals cover targeted planned moves to a familiar goal at departure.
- Visits count verified remembered arrivals in reach. Misses include local contradictions. Food and fuel count deposits, materials count stone deposits and blocks installed, built counts new cells.
- Compare increments across equal time intervals and normalize deliveries by living agent-seconds. Profiler markers are `SpatialMemory.Schedule`, `SpatialMemory.Route` and `SpatialMemory.Observe`.
