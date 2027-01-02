# World: camera rings and rendering

Root: `Assets/Scripts/ObjectSystem/`. Assembly: `ObjectSystem`. World map: `docs/map/world.md`.
Tests: `Assets/Tests/EditMode/` — `GrassLodBandsTests`.

## FirstAct landscape capture (Editor)

- `Assets/Scripts/Editor/Menu/MenuLandscapeCaptureWindow.cs` waits for ordinary camera frames and records backdrop diagnostics.
  Its `MenuLandscapeCaptureWindow.Inspection.cs` partial compares the live view, Gameplay target, preview and imported texture at one crop. Only Replace updates the seasonal slot.
- `Assets/Scripts/Core/Menu/CaptureVisibility.cs` restores local renderer and shadow state on pool transfer and capture exit.
  `SkyCover.CaptureCamera` holds the visual sun, fog and weather maps between reference and preview while network time continues.
- `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/FarObjectRenderer.Capture.cs` samples missing spawn rules in loaded far rings via `ChunkGenerator.CaptureMissing`.
  It submits independent LOD 0 indirect lists. On exit the gameplay renderer recollects its sources. Ring statistics count gameplay candidates before GPU filtering.
- `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/OriginalCaptureSnapshot.cs` owns the copied inputs and tracks live identity, reuse, detail and terrain through `CaptureStamp`.
  `OriginalCaptureSnapshot` compares changed scenery and replays spawn footprints when needed. Stack increments alone leave geometry unchanged.
  `OriginalCaptureSession` releases invalidated attempts before taking another reference under the same deadline. Streaming waits consume time without counting as retries.
- EditMode coverage lives in `FarBatchMathTests.cs` and `Assets/Tests/EditMode/Menu/MenuEnvironmentTests.cs`.

## Camera view

- `ViewSector` (`Assets/Scripts/Model/BehavioursMap/View/ViewSector.cs`): 16 sectors of 22.5° with 3° hysteresis, each with a central direction; 0 is +Z, 4 is +X.
- `ViewOrientation`: single source of the view (continuous yaw and pitch, `Forward`, `Right`, `ToWorld`); written only by the local `CameraComponent`.
  `ViewChanged` fires on every change, its listeners must be O(1); `SectorChanged` fires on a sector change, for heavy consumers.
- Shader globals: `_ViewBasis` (continuous) and `_ViewColumn` (`ViewOrientation.ColumnOf`, nearest of `BakedSides` baked sides); shader side in `Assets/Shaders/Include/ViewOrientation.hlsl`.
- Blocks sit on a world-anchored lattice: offset (bx, bz) from the window centre in `WindowSide` chunks; the LOD is the Chebyshev ring, equal to `SimRingOf`.
  A turn never changes the LOD or the mesh of a block.
- `ViewWedge` picks the blocks of a sector.
  With f along and l across the central direction a block is drawn if f >= -0.75 and l <= 1.5 + tan(52° + 14.25°) * f.
  The half-angle is the ground half-angle of the frame (vertical FOV 50°, aspect up to 2.4) plus half a sector and the hysteresis; a wider screen needs a larger `FrustumHalfDegrees`.
- Shared culling (`Assets/Scripts/Core/Rendering/`): `VisibilityConfig`/`VisibilityRuntime`, `Frustum6`,
  `HierarchicalBounds`, `CameraFrustumState`, `ProjectedSizeMath`, `TerrainHorizonOcclusion`, `VisibilityDiagnostics`, `VisibilityDebugOverlay`.
- `MapGenerator.TryGetTerrainHorizon` builds a conservative opaque-terrain horizon buffer
  (`ConservativeTerrainSampler`, invalidated on move, edit, load and unload).
  A sample budget change invalidates the horizon. Diagnostics count rings with vertex samples and actual sample attempts.
  Only full-resolution terrain supplies occluders. Orthographic cameras bypass the radial horizon.
  The cached horizon expands angular and height uncertainty as the viewpoint moves.
- `EndlessTerrain` keeps active `ViewWedge` meshes and `SunReach` shadow-only blocks, prioritizing frustum-visible builds and reporting diagnostics.
- `EndlessObjects` partitions the near window into 8×8 groups per chunk. `NearObjectVisibility` uses
  world bounds of settled static meshes, keeps off-camera casters in the shadow pass and restores renderer state before reuse.
  Spatial grouping off restores camera visibility. Profile with `Visibility.NearCull`. Construction geometry and materials: `docs/map/construction-rendering.md`.
- `FarObjectRenderer` caches per-chunk tight bounds (`CachedChunk`) and classifies block→chunk frustum, horizon and projected size.
  Mesh batches validate LOD ranges against the full submesh descriptor. Incomplete tree slots use a supported billboard
  when allowed. `~gfx vis diag on` and `~gfx vis stats` show near hidden meshes and per-ring candidates retained
  by cluster culling before instance filtering and capacity limits.
  Visibility samples carry frame and config revision. Mixed frames are discarded. Stats stay pending until a matching frame completes.
  Far source counts include shadow-only instances. GPU visual output is unavailable without readback and excluded from Hi-Z decisions.
  GPU culling runs `Assets/Resources/Rendering/FarCull.compute`: visual draws use `Off` + visible buffer, shadow companions read source buffer with `ShadowsOnly`.
  The compute pass updates count words in a raw staging buffer before copying indexed commands to the draw buffer.
  The CPU path refreshes chunk pointers before each synchronous collection job. When source candidates exceed capacity,
  CPU visibility filtering runs before packing, with visible instances ahead of shadow-only casters.
