# Agent AI — local rules

Map: `docs/map/ai.md`. Hot methods and tick order: `docs/map/HOT_PATHS.md`.
Before a hot-path change: `docs/OPTIMIZATION.md`; the structures to reuse are its section 5, the per-agent SoA registry its section 6.

- Agents tick only from `EntityManager.Update`. Do not add a second tick path, a coroutine or a UniTask loop for agents.
- Rules are read in the tick through `SimulationRules.Frame` by `ref readonly`.
- A change of `InputVectorizer.VectorSize`, `ActionCatalog.Count`, `PlanCatalog.Count` or any layer size increments
  `SharedBrainSnapshot.Version`; say in the report that saved brains are incompatible.
- Agent code never reads `ViewOrientation`.
