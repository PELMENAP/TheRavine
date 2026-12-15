# Client graphics

- Storage and migration live in `Assets/Scripts/Core/Settings/GameSettings/GlobalSettings.cs`.
- `Assets/Scripts/Core/Settings/GraphicsOptions.cs` resolves presets. `Assets/Scripts/UI/Settings/SettingsUI.cs` shows their labels in menu order.
- `GlobalSettingsController` owns `ClientGraphics` from `Assets/Scripts/GameSceneManagerSystem/ClientGraphics.cs`. Batch mode and the null graphics device skip display changes.
- Tests in `Assets/Tests/EditMode/GraphicsOptionsTests.cs` cover compatibility, overrides, scales and menu mapping.

- `SettingsWriteSequencer` shares the first read and the latest profile across controllers. Pending edits run once in order after the read. Writes serialize the latest snapshot.
- `GraphicsDeviceAvailability` gates visual startup, including the menu, transitions, terrain and compute buffers. Water queries use the configured liquid flag even without a mesh.
- `GlobalSettingsHandoverTests` and `LaunchAttemptTests` cover delayed reads and writes, launch cancellation, world selection and graphics capability checks.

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
Surface Cache needs URP, compute shaders, a renderer feature and a volume override whose type names contain `SurfaceCache`.
`Assets/Scripts/GameSceneManagerSystem/SurfaceCacheBinding.cs` finds them by name in `Unity.RenderPipelines*` assemblies and drives the override's enable parameter.
The override is added to the local volume profile only while the mode is effective; off sets the enable parameter false and then removes it.
Probes: `RuntimeProbeLayer` follows `MapGenerator.ChunkLoaded/ChunkUnloaded` with `RuntimeProbeSet` (radius 2, hysteresis 1, 3x3 probes at two heights per chunk).
Topology (register, remove, tetrahedralize) runs only when the chunk set changes; daylight coefficients are rewritten every 0.5 s and only on change.
Coefficients are an approximation: sky and ground ambient plus one sun lobe from `WorldDayPhase.Sun` and the biome tint (`ProbeDaylight`). No occlusion or bounce.
`RuntimeProbeSink` resolves `LightProbes.AddProbes/RemoveProbes/UpdateProbes/Tetrahedralize` by exact signature; absent signatures give fallback `NoProbeApi`.
`~gfx gi trace on|off` writes a per-frame CSV to the persistent data path. Columns: sector, `MapGenerator.TerrainActiveBlocks`, `TerrainBuiltBlocks` and delta,
frame ms, pose, daylight, mode. Diagnostic only.
Profiler markers: `Ravine.Probes.Register`, `Remove`, `Tetrahedralize`, `Coefficients`. `~gfx gi` prints their cumulative milliseconds.

## Stage D build variants

`Assets/Scripts/Editor/LightingVariantBuild.cs`, menu **Tools → Ravine → Lighting → Stage D**. Output goes to a folder with a stageD manifest (JSON).

| Variant | Static batching | Default Mesh Buffer Target | Renderer |
|---|---|---|---|
| D0 | as found (on) | as found (0) | tracked assets, no Surface Cache |
| D1 | off | Raw | tracked assets |
| D2 | off | Raw | clones of the URP assets and renderer in `Assets/_StageDTemp`, plus Surface Cache |

Batch: `-batchmode -executeMethod LightingVariantBuild.BuildFromCommandLine -stageDVariant D1 -stageDOut <dir>` (Windows x64 target).
The snapshot is written to Library/StageDLightingState.json (not tracked) before the first change and restored in `finally` and on the next editor start.
`-stageDAbort` applies the variant and exits without restoring: the next start must log "project settings restored" and leave `git status` clean.
The manifest records commit, Unity and URP versions, effective settings, renderer features and any difference from the expected D0 values.
D2 refuses to build when the installed URP has no Surface Cache feature type.

## Acceptance runs

Done only after these run in Unity 6.7 on Windows x64 DX12; measurements and captures stay outside git.
1. Clean import, then EditMode with a fresh XML containing executed tests; run the stage C Player (Original and Low, AO, exposure, scale, restart).
2. Build D0, D1, D2; check each manifest; after the builds `git status` shows no change in `ProjectSettings` or `Assets/Settings`.
3. `~gfx gi scgi` beside a wall: capture off, on, off from one pose; the cache must stop when off. Repeat after a scene change and a camera swap.
4. Probes: `~gfx gi probes`, cross chunk borders and teleport; the live group count stays at most `MaxOwned` and returns to zero after `~gfx gi off`.
5. Sector runs: slow and fast 360° turns at a wall with the trace on and `DayCycle` frozen; compare a shared receiver with D1. Then boundary, teleport, pooled reuse, wall removal, building.
6. Coverage: terrain, rocks, walls, trees, pooled objects, alpha-clipped foliage, billboards, `FarObjectRenderer` indirect draws, near and far grass; record contributes, receives, or neither.
7. Protocol: 30 s warm-up, five 120 s runs per scenario, one 60 min route; same save, scene, camera path, weather and time. Compare D1-D0 on Low, D2-D1, probes-D0.
