# Construction appearances and near rendering
Root: `Assets/Scripts/ObjectSystem/Map/WorldGeneration/IEndless/`. Assembly: `ObjectSystem`.
Tests: `ConstructionAppearanceTests`, `ConstructionCoverageTests`, `BuildGridEditTests`, `ChunkStoreTests`, `ChunkSnapshotTests`.

## Appearance
- The three SolidBlock forms use `PrefabID` for footprint, levels, collision and placement. Custom box types opt in through `ObjectInfo` with a default appearance ID.
- `ConstructionAppearanceCatalog` maps stable IDs to opaque palette tints, texture-array layers and quarter turns by local face. Construction instances have no rotation field.
- The built-in catalog has stone, two tints of brick and turned paving. The two brick appearances share the same top, underside and side layers.
- To author a catalog, put a `ConstructionAppearanceCatalog` asset under `Assets/Resources/Rendering/` with the name `ConstructionAppearances`. It owns the texture array and face layer mappings.
- `SolidBlockTool` creates the three test forms and assigns one preview material and cube mesh. Runtime near rendering also supports the shipped forms without running the editor tool.
- While aiming, P cycles compatible appearances. Shift+P repaints the aimed block. Normal placement uses the selected appearance when the shape supports it.
- `WorldEdits.TryPlace` and `WorldEdits.TryRepaint` validate the catalog against the object type. RPC policy is in `docs/SECURITY.md`, section 14.
- `ObjectInstInfo.AppearanceId` is a ushort; zero selects the type default. Disk v17 writes it; older files use the type default. Network protocol 17 replicates it in chunk snapshots.

## Near rendering
- `EndlessObjects` handles placement, removal, chunk streaming and settled-state notifications from `ObjectViewMotion`.
- `ConstructionCoverage` probes `ChunkData` occupancy at existing near chunk columns. World-space contact and opaque, settled box geometry determine coverage.
- Side faces are split into one-cell strips before subtracting each neighbour's height interval. Top and bottom coverage use the adjacent vertical boxes in the same footprint cell.
- Missing chunks, non-opaque neighbours and animating blocks leave surfaces exposed. Geometry is revisited on edits, stream changes and animation completion.
- A geometry change invalidates the owning and bordering near chunks. Repaint invalidates the owning chunk. Camera changes apply `NearObjectVisibility` to existing renderers.
- While `ConstructionMeshBuilder` collects faces within the frame deadline, pooled renderers provide the fallback. Upload completes before those renderers are hidden.
- A populated chunk uses one mesh with one opaque submesh; UV, layer and tint are vertex data. `ConstructionBlock.shader` uses the same geometry for color, normals, depth and shadows.
- Unsupported boxes and animated objects keep individual rendering. Collision, mining and far rendering use the existing paths.

## Comparison modes
- `ChunkGenerationSettings.constructionRendering` selects `Individual`, `Enclosed`, `ExposedFaces` or `MergedFaces`. `ExposedFaces` is the default.
- `MergedFaces` joins coplanar rectangles with equal tint, layer, orientation and UV scale. Addressing must repeat for distinct origins whose phases differ by whole tiles.
- Compare a thin wall, a dense stack and a structure over a seam. Record renderer and draw counts, triangles, CPU and GPU time, time for single and bulk edits, plus mesh and texture memory.
- Use `Visibility.NearCull` for camera work and the `Construction.BuildChunk` marker for geometry rebuild and upload work.
