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
| `StructureGenerator` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/StructGenerator/StructureGenerator.cs` | Editor gizmo preview of one preset (on `MapGenerator.prefab`) |

## Data flow

1. Presets are listed in `ChunkGenerationSettings.structurePresets`; output capacity per chunk is `maxStructurePlacements`.
   Structures need objects to be on (`endlessFlag[2]`), like natural spawn.
2. `ChunkGenerator` bakes `StructureTable` once. Limits: `MaxTiles` (64) tiles per preset, `MaxSide` (32) terrain cells per grid side;
   a grid larger than a chunk (`MapGenerator.TerrainSide`) is skipped, a grid never crosses a chunk border.
3. Neighbour rule: a pair is allowed when both tiles allow it in opposite directions; a direction without a rule allows any tile.
4. `ChunkGenerator.Generate` runs `StructureSpawnJob` after the terrain jobs and before natural spawn, so spawned objects avoid structure cells.
   The chunk hash seeds it: an evicted, unmodified chunk regenerates the same structures; a modified chunk restores its saved objects.
5. Site of a preset: `chunkChance` per chunk, up to `siteAttempts` random origins and `maxPerChunk` sites; no ravine wall row under the grid,
   terrain height span at most `maxHeightSpan`, the spawn-profile mask (`SpawnLayerJob.RangeFactor`, noise) at the grid centre as probability.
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
