# Biosphere: chemistry field and cell organisms

Root: `Assets/Scripts/EntitySystem/AI/Biosphere/`. Assembly: `EntitySystem`. Namespace: `TheRavine.EntitySystem.Biosphere`.
Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Biosphere.cs`. Tests: `Assets/Tests/EditMode/` — `ChemistryTests`, `CellTests`.

Behind `SimulationRules.biosphereEnabled` (default on). With the flag off no `BiosphereSystem` exists, no native memory is
allocated and no job is scheduled. The control discards cells on unload.

With `cellSelection`, existing positions are visited once from a rotating start and share the beginning-of-step field.
The spare chemistry buffer supplies the snapshot. `Structure` comes out of seed and daughter energy.
Death transfers that stock and remaining energy to patch detritus. Failed fruit placement returns energy to the parent or patch.
The excess of initial plant energy over the cell payment is logged as `fruit_external`, part of `flow_food_spawn`.
`GeneSensor.Detritus` reads this local stock and `GeneAction.Orient` biases division by a heritable polarity with maintenance cost.
`Lineage` and `Generation` follow local daughters and emigrants. The test in `CellTests` supplies the oriented genome.
`BiosphereSystem` caches unloaded chunks and serializes overflow. The population checkpoint stores cell records, including empty chunks.
`ChunkBiosphere.CaptureCells` saves expressed genes, field, contents, timers, energy, structure and detritus.

Each loaded terrain chunk enters the simulation independently of food searches.
By default, placement tries 16 founders on dry land per chunk. Reseeding accrues 0.2 founders per simulation second per chunk below the population threshold.

The view uses the local camera pivot, then the main camera or an active game camera rendering the Default layer.

## Entry points

| Type | File | Role |
|---|---|---|
| `BiosphereSystem` | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereSystem.cs` | One per world while the flag is on: a `ChunkBiosphere` per chunk, one `BiosphereStepJob`, one `Complete`, flows |
| `ChunkBiosphere` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChunkBiosphere.cs` | Field and cell population of one chunk; owns and disposes its `NativeArray`s |
| `ChemistryField` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryField.cs` | One uniform vector or a spatial double buffer, substances then morphogens |
| `ChemistryTable` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryTable.cs` | Built once from the rules; blittable `ChemistryView` for jobs; rejects unbalanced reactions |
| `ChemistryMath` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryMath.cs` | `React`, `Extent`, `ElementMass`; used by the field and by the cells |
| `ChemistryKernels` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryJobs.cs` | Static `React`, `Diffuse`, `Exchange`, `Step` over a chunk's pointers; `ChemistryDiffusionJob` for one field |
| `CellTickJob` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellTickJob.cs` | The only code that changes cells: a plain struct over a slot's pointers, no longer an `IJob` |
| `ChunkSlot` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChunkSlot.cs` | Pointers to one chunk's arrays and per-tick scalars; also `BiosphereStepJob`, the parallel job over slots |
| `CellPrograms` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellPrograms.cs` | Shared instruction sequences indexed by offset, independent of the species tag |
| `CellProgram` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellGene.cs` | Genome as a pure function: `CellGene` rules over a `CellSense` give a `CellDecision` |
| `CellBodyJob` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellBodyJob.cs` | Bodies of bonded cells per chunk, measured only for the log (`BiosphereSystem.SampleBodies`) |
| `CellReseeder` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellReseeder.cs` | Permanent reseeding: a founder budget per chunk, species weighted down by their world count |
| `BiosphereTools` | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereTools.cs` | Editor and debug-build component: inspector buttons to seed, kill and reseed (`BiosphereToolsEditor`) |
| `CellRenderer` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellRenderer.cs` | Indirect instancing (`BiosphereCell.shader`, `MyceliumWeb.shader`, fallback) while `biosphereViewEnabled` |
| `CellInstances` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellInstances.cs` | Single-pass Burst job writing compact `float4` instances grouped by species and type around the camera |
| `MyceliumInstances` | `Assets/Scripts/EntitySystem/AI/Biosphere/MyceliumInstances.cs` | Single-pass Burst job emitting bonded ground-web `float4` instances (`xyz`, density) within view radius |
| `CellLook` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellLook.cs` | Colour, `CellShape` and scale tables from `cellSpecies` and `biosphereCellTypes` |
| `BiosphereParams` | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereParams.cs` | Blittable scalars of the rules, `RulesFrame.Biosphere` |

## Data flow

1. `ColonyFood.Tick` calls `BiosphereSystem.Tick` after the ecology of the frame (`ChunkFoodIndex.TickEcologyFrame`) while `RulesFrame.BiosphereEnabled`, in a frame that carries no critter tick.
   With the flag off it calls `DisposeBiosphere`, leaving any active `CritterSystem` intact.
