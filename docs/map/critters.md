# Critters: a mobile middle tier between agents and cells

Root: `Assets/Scripts/EntitySystem/AI/Critters/`. Assembly: `EntitySystem`. Namespace: `TheRavine.EntitySystem.Critters`.
Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Critters.cs`. Tests: `Assets/Tests/EditMode/` — `CritterLifecycleTests`, `CritterControllerTests`,
`CritterLatticeTests`, `CritterSeedTests`, `CritterInteractionTests`, `CellGrazeTests`, `FoodWebTests`.

Behind `SimulationRules.crittersEnabled` (default on). With the flag off no `CritterSystem` exists, nothing is allocated and
nothing is scheduled; turning it off at runtime disposes the system. A critter has a tiny evolved controller and no learning:
it adapts only by selection and mutation. Nothing here is saved.
A critter stands on a terrain cell (`Cell`, `MapGenerator.TerrainScale` units) and moves up to `critterMaxStepsPerTick` cells per tick along one of 8 headings.
The view interpolates `Prev` (the cell at tick start)→`Cell`: `CritterInstances` gathers the candidates around the camera when a tick has closed, a critter was struck
or the camera has moved, and places them each frame.

Each loaded terrain chunk enters the simulation independently of food searches.
By default, placement tries 12 founders on dry land per chunk. Reseeding accrues 0.02 founders per simulation second per chunk below the population threshold.

The view uses the local camera pivot, then the main camera or an active game camera rendering the Default layer.

## Entry points

| Type | File | Role |
|---|---|---|
| `CritterSystem` | `Assets/Scripts/EntitySystem/AI/Critters/CritterSystem.cs` | One per world: `Step`, the job chain, the managed resolve pass, `TryFindNearest`, `TryStrike` |
| `CritterStore` | `Assets/Scripts/EntitySystem/AI/Critters/CritterStore.cs` | SoA of `NativeArray`s (`Cell`, `Prev`, `Pos`, `StepAcc`, `LegTarget`, `LegTime`, gut, energy, genome); swap-back |
| `CritterGenome` | `Assets/Scripts/EntitySystem/AI/Critters/CritterGenome.cs` | Flat float block per critter: layout (`Count`, `Idx*`), `CritterGenes` view, `Mutate`, `WriteTemplate` |
| `CritterSense` | `Assets/Scripts/EntitySystem/AI/Critters/CritterSense.cs` | Sensor indices; `CritterOutput` holds the output indices |
| `CritterController` | `Assets/Scripts/EntitySystem/AI/Critters/CritterController.cs` | One linear layer and tanh from the sense vector to the outputs, weights from the genome |
| `CritterGridJob` | `Assets/Scripts/EntitySystem/AI/Critters/CritterJobs.cs` | Bucket = 8×8 food block; also `CritterSenseJob`, `Decide`, `Act`, `CritterStepJob`, `Metabolism` jobs |
| `CritterEatersJob` | `Assets/Scripts/EntitySystem/AI/Critters/CritterPassJobs.cs` | Burst scans between the managed passes (one per pass, same file); `CritterMeal` |
| `CritterWorld` | `Assets/Scripts/EntitySystem/AI/Critters/CritterWorld.cs` | Per-chunk snapshot: land mask, plant and fruit density per 8×8 block, budgets and counts; `CritterWorldView` for jobs |
| `ICritterEnvironment` | `Assets/Scripts/EntitySystem/AI/Critters/ICritterEnvironment.cs` | What the system needs from the world; `ChunkFoodCritterEnvironment` is the `ChunkFoodIndex` adapter |
| `ICritterObserverSource` | `Assets/Scripts/EntitySystem/AI/Critters/ICritterObserverSource.cs` | Agent and player bodies as one position list; `EntityManager` implements it |
| `NearChunks` | `Assets/Scripts/EntitySystem/AI/Critters/NearChunks.cs` | Which chunks have an observer within `lifeFarDistance`; critters and biosphere each own one |
| `CritterReseeder` | `Assets/Scripts/EntitySystem/AI/Critters/CritterReseeder.cs` | Founder budget per land chunk, species weighted down by their count in the chunk, cap per chunk |
| `CritterParams` | `Assets/Scripts/EntitySystem/AI/Critters/CritterParams.cs` | Blittable scalars of the rules, `RulesFrame.Critters` |
| `CritterView` | `Assets/Scripts/EntitySystem/AI/Critters/CritterView.cs` | Made by `CritterSystem` while `critterViewEnabled`; `CritterInstances` and `CritterLook` hold matrices and look |

## Tick order

1. `ColonyFood.Tick` calls `CritterSystem.Tick` when `critterTickInterval` has passed, never in the frame of the ecology tick (it runs in the next frame, `dt` from its own last tick).
   The food snapshot refreshes in the first critter tick after an ecology tick (`NoteEcologyTick`).
2. `CritterWorld.Sync`: slots for the chunks of `ChunkFoodIndex.CopyChunkKeys`, land mask once per chunk, plant, fruit, wood and stone blocks.
3. `CritterReseeder.Reseed`: founders are a `CritterSeed` inflow. Observers (agents and players, one rule) are copied to a native array.
4. `ScheduleChain`: `CritterGridJob` → `CritterClockJob` → `CritterSenseJob` (3×3 blocks) → `CritterDecideJob` → `CritterActJob` (turn or leg, `StepAcc`)
   → `CritterStepJob` → `CritterMetabolismJob`; the handle is stored.
   Jobs but `CritterStepJob` write only their own index. `CritterStepJob` resolves steps in index order against land and `critterCellCapacity`:
   up to `critterMaxStepsPerTick` steps while `StepAcc ≥ 1`; a refused step ends them, turns the critter, keeps `StepAcc` and ends a leg.
5. `CompletePending`: one `Complete`, then the managed passes, each over a list a Burst job of `CritterPassJobs` made (attackers, eaters, guts, breeders, walkers, leavers), in index order:
   predation, eating (`TryEat`, carrion `TryEatCarrion`), dung, gut seeds, treading, reproduction, then removal with swap-back.
   Eating starts with `CritterWorld.RefreshReach` (`FillReachRows`: food, wood and stone cells per chunk as 64 rows of bits) and `CopyNests`; `CritterEatersJob` lists only critters
   with something of their diet in the 3×3 cells, a raidable nest or a cell to graze. A chunk outside the critter world, or an environment without rows, counts as full.
   The dead become a corpse (`TryAddCorpse`) or soil (`ReturnToSoil`); critters in unloaded chunks are despawned the same way.
   With `lifeJobsDeferred` `Step` returns after scheduling and `EntityManager.TickAgents` closes the tick before the agent batch; without it `Step` closes it at once.
   `TryFindNearest`, `TryStrike`, `SampleEnergy`, `SimulationLog.Sample` and `Dispose` call `CompletePending` first; `CritterView` draws its last frame while a tick is open.
   Totals and per-chunk counts are `CritterRecountJob`.
   Markers: `CritterSystem.Sync`, `.Reseed`, `.Schedule`, `.Wait`, `.Resolve` (`.Predation`, `.Feeding` with `.Reach`, `.Virology`, `.Reproduction`, `.Tread`), `.Finish` (`.Leavers`,
   `.Recount`), `.View`; per frame `CritterView.Rebuild`.

## Levers

Cheaper evaluation of the same laws (`PHILOSOPHY.md` section 6), all behind `lifeLeversEnabled`; off, each number counts as 1.
`HeadlessSimulation` turns the flag off unless `-simSet` names it, and so do `TestRules.Bind` and `TestRules.LeversOff`.

- `critterFoodSearchTicks`: `CritterEatersJob` lists a critter once in this many ticks (`SinceSearch`). `Bites` is the number of ticks the search stands for: wood, stone and nest raids take
  that many portions, so their rate per second is kept; a food item is still one per search.
- `critterThinkTicks`: `CritterClockJob` sets `Thinks`; without it `Sense` and `Output` of the last decision are used again and `Target` is -1. A new, fleeing or attacking critter thinks every tick.
- `critterTreadSample`: one walker in this many treads (random), with its seconds multiplied; the others keep the `Ground` they last measured.
- `critterFarTicks`: a critter in a chunk without an observer within `lifeFarDistance` waits (`Lived` 0, time in `Owed`) and lives one tick in this many over the whole time.
  `LivedTicks` scales the step limit and the tries of an attack (`TriesOver`); a turn is limited by `critterFarMaxTurn`. Without an observer source nobody is far.
- The turn of a critter comes from its `Id`, so the work spreads over the ticks. A waiting critter can be hunted and struck, and pays the owed drain in its next step.

## Soil, dung and seeds

- Treading: a sample of those that stepped (Levers) goes once per tick through `ChunkFoodIndex.TreadBatch` (same `Compaction.TreadAmount` as `Tread`); their next speed is multiplied by `Ground`.
- Dung: nutrition not assimilated is returned with `ReturnToSoilBatch` at the critter's cell; the stored part is `SoilReturn`, the rest stays `CritterEat`.
- Seeds: a fruit with an origin block puts `cellSeedShare` of its nutrition into a one-slot gut (`CreatureCore.TakeSeed`); after `cellSeedGutSeconds` or at death it is dropped (`DropSeed`)
  through `ISeedSite` into `BiosphereSystem` with the producing cell's genome; a refused seed returns to soil (`GutHold` out, `GutRelease` in). Agents use the same rule.
- Carrion: gene `DietCarrion` (normalised with the other diets) bites corpses through `ChunkFoodIndex.TryClaim`; viral payloads stay on the corpse.

## Wood and stone

- Genes `DietWood`, `DietStone` (normalised with the other diets); a share under `critterGnawMinDiet` never bites. Sensors `Wood*`, `Stone*` are written only for a genome with the gene.
- What is gnawable is `ObjectInfo` data: `WoodKind` (living or dead; editor menu "Mark Wood Objects"), `StoneSize` > 0. Colony buildings of wood included.
- `ChunkFoodIndex.TryGnaw` wears one object in the 3×3 terrain cells; wear lives in `ChunkData` per object, leaves with it and is not saved. A worn-out object goes through `WorldCommandBuffer`.
- A living tree defends itself: a bite takes and pays `1 - critterWoodDefence x wear`; a wound closes by `critterWoodHeal` (`ChunkData.WearOf`).
- Wood pays `critterWoodBiteEnergy` (`WoodIntake` inflow); the undigested part is dung. Stone costs `critterStoneBiteCost` (`CritterDrain`)
  and raises chunk fertility up to `critterStoneFertilityCeiling`.
- A controller saved with the old 16-sense layout is re-laid by `CritterGenome.Upgrade`.

## Interactions

- Grazing: gene `DietCell` (fifth diet). An eater with nothing to pick up queues `GrazeRequest` through `IGrazeSite` (`BiosphereSystem`); the chunk step takes `cellGrazeFraction`
  of the cell's energy and of each substance before the cell tick. The result returns by the critter's stable id (`CritterStore.Id`, `TryFind`; the store reorders), read in `ApplyGrazes`.
  The critter gains `energy × DietCell × digest`, the rest is dung. A result whose critter is gone returns to the soil;
  energy in `GrazeInTransit` counts in `EnergyStock`.
- Toxin: a substance has `toxicity`; the dose of a bite (or of a fruit, carried in the origin pool: `ToxinOf`) costs `CreatureCore.ToxinCost` = dose × `critterToxinCost`.
  A critter pays it from its energy (`CritterDrain`) and dies `DeadToxic` (`critter_died_toxic`) when it cannot; an agent takes the same number as damage in `EatCommand`.
- Strains: a critter holds the `ViralPayload` of the food or corpse it took (`TryTakeEatenPayload`, slot in `CritterStore.Strain`) and a `Load`. Load grows by `critterViralGrowth`,
  falls by `critterViralClearance` and gene `Immune` (upkeep `critterImmuneUpkeep`), raises the drain by `critterViralDrainMul`. Critters pass a copy with `critterViralContactChance`
  to those within `critterViralContactCells`, times `critterViralCrossSpecies` to a species the strain is not adapted to (`StrainHost`); a jump adapts it.
  A carrier's corpse keeps the strain (`TryAddCorpse` with a payload); recovery or death returns the buffer.
- `EmergeStrains`: with `critterViralEmergence` per critter and second, whatever its species, a strain of `critterViralRecipe` arises (`critter_strains` in the log).
- Raids: with nothing to eat, a critter with `DietPlant` standing in a nest of another colony takes `NestRaid.Bite` (`nestRaidPortion`), the law agents use in `EatCommand` when not at their own nest.
  A raid books `StorageStolen`, marks `Danger` (`nestRaidDangerMark`) and the food is digested like any plant.
- Alarm: sensor `CritterSense.Danger` reads a per-chunk snapshot (`CritterWorld.RefreshDanger`, once per tick) of the strongest nest `Danger`. A critter at full speed with a larger body near
  flees (`Flee`); its position is marked once per tick in every covering nest through `MarkFlight` = `ColonyMarks.Flight`, the same rule a panicking agent marks by.

## Pursuit

- Reach: an attack needs the target within `critterReachCells` cells (Chebyshev); `CritterSystem.WithinReach` re-checks it in `Predation` after the steps (`Attacks` counts the passed ones).
- Speed: gene `Speed` (0.5–2). Top speed = `critterMaxSpeed × Speed × size^−critterSizeSpeedExponent`; move drain grows as `(speed / critterMaxSpeed)^(critterSpeedCostExponent−1)`;
  basal drain × `1 + critterSpeedUpkeep × max(Speed−1, 0)`. `CritterSpeciesRule.speed` 0 reads as 1; `critterPredatorTurn` gives a meat-eating template a `Turn←SmallerLat` weight when it has none.
- Bearing: sensors `BiggerFwd` and `SmallerFwd` are the dot of the unit direction to the nearest bigger or smaller critter with the heading (1 ahead, −1 behind).
- Legs: output `Commit` above 0 with no leg sets `LegTarget` = `Cell` + heading × round(`Commit` × `critterLegMaxCells`).
  While `LegTime` (`critterLegMaxSeconds`) runs, heading points at the target, `Turn` is ignored; a leg ends on arrival, a refused step, timeout or `Flee`. Seeded templates have weight 0 on `Commit`.
- Log: `critter_attacks`, `critter_speed_meat`, `critter_speed_plant`, `critter_leg_share`; recipe in `docs/simulation_log.md` revision 28.

## Flows

`CritterSeed` (inflow); `GutHold`, `GutRelease` (seed energy in a gut); `CritterEat` (nutrition not digested), `CritterDrain` (basal, movement, attack), `CritterBirth`, `CritterDeath`
(energy that corpse and soil could not hold); stock `StockCritters`. Predation moves energy to the hunter by `critterMeatEfficiency` and the
rest becomes a corpse. `CritterLifecycleTests` checks the ledger identity per tick.

## Adding a capability

- Genes are appended to `CritterGenome` (after `IdxMutationScale`, with a range in `GeneRanges`); never reorder. The controller block has fixed room
  (`MaxSense`, `MaxOutput`), so sensors and outputs never move the genes behind them.
- A sensor is appended to `CritterSense` and written in `CritterSenseJob`; an output is appended to `CritterOutput` and read in `CritterActJob`.
- At most one new stage job is inserted into the chain in `CritterSystem.ScheduleChain`; its own data lives in its own `CritterStore` columns.
- Every constant goes to `SimulationRules.Critters.cs`; fields read in jobs go through `CritterParams`.
- No `switch` on species: a species is data (`critterSpecies`: Grazer, Fruiter, Hunter, Worm, Beetle, Stoneworm) and a tag the child inherits.
- A critter at `critterSatedFraction` of its capacity (`critterEnergyPerSize` x size) does not eat; a `litterEnergy` above the capacity means the species never breeds.

## Creatures and critters

A struck wood eater leaves a thread (`docs/map/mining.md`).
`CritterSystem.TryStrike(from, reach, power, out energy)` kills the nearest critter in reach by a rule over power and critter size
(`StrikeChance`) and drops its body as a corpse. Agents and the player call it through `CreatureCore.StrikeCritter` with their own
`EntityTuning`: power is `AttackDamage × critterStrikePower`, reach `AttackRange`. An agent with no food in reach sees the nearest critter as food
(`EntityModel.CachedFoodIsCritter`); `EatCommand` and `TakeCommand` strike by `TryHuntCritter`, then eat or carry the corpse. The agent input vector is unchanged.

## Invariants

- Matter is never created by birth or death; a child gets part of the parent energy. Every critter dies of age or hunger.
- Diet genes are normalized to a fixed sum: a diet is a trade-off. Appearance (`CritterLook`) is never read by the simulation.
- Mutation changes the genome only; the species tag is copied. The store is not part of the agent SoA registry.
