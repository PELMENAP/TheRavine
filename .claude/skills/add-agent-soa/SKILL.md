---
name: add-agent-soa
description: Add, change or remove a persistent per-agent array or system (a table indexed by ManagerIndex), including its spawn reset, swap-back removal, clearing, disposal, tests and map. Use when a task adds a field or system whose rows follow an agent, or touches IAgentSoaTable, AgentRows.BuildRegistry or NativeColumn. Not for batch-local scratch buffers, per-colony state or grid snapshots.
---

# Add a per-agent storage table

Canonical contract: `docs/OPTIMIZATION.md` section 6. Map: `docs/map/agent-storage.md`. Do not restate them here; open them first.

## Decide the domain

- Rows that follow an agent across the colony lifetime and are indexed by `ManagerIndex`: a table, this skill applies.
- Batch-local scratch (`BatchIdx`), grid snapshot (`GridSlot`), per-colony state, motion ownership, colony membership: not a table. The map lists why and where each moves. Stop and use that mechanism.

## Workflow

1. Ownership: one class allocates and disposes the storage (`EntityManager` for systems, `AgentExperimentLogs` for experiment logs). The registry and `AgentRows` own nothing.
   An optional table is allocated only while its rule is on; otherwise it stays null.
2. Storage: plain columns use `NativeColumn<T>` with an explicit reset value; block storage, rings and lattices keep their own layout. Capacity comes from `maxPopulation + PredatorCount`, grows only outside a job.
3. Implement `IAgentSoaTable.RemoveSwapBack(int index, int last)`: row `last` moves into `index`, then `last` is reset to the empty value (not always `default`). `index == last` only resets.
4. Register: add a parameter to `AgentRows.BuildRegistry` (null for an optional table) and pass it from `ColonyPopulation` and `EntityManager`. Registration order only matters if a table must run before another; none may read another.
5. Spawn reset: write it next to the others in `ColonyPopulation.RegisterEntity`. A spawn into a reused slot must not see the previous agent.
6. Disposal: dispose in the owner's teardown, once, after jobs using the arrays have completed.
7. Constants of the table belong to `SimulationRules` (`[FrameField]` if read on a hot path, then `python3 tools/rulesframe.py gen`).
8. Tests in `Assets/Tests/EditMode`: add the table's values to `AgentRowsLifecycleTests` (`World.Spawn`, `AssertMatchesReference`, `AssertRowIsClean`); a swap-back case in `SoaSwapBackTests` if it has its own layout;
   `AllocationAssert.Zero` for any tick-time method it adds.
9. Every new file under `Assets` comes with its `.meta` (a new `.cs` is an asset); Unity creates it on import, a session without Unity writes one with a fresh GUID.
10. Docs in the same commit: `docs/map/agent-storage.md` (who is registered), the map of the owning subsystem, `docs/map/HOT_PATHS.md` if a tick method is added, then `python3 tools/docmap.py gen`.

## Required checks (no Unity)

```bash
python3 tools/verify.py soa            # every RemoveSwapBack(int, int) type is an IAgentSoaTable taken by BuildRegistry
python3 tools/verify.py meta --base HEAD
python3 tools/verify.py docs           # docmap check --strict and rulesframe check
python3 tools/verify.py hot --base HEAD
```

## Required in Unity (report as "not run" when there is no Unity)

Compilation, then `AgentRowsLifecycleTests`, `AgentSoaRegistryTests`, `NativeColumnTests`, `SoaSwapBackTests` and the allocation tests. Never write that a test passed unless its result was read.

Optional: a benchmark run for a table added to a hot system (`docs/BENCHMARKS.md`).