2. `SyncChunks` skips work when `ChunkFoodIndex.ChunkSetVersion` is unchanged; otherwise creates a `ChunkBiosphere` per key (`CopyChunkKeys`, `FillLandMask`)
   and disposes those whose key is gone. A new chunk gets `biosphereFoundersPerChunk` founders: `BiosphereSystem.PickSpecies`
   draws the species of each by the weights of `SimulationRules.cellSpecies`; the founder is queued as a `SeedRequest`.
3. Before scheduling, `CellReseeder.Reseed` adds `biosphereReseedRate × dt` to each chunk budget (at most one founder per tick); it is a
   `SeedRequest` of a species drawn by `weight / (1 + biosphereReseedRareBias × cells of the species)` (default 0).
   With `biosphereReseedEmptyOnly` (default) only a chunk with no cell and no queued seed gets one (`CellReseeder.NeedsFounders`); off, any chunk below `biosphereReseedMaxCells`.
   Founder energy is a `CellSeed` inflow.
   `BiosphereSystem.Tick` multiplies its `dt` by `biosphereTimeScale` (cells, reactions, diffusion, exchange, fruit timers, reseed budget); soil regeneration is not scaled.
4. Per chunk the soil of `ChunkFoodIndex.TryGetSoil` is the budget. `BiosphereSystem` keeps a persistent `NativeArray<ChunkSlot>`, bound when the chunk set changes;
   before each tick it writes the per-tick scalars of every slot and schedules one `BiosphereStepJob` (batch 1). For slot `i` the job resets the counters, runs `CellTickJob`,
   then spatial reactions, diffusion and exchange (`ChemistryKernels.Step`); it writes only slot `i`'s memory and toggles its flip.
   Empty uniform fields run `ChemistryKernels.StepUniform` once per tick without diffusion. A queued seed or writable view expands the current vector before local access.
   `ChunkBiosphere.WriteTick` refreshes expanded pointers before scheduling. On extinction, exchange compares final vectors exactly and keeps spatial storage for reuse.
   Lever `biosphereFarTicks` (behind `lifeLeversEnabled`, see [critters](critters.md)): a chunk with no observer in `lifeFarDistance` steps once in this many ticks (`ChunkBiosphere.Wait`, `Turn`).
   Its cells take one step over the whole time, with `ChunkSlot.Ticks` times the limits of fruit and emigrants; the field takes the waited ticks one by one, so diffusion keeps its rate.
   Queued seeds, grazes and kills wait in the chunk. `Collect` counts the stock of a waiting chunk and books none of its flows. A tick with `ComputeMass` steps every chunk.
5. `CellTickJob` first removes the species of `ChunkBiosphere.KillMask`, then applies seeds; per cell: sense morphogens, run the genome, take substances, react inside the cell, take soil energy,
   pay basal drain (death at zero), excrete, produce morphogens, fruit, apoptosis, spore, divide into a free land cell of the chunk or across its border.
6. `BiosphereSystem.CompletePending` (field state goes to `ChemistryField`, then `Collect`): flows to `EnergyLedger`, `ChunkFoodIndex.DrawSoil`, `ReturnToSoilLocal` for dead
   cells (returning energy to local `SoilGrid` sub-cells via `DeathSoil`), `TryAddFruit` for fruit where `HasPlantRoom`,
   else its energy goes to the soil (a plant item; creatures eat it through `TryClaim`, counted by `FruitEaten`).
   The fruit keeps the genome of its producing cell in the `FruitOrigin` pool (freed when the fruit is eaten, spoils or wilts); a body that carries the seed
   drops it through `ISeedSink` (`BiosphereSystem` drop queue, flushed in `Tick`) as a `SeedRequest` with that genome; a refused seed returns its energy to the soil (`CellTally.Rejected`).
   Grazing: `BiosphereSystem.TryQueueGraze` (`IGrazeSite`) queues a critter graze, and `TryQueueAgentGraze` queues an agent graze (`ICellGrazeReceiver`, negative ticket).
   `ChunkBiosphere.CellRows` holds a main-thread 64x64 occupancy bitmask rebuilt in `Collect` so agents locate cells with `TryFindNearestCell` without racing the job.
   `CellTickJob.ApplyGrazes` runs after the seeds and takes `cellGrazeFraction` of the cell's energy and of each substance (they go back to the field). It writes a `GrazeResult` with the toxin dose
   (`ChemistryView.Toxicity`); `Collect` hands results to `CritterSystem`, in transit they are the critters' stock. A fruit carries the dose of its cell (`FruitOrigin.ToxinOf`).
   `ElementMass` accumulation in `CellTickJob.Finish` is gated by `ComputeMass` / `RequestElementMass`; `SimulationLog` calls `SampleElementMass`.
   With `lifeJobsDeferred` `Tick` first closes the previous tick, syncs, reseeds, schedules and returns; the chains run across the frame boundary, with `FruitSearchCells` cached at schedule time.
   `SampleEnergy`, `SimulationLog.Sample`, `SeedAround` and `Dispose` close the open tick first, and `SyncChunks` runs only after that; `CellRenderer` draws its last frame while one is open.
   Emigrants: `TryFindFree` also takes a neighbour outside the chunk; the child (position, species, share of energy, mutated `CellGene` snapshot) goes to the outbox `ChunkBiosphere.Emigrants`
   (`biosphereEmigrantsPerChunkTick`; full means no division, 0 means no crossing; spores have their own `biosphereSporesPerChunkTick` on top of it).
   The parent pays `cellDivideCost` and the share at once, the child's content share returns to the field.
   `Collect` hands each to the drop queue of the target chunk (`CollectEmigrants`, `TryQueueDrop`); `FlushDrops` queues it as a carried seed with `Emigrant` set, so it lands one tick later.
   Spore: gene action `Spore` fires with `cellSporeEnergy`; the cell pays `cellSporeCost` plus the share, `Dist` = rate × `biosphereSporeMaxCells`.
   `Collect` draws the direction (4 tries for loaded land).
   A refusal (water, unloaded, occupied, full queue) returns the energy to the soil of the source chunk: flows `CellEmigrate` (out) and `CellEmigrantReturn` (in); a landing is a `CellSeed`.
   Bonds: gene action `Adhere` (rate = strength, arg = adhesin) sets `ChunkBiosphere.Bond` (`CellBond.Pack`) and costs `cellAdhesionCost`.
   Two neighbours in one chunk are bonded while both hold the same adhesin; the weaker one sets the strength.
   `ShareWithBonded` evens out their energy and substances (`cellBondShareRate`), a type of larger `bondPull` keeps a larger share (fruit cells are fed so).
   The share of bonded neighbours guards from a graze (`cellBondGuard`), lowers the drain (`cellBondDrainSave`)
   and is the gene sensor `Bonds`: rim and inner cells can take different types.
   `GeneParameters` holds threshold and rate per slot. Division copies the program offset, then mutates a private copy of each pair.
   `FruitGenes` and `SeedGenes` carry complete `CellGene` snapshots. Incoming programs enter the shared table before the next schedule.

