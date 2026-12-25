# Ravine: valley, mountain range, plateau

Root: `Assets/Scripts/ObjectSystem/Map/WorldGeneration/`. Assembly: `ObjectSystem`. Namespace: `TheRavine.Generator`.
Tests: `Assets/Tests/EditMode/RavineProfileTests.cs`, `Assets/Tests/EditMode/ChunkStoreTests.cs`. Chunks and terrain: `docs/map/world.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `RavineProfile` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/RavineProfile.cs` | `Surface(x, z)`: ground under the relief; zones and water by world z |
| `RavineRidge`, `RidgeBakeJob` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/RavineRidge.cs` | Heights of the mountain range on the wall, baked once per world from the seed |
| `ChunkGenerationSettings` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkGenerationSettings.cs` | Header `Ravine`: sizes of the valley and the range |
| `MapGenerator` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.cs`, `MapGenerator.Terrain.cs` | `Ravine` (one instance), `plateauSettings`, `AboveWater` |
| `RavineBackdrop` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/RavineBackdrop.cs` | The range, plateau and valley floor beyond the streamed terrain |
| `ExploredRelief` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/ExploredRelief.cs` | Coarse heights of the land the viewer has been near, for the backdrop |

## Data flow

1. `MapGenerator.SetUp` builds `Ravine` from the valley settings, bakes `RavineRidge` into it, then the valley `ChunkGenerator` and, unless the profile is flat, the plateau one.
2. `t = Blend(z) = saturate((|z| - halfWidth) / ridgeRun)`: 0 valley, between 0 and 1 wall, 1 plateau.
   `Surface(x, z)` is 0, the range or `wallHeight`. `Elevation(z)` is the plain slope of a profile without a range.
3. A chunk whose centre is on the plateau is built by the plateau generator; a chunk across the wall is a valley chunk.
4. Plateau settings without `regions` fall back to the valley settings with one warning; `endlessFlag` and `isRiver` always come from the valley.
5. Noise, biome and erosion jobs work on relief 0..1; `FillChunkArraysJob` writes `relief * maxTerrainHeight + Surface(x, z)` to `ChunkData.HeightRaw`.
6. `CatchUpTerrain` strips the surface (`ReliefFromHeightJob`), erodes, adds it back (`HeightFromReliefJob`); `HeightEdits` hold final heights.
7. `TerrainFinalizeJob` marks wall cells: region `mountainRegionIndex`, biome 0. Their move cost follows the real slope by the law of all ground. `SpawnLayerJob` places nothing on them.
8. Every 0..1 normalisation by `maxTerrainHeight` subtracts `Surface(x, z)` first: `TerrainSensor` height input, `SpawnLayerJob` height range.
9. Water: `MapGenerator.AboveWater(ravine, height, z, waterLevel)` is the height above the local water surface.
   `WaterBase` is the level of the valley up to the plateau, so the foot of the range is a shore.
   Users: `WaterModifier`, `WaterDistanceJob`, `ChunkFoodIndex`, `IsHeightIsLiveAble`, `IsWaterHeight`.
10. `EndlessLiquids` puts a block's water at the level of the valley or the plateau and hides it on blocks higher on the range or across the plateau edge.
11. Bounds of terrain blocks, grass windows, liquids and far objects are centred on `ElevationRange` of their block and cover its span.

## Mountain range

- `RidgeBakeJob`: uplift against implicit stream-power incision with a talus limit, 64 m grid, then 32 m. It repeats along x with `RavineRidge.Period`; the other side is half a period away.
- The bake runs in `SetUp` with strict floats: every machine of a session gets the same range from the seed.
- `RavineProfile.Surface` and `RavineRidgeHeight` in `RavineProfile.hlsl` read the grid by the same cubic B-spline. Change both together.
- The crest is drawn along the edge of the plateau, `ravineCrestGap` before it; behind it the ground goes over into the plateau.
- A rock face (`ravineHeadwall`, `ravineHeadwallSlope`) runs under the crest along the whole range.
  It must stay steeper than `MapGenerator.MaxWalkableSlope`: walking up to the plateau is closed by design.
- `RangeCalmJob` leaves `ravineReliefShare` of the valley relief on the range before the erosion: terraces and massif cliffs would open ways through the face.
- `RavineProfile` holds pointers into `RavineRidge`; `MapGenerator` disposes it after both generators.

## Backdrop

- Shader `Assets/Shaders/Terrain/RavineBackdrop.shader`; the shape on the GPU is `Assets/Shaders/Include/RavineProfile.hlsl`: globals `_RavineProfile`, `_RavineRidge`, set in `MapGenerator.SetUp`.
- Created by `MapGenerator` as `endless[4]` with terrain on and a non-flat profile: `ravineBackdropMaterial`, else `ravineBackdropShader` + terrain material properties.
- One static grid mesh for one side, split along x into parts culled on their own, drawn for `_BackdropSide` ±1.
  Columns follow `Camera.main` along x in steps of `backdropStep`; plateau rows grow with distance.
- The mirrored side uses a submesh with reversed triangle winding. All passes cull back faces so the underside cannot cover the sky.
- Height is the range plus relief. Where `ExploredRelief` knows the land, relief is as recorded, with rivers, crags and changes. Elsewhere it comes from `FarLand`.
  It writes depth near the far plane, behind streamed terrain.
- `FarLand` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/FarLand.cs`) samples the generators at every 32nd cell through `ChunkGenerator.SampleFar`.
  Seas, plains, hills, massifs, islands and climate are the real ones; rivers and local relief are left out, crags of unexplored land are made up by the shader.
  It fills all tiles on start and teleport, then one tile per tick; a ring texture along x.
- `ExploredRelief`: 2×2 samples per chunk, a ring texture along x; records at most two chunks per tick around the viewer, uploads at intervals.
- Slopes: rock, scree fans, gullies and snow by `SnowCover` (`Assets/Shaders/Include/SnowLine.hlsl`), the rule of the near ground. The range shades itself from the sun.
- The backdrop also covers missing pixels during terrain LOD changes or when the camera wedge is rebuilding.
- A vertex beyond `_PullStart` of the far plane is pulled along its view ray toward `_PullLimit`; the far plane is not changed. No shadows; no chunk data.
- Haze: `backdropHazeDensity` over the true distance, thicker low, thin above `_HazeTop`; its colour is the sky behind it (`Assets/Shaders/Include/SkyGlobals.hlsl`), so dusk and night colour it.
- Steep terrain: `BiomeTerrainCommon.hlsl` samples far rock in a side projection above `_RockSideSlope`; the near path is triplanar.
- Near and backdrop rock blend rotated, offset texture variants. Distant, minified projections use one sample.

## Saving

- Chunk files store absolute heights and object y. Format 8 indexes objects by build cell; older files are refused.
- `worlds/{id}/explored.bin` holds `ExploredRelief`. A file of another seed or `ChunkStore.TerrainFormat` is ignored; the land is then seen anew.
- Formats 8 to 14 hold heights of an older terrain: `ChunkStore.MoveToNewTerrain` moves placed objects and height edits by one whole step onto the new ground, not below the water.
- Files of format below 5 are read only for chunks whose z range has no elevation; elsewhere they are refused like an unknown version.

## Invariants

- Zones and water depend on world z only, the range on x and z; both generators share the profile, so height is continuous across the generator border up to relief.
- `ravineWallHeight = 0` is the flat world: no elevation, no wall cells, no plateau generator.
- Player and agents use the same `AboveWater` test and stand on `max(terrain, support)`; neither has a rule of its own on the range.

## Hot paths

`docs/map/HOT_PATHS.md`, sections World and Rendering.
