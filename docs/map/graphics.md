# Client graphics

- Storage and migration live in `Assets/Scripts/Core/Settings/GameSettings/GlobalSettings.cs`.
- `Assets/Scripts/Core/Settings/GraphicsOptions.cs` resolves presets. `Assets/Scripts/UI/Settings/SettingsUI.cs` shows their labels in menu order.
- `GlobalSettingsController` owns `ClientGraphics` from `Assets/Scripts/GameSceneManagerSystem/ClientGraphics.cs`. Exit drops camera and probes. Batch and null devices skip display changes.
- Tests in `Assets/Tests/EditMode/` include `GraphicsOptionsTests`, `GlobalSettingsHandoverTests` and `LaunchAttemptTests`.

## Presets

The existing Unity quality levels remain Low and Default. The menu entries map to stable stored IDs independently of Unity indices.
Positional settings fields for the graphics version and overrides follow the previous last field, sfxVolume.
Version zero maps index 0 and below to Low, the rest to Medium. ID 1 is reserved: it belonged to a removed preset and loads as Medium with its overrides kept.
New settings and invalid IDs use `GraphicsOptions.Initial` (Medium).

| Preset | Stored ID | Unity level | Scale | Tone | AO |
|---|---:|---|---|---|---|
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
| `~gfx ao` | off, ssao, low, medium, high. Low supports only off. `~gfx vis`: stats, reset, mode or `<key> <val>` (runtime only). |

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
The feature leaves transparent water and its own reflection path unchanged. The request is independent of GI and never written to GlobalSettings.

## Transparent water reflections (E2, source-reviewed only)
Nothing here was compiled or run. URP statements cite the public reference revision 6de268e9 of package 17.7.0; the editor package may differ.
`~gfx ssr surfaces opaque|transparent` is independent of `off|half|full` and of GI, local, and opaque after a restart. Unknown words change nothing. Each control has its own half-second limit.
`Assets/Scripts/Core/Lighting/ReflectionPlan.cs` holds the requested modes and the applied plan. The volume, the camera binding and `~gfx ssr` read the plan only.
The status is source-level configuration, not proof of GPU work. The plan is resolved on each request, on a camera change and about once a second while SSR is requested,
so a late or unloaded map, a replaced material or shader, a projection or stack role change follows. LightMode tags are cached per material and shader; enablement, queue, layer are read each time.
SSR itself needs the E1 renderer and a perspective main camera at the base of its stack; without them nothing is enqueued, the plan is inactive and the environment reflection stays.
Transparent also needs usable water (see the list after the table). With the feature active but the water unusable the plan degrades to opaque, never to off, and the status names the reason.
`Assets/Shaders/Water/Water.shader` has two passes over one vertex stage, property block and normal function, so both see the same displaced position and normal.
ForwardLit declares the URP reflection keyword. On: the environment call with the screen UV (a deprecated wrapper) is the single reflection term. Off: [water.md](water.md).
That helper blends once, lerp(environment, SSR colour, SSR confidence) (GlobalIllumination.hlsl 543-599). The water Fresnel mix runs once after it. With the keyword off the SSR colour is zero.
DepthNormals writes the reflection normal in URP packing and smoothness in alpha, back faces culled. Only the SSR transparent depth-normal pass draws it, and treats water as an opaque hit.
DrawObjectsPass.cs 364-369 sets the SSR keyword for the opaque queue and for transparents only in the transparent mode. In the opaques-only mode the water runs with the keyword off.
ShaderBuildPreprocessor.cs 738-756 and 1239-1248 prefilter per pipeline asset: with every renderer on SSR and unused variants stripped, only the keyword-on variant stays.
The E1 pipelines keep the SSR renderer at index 0 and add an AO-only control renderer at index 1 that no camera selects, so both variants stay.
Order of a frame on the E1 renderer (UniversalRendererRenderGraph.cs, ScriptableRenderPass.cs, ScreenSpaceReflectionPass.cs, ScreenSpaceReflectionDepthNormalOnlyTransparentPass.cs):

