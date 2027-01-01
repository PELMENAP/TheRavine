# Landforms: local terrain, river and erosion rules

Root: `Assets/Scripts/ObjectSystem/Map/`. Assembly: `ObjectSystem`. Namespace: `TheRavine.Generator`. Tests: `Assets/Tests/EditMode/LandformBlendTests.cs`.
Read `docs/map/world.md` first; do not read `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (vendored).

## Data

- `LandformSettings` (`Assets/Scripts/ObjectSystem/Map/Tools/NoiseLayerSettings.cs`):
  centre in (continentalness, ruggedness), height scale and offset, ridge, warp, terraces, river width, carve and warp, erosion multiplier.
- `LandformPresets.All` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkJobs/LandformPresets.cs`): `Hills` is the identity and is first.
- `ChunkGenerationSettings`: `landforms`, `continentalnessSettings`, `ruggednessSettings`, `ridgeNoiseSettings`, `landformWarpSettings`, `landformBlendRadius`, `landformBaseWeight`,
  `landformContrast`.
- `ChunkGenerator` bakes `landforms` into a persistent `NativeArray<LandformParams>` and owns `riverShapeMap` and `erosionScaleMap`.

## Flow

- `Noise.HeightRiverMapJob` runs per cell at full resolution, no 2x2 duplication: `LandformBlend.Control` gives (c, r) with contrast, `LandformBlend.Evaluate` gives `LandformParams`.
- The same job warps coordinates by two plain `GetNoise` samples (skipped when warp and river warp are zero), mixes the ridge noise, terraces, then applies scale and offset.
- `FastNoiseLite.DomainWarp` is not used in jobs: it reads `RandVecs2D`, which fails inside Burst here.
- `LandformBlend.Evaluate` uses the smoothstep kernel of `BiomeModifierJob`; only the difference from identity is summed, so identity and an empty array stay exact and there is no fallback branch.
- `BiomeModifierJob` reads `riverShape`: river band radius times `riverWidth` (0 means no river), river blend times `riverCarve`.
- `HydraulicErosionJob` multiplies its delta by `erosionScale`; droplets are unchanged.
- `CatchUpTerrain` has no noise maps: `Noise.LandformErosionJob` refills only `erosionScaleMap`, inside the `ErosionBudget`; `ChunkData` and `ChunkStore` do not hold it.

## Massifs

- Rare large mountains over any landform, valley only: `massifNoiseSettings` is the mask, `massifThreshold` its rarity, `massifHeight` the height in shares of `maxTerrainHeight`; 0 leaves them out.
- `HeightRiverMapJob` adds them after the landform scale; ridges come from the ridge noise; `riverCarve` fades to 0 under a massif.
- `MapGenerator.ReliefHeight` is the highest relief. Bounds and shadow reach use it; `maxTerrainHeight` is only the unit of relief.

## Oceans, plains, start land

- `SeaParams` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkJobs/SeaParams.cs`) over the noise `seaNoiseSettings`, valley only; `seaStrength` 0 leaves it out.
  High values of the mask are ocean, low values a dry plain with little relief, the band between keeps the landforms with their lakes and hills.
- It changes the height after the landform scale, not (c, r), so the erosion scale does not depend on it. Rivers and massifs fade out in the ocean.
- `startLandRadius`: around the world origin the land is a dry plain without rivers and massifs, for the player and every colony there alike.

## Local relief

- `LocalReliefJob` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkJobs/LocalReliefJob.cs`) runs after `BiomeModifierJob` on its heights and climate, before erosion.
- `BiomeSettings.relief` (`BiomeRelief`, metres) says what a biome has: hills, crags, mesas, dunes, gullies, marsh with pools.
  `ChunkGenerationSettings.localRelief` holds sizes, patches and the switch `enabled`.
- Each kind has a patch mask of its own, so a biome alternates between its kinds and quiet ground. Biome weights are cubed: a plain mean of neighbours evens the biomes out.
- None on the ravine wall, whose cliff must stay closed. It fades out beside it, in rivers, at the shore, on massifs, near the world origin and, by `plainCalm`, on the large plains.
  Archipelagos rise in parts of the oceans for any biome.
- Climate and biome come from the heights before it, so a crag does not change its own biome.
- All kinds sample two noises of frequency 1 at coordinates divided by the size of the kind; a new kind needs an amplitude, a size and a branch in `AddRelief`.

## Biomes and snow

- `BiomeModifierJob` starts from `biomeBaseWeight` of an unchanged height, so climate that no biome covers has no step at its border.
- Biome 0 is `BiomePresets.HeatherMoor`: cold ground and mountain slopes. Wall and mountain cells also carry index 0.
- `BiomeSettings.albedoLayer` is a layer of `Assets/Sprites/TerrainTextureArray.asset`; the normal maps use the same number. Order: savanna, steppe, taiga, temperate forest,
  temperate rainforest, tropical forest, tropical rainforest, tundra, desert, swamp. The moor uses the taiga layer.
- Snow is not a biome: `Assets/Shaders/Include/SnowLine.hlsl` (`SnowCover`) takes world height, slope and season. Values: header `Snow` of `ChunkGenerationSettings`, sent by `BiomeShaderGlobals`.
- `SnowAtHeight` also thins the grass in `PlaceGrass.compute`.

## Revision of saved settings

- `TerrainRevision` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/TerrainRevision.cs`) brings settings with an older `terrainRevision` to the current shape.
- Revisions are applied one after another from the saved one: a new change is a new step, an old step is not edited.
- It runs in memory in `MapGenerator.SetUpAsync`, and on the prefab by `TerrainRevisionSetup` on Play.
- Revision 4 only sets `BiomeSettings.rocks` (`docs/map/structures.md`): the shape of the land is unchanged.
- A change of terrain shape raises `TerrainRevision.Current` and the `TerrainFormat` of `ChunkStore` together.

## Invariants

- Water level stays global (`SimulationRules.WaterLevel`).
- `Generate` and `CatchUpTerrain` produce the same erosion scale for the same chunk: both call `LandformBlend.Control` and `LandformBlend.Evaluate`.
- Noise parameters cannot vary per cell; local variation comes from blending the outputs of a fixed set of noise fields.
