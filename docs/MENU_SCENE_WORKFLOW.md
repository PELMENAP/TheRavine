# Menu Scene Workflow

Reproducible authoring workflow for the hybrid `Assets/Scenes/Menu.unity` title scene.

## Architecture

- **Pure math & data (`Assets/Scripts/Core/Menu/`)**: `MenuSeasonKind`, `MenuSeasonPreset`, `MenuSeasonResolver`, `MenuProjectionMath`, `MenuSafeArea`, `MenuCatenaryMath`, `MenuBakedLandscapeData`, `MenuAssetProvenance`.
- **Runtime (`Assets/Scripts/GameSceneManagerSystem/`)**:
  - `Menu/MenuEnvironmentController.cs` — single-instance controller managing the baked far plate, crop-only aspect transform, seasonal masks, bounded water reflection lookup, sparse particles, and overscan-clamped camera breathing.
  - `MainSceneManagerSystem/MenuDayCycle.cs` — supports locked art-directed Menu lighting with automatic restoration of global `RenderSettings` on destroy.
  - `Menu/BoidsMenuBackground.cs` — winged bird silhouette mesh, distant corridor with UI safe-area fading, and non-compute CPU instanced fallback.
- **Shaders (`Assets/Shaders/Menu/`)**: `MenuBakedPlate.shader`, `MenuWater.shader`, `MenuFoliageSeason.shader`, `MenuBirdsRender.shader`, `MenuBirdsFallback.shader`.
- **Editor-only tools (`Assets/Scripts/Editor/Menu/`)**: excluded from player builds via `#if UNITY_EDITOR`.
- **EditMode tests (`Assets/Tests/EditMode/Menu/MenuEnvironmentTests.cs`)**: projection crop, overscan sway clamp, mirrored reflection pose, stale metadata, catenary endpoints, safe areas, and season resolution.

## Asset Layout

- Meshes: `Assets/Meshes/Menu/` (source vehicle: `Assets/Meshes/Trolleybus.fbx`)
- Materials: `Assets/Material/Menu/`
- Prefabs & presets: `Assets/Prefabs/Menu/` (provenance manifest: `Assets/Prefabs/Menu/menu_kit_provenance.json`)
- Baked plates & metadata: `Assets/Sprites/Textures/Menu/` (`MenuBakedLandscapeData.asset`)

## Reproducible Author Steps (Unity 6.7 Editor)

1. **Inspect existing trolleybus asset**
   - Run `Tools/TheRavine/UI/Menu/Inspect Trolleybus FBX` to verify submeshes, UVs, bounds, and triangle counts of `Assets/Meshes/Trolleybus.fbx`.
2. **Generate the modular environment kit**
   - Run `Tools/TheRavine/UI/Menu/Generate Environment Kit`.
   - Re-running updates procedural assets in place without duplicating objects or overwriting any entry in `Assets/Prefabs/Menu/menu_kit_provenance.json` flagged `"handAuthored": true`.
3. **Capture a real world fragment**
   - Enter Play Mode in a prepared disposable world session and wait for terrain chunks and vegetation to settle.
   - Frame the lakeshore, island, and distant ridge with the active camera.
   - Open `Tools/TheRavine/UI/Menu/Landscape Capture`:
     - Click **1. Validate Source Camera & Renderer Features** (flags active UI documents, streaming state, and fullscreen renderer features).
     - Select target season slot (`Spring`, `Summer`, `Autumn`, or `Winter`), resolution (default `3840×2160`), overscan fraction (default `0.18`), linear HDR `.exr`, mirrored water reflection plate, and optional silhouette mask / low-cost still.
     - Click **2. Capture Far Plate (Bake Assets)**. The capture camera disables UI documents, boids, and incompatible renderer features temporarily and restores all state in `finally`.
     - Click **3. Compare Baked Metadata vs Active Camera** to verify pose, FOV, and horizon alignment.
4. **Assemble `Assets/Scenes/Menu.unity`**
   - Open `Assets/Scenes/Menu.unity`.
   - Run `Tools/TheRavine/UI/Menu/Assemble Menu Scene`. Re-running replaces the existing `MenuEnvironmentRoot` cleanly.
   - Toggle `Tools/TheRavine/UI/Menu/Toggle Safe Area Guide` (and `Toggle World Panel Safe Area`) to inspect `Menu.uss` protected zones across aspect ratios (4:3, 16:10, 16:9, 21:9).
5. **Bake near-field static lighting**
   - Run `Tools/TheRavine/UI/Menu/Bake Near-Field Lighting`. Only static solid props carry `ContributeGI`; moving foliage, grasses, reeds, water, particles, and birds are excluded.
6. **Validate**
   - Run `Tools/TheRavine/UI/Menu/Validate Menu Scene` to check for missing references, duplicate roots, stray colliders, gameplay `MapGenerator` presence, stale projection data, and multi-aspect crop coverage.
   - Save `Assets/Scenes/Menu.unity`.

## Reverting Generated Content

- Run `Tools/TheRavine/UI/Menu/Revert Generated Content` to remove `MenuEnvironmentRoot` from the active scene and delete non-`handAuthored` assets tracked in `Assets/Prefabs/Menu/menu_kit_provenance.json`.
