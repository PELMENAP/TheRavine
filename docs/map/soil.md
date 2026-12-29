# Soil: compaction and humus
Root: `Assets/Scripts/ObjectSystem/Map/WorldGeneration/`, `Assets/Scripts/EntitySystem/AI/Perception/`. Assemblies: `ObjectSystem`, `EntitySystem`.
Tests: `Assets/Tests/EditMode/` — `SoilGroundTests`, `ChunkEcologyRecoveryTests`, `ChunkStoreTests`, `SoilShaderFeedTests`. World map: `docs/map/world.md`.

## Entry points
| Type | File | Role |
|---|---|---|
| `SoilGrid` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/SoilGrid.cs` | 16x16 sub-cells per chunk, 4x4 map cells each: addressing, byte quantization |
| `ChunkData` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkData.cs` | `Compaction` (0..1 per sub-cell), `AddCompaction`, `RelaxCompaction`, `CompactionVersion`, `HumusVersion` |
| `ChunkFoodIndex` | `Assets/Scripts/EntitySystem/AI/Perception/ChunkFoodIndex.cs` | `FoodChunk.Humus`, `Tread`, `TreadBatch`, `GroundSpeedAt`, `ReturnToSoil`, `ReturnToSoilBatch`, `TryGetGround` |
| `AltitudeSoil` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/AltitudeSoil.cs` | The law of thin soil: share of the richness by world height, `WorldTickRules.altitudeSoil` |
| `ChunkFoodIndex` (gnaw) | `Assets/Scripts/EntitySystem/AI/Perception/ChunkFoodIndex.Gnaw.cs` | Wood and stone blocks, `TryGnaw`; ground stone raises `FoodChunk.Fertility` |
| `ChunkFoodIndex` (trees) | `Assets/Scripts/EntitySystem/AI/Perception/ChunkFoodIndex.Trees.cs` | Seed bank of trees per chunk: `GrowTrees`, `TreeSeedsIn`, `CountTrees` |
| `SoilShaderFeed` | `Assets/Scripts/EntitySystem/AI/Perception/SoilShaderFeed.cs` | Fills `_SoilBuffer` and `_SoilGridBuffer` of `GrassSoilBuffer`, uploads only what changed |

## Data flow
1. Every creature treads the same way: `EntityManager.StampAndTreadAgents` and `PlayerController.TreadSoil` call `ChunkFoodIndex.Tread`, critters `TreadBatch` (one `Compaction.TreadAmount`).
2. `Tread` adds `CompactionPerSecond` scaled by body and walk to the sub-cell and returns `GroundSpeed`: `EntityModel.GroundSpeedMul` in `SpeedMul`, `groundSpeedMul` in the player speed.
3. `TickEcologySlice` (a round-robin slice per frame, at most `ecologyMaxChunksPerFrame` unless a full cycle would pass `ecologyMaxStep`)
   relaxes `Compaction` by `CompactionHalfLife`; `ChunkFoodIndex.GrowPlants` (from `ColonyFood.Tick`, each ecology step) adds plants at
   `foodGrowthRate` x season x fertility x (1 - depletion) x (1 - count / (`foodChunkCapacity` x fertility)), season = `foodGrowthWinter`..`foodGrowthSummer` by `SeasonClock.Value`.
   Rain multiplies it by `plantDryGrowth`..`plantWetGrowth` of `FoodChunk.Moisture` (`Moisten`: the chunk wetness fills it, half is lost in `plantMoistureHalfLife`); without weather it is 1.
   A sprout picks a plant species by its count in the chunk plus `plantImmigrationWeight`; compaction skips it with probability `compaction * CompactionFertilityLoss`.
   `GrowTrees` (same step, `treeSeedsEnabled`) fills `FoodChunk.TreeSeeds`: grown trees (living wood, NAL, with an offspring) shed `treeSeedRate`, wind adds `treeSeedImmigration`.
   A seed wakes by `treeGermination` x wetness (`WeatherEvent`) x fertility x season x (1 - wood / (`treeChunkCapacity` x fertility)) and stands as the sapling. Nothing eats the bank.
   Fertility here is `FoodChunk.Richness`: the mineral pool times the mean `AltitudeSoil` share of the chunk. The share is recomputed from the relief and never saved.
   High ground so grows less, holds fewer plants and trees and wakes fewer seeds; `PickSoilCell` puts sprouts on the lower cells of a slope.
   The same curve thins trees at generation (`SpawnLayerJob`), their spread (`NalTickHandler`) and cell founders (`CellReseeder.SoilFeeds`).
   It changes only what enters the world, so it moves and destroys no energy: humus stays where life leaves it.
4. NAL GROW acceptance in `NalTickHandler.OnRandomTick` is scaled by `1 - WorldTickRules.compactionGrowthLoss * compaction`.
5. `ReturnToSoil` (digestion, critter dung, death, corpse spoilage by `SpoilToSoil`) adds to the humus of the sub-cell at the position; wilting and `DrawSoil` act on the whole grid.
6. `ChunkFoodIndex.SoilEnergy` is always the sum of `Humus`. `CaptureChunk` and `RestoreChunk` move the grid through `ChunkEcology.Humus`.
7. `SoilShaderFeed.Publish` refills a chunk slot only when its `HumusVersion`, `CompactionVersion` or `Epoch` changed; the shader thins and lowers blades by compaction, enriches by humus.

## Invariants
- Compaction is simulation data, not the render-bound `GrassTrampleField`; the planner trail channel is never used for it.
- `ChunkStore` format 9 per chunk: fertility, depletion, humus floats, compaction bytes, corpses, tree seeds (format 8 has none). Older formats are refused whole, objects were indexed by terrain cell.
- Loaded humus per cell and in total is at most `ChunkStore.MaxSoilEnergy`, a corpse at most `ChunkStore.MaxCorpseEnergy`; a record out of range drops the ecology and compaction, not the objects.
- A compaction change dirties the chunk only when the stored byte changes; humus and compaction are not replicated to clients.
- `GrassSoilBuffer` binds both buffers neutral while `GrassSystem` runs. `GraphicsDeviceAvailability` keeps the feed and buffers inactive without compute support.

## Hot paths
`ChunkFoodIndex.Tread`, `GroundSpeedAt`, `SoilShaderFeed.Publish`: see `docs/map/HOT_PATHS.md`.
