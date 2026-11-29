# Biosphere: chemistry field and cell organisms

Root: `Assets/Scripts/EntitySystem/AI/Biosphere/`. Assembly: `EntitySystem`. Namespace: `TheRavine.EntitySystem.Biosphere`. Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Biosphere.cs`.
Tests: `Assets/Tests/EditMode/` — `ChemistryTests`, `CellTests`.

Everything is behind `SimulationRules.biosphereEnabled` (default off). With the flag off no `BiosphereSystem` exists, no native memory is allocated and no job is scheduled. Nothing here is saved.

## Entry points

| Type | File | Role |
|---|---|---|
| `BiosphereSystem` | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereSystem.cs` | One per world while the flag is on. Keeps one `ChunkBiosphere` per chunk of `ChunkFoodIndex`, schedules all chunk jobs, one `Complete`, then books the flows |
| `ChunkBiosphere` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChunkBiosphere.cs` | Field and cell population of one chunk; owns every `NativeArray` and disposes them with the chunk |
| `ChemistryField` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryField.cs` | Double-buffered concentrations `[fieldCell * Channels + channel]`: substances first, then morphogens |
| `ChemistryTable` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryTable.cs` | Built once from `SimulationRules`; blittable `ChemistryView` for jobs. Rejects a reaction that does not balance every element |
| `ChemistryMath` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryMath.cs` | `React`, `Extent`, `ElementMass`; used by the field jobs and by the cells |
| `ChemistryReactionJob`, `ChemistryDiffusionJob`, `ChemistryExchangeJob` | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryJobs.cs` | Burst jobs of the field |
| `CellTickJob` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellTickJob.cs` | The only code that changes cells |
| `CellProgram`, `CellGene` | `Assets/Scripts/EntitySystem/AI/Biosphere/CellGene.cs` | Regulatory program: pure function from sensed state to `CellDecision` |
| `BiosphereParams` | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereParams.cs` | Blittable scalars of the rules, `RulesFrame.Biosphere` |

## Data flow

1. `ColonyFood.Tick` (every `ecologyTickInterval`, after `ChunkFoodIndex.TickEcology`) calls `BiosphereSystem.Tick` while `RulesFrame.BiosphereEnabled`; with the flag off it disposes an existing system.
2. `SyncChunks` creates a `ChunkBiosphere` for each key from `ChunkFoodIndex.CopyChunkKeys` (land mask from `FillLandMask`, founders queued as `SeedRequest`) and disposes those whose key is gone.
3. Per chunk the soil of `ChunkFoodIndex.TryGetSoil` is the budget of the tick. One chain per chunk: `CellTickJob`, `ChemistryReactionJob`, `ChemistryDiffusionJob` (reads the current buffer, writes the spare one), `ChemistryExchangeJob`, then the buffers flip.
4. `CellTickJob` per cell: sense the morphogens of its field cell, run the genome, take substances from the field, run the reactions inside the cell (`cellRate`), take soil energy, pay basal drain (death at zero energy), excrete, produce morphogens, fruit, apoptosis, division into a free neighbouring land cell of the same chunk.
5. After `Complete`, `BiosphereSystem.Collect` books the flows to `EnergyLedger`, takes the soil with `ChunkFoodIndex.DrawSoil`, returns the energy of dead cells with `ChunkFoodIndex.ReturnToSoil` and places fruit with `ChunkFoodIndex.TryAddFruit` (a plant item in the same food index; creatures eat it through `TryClaim`, `ChunkFoodIndex.FruitEaten` counts it).

## Invariants

- Each reaction conserves every element; the table drops one that does not (`ChemistryTable.Rejected`). A reaction fires only with all reactants present, with an extent limited by the scarcest reactant; amounts never go negative.
- Diffusion is symmetric between 4 neighbours with closed chunk borders, so it conserves each channel; the read buffer is never written in the same job.
- Only the exchange job (reference concentrations, morphogen decay) changes mass; morphogens are signals, not matter.
- A cell has content (one amount per substance) and energy. Death and division move content and energy, never create them; the ledger identity per tick is checked in `CellTests`.
- Cells live inside one chunk: a division needs a free land cell in the same chunk. The cell type is recomputed every tick from the morphogen state, never stored as a label.
- Per-chunk arrays have a fixed capacity `biosphereMaxCellsPerChunk`; removal is swap-back inside the job and keeps `ChunkBiosphere.Occupancy` in step.
- The tables (substances, reactions, cell types, founder genome) are read when the system is created; scalar rules are read every tick from `RulesFrame.Biosphere`.
- Cells do not read the player and the player does not control them; the brain input vector and `SharedBrainSnapshot.Version` are not touched.

## Hot paths

`docs/map/HOT_PATHS.md`, section Biosphere.

## Open issues

None recorded here.
