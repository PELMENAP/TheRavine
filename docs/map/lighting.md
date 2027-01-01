# Lighting: sun shadows, sky ambient, sun shafts, surface relief

The sun itself is `DayCycle` ([core.md](core.md)); quality profiles, AO, GI and SSR are in [graphics.md](graphics.md); clouds and their shadows in [weather.md](weather.md).

## Entry points

| Type | File | Role |
|---|---|---|
| `DayCycle` | `Assets/Scripts/Core/DayCycle.cs` | Direction, colour and strength of the sun; sky ambient (`skyAmbient`) |
| `RavineSunShafts` | `Assets/Scripts/GameSceneManagerSystem/RavineSunShafts.cs` | Renderer feature: shafts of light and lens flares; its settings are on the renderer asset |
| Sun shafts shader | `Assets/Resources/Weather/SunShafts.shader` | Mask of open sky, two radial blurs, composite with flares |
| `GraphicsProfileSetup` | `Assets/Scripts/Editor/GraphicsProfileSetup.cs` | Before interactive Play and a client build: installs the features and the shadow bias into the assets |
| `NormalMapSetup` | `Assets/Scripts/Editor/NormalMapSetup.cs` | Called by `GraphicsProfileSetup`: puts the normal maps on the materials |
| Normal map generator | `tools/normalmaps.py` | Writes the maps in `Assets/Sprites/Textures/Normals` from the colour textures |

## Shadows of the sun

- Lights take the bias from the pipeline asset, not from their own fields. The bias is counted in texels of the shadow map.
- With both biases at zero a face that the sun only grazes shadows itself in soft stripes. `EnsureShadows` sets both to 1 and ends the near cascade at 60 m.
- It touches only an asset with both biases at zero, so later tuning in the inspector stays. Save the changed pipeline assets in version control.
- The far cascade covers the same sphere for any split: a nearer split sharpens near shadows at no cost and coarsens those between 60 m and the old border.

## Sky ambient

- `RenderSettings.ambientIntensity` is written by `DayCycle` with every environment update, only in a scene whose ambient source is the skybox. The value in the scene file is not used in play.
- The value is in gamma space. At night the sky is black, so the ambient is too.
- All shaders with `SampleSH` read it: terrain, water, grass, far objects, clouds, rain, tornado, leaves.
- An environment update waits while `_LightningFlash` is up; otherwise the flash would stay in the shadows.

## Sun shafts and flares

1. `RavineSunShafts` enqueues nothing when the sun is below the horizon, behind the camera or far outside the frame. Only a perspective base game camera with post-processing qualifies.
2. Strength on the CPU: sun intensity (already dimmed by clouds), height of the sun (strongest when low), `SkyCover` cover and rain, distance of the sun from the frame.
3. The mask reads the camera depth attachment after transparents, not the depth texture: `RavineBackdrop` and the cloud meshes are transparent-queue and write only there.
   So hills, trees and clouds hide the sun by their shape. Cirrus, rain and the funnel write no depth and hide nothing.
4. Haze at the camera is the `FogCycle` density (`SkyCover.FogDensity`, `FogTop`) times the fog map. A little strengthens the shafts, thick fog hides shafts and flares. Under water there are none.
5. Flares follow the seen share of the sun disc, sampled at its place, and vanish when the sun leaves the frame.
6. The passes run at a quarter of the resolution, after the volumetric fog and before bloom. The composite adds light and never darkens.

## Relief from normal maps

- `SurfaceNormals.png` is an array of 12 layers in one row: the 10 layers of `TerrainTextureArray.asset` in their order, then rock and snow. Beach sand uses the desert layer.
  A new or moved albedo layer needs the same change in the layer list of the generator, in the layer numbers of `BiomeTerrainCommon.hlsl` and in `NormalMapSetup.SurfaceLayers`.
