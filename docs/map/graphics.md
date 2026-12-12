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
