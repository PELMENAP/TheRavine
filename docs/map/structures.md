# World: generated structures

Root: `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/`. Assembly: `ObjectSystem`. World map: `docs/map/world.md`.
Tests: `Assets/Tests/EditMode/StructureGeneratorTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `GenerationSettingsSO` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/GenerationSettingsSO.cs` | Structure preset: grid, tiles, collapse budgets, site rules, `integrity` |
| `TileRuleSO`, `TileRule` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/TileRuleSO.cs` | Tile: object or empty, neighbours per `Direction`, weight, stack, `fillCell` |
| `TilePatternSO` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/TilePatternSO.cs` | Tiles fixed before the collapse, offsets from the grid centre |
| `StructureTable` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureTable.cs` | `Bake`: presets, tiles, neighbour masks, weights and seeds as native arrays |
| `StructureCollapse` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureCollapse.cs` | Greedy collapse of one grid; reused scratch arrays |
| `StructureSpawnJob` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureSpawnJob.cs` | Burst: sites of every preset in one chunk, collapse, `StructurePlacement` list |
| `StructureStamp` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureStamp.cs` | Writes one placement into `ChunkData` |
| `StructurePresetsMenu` | `Assets/Scripts/Editor/StructurePresetsMenu.cs` | `Tools/TheRavine/Setup/World Objects/Create Structure Presets`: writes and lists seven presets in `MapGenerator.prefab` |
| `StructureGenerator` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureGenerator.cs` | Editor gizmo preview of one preset (on `MapGenerator.prefab`) |

## Data flow

1. Presets are listed in `ChunkGenerationSettings.structurePresets`; output capacity per chunk is `maxStructurePlacements`.
   Structures need objects to be on (`endlessFlag[2]`), like natural spawn.
2. `ChunkGenerator` bakes `StructureTable` once. Limits: `MaxTiles` (64) tiles per preset, `MaxSide` (64) terrain cells per grid side;
   a grid larger than a chunk (`MapGenerator.TerrainSide`) is skipped, a grid never crosses a chunk border.
3. Neighbour rule: a pair is allowed when both tiles allow it in opposite directions; a direction without a rule allows any tile.
4. `ChunkGenerator.Generate` runs `StructureSpawnJob` after the terrain jobs and before natural spawn, so spawned objects avoid structure cells.
   The chunk hash seeds it: an evicted, unmodified chunk regenerates the same structures; a modified chunk restores its saved objects.
5. Site of a preset: `chunkChance` per chunk, up to `siteAttempts` random origins and `maxPerChunk` sites; no ravine wall row under the grid,
   terrain height span at most `maxHeightSpan`, the spawn-profile mask (`SpawnLayerJob.RangeFactor`, noise) at the grid centre as probability.
   A preset with `standsWhole` takes only a site with no cell of an earlier preset in or beside it and with room in the output for its whole grid;
   its placements carry `Floor`, one level for the ground of every cell, the empty ones too.
6. `StructureStamp.Apply`: a natural object stands on the raw terrain height like a spawned one;
   a build-grid object is stacked from level 0 up to `Stack` copies with `LevelSpace.SnapY`, on every build cell of the terrain cell when `fillCell`,
   and the ground under it is filled to the first level (`LevelSpace.NeedsFill`). Occupied cells are skipped.

## Collapse (`StructureCollapse.Run`)

- Domains are `ulong` masks over the preset's tiles; `Result` holds a local tile index, `Empty` or `Undecided`.
- Start: seed tiles (`initialPattern`, else `initialTile` at the centre), else one random cell.
- Step: the next cell is random (`CollapseOrder.Random`) or the most constrained one (`LeastOptions`); the tile is weighted random among the options left.
- After each collapse the direct neighbours are always constrained, so any two adjacent placed tiles allow each other.
  Deeper propagation re-checks at most `maxPropagationIterations` cells. A cell left without options stays empty; there is no backtracking or restart.
- After `maxStepIterations` steps the open cells get the greedy fill (`IsGreedyCollapse`, direct neighbours only) or stay empty.
- `integrity` in `StructureSpawnJob` drops each placed tile with probability `1 - integrity`: ruins.

## World presets (folder `Presets` next to the generator, written by the menu)

- Tiles are position-blind: a shape comes from the cells `initialPattern` or `initialTile` pin and from the neighbour rules.
  A tile of weight 0 is placed only by those pins. Several tiles may share one object; their rules differ.
- The menu finds each asset by path and sets its fields through `SerializedObject`: a second run keeps assets and GUIDs.
- Each preset is listed once in `chunkGenerationSettings.structurePresets` (valley, not plateau).
- `RuinedEnclosure` 20×20: interior pinned empty, ring of `SolidBlock` wall (stack 2–6, fill) and rubble, never two rubble cells in a row; `LeastOptions`, integrity 0.62.
- `FallenTower` 10×10: `SolidBlock2x2x2` pinned at the centre (stack 4–8, no fill), rubble around it; integrity 0.6.
- `FairyRing` 14×14: centre 12×12 pinned empty, two gaps pinned on the rim, one mushroom species along each arc; moist mask.
- `BirchGrove` 28×28: gigant birch at the centre, size classes allowed next to each other by a ladder, saplings never next to a gigant; temperate mask.
- `SpruceWindbreak` 32×6: adult and teen spruce, gaps never touch, 8 steps then greedy fill; cold mask.
- `Windfall` 24×24: border pinned empty; a mushroom tile names the side its host stands on and allows only dead wood or a stump there; integrity 0.8.
- `CairnField` 24×24: `SolidBlock2x1x1` (stack 2–4, no fill) never next to another; dry mask; integrity 0.5.
- Tests: `Assets/Tests/EditMode/StructurePresetAssetTests.cs` (bake limits, adjacency, band of object share per preset, one check per preset shape).

## Rock outcrops (folder `Rocks` next to the generator, written by `Tools/TheRavine/Setup/World Objects/Create Rocks`)

- Five presets `Outcrop8`, `Outcrop16`, `Outcrop32`, `Outcrop64`, `Outcrop120`: name = width in world units, grids of 4 to 60 cells.
  They stack `RockMass` (a `SolidBlock2x2x2`-style box, fixed) and `RockChunk` (1x1x1, `StoneSize` 1, lifted by bodies); the first class has four sites per chunk, later ones fewer.
- Tiles: `Core` (weight 0, pinned at the centre, stack 6-8), `Ridge`, `Edge`, `Chip` (RockChunk, stack 2-4, touches any rock tile), `Void` (only next to `Edge` or `Chip`).
- The count per chunk falls by `exp(-RocksMenu.Falloff)` from class to class; a chunk rolls the preset once (`chunkChance`), then places up to `maxPerChunk` sites.
- They stand only in stony biomes: `BiomeSettings.rocks` is the share of their sites that a biome keeps (heather moor 0.5, desert 0.6, savanna 0.3, others 0).
  `StructureTable.Bake` marks a preset `Rocky` when one of its tiles has `StoneSize` above 0; a refused site is spent, not tried again elsewhere.
- Outside those biomes `RockChunk` does not occur in nature, and it is what a nest turns into its building blocks.
- Listed once in `structurePresets`. Tests: `Assets/Tests/EditMode/RockAssetTests.cs`.

## Trade hub (folder `Hub` next to the generator, written by `Tools/TheRavine/Setup/World Objects/Create Trade Hub`)

- `TradeHubMenu` (`Assets/Scripts/Editor/TradeHubMenu.cs`) writes the objects `MarketCross` and `MarketTerminal`, their meshes (`TradeHubMeshBuilder`) and the preset `TradeHub`, listed last.
- Grid 18×18, `standsWhole`: the cross at the centre, radio, terminal and slot machine in a row on its +Z side with their fronts to +Z, low `SolidBlock` walls at the corners.
- The place of the machine is for the object `SlotMachine` of `SlotMachineMenu`: empty until its asset exists and the menu is run again. The radio likewise.
- Rarity is `TradeHubMenu.ChunkChance`. No tile is stone, so the preset is not `Rocky` and stands in every biome.
- The cross and the terminal are `Static` without an item: nobody carries them away. The radio and the machine are ordinary things and can be taken.
- The hub belongs to nobody: fees go to the vault, a machine in it plays for the vault (`SiteServices.HouseAt`).
- Tests: `Assets/Tests/EditMode/TradeHubAssetTests.cs`, ignored until the menu was run.

## Ecological anomalies (folder `Anomalies` next to the generator, written by `Tools/TheRavine/Setup/World Objects/Create Anomaly Presets`)

- `AnomalyPresetsMenu` (`Assets/Scripts/Editor/AnomalyPresetsMenu.cs`) creates 4 rare `GenerationSettingsSO` presets (`AnomalyKind` on `StructurePreset`, recorded as `ChunkData.Anomaly` by
  `ChunkGenerator`) with procedural meshes generated under the Structures/Anomalies mesh folder by the menu:
  - `SporeRift`: bounded morphogen signal + elevated `ChunkBiosphere.MutationMul` (`BiosphereSystem.ApplySporeRift`, element mass unchanged).
  - `ThermalFissure`: winter-active warmth emitted to `WarmthField` (booked as `FuelHeat`/`WarmthEmit` in `EnergyLedger`) + faster moisture drying (`ColonyFood.TickAnomalies`).
  - `StormBald`: sparse rock cairn raising local `WeatherEvent.ChargeBiasAt` inside its radius (lightning strikes scale with charge; no trees).
  - `MineralOutcrop`: `RockChunk` chips + bounded `ChunkFoodIndex.RaiseFertility` bonus (no artificial creature spawns).
- Tests: `Assets/Tests/EditMode/AnomalyAndVariantTests.cs`.
