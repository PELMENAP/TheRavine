# Client graphics

- Storage and migration live in `Assets/Scripts/Core/Settings/GameSettings/GlobalSettings.cs`.
- `Assets/Scripts/Core/Settings/GraphicsOptions.cs` resolves presets. `Assets/Scripts/UI/Settings/SettingsUI.cs` shows their labels in menu order.
- `GlobalSettingsController` owns `ClientGraphics` from `Assets/Scripts/GameSceneManagerSystem/ClientGraphics.cs`. Batch mode and the null graphics device skip display changes.
- Tests in `Assets/Tests/EditMode/GraphicsOptionsTests.cs` cover compatibility, overrides, scales and menu mapping.

## Presets

The existing Unity quality levels remain Low and Default. The menu entries map to stable stored IDs independently of Unity indices.
MemoryPack fields for the graphics version and overrides follow the previous last field, sfxVolume.
Version zero clamps indices to 0 or 1 before selecting the preset. The next settings save writes version 1.

| Preset | Stored ID | Unity level | Scale | Tone | AO |
|---|---:|---|---|---|---|
| Original | 1 | Default | Asset | Project | Off |
| Low | 0 | Low | Asset | Project | Off |
| Medium | 2 | Default | 75% | AgX | GTAO Low |
| High | 3 | Default | 85% | AgX | GTAO Medium |
| Ultra | 4 | Default | Native | AgX | GTAO High |

An asterisk marks manual overrides. Changing presets or running `~gfx reset` clears them.
The spatial modes use URP unity.auto. When the pipeline rejects this provider the runtime asset uses native scale.
The main camera receives a local runtime profile with fixed exposure (0 EV) for explicit tone modes. GTAO uses the fragment path without temporal filtering.
Profile changes, a new main camera and jumps over 32 world units reset camera history. The runtime URP copy and volume are released on service teardown.

## Renderer setup

`Assets/Scripts/Editor/GraphicsProfileSetup.cs` adds `RavineAmbientOcclusion` once to the HighFidelity renderer before interactive Play or a client build.
The same operation is available from **Tools → Ravine → Rendering → Install profile ambient occlusion**. Save the renderer asset in version control after installation.
The feature remains available for URP shader stripping and only enqueues passes for the selected main camera when AO is requested.

## Terminal

`~gfx` shows profile, scale, tone, AO and the active and available URP upscalers. Changes apply to the local client. Each option accepts `preset` to clear its override.

| Command | Values |
|---|---|
| `~gfx scale` | native, quality (85%), balanced (75%), performance (67%) |
| `~gfx tone` | project, neutral, aces, agx |
| `~gfx ao` | off, ssao, low, medium, high. Low profile supports only off. |

## Experimental lighting (stage D)

`~gfx gi off|scgi|probes` sets the requested mode on `ClientGraphics.SetLighting`; `~gfx gi` and `~gfx` show requested, effective and fallback reason.
The request lives only in `ClientGraphics`: it is not in `GlobalSettings`, survives profile and AO changes, and is `off` after a restart.
`Assets/Scripts/Core/Lighting/LightingMode.cs` resolves the effective mode from `LightingCapabilities`. Any missing prerequisite keeps the existing lighting.
`LightingFallbackGate` logs one warning per status change; `ClientGraphics` re-checks prerequisites once a second while a mode is requested.
The D2 renderer uses `Assets/Scripts/GameSceneManagerSystem/SurfaceCacheBinding.cs`. It targets the main camera and checks the blended volume state.
`ClientGraphics` looks up the feature on the camera renderer. Hardware and compute backends must support inline ray tracing.
The feature skips the entire GI pass for off, fallback and other cameras. This preserves normal indirect lighting and avoids the URP disabled-state zero GI pass.
The local volume uses `SurfaceCacheGIVolumeOverride.enabled`. Changing targets releases the previous cache. Platforms without Surface Cache use a no-op feature.
Probes use the Unity 6.7 runtime API, one `LightProbes` object per chunk: constructor, `SetPositionsSelf`, `SetSHCoefficientsSelf`, then static `Append`, `Remove` and `Tetrahedralize`.
`RuntimeProbeLayer` follows `MapGenerator.ChunkLoaded/ChunkUnloaded` with `RuntimeProbeSet` (radius 2, hysteresis 1, 3x3 probes at two heights per chunk).
Membership events, focus changes and retries trigger planning. A failed registration releases its reservation until the next retry.
Initial coefficients precede registration. A failed write never advances the cached daylight value. Topology and coefficient changes share one tetrahedralization per update.
Teardown removes only the objects created here, tetrahedralizes once, destroys them and warns if the scene probe count differs from the one at bind.
Coefficients are an approximation: sky and ground ambient plus one sun lobe from `WorldDayPhase.Sun` and the biome tint (`ProbeDaylight`). No occlusion or bounce.
The sun lobe uses the direction from the probe to the light, as `SphericalHarmonicsL2.AddDirectionalLight` documents; the ground bounce comes from below.
`~gfx gi trace on|off` writes a per-frame CSV to the persistent data path. Columns: sector, `MapGenerator.TerrainActiveBlocks`, `TerrainBuiltBlocks` and delta,
frame ms, pose, daylight, mode. Diagnostic only.
Profiler markers: `Ravine.Probes.Register`, `Remove`, `Tetrahedralize`, `Coefficients`, `TetrahedralizeCoefficients`. `~gfx gi` prints their cumulative milliseconds.
`tools/stage_d_stats.py` reads invariant-culture traces. `summary` reports individual runs and `sectors` reports frame spikes and blocks built after each sector change.
`compare BASE_DIR OTHER_DIR BASE_MODE OTHER_MODE` requires each measured frame to match the supplied mode without fallback.
Modes are `Existing`, `SurfaceCache` and `Probes`. Short runs and invalid traces receive no speed verdict. Trace formatting adds overhead.

