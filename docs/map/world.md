# World: chunks, terrain, objects, ticks, rendering

Root: `Assets/Scripts/ObjectSystem/`. Assembly: `ObjectSystem`. Namespace: mostly `TheRavine.Generator`.
Tests: `Assets/Tests/EditMode/` — `ChunkStoreTests`, `ChunkPlacementTests`, `BuildingVolumeTests`, `FootprintTests`, `NalRegionTests`,
`RandomTickJobTests`, `RandomTickMathTests`, `WorldCommandBufferTests`.

Do not read `Assets/Scripts/ObjectSystem/Map/Tools/FastNoiseLite.cs` (vendored).
`ChunkGenerator.cs` is over 500 lines: take the member's line from `docs/map/LARGE_FILES.md`.
`MapGenerator` partial files in `Assets/Scripts/ObjectSystem/Map/WorldGeneration/`: `MapGenerator.Coordinates.cs`, `.Chunks.cs`, `.Terrain.cs`, `.Objects.cs`, `.Window.cs`, `.Persistence.cs`.
Transit spawning (`transitEnabled`): `ColonySites.ChooseSquare` + `EvaluateSite` across `±transitSpawnHalfExtent`, rejecting water/walls/mountains (`docs/map/economy.md`).
Fields and lifecycle of `MapGenerator` stay in `MapGenerator.cs`. Camera rings and rendering: `docs/map/world-camera.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `MapGenerator` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.cs` | Chunk window, chunk supply and eviction, object placement, height queries |
| `ChunkData` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkData.cs` | One chunk: heights, objects, level mask, buildings, dirty flags |
| `ChunkGenerator` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkGenerator.cs` | Builds a chunk with the Burst jobs of `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkJobs/` |
| `ChunkStore` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkStore.cs` | Saves and restores modified chunks |
| `ChunkSnapshotCodec` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkSnapshotCodec.cs` | Optional heights and one reusable staging chunk per receiving map |
| `WorldSnapshotScheduler` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldSnapshotScheduler.cs` | Per-client queues, `ChunkData.Version` checks, reusable buffer and byte budget |
| `WorldSnapshotStream` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldSnapshotStream.cs` | Named message `ravine.world.snapshot`: server send loop, client receive |
| `SnapshotSubscriptions` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/SnapshotSubscriptions.cs` | Chunk subscriptions and requests shared by the world and fire streams |
| `WorldCommandBuffer` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldCommandBuffer.cs` | Queue of world changes; also `WorldEdits`, `WorldEditResult` |
| `RandomTickService` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Ticks/RandomTickService.cs` | Random ticks over the simulated square |
| `NalTickHandler` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/NAL_PC.cs` | Object ecosystem (NAL) on random ticks |
| `ObjectSystem` | `Assets/Scripts/ObjectSystem/ObjectSystem.cs` | Registry of placed object instances; pooling through `PoolManager` |
| `ObjectInfoRegistry` | `Assets/Scripts/ObjectSystem/ObjectInfoRegistry.cs` | Catalogue of all `ObjectInfo` and of `BlueprintInfo` (`blueprints`, `GetBlueprint`) |
| `FarObjectRenderer` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Rendering/FarObjectRenderer.cs` | Instanced far-LOD objects and billboards |
| `ParticleService` | `Assets/Scripts/ObjectSystem/Particles/ParticleService.cs` | Wind particles (`ParticlePool`, `LeafParticleEmitter` overrides); standalone `FallenLeavesLayer` |
| `FrameBudget` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/FrameBudget.cs` | Deadline inside a frame |

## Grid