- `GrassSystem` ring 0 passes six frustum planes to `PlaceGrass.compute` and checks ortho/near/far/dimension changes.
  `GrassSystem.Far` retains cached block buffers and filters builds and draws by frustum, horizon and projected size.
- `CameraComponent` and `CameraInputController` read `SimulationRules.CameraSettings`. Log and nest views use `SimulationRules.Diagnostics`.
- `EntityManager.AgentVisibility` runs `AgentVisibilityCuller` (3D frustum, optional horizon, label hysteresis, optional `SetShadowOnly`) when `HasDevice`;
  legacy horizontal culling remains the fallback when `Agent3DCulling` is off.
- `CellRenderer`/`CellInstances` and `CritterView`/`CritterInstances` keep tight per-group bounds and cull by frustum and projected size without completing pending jobs.
  Both views resolve the same active game camera independently of the collection pivot. Cell bounds use cached primitive mesh bounds.
  The mycelium web tracks its own chunk selection and can draw without ordinary cells.
- `VisibilityDebugVisualizer` renders cull decisions, active/frozen frustum and horizon rings only while `VisibilityDebugOverlay.IsEnabled`.
- `MapGenerator.ViewRingOf` / `ViewRingOfChunk` describe only what the camera draws. `SimRingOf` describes what is simulated and does not depend on the sector.
- `IViewDirectional.SetSector`: `EndlessTerrain` and `EndlessLiquids` build only the blocks that entered (nearest rings and nearest to the view axis first);
  blocks that left are hidden and keep their mesh in the pool.
  `EndlessTerrain.BuiltBlocks` counts builds.
- `FarObjectRenderer` rebuilds its instance buffer on a sector or window change at its existing rate limit; the pool, `sources` and the `farMaxInstances` budget are sized from `ViewWedge.MaxBlocks`.
- Far types with `CastShadowsFar` get three batches: within `ChunkGenerationSettings.farShadowDistance` of the window centre they cast shadows, beyond it they do not;
  the third casts from outside the wedge without being drawn (`SunReach`, [lighting.md](lighting.md)).
- `Camera.main` is the camera of the local player: `PlayerModelView` tags it when the server has spawned it. The prefab stays untagged, because every machine spawns the cameras of all players.
- Rendering resolves the active `Camera.main` at use. `CameraFrustumState` tracks camera identity as well as pose. The terrain horizon rebuilds when its camera owner changes.
- `GrassSystem` ring 0: heights are uploaded when the window centre changes; the placement compute re-runs when `Camera.main` moves by `replaceMoveStep` or turns by `replaceTurnDegrees`.
- Ring 0 placement culls by the camera frustum (`cullMargin`); with `drawDistance` above zero it also thins density to zero at that distance. Far blocks are not culled this way.
- Ring 0 casts grass shadows only within `shadowDistance` of the camera (`_GrassView`, tested in the `ShadowCaster` vertex stage).
- Grass rings 1 to `GrassLodBands.FarRings`: one pool slot per wedge block (`ViewWedge.MaxBlocksInRing`), on the same block lattice as the terrain and following the view sector.
- A far block runs the same `PlaceGrass` kernel on a coarser cell grid (`lodCellSteps`, 4 and 8 units) with wider blades (`lodWidthScales`); buffer size is `GrassLodBands.Capacity`.
- After a window-centre change far blocks are rebuilt nearest first, `lodBlocksPerFrame` per frame, once `MapGenerator.TryBuildHeightWindow` finds all chunks;
  blocks leaving the wedge keep their buffer.
- One draw for the window and one per built far block; mesh by ring from `lodMeshes` (empty falls back to `grassMesh`); only ring 0 casts shadows; beyond the last grass ring there is no grass.
- The grass LOD is drawing only: placement rules, trample and soil do not depend on it. Far grass lies outside `GrassTrampleField`, whose texture clamps at its edge.
- No world bend: geometry is drawn where it is. Beyond the streamed terrain the mountain range comes from `RavineBackdrop` (`docs/map/ravine.md`).
- A view-dependent component implements `IViewOriented` (called on every `ViewChanged`, O(1)) and registers with `ViewOrientation`; a plain transform uses `ViewOrientedTransform.Attach`.
- Far billboards: `BakedSides` sides in a circle (column k looks with yaw k * 360 / N); atlas baked by `Assets/Scripts/Editor/TreeMeshBaker.cs`; atlases baked with another side count must be re-baked.

## Stumps, fallen trunks, meat and saplings

- `Assets/Scripts/Editor/RemainsMenu.cs`, menu Tools/TheRavine/Setup/World Objects/Build Stumps, Logs, Meat and Saplings:
  bakes meshes and materials and puts them on the stump, dead tree, sapling and corpse prefabs.
- Shapes come from `Assets/Scripts/Editor/RemainsMeshBuilder.cs`: four variants per trunk, stump and sapling, three cuts of meat, three Mesh LOD levels in one mesh, one submesh and one material each.
- Vertex colour is the tint, its alpha the weight of the bark texture; shader `Assets/Shaders/Objects/Remains.shader`.
- A sapling uses the foliage texture of its grown tree as cut cards (`_ALPHATEST_ON`, two-sided); its stem has weight 0.
- Stump heights match the top of the collision cylinder in their `ObjectInfo`; a trunk lies along X, as its capsule.
- `Assets/Scripts/ObjectSystem/TreeGenerator/RemainsPlacer.cs` picks the variant and turn from the position and leans the view on the terrain. It only changes the view, never the object in the chunk.
- Test: `RemainsAssetTests`.
