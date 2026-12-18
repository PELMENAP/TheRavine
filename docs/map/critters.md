# Critters: a mobile middle tier between agents and cells

Root: `Assets/Scripts/EntitySystem/AI/Critters/`. Assembly: `EntitySystem`. Namespace: `TheRavine.EntitySystem.Critters`.
Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Critters.cs`. Tests: `Assets/Tests/EditMode/` — `CritterLifecycleTests`, `CritterControllerTests`.

Behind `SimulationRules.crittersEnabled` (default on). With the flag off no `CritterSystem` exists, nothing is allocated and
nothing is scheduled; turning it off at runtime disposes the system. A critter has a tiny evolved controller and no learning:
it adapts only by selection and mutation. Nothing here is saved.

Each loaded terrain chunk enters the simulation independently of food searches.
By default, placement tries 12 founders on dry land per chunk. Reseeding accrues 0.2 founders per simulation second per chunk below the population threshold.

The view uses the local camera pivot, then the main camera or an active game camera rendering the Default layer.

## Entry points

| Type | File | Role |
|---|---|---|
| `CritterSystem` | `Assets/Scripts/EntitySystem/AI/Critters/CritterSystem.cs` | One per world: `Step`, the job chain, the managed resolve pass, `TryFindNearest`, `TryStrike` |
| `CritterStore` | `Assets/Scripts/EntitySystem/AI/Critters/CritterStore.cs` | SoA of `NativeArray`s (position, heading, speed, energy, age, species, state, genome), scratch columns, swap-back |
| `CritterGenome` | `Assets/Scripts/EntitySystem/AI/Critters/CritterGenome.cs` | Flat float block per critter: layout (`Count`, `Idx*`), `CritterGenes` view, `Mutate`, `WriteTemplate` |
| `CritterSense` | `Assets/Scripts/EntitySystem/AI/Critters/CritterSense.cs` | Sensor indices; `CritterOutput` holds the output indices |
| `CritterController` | `Assets/Scripts/EntitySystem/AI/Critters/CritterController.cs` | One linear layer and tanh from the sense vector to the outputs, weights from the genome |
| `CritterGridJob` | `Assets/Scripts/EntitySystem/AI/Critters/CritterJobs.cs` | Also `CritterSenseJob`, `CritterDecideJob`, `CritterActJob`, `CritterMetabolismJob` |
| `CritterWorld` | `Assets/Scripts/EntitySystem/AI/Critters/CritterWorld.cs` | Per-chunk snapshot: land mask, plant and fruit density per 8×8 block, budgets and counts; `CritterWorldView` for jobs |
| `ICritterEnvironment` | `Assets/Scripts/EntitySystem/AI/Critters/ICritterEnvironment.cs` | What the system needs from the world; `ChunkFoodCritterEnvironment` is the `ChunkFoodIndex` adapter |
| `ICritterObserverSource` | `Assets/Scripts/EntitySystem/AI/Critters/ICritterObserverSource.cs` | Agent and player bodies as one position list; `EntityManager` implements it |
| `CritterReseeder` | `Assets/Scripts/EntitySystem/AI/Critters/CritterReseeder.cs` | Founder budget per land chunk, species weighted down by their count in the chunk, cap per chunk |
| `CritterParams` | `Assets/Scripts/EntitySystem/AI/Critters/CritterParams.cs` | Blittable scalars of the rules, `RulesFrame.Critters` |
| `CritterView` | `Assets/Scripts/EntitySystem/AI/Critters/CritterView.cs` | Made by `CritterSystem` while `critterViewEnabled`; `CritterInstances` and `CritterLook` hold matrices and appearance |
| `PointGrid` | `Assets/Scripts/EntitySystem/AI/Flock/PointGrid.cs` | Counting-sort hash grid over an `IGridPoints` view; shared with `BoidBucketJob` |
| `CritterRulesMenu` | `Assets/Scripts/Editor/CritterRulesMenu.cs` | `Tools/Ravine/Rules/Create Critter Variants`: rules variants `Critters` (all species) and `CritterGrazers` (one) |
| `LifeRulesMenu` | `Assets/Scripts/Editor/LifeRulesMenu.cs` | `Tools/Ravine/Rules/Create Life Variant`: `SimulationRules.Life`, biosphere and critters on, denser founders, faster reseed |
| `LifeRulesMenu` (load) | `Assets/Scripts/Editor/LifeRulesMenu.cs` | `Create Life Load Variants`: `LifeLoad50k` … `1M`, `LifeLoad100kSync`; recipe in `docs/simulation_log.md` |

## Tick order

1. `ColonyFood.Tick` calls `CritterSystem.Tick` when `critterTickInterval` has passed, never in the frame of the ecology tick (it runs in the next frame, `dt` from its own last tick).
   The food snapshot refreshes in the first critter tick after an ecology tick (`NoteEcologyTick`).
2. `CritterWorld.Sync`: slots for the chunks of `ChunkFoodIndex.CopyChunkKeys`, land mask once per chunk, plant and fruit blocks.
3. `CritterReseeder.Reseed`: founders are a `CritterSeed` inflow. Observers (agents and players, one rule) are copied to a native array.
4. `ScheduleChain`: `CritterGridJob` → `CritterSenseJob` → `CritterDecideJob` → `CritterActJob` → `CritterMetabolismJob`; the handle is stored.
   A job writes only its own index; a step onto water or an unloaded chunk is refused and the critter turns.
5. `CompletePending`: one `Complete`, then the managed pass in index order: predation, eating (`ICritterEnvironment.TryEat`), reproduction, then removal with swap-back.
   The dead become a corpse (`TryAddCorpse`) or soil (`ReturnToSoil`); critters in unloaded chunks are despawned the same way.
   With `lifeJobsDeferred` `Step` returns after scheduling and `EntityManager.TickAgents` closes the tick before the agent batch; without it `Step` closes it at once.
   `TryFindNearest`, `TryStrike`, `SampleEnergy`, `SimulationLog.Sample` and `Dispose` call `CompletePending` first; `CritterView` draws its last frame while a tick is open.
   Markers: `CritterSystem.Sync`, `.Reseed`, `.Schedule`, `.Wait`, `.Resolve`, `.Finish`, `.View`.

## Flows

`CritterSeed` (inflow); `CritterEat` (nutrition not digested), `CritterDrain` (basal, movement, attack), `CritterBirth`, `CritterDeath`
(energy that corpse and soil could not hold); stock `StockCritters`. Predation moves energy to the hunter by `critterMeatEfficiency` and the
rest becomes a corpse. `CritterLifecycleTests` checks the ledger identity per tick.

## Adding a capability

- Genes are appended to `CritterGenome` (after `IdxMutationScale`, with a range in `GeneRanges`); never reorder. The controller block has fixed room
  (`MaxSense`, `MaxOutput`), so sensors and outputs never move the genes behind them.
- A sensor is appended to `CritterSense` and written in `CritterSenseJob`; an output is appended to `CritterOutput` and read in `CritterActJob`.
- At most one new stage job is inserted into the chain in `CritterSystem.ScheduleChain`; its own data lives in its own `CritterStore` columns.
- Every constant goes to `SimulationRules.Critters.cs`; fields read in jobs go through `CritterParams`.
- No `switch` on species: a species is data (`critterSpecies`) and a tag the child inherits.

## Creatures and critters

`CritterSystem.TryStrike(from, reach, power, out energy)` kills the nearest critter in reach by a rule over power and critter size
(`StrikeChance`) and drops its body as a corpse. Agents and the player call it through `CreatureCore.StrikeCritter` with their own
`EntityTuning`: power is `AttackDamage × critterStrikePower`, reach `AttackRange`. An agent with no food in reach sees the nearest critter as food
(`EntityModel.CachedFoodIsCritter`); `EatCommand` strikes, then eats the corpse through the existing meat path. The agent input vector is unchanged.

## Invariants

- Matter is never created by birth or death; a child gets part of the parent energy. Every critter dies of age or hunger.
- Diet genes are normalized to a fixed sum: a diet is a trade-off. Appearance (`CritterLook`) is never read by the simulation.
- Mutation changes the genome only; the species tag is copied. The store is not part of the agent SoA registry.
