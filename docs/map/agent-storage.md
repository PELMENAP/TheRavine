# Per-agent storage

Rows of per-agent arrays and the one place that adds and removes them. Contract and procedure: `docs/OPTIMIZATION.md` section 6.
Tests: `Assets/Tests/EditMode/AgentRowsLifecycleTests.cs`, `AgentSoaRegistryTests.cs`, `NativeColumnTests.cs`, `SoaSwapBackTests.cs`, `SparseSchedulingTests.cs`.

## Files

| Type | File | Role |
|---|---|---|
| `IAgentSoaTable` | `Assets/Scripts/EntitySystem/AI/Storage/IAgentSoaTable.cs` | `RemoveSwapBack(int index, int last)`: row `last` moves into `index`, then `last` is reset |
| `AgentSoaRegistry` | `Assets/Scripts/EntitySystem/AI/Storage/AgentSoaRegistry.cs` | Ordered list of registered tables; throws on null, a repeat or a late registration |
| `NativeColumn<T>` | `Assets/Scripts/EntitySystem/AI/Storage/NativeColumn.cs` | One owned native array of rows with a reset value, `EnsureCapacity`, swap-back |
| `AgentRows` | `Assets/Scripts/EntitySystem/AI/Population/AgentRows.cs` | Entity list, motion map, registered tables and grid mark in one `Append` / `Remove`; builds the registry |
| `AgentExperimentLogs` | `Assets/Scripts/EntitySystem/AI/Debug/AgentExperimentLogs.cs` | Lifecycle of the two optional experiment logs; one registered table |
| `ColonyPopulation` | `Assets/Scripts/EntitySystem/AI/Population/ColonyPopulation.cs` | Spawn writes, colony-level work around `AgentRows.Remove` |

## Who is registered

`AgentRows.BuildRegistry` registers, in this order: `InstinctSystem`, `BoidSystem`, `UtilityPriorSystem`, `CasteThresholdSystem`, `SkillGraphStore`, `SpeechBus`,
then when present `AgentExperimentLogs` (`BehaviourDescriptorLog`, `BehaviourMotifLog`), `NoveltyProgressSystem`, `HelpLog`, `KnowledgeSystem`.
`EntityManager` allocates each optional table only while its rule is on; a null table is skipped by `BuildRegistry`.

## Not registered, on purpose

| Storage | Why | Where it moves |
|---|---|---|
| `SurveySystem` | Batch-local scratch indexed by `BatchIdx`; holds no persistent row | Nowhere; its `RemoveSwapBack` is kept for its own test |
| `MotionSystem` | Ownership map of active movers (`_motionOf`, `_owners`) that must move before the list swaps | `AgentRows.Remove`, before the list change |
| Colony membership | `ColonyState.Members` holds manager indices; one list per colony | `AgentRows.Remove` (`RemoveMember`, `RemapMember`) |
| `EntitySpatialGrid` | Snapshot rebuilt each tick window; `GridSlot` is not a row | `MarkStale` in `AgentRows.Remove` |
| Per-colony state | Indexed by colony index (skill cycle factors, speech tables) | Not agent rows |
| `CritterStore` | Own population, not an agent | Not agent rows |

## Removal order in `AgentRows.Remove`

1. `ColonyPopulation` clears the model's count and the guest count.
2. Colony membership leaves (`RemoveMember` reads the list before the swap).
3. `MotionSystem.RemoveSwapBack`.
4. The entity list swaps; the moved agent gets its new `ManagerIndex` and `RemapMember`.
5. Registered tables run in registration order; they never read each other.
6. `EntitySpatialGrid.MarkStale`, `RemoveAt(last)`, `ManagerIndex` and `GridSlot` become -1.

## Index invariant

`entities[model.ManagerIndex] == model` for every live agent. `ManagerIndex` is assigned only in `AgentRows.Append` and `AgentRows.Remove`.
`RowOf` checks it in constant time. A removal whose index does not point at the model is refused: `Violations` counts it, editor and development builds log it,
and no other row is touched. `FirstBrokenRow` is the linear check for tests.

## `NativeColumn<T>`

- A class, so a copy of the reference never owns a second allocation; `Dispose` is idempotent.
- The reset value is explicit: `new NativeColumn<T>(rows, stride)` resets to default, `(rows, stride, value)` to `value` (`BehaviourMotifLog` keys and history, `InstinctSystem` outputs).
- Jobs take `Array` and index it themselves; `EnsureCapacity` replaces the array and only runs outside a job.
- Migrated: `CasteThresholdSystem`, `NoveltyProgressSystem`, `BehaviourDescriptorLog`, `BehaviourMotifLog`, `InstinctSystem`, `UtilityPriorSystem` (rows and plan outputs).
- Left as they are: `MotionSystem`, `SpeechBus`, `SkillGraphStore`, `KnowledgeSystem`, `HelpLog`, `BoidSystem`, `EntitySpatialGrid` (block storage, rings, lattices or mixed layouts).

## Adding a table

1. Implement `IAgentSoaTable` (use `NativeColumn<T>` for plain columns).
2. Add a parameter to `AgentRows.BuildRegistry`, null for an optional table, and pass it from `ColonyPopulation` and `EntityManager`.
3. Write its spawn reset next to the others in `ColonyPopulation.RegisterEntity`.
4. Add its values to `AgentRowsLifecycleTests` (`World.Spawn`, `AssertMatchesReference`, `AssertRowIsClean`).
`AgentSoaRegistryTests` fails for a class with `RemoveSwapBack(int, int)` that is not an `IAgentSoaTable`, and for a table type missing from `BuildRegistry`.