## Appearance

`CellInstances.Rebuild` filters `ChunksByKey` by radius and padded frustum before Burst checks exact distances. View-only refresh reuses the buffer for an unchanged chunk sequence.

Species give colour, `CellShape` and optional `myceliumWeb` ground decal; the cell type gives scale and tint, energy shrinks the cell. All of it is data in
`SimulationRules` and only draws: no simulation code reads it. Cells and mycelium webs farther than `biosphereViewRadius` from the view point
are not drawn; the view needs no scene object and is absent in batch mode and in tests.
`MyceliumMenu` (`Assets/Scripts/Editor/MyceliumMenu.cs`) configures the 5 mushroom mycelium rows, `MyceliumWeb.mesh` and `MyceliumWeb.mat`.

## Invariants

- `ChemistryTable` compiles positive rates into `Environmental` and `Intracellular` in source order. Both use `ChemistryMath.React`.
- Each reaction conserves every element; the table drops one that does not (`ChemistryTable.Rejected`) and compacts accepted entries.
- `biosphereFieldSide` is validated as a power of two in `[1, CellTickJob.ChunkSide]`.
- A reaction fires only with all reactants present, by the scarcest one; amounts never go negative.
- Diffusion is symmetric over 4 neighbours with closed chunk borders; the read buffer is never written in the same job.
- Only the exchange job (reference concentrations, morphogen decay) changes mass; morphogens are signals, not matter.
- Death and division move content and energy, never create them; `CellTests` checks the ledger identity per tick.
- A cell stands in one chunk; only a child crosses a border, through the outbox. The cell type is recomputed every tick from the morphogens and bonds, never a label.
- A bond never crosses a chunk border and moves energy and substances between cells without loss. No code names a body: it is what bonds hold together.
- `CellSpeciesDef` carries per-species fruiting thresholds (`FruitPoolThreshold`, `MinMoisture`, `MinSeason`, `MinBondsForFruit`) and stress drains (`MinHumus`, `HumusStarveDrain`, `CompactionDrain`,
  `FireDrain`). Fire, compaction and depleted humus drain into `CellTally.Basal`.
- `PlayerForaging` carries fruit spores in `PlayerBody.Gut` via `CreatureCore.TakeSeed`, matching agents; `PlayerEntity` steps and drops them through `CreatureCore.DropSeed`.
- `ChunkFoodIndex.TryAddFruit` accepts an optional `ObjectInfo` override so mycelium species spawn their mapped mushroom `fruitingBody`.
- A species is data (`cellSpecies`: genome, seeding weight, founder energy) and a tag the cell inherits by division; no code reads it
  to choose behaviour. Genomes drift by mutation at division, the tag does not.
- Per-chunk arrays have the fixed capacity `biosphereMaxCellsPerChunk`; removal is swap-back inside the job.
- Substance, reaction, cell type and founder genome tables are read at creation; scalar rules every tick from the frame.
- Cells do not read the player and the player does not control them; the brain inputs are untouched.

## Hot paths

`docs/map/HOT_PATHS.md`, section Biosphere.