## Documented Surface Cache constraints (Unity 6.7 manual)

To be confirmed in the Player; none of them is verified here.
- URP only; needs compute shaders. Hardware ray tracing only on DX12, other APIs use the compute fallback. Static batching off and Default Mesh Buffer Target Raw for the whole project.
- Renderers contribute when their rendering layer mask intersects the override's Rendering Layer Mask (all layers by default).
- Alpha-cutout materials block and bounce light as solid. Skinned meshes receive but do not bounce.
- Transparent materials get no indirect light. Lightmaps and Adaptive Probe Volumes stop applying to opaque surfaces.
- Terrain, Forward+ and indirect draws (`RenderMeshIndirect`, `DrawMeshInstancedIndirect`) are not covered by the pages read; the coverage run decides.

## Stage D build variants

`Assets/Scripts/Editor/LightingVariantBuild.cs`, menu **Tools → Ravine → Lighting → Stage D**. Output goes to a folder with a stageD manifest (JSON).

| Variant | Static batching | Default Mesh Buffer Target | Renderer |
|---|---|---|---|
| D0 | as found | as found | AO control |
| D1 | off | Raw | AO control |
| D2 | off | Raw | AO and Surface Cache |
| E1 | as found | as found | AO and opaque SSR |

All variants clone the shared renderer and Low and Default pipelines into a unique folder. AO is installed on the copy before the manifest is captured.
The editor writes StageDLightingState.json in Library. This snapshot records settings and copy GUIDs. Restoration runs in finally and at editor startup.
Cleanup checks the folder GUID and removes only owned copies after the settings match. Unresolved snapshots block another build.
Batch entry point is `LightingVariantBuild.BuildFromCommandLine` with `-stageDVariant D0|D1|D2|E1` and `-stageDOut <dir>`.
`-stageDAbort` simulates an interruption after applying the variant. The next editor startup handles recovery.
The manifest records commit, pre-build dirty state, Unity and URP versions, settings, pipeline paths and renderer features.

## Opaque screen space reflections (E1)

**Tools → Ravine → Lighting → Stage E → Build E1** prepares the isolated renderer with `Assets/Scripts/GameSceneManagerSystem/RavineReflections.cs`.
`~gfx ssr off|half|full` selects the local opaque reflection mode. `~gfx ssr` reports the selection or a missing renderer or perspective camera.
SSR starts off. Only the main perspective camera may enqueue the pass. The local volume requests linear marching and half or full resolution.
The feature leaves transparent water and its environment reflection path unchanged. The request is independent of GI and never written to GlobalSettings.

## Transparent water reflections (E2, source-reviewed only)

`~gfx ssr surfaces opaque|transparent` selects which surfaces take part; it is independent of `off|half|full` and of GI, local, and opaque after a restart. Unknown words change nothing.
`Assets/Scripts/Core/Lighting/ReflectionPlan.cs` resolves the request. Transparent needs the E1 renderer, a perspective main camera and a water material with a pass named DepthNormals.
Without that pass the request degrades to opaque, never to off. `~gfx ssr` states the reason. The volume mode becomes opaques and transparents only in the transparent plan.
`RavineReflections` also requires a game camera at the base of its stack, so scene view, probe, preview and overlay cameras keep the environment reflection.
`Assets/Shaders/Water/Water.shader` has two passes over one shared vertex stage, property block and normal function, so both see the same displaced position and normal.
ForwardLit declares the URP reflection keyword. Its existing environment call with the screen UV is the single reflection term; the Fresnel mix runs once after it and is untouched.
With the keyword off the formula is the previous one. DepthNormals writes the reflection normal and smoothness with depth, back faces culled.
Nothing draws it unless URP asks for transparent depth normals.
D0, D1, D2 and E1 never request it: E1 mode stays opaques only. No texture, copy or pass is added by this change.

Order of one frame on the E1 renderer (events marked as assumed come from the Unity manual, not from package source):

| Step | Producer | Consumer |
|---|---|---|
| Depth texture | URP depth prepass (priming forced, prepass copy) | water depth fade and foam, caustics, underwater post, fog |
| Normals | URP depth-normal prepass, opaque queue only | AO, SSR; water is excluded by its queue |
| Opaque colour | camera colour target | caustics add into it; underwater post and fog read it |
| SSR (assumed) | RavineReflections | water ForwardLit through the URP helper |
| Water | ForwardLit, transparent queue, premultiplied | later colour consumers |
| Underwater post | AfterRenderingTransparents, only below the surface | absorption and fog of the camera below water |
| Volumetric fog | BeforeRenderingPostProcessing, depth and colour | one fog segment from the camera to the water plane or surface |

Neither URP asset requests the opaque texture and no project pass asks for colour input; the water shader samples depth only.
Scene fog of the render settings is off in the test scene, so MixFog in the water pass is neutral there and the volumetric pass is the only fog on water pixels.
Ripples: the state texture is bound by a property block on the renderer of the original water object only, the window vector is global and snapped. Pooled blocks read the black default.
The window of 96 m always lies inside the central 384 m block, so the central-only binding is intended and unchanged.