| Step | Event (value) | Pass | Reads | Writes |
|---|---|---|---|---|
| 1 | depth prepass | URP depth normals, opaque queue | opaque geometry | camera depth and normals |
| 2 | AfterRenderingPrePasses (200) | SSR transparent depth normals, transparent mode | camera depth and normals | private copies with the DepthNormals pass drawn; globals untouched |
| 3 | AfterRenderingPrePasses + 5 (205) | SSR | depth and normals (private in transparent mode), colour history | SSR texture |
| 4 | BeforeRenderingOpaques (250) | water plane | camera, water height provider | global water level, underwater flag |
| 5 | opaque draw | opaque forward | SSR texture | camera colour |
| 6 | AfterRenderingOpaques + 1 (301) | caustics, when enabled | depth, shadows | added into camera colour |
| 7 | before transparents | colour history capture 1 | camera colour | history of opaques only |
| 8 | transparent draw | water ForwardLit | depth for shore, probes, SSR texture in transparent mode | premultiplied camera colour |
| 9 | AfterRenderingTransparents (500) | underwater post, only when the camera is below the surface | camera colour, depth | new camera colour |
| 10 | after that event | colour history capture 2 | camera colour | raw history with water, absorption, no fog |
| 11 | BeforeRenderingPostProcessing (550) | volumetric fog | colour, depth, shadows, global water level | camera colour |

Steps 2 and 3 share one event bucket and run in order of value. Step 4 runs in the bucket that starts at 250, before the opaque draw, so every later pass reads the plane.
Underwater means camera height below the water level plus the near-plane margin (default 0.3 m): the post pass then covers a near plane that clips the surface.
Inactive: a camera or renderer that cannot run the feature (secondary, orthographic, reflection, another renderer) enqueues no pass and keeps the environment reflection.
Opaque fallback: unusable water (no map, no water renderer, no pass tagged DepthNormals or DepthNormalsOnly, that pass disabled, a queue outside 2501-5000, a layer outside the transparent mask).
The requested mode is kept and returns when the water does. Hiding only the central block changes none of those facts, because pooled blocks share the material.

The transparent mode reads the raw colour history of step 10 (water and absorption, no fog); the opaques-only mode reads that of step 7.
Without a history no previous colour is bound; where the SSR alpha is zero the helper returns the environment term.
No URP asset requests the opaque texture: `ClientGraphics` asks for it on the main camera only, see [water.md](water.md).
Absorption comes from depth, transmission from the premultiplied blend and distortion from the normal; refraction reads the opaque texture ([water.md](water.md)).
Volumetric fog is the only fog on water pixels (scene fog is off in the test scene). It runs once over camera to surface or opaque pixel; reflections carry no fog.
Density and height of the fog come from the simulated air ([weather.md](weather.md)) and rain. The fog resolution (full, half or quarter, asset half) is separate from SSR and AO.
The fog clip uses one plane per camera from the height provider; the water plane pass writes it even when caustics and underwater post are off. Transparent particles receive no SSR.

Ripples: the state texture is bound by a property block on the central water renderer only; the window vector is global and snapped. Pooled blocks read the black default.
The window (default 96 m) follows the viewer MapGenerator chose, in any registration order, respawn or teleport, and holds its place without a viewer; 256 m caps it inside the central block.
A splash waits in `RippleStampQueue` with its world position until the next 30 Hz step. The step shifts the window first, then drops queued stamps outside the new one.
A whole-window shift gives the same wrapped coordinate, so a stamp survives only when its world position lies in the new window. Disable and re-enable empty the queue.
`RippleWindowState` takes stamps only while the stamp buffer exists; each ripple step restores it at the held centre, so a restarted or replaced system works with a still viewer. Splashes still fire.