- Constants in `MapGenerator`: `TerrainSide` (cells per side), `TerrainScale` (world units per cell), `chunkSize`, `WindowSide`; `ChunkData.TerrainCells`.
- Chunk persistence belongs to the authoritative session; a remote replica cannot save local chunk files during teardown.
- Build layer (`Occupancy`, objects): `BuildScale` (1 unit), `BuildSub`, `BuildSide`, `BuildCells`. Natural objects anchor on the even build cell, cover 2x2; `BuildGrid` ones take one.
- Helpers: `WorldToChunk`, `WorldToLocalIdxTerrain/Build`, `CellToChunkTerrain/Build`, `BuildCellOf`, `TerrainIdxOfBuild`, `BuildAnchorOf`. Random tick, NAL and fire read the anchor build cell.
- Noise: `Noise`, settings `NoiseLayerSettings`. Chunk jobs: `BiomeModifierJob`, `LocalReliefJob`, `HydraulicErosionJob`, `TerrainFinalizeJob`; spawn: `SpawnLayerJob`.
- Landform layer (local terrain, river and erosion rules): `docs/map/landforms.md`.
- Ravine shape (`RavineProfile`, plateau generator `plateauSettings`, relative water `MapGenerator.AboveWater`, mountain range `RavineRidge`, chunk file format 17): `docs/map/ravine.md`.

## Frame flow

1. `MapGenerator.Update` moves the window when the viewer's chunk changes (`MoveWindow`).
2. It applies queued world changes (`ApplyWorldCommands`), then runs `RandomTickService` where `WorldAuthority.IsAuthority`.
3. Dirty chunks are flushed once per frame (`FlushDirty`).
4. Missing chunks of the simulated square are supplied by `SupplySimSquare`, inside out, with half of the remaining `FrameBudget`.
5. Each endless layer gets `Tick(deadline)`; then `ProcessChunkRequests(deadline)`.
6. Far chunks are evicted (`EvictChunks`) unless used recently or `IsRetained`; one that needs saving goes through `UnloadChunk`, `evictionSavesPerFrame` per frame.
7. `SupplyLookahead` ensures the neighbour window near a chunk edge (`lookaheadEdgeFraction`); `MoveWindow` is the teleport fallback, its chunks counted in `RandomTickStats.MoveWindowChunks`.

## Endless layers (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/IEndless/`)

- `EndlessTerrain`: central window mesh with collider and a pool of block meshes for the blocks of the current view sector.
- `EndlessLiquids`: LOD water blocks on the same blocks, index-based edge stitching against a coarser neighbour on any world side.
  - Water surface uses scene depth, environment reflections and alpha blending; a DepthNormals pass serves transparent SSR ([graphics](graphics.md)).
  - Water normals use two decorrelated samples. The underside blends with the scene at every angle.
