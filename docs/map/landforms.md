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

## Biomes and snow

- `BiomeModifierJob` starts from `biomeBaseWeight` of an unchanged height, so climate that no biome covers has no step at its border.
- Biome 0 is `BiomePresets.HeatherMoor`: cold ground and mountain slopes. Wall and mountain cells also carry index 0.
- Snow is not a biome: `Assets/Shaders/Include/SnowLine.hlsl` (`SnowCover`) takes world height, slope and season. Values: header `Snow` of `ChunkGenerationSettings`, sent by `BiomeShaderGlobals`.
- `SnowAtHeight` also thins the grass in `PlaceGrass.compute`.

## Revision of saved settings

- `TerrainRevision` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/TerrainRevision.cs`) brings settings with an older `terrainRevision` to the current shape.
- It runs in memory in `MapGenerator.SetUpAsync`, and on the prefab by `TerrainRevisionSetup` on Play.
- A change of terrain shape raises `TerrainRevision.Current` and the `TerrainFormat` of `ChunkStore` together.

## Invariants

- Water level stays global (`SimulationRules.WaterLevel`).
- `Generate` and `CatchUpTerrain` produce the same erosion scale for the same chunk: both call `LandformBlend.Control` and `LandformBlend.Evaluate`.
- Noise parameters cannot vary per cell; local variation comes from blending the outputs of a fixed set of noise fields.
