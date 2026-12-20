# Agent AI — local rules

Map: `docs/map/ai.md`. Hot methods and tick order: `docs/map/HOT_PATHS.md`. Reuse table: `docs/OPTIMIZATION.md` section 5; per-agent SoA contract: section 6.

- Agents tick only from `EntityManager.Update`. Do not add a second tick path, a coroutine or a UniTask loop for agents.
- Rules are read in the tick through `SimulationRules.Frame` by `ref readonly`.
- A change of `InputVectorizer.VectorSize`, `ActionCatalog.Count`, `PlanCatalog.Count` or any layer size increments
  `SharedBrainSnapshot.Version`; say in the report that saved brains are incompatible.
- Agent code never reads `ViewOrientation`.