- `EndlessObjects` reuses object instances through `ObjectSystem` and animates only an existing view whose `ChunkData.Version` changed; streaming a new view never animates.
- `ObjectViewMotion` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/IEndless/ObjectViewMotion.cs`): `RavineTween` slots, fixed budget; over budget a change is instant.
- A new object pops in, a removed one shrinks and is then released; `ReleaseView` cancels motions and releases at once. `PooledObject.BaseScale` is restored in `Pool.Get`.
- NAL growth: a `BehaviourType.GROW` object whose cell turns into its `EvolutionStep` keeps its pooled instance and scales to `growthFraction` of the next size over `growthDuration`,
  then the next stage is taken.
- Growth ratio: `ObjectGrowthMath.Resolve`: renderer bounds per axis (cached per pool pair), else `CollisionTable` heights, else 1. The data already holds the next stage.
- Soil and trample on grass: `GrassInstancedShader.shader` reads `SoilShaderFeed` and `GrassTrampleField` at render time; placement is untouched; compaction and humus: `docs/map/soil.md`.
- `GrassSoilBuffer` owns `_SoilBuffer` and keeps a neutral one bound while `GrassSystem` runs, because D3D12 skips draws with an unbound SRV; `SoilShaderFeed` only fills it.
- `GrassTrampleField`: window-aligned R16 texture, compute decay and stamps from a fixed-capacity buffer; hosted by `GrassPlayersManger`, found by `ServiceLocator`, recentred by `GrassSystem`.
- Every creature stamps through `GrassTrampleField.StampCreature`: `EntityManager` for agents, `PlayerController` for players. Colony trails are not written into it.
- Mesh jobs: `TerrainMeshJobs.cs`. Grass: `GrassSystem` in the GrassGenerator folder. Ripples: the RippleSystem folder.

## Objects

- `ObjectInfo` (`Assets/Scripts/ObjectSystem/ObjectInfo/ObjectInfo.cs`): data of an object kind; `BehaviourType` is `None`, `NAL` or `GROW`.
- Multi-level buildings: `ObjectInfo.Levels` up to `ObjectInfo.MaxLevels` (64). A chunk stays flat: upper levels are entries of `ChunkData.UpperHandles`; `ChunkData.MaxObjects` bounds it.
- `ChunkData.TryGetBuilding` returns a `BuildingVolume` only for buildings with more than one level.
- Occupancy queries: `MapGenerator.IsOccupiedAt`, `ChunkData.HasLevelAt`. Footprints: `Footprint.cs`. Placement results: `PlacementResult.cs`.
- Spread on death or pick-up: `SpreadPattern` in `Assets/Scripts/ObjectSystem/ObjectInfo/SpreadPattern.cs`.
- Blueprint: `BlueprintInfo` (`Assets/Scripts/ObjectSystem/ObjectInfo/BlueprintInfo.cs`), a bottom-first list of cell offsets (in cells), level and object id; `TryValidate` gives `BlueprintReject`.
- `WorldEdits.CanPlace` and `TryPlace` share one validation (`MapGenerator.CanPlaceSnapped`); `TryPlaceBlueprint` dry-runs every cell, then applies in order and flushes once.
- Roof: `ChunkData.UpperCount` counts the taken levels above 0 of the primary and footprint cells; `MapGenerator.HasRoofAt` reads it for loaded chunks only (`CreatureCore.Sheltered`).
- Trees: `Assets/Scripts/ObjectSystem/TreeGenerator/`. Wind: `WindField` and `WindSampler` in `Assets/Scripts/ObjectSystem/Wind/WindField.cs`.
- Structures generated with the chunk (ruins, groves, stone rows): `docs/map/structures.md`.

## Collision (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/Collision/`)

- No PhysX for world objects: a body is a circle with a vertical span, pushed out of object shapes found through `ChunkData.Occupancy`.
- Shape of an object kind is data in `ObjectInfo`: `CollisionKind` is `None`, `Cylinder` (radius and height in world units) or `Box`.
- A box is `collisionSteps` in steps: x, z times `MapGenerator.TerrainScale` (one cell), y times `levelHeight`; its prefab fills it exactly (`SolidBlockAssetTests`).
- `collisionOffsetSteps` moves the shape from the object position, in the same steps. The shape bottom is the object's y.
- `CollisionTable` bakes every `ObjectInfo.BakeCollision` into `CollisionShape` by object id; `MapGenerator.Collision` owns it.
- `ObstacleQuery` is the only collision for world objects: `Resolve`, `ResolveSwept` and `Support`. All are generic over `IObstacleLookup` and Burst-compatible.
- One cell walk serves all three: `ObstacleQuery.Walk` visits each shape found, a private visitor struct decides what to do with it.
- `Resolve` pushes the body circle out of shapes. A shape whose top is not above `feetY + stepUp` is not blocking: the body steps onto it.
- `Support` returns the highest shape top under the body circle that is not above `feetY + stepUp`; ground for a body is `max(terrain height, support)`.
- `ResolveSwept` splits a move into sub-steps no longer than the body radius, resolves after each, and stops at the first hit.
  A move not longer than the radius costs one `Resolve`. More than `MaxSweepSteps` sub-steps stop at the last resolved position (`SweepReach`).
- Callers: `MapGenerator.ResolveObstacles` and `MapGenerator.SupportObstacles` (player, through `TerrainPhysicsResolver`),
  `MotionJob` (agents, through `HeightAtlas`), `MoveMobsJob` (mobs, through the same `HeightAtlas`).
- Ground objects are found by their primary cell; objects with a base level above zero by a scan gated by `ChunkData.ElevatedCount`.
- The search covers at most `ObstacleQuery.MaxCellReach` cells around the body; a larger shape extent is not found beyond it.
- Upright tree and prop prefabs carry no `CapsuleCollider`; their shape is data in `ObjectInfo`. The fallen trunks `DEAD_BIRCH` and `DEAD_SPRUCE` keep a lying capsule on the child that turns.
- A platform is an `ObjectInfo` with a shape and no `ObjectPrefab`: no pool, no near view, and `FarObjectRenderer` skips it while `LodSet` is empty.
  A branch is such an object placed at a base level above zero on a tree's cell.