- The generator reads light tones as high. After changing a ground, bark or cliff texture run it again; the import settings stay in the .meta files.
- `TerrainNormal` sums the relief as a gradient in world axes, so the triplanar rock needs no tangents. `TerrainCover` gives colour and relief the same shares.
- `_NormalStrength` of the terrain material is 0 in the shader and 1 after `NormalMapSetup`. The relief fades out by `_NormalFarDistance`; farther pixels read no normal map.
- Low turns the ground relief off through the global `_SurfaceNormalsOff`, written by `ClientGraphics`. Objects keep theirs.
- `Remains.shader` derives texture axes from screen derivatives. In the item variant, vertex RGB tints the mesh and alpha carries gloss up to 0.25 or selects the stone (0.5) or wood (1) normal map.
- `NormalMapSetup` skips a material that already has a normal map. Sprite items, far trees, meat, saplings and the backdrop have none.
- Items share `Assets/Material/Items/VertexColor.mat`. Bark and leaf materials live under `Assets/Material/Tree/Birch` and `Assets/Material/Tree/Spruce`.
- The `DepthNormals` pass writes the mapped normal, so AO and GI see the relief.

## Opaque shaders and the depth prepass

- The renderer forces depth priming: an opaque pixel is drawn only where the prepass wrote the same depth.
- AO, SSR and Surface Cache GI ask for normals, and then the prepass draws only `DepthNormals` passes. Without them it draws `DepthOnly`. An opaque or cutout shader needs both.
- Both passes must use the vertex function and the clip of the lit pass, or the pixels vanish. Write the normal with `EncodeDepthNormals` from `Assets/Shaders/Include/DepthNormals.hlsl`.
- `python3 tools/verify.py shaders` checks that the passes are present, not that they match. CI runs it. Transparent shaders are not in the prepass.

## Surface Cache GI on the project's shaders

- Lit passes of opaque shaders take their ambient from `IndirectLight` in `Assets/Shaders/Include/IndirectLight.hlsl`, not from `SampleSH`, and declare `_SCREEN_SPACE_IRRADIANCE`.
- Where the irradiance is exactly zero (outside the GI volume, or no patch yet) the sky ambient is used instead.
- They receive it: ground, grass, far trunks, leaves and billboards, remains, biosphere cells, falling leaves. `CritterView` uses URP Lit.
- Transparent shaders keep the sky ambient: the cache holds opaque surfaces only. `RavineBackdrop` is in the transparent queue. `BoidsRender` has its own constant light.
- A material without a `Meta` pass enters the GI world with the URP fallback material, so the ground bounces a neutral colour and not its own.

## Low sun in the sky

- `Assets/Shaders/Skybox/Skybox.shader` colours the disc, the Mie glow and the horizon with the colour of the sun light, normalised, as the sun goes below 14 degrees.
- That colour is the `sunGradient` of `DayCycle` and `MenuDayCycle`, the one that lights clouds and ground. By day `_SunColor` and `_FogColor` of the material apply.

## What casts the shadows

- The shadow pass of the ground draws both sides, so the ground also stops a sun just below the horizon.
- `EndlessTerrain` forces `ShadowCastingMode.On` and `receiveShadows = true` on the central terrain renderer, matching the ring blocks.
- `SunReach` (`Assets/Scripts/ObjectSystem/Map/WorldGeneration/SunReach.cs`): blocks outside the view whose shadow can reach the viewer. They lie toward the sun; the lower the sun, the farther.
- `MapGenerator.UpdateSunReach` recomputes it each frame and calls `ISunCaster.SetSunReach` only when the rounded value changes. Height comes from `maxTerrainHeight` and `Ravine.ElevationRange`.
- `EndlessTerrain` builds these blocks after the visible ones, at the LOD of their ring, with `ShadowCastingMode.ShadowsOnly`. Turning toward such a block shows it at once.
- `FarObjectRenderer` has a third, shadow-only batch for types with `CastShadowsFar`, within `farShadowDistance`. Chunks are not loaded for it: the simulated square already holds them.
- The shadow distance of the pipeline asset limits where shadows are seen, not how far their caster may be. `RavineBackdrop` casts none.
- Creatures out of the frame are hidden by `EntityManager` together with their shadow.