## Random ticks and NAL (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/Ticks/`)

- Every `WorldTickRules.tickSeconds` of `SimulationClock` time, `RandomTickJob` samples `cellsPerChunkPerTick` cells per chunk of the square.
- The square is the window out to `WorldTickRules.nalRings` rings; it does not depend on the camera view. Far rings get fewer cells (`farCellDivisor`).
- Hits on primary object cells go to `IRandomTickHandler` subscribers: `NalTickHandler`, `FireEvent` (map events: `docs/map/map-events.md`).
- A chunk that re-enters the square catches up: up to `catchUpBurstRounds` extra rounds per tick, bounded by `catchUpMaxSeconds`.
- NAL uses `NalRules` and `RandomTickMath`. Mushrooms spread to unoccupied land cells. Objects with a positive `decaySeconds` and no behaviour rot.
  A living tree drops the light materials of its death pattern (`litterChance`) until a chunk holds `litterPerChunk` of that kind.
- Every world change made by a handler goes through `WorldCommandBuffer`.

## Saving

- `ChunkStore` stores `NeedsSave` chunks in `worlds/{worldId}/chunks/`: a checkpoint copies to `ChunkImages` in one frame, a worker writes; eviction and exit write inline. A replica never persists.
  `ChunkCaptureLedger` acknowledges only keys the worker reports committed; the rest stay dirty.
- On generation the file is applied on top of the procedural result (`TryRestore`).
- Before a population checkpoint, held fuel returns to its source cell. A blocked placement leaves it with the agent and fails the save.
- Fuel pickup and settlement modify the same chunk. A failed write leaves the chunk dirty for retry and keeps the previous population file available.
- Once placement succeeds, the map owns the fuel. Agent records store carried food energy and carry no copy of settled fuel.
- File: header with magic, version, seed, chunk key, objects, height edits and chunk ecology; writes through `AtomicFile`.
- Chunk ecology stores fertility, depletion, soil energy and corpse energy, taboo and optional viral payload; old chunks use ecology defaults.
- Non-finite values or an oversized file reject the whole file; unknown object ids are skipped.
- An invalid or truncated ecology record drops only the ecology; objects and height edits are restored.

## Replication

- Every mutation of a chunk (objects, height edits) increments `ChunkData.Version`; height changes also increment `ChunkData.HeightVersion`.
- The server scans the subscriptions every `snapshotMinInterval`; a subscribed chunk whose `Version` differs from the one last sent to that client is queued once.
- A snapshot carries `HeightRaw` only on the first send to a client or when `HeightVersion` changed; otherwise it carries objects and height edits.
- `WorldSnapshotScheduler.Pump` sends at most `snapshotBytesPerFrame` per frame, one 8 KB fragment per client in turn; one client has one snapshot in flight.
- A changed token, an unloaded chunk or a new client resets the sent state; the client applies a snapshot only for its current token and a revision not older than the applied one.

## Teardown

- `MapGenerator.BreakUp` (same as `OnDisable`): stops `Update`, unsubscribes, saves modified chunks, disposes the endless layers.
- Chunk data, the chunk pool, `ChunkGenerator`, random ticks and `Commands` are disposed in `OnDestroy`, when nothing can query them.

## Invariants

- Simulation, perception and rules never depend on the view; only drawing does. Per-frame generation work stops at the `FrameBudget` deadline.
- Random ticks and world edits run only on the authority. Loaders follow `docs/SECURITY.md` section 7.
- Player and agents collide with the same shapes through the same `ObstacleQuery.Resolve`; neither has its own obstacle rules.
- `ChunkData.ElevatedCount` equals the number of objects with a base level above zero; every add, remove and clear keeps it.

## Hot paths
`docs/map/HOT_PATHS.md`, sections World and Rendering.
