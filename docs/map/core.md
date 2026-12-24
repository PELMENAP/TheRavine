# Core: lifecycle, services, saves, input, sound

Root: `Assets/Scripts/Core/`, `Assets/Scripts/GameSceneManagerSystem/`, `Assets/Scripts/SFX/`.
Assemblies: `Core`, `Audio`; `Assets/Scripts/GameSceneManagerSystem/` is in `Assembly-CSharp`.
Tests: `Assets/Tests/EditMode/ServiceContainerTests.cs`, `Assets/Tests/EditMode/AtomicFileTests.cs`,
`Assets/Tests/EditMode/RavineLoggerTests.cs`, `Assets/Tests/EditMode/WorldRegistryPathTests.cs`, `Assets/Tests/EditMode/WorldAuthorityTests.cs`, `Assets/Tests/EditMode/FpsWindowTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `GameInitializer` | `Assets/Scripts/Terminal/GameInitializer.cs` | DontDestroyOnLoad; creates the global services in `Awake`, before the game scene loads |
| `Bootstrap` | `Assets/Scripts/GameSceneManagerSystem/StateMachine/Bootstrap.cs` | Game scene start; return to the main menu (`SwitchToMainMenu`) |
| `GameStateMachine` | `Assets/Scripts/GameSceneManagerSystem/StateMachine/GameStateMachine.cs` | Ordered services, admission limits and gameplay UI |
| `SceneSession` | `Assets/Scripts/Core/SceneSession.cs` | Owns startup, cancellation and ordered cleanup of `ISetAble` services |
| `ServiceLocator` | `Assets/Scripts/Core/ServiceLocator/ServiceLocator.cs` | `Services` (by type) and `Players` (`PlayerContainer`) |
| `SimulationClock` | `Assets/Scripts/Core/SimulationClock.cs` | The only source of simulation time |
| `WorldAuthority` | `Assets/Scripts/Core/WorldAuthority.cs` | `Role` (offline, host, server, replica: no checkpoint), `IsAuthority`, `IsRemoteClient`, `HasRemotePeers`, `IsSoloAuthority` |
| `F3Overlay` | `Assets/Scripts/UI/Overlay/F3Overlay.cs` | Key F3 text block: FPS (`FpsWindow`), agent count, day phase and rain; created by `Terminal.Setup`, reads only |
| `SkyCover` | `Assets/Scripts/Core/SkyCover.cs` | Static cloud cover and rain over the camera, written by `WeatherView`, and the drawn fog, written by `FogCycle`; visuals only |
| `RavineLogger` | `Assets/Scripts/Core/RavineLogger.cs` | Buffered file log; static facade in `Assets/Scripts/Core/RavineLog.cs` |
| `WorldRegistry` | `Assets/Scripts/Core/Settings/WorldRegistry.cs` | Create / load / unload / delete / rename / save worlds |
| `AutosaveCoordinator` | `Assets/Scripts/Core/Settings/WorldData/AutosaveCoordinator.cs` | Autosave loop, `SubscribeBeforeSave` hooks |
| `ActionMapController` | `Assets/Scripts/Core/NewInputSystem/ActionMapController.cs` | Switches action maps: Gameplay / Pause / Inventory / UI |
| `PoolManager` | `Assets/Scripts/Core/PoolManager.cs` | Object pool by prefab id |
| `AudioService` | `Assets/Scripts/SFX/Audio/AudioService.cs` | Sound playback by channel |

## Lifecycle

1. `GameInitializer.Awake` registers storage and `RavineLogger`, `ActionMapController`, `GlobalSettingsController`, `WorldRegistry`, `AutosaveCoordinator`, `WorldSettingsController`.
2. Main menu: `Assets/Scripts/GameSceneManagerSystem/MainSceneManagerSystem/MenuMainScript.cs`; world list UI in `Assets/Scripts/UI/Settings/`.
3. `SceneLaunchService` delegates local and test requests to `NetworkConnectionManager`. All launches and returns share one `SceneLoader` in `Assets/Scripts/Core/SceneTransition.cs`.
4. `Bootstrap` starts the selected transport and waits for the local player or first dedicated server player. Tests start their lists immediately.
5. The three arrays on `GameStateMachine` run in serialized order. Main: `ObjectSystem`, `MapGenerator`, `EntitySystem` → `DayCycle`, `UIInventory` → `PauseUI`.
6. `AmbientSystem` starts with its GameObject. `EntityManager` owns the simulation warmup and the ambient probe. Mob services run where included in a scene list.
7. Bootstrap.SwitchToMainMenu saves the world before starting the fade. A failed checkpoint leaves the scene running.
8. ReleaseServicesAsync runs after the fade and before LoadSceneAsync.
9. `ReleaseServicesAsync`: `EntityManager` disabled → `SceneSession.ShutdownAsync` → `EntityManager.ReleaseServices` → Netcode `Shutdown` → `ReleaseSessionAsync` → `ClearSession`.
   `WorldRegistry` retains the menu catalogue. Its loaded state, profiles, population provider, autosave hooks and world settings are cleared on exit.
10. Each step of `ReleaseServicesAsync` is guarded: a failing step is logged and the next ones still run.
11. The game scene keeps running for several frames after `ReleaseServicesAsync`, until the menu scene activates.
12. `GameInitializer.OnDestroy` (active `Instance` only): `ServiceLocator.ClearAll()` and `RavineLog.Shutdown()`.

## Services

- `ServiceLocator.Register` defaults to session lifetime. Only application owners use `application: true`. `ClearSession` also removes the old players.
- `AutosaveCoordinator` and `WorldSettingsController` belong to the application. The loop drains before teardown and restarts on a failed exit checkpoint.
- `GameInitializer` waits for pending settings writes on application quit. `SettingsLedger` retains edit order across delayed writes and controller replacement.
- Legacy static `Instance` classes, not a pattern for new code: `MusicSystem`, `AmbientSystem`, `AudioService`, `SFXSystem`, `UISoundSystem`,
  `RippleStampSystem`, `GameInitializer`, `FaderOnTransit`, `DialogSystem`.
- `ServiceContainer.Register` returns `false` on a repeated type or on `null`; it never replaces.
- All registrations go through `ServiceLocator.Register`, which logs a failure through `RavineLogger`.
- Scene services leave through `ServiceContainer.Unregister(instance)`, which removes only that instance.
- `Replace` returns the previous instance.
- `ServiceContainer.Clear` removes all registrations and disposes container-owned `IDisposable` services other than Unity objects.
- Register scene-owned disposables with `disposeOnClear: false` so their owner can free them after scene teardown work.

## Saves

- Storage layer: `IAsyncPersistentStorage` in `Assets/Scripts/Core/Storage/IAsyncPersistentStorage.cs`.
- Default implementation: `EncryptedPlayerPrefsStorage` (AES-CBC + MemoryPack); `EncryptionUtility` is obfuscation, not security.
- Repository layer: `IFileManager` in `Assets/Scripts/Core/Storage/IFileManager.cs`.
- `WorldRegistry` serializes checkpoint requests (autosave, save, pause, scene exit); chunk and `population.bin` files are written on a worker. Before-save hooks bind to the loaded world session.
- A population provider captures on the main thread before chunk flush. Population publication follows successful player, codex, configuration and chunk saves.
- `PopulationRepository` stores version 5 in `worlds/{worldId}/population.bin`; versions 1–4 remain readable.
  Seed and world creation time bind the file across renames.
- A missing file is legacy state. Invalid bounds, references or versions cause a load error and preserve the file. A valid empty file is a saved population.
- `WorldStateRepository` key `world_data_{id}`; `WorldConfigRepository` key `world_settings_{id}`.
- `WorldRegistry` owns the current world’s `PlayerProfileSessions`; checkpoints flush detached pending profiles before publishing the world.
- Loading or unloading a world is refused while player profile sessions are attached.
- `PlayerProfileStore`: version 7 bounded per-player files under the world directory; token hashes, skills, stack limits, the layout flag, the body, money and chronicle. Versions 1–7 are readable;
  versions below 5 carry no body, below 4 no layout flag, below 3 no stack limits, and version 1 no skills. An unreadable or invalid file loads as absent.
- `GlobalSettingsRepository` key `global_game_settings`; `SettingsLedger` keeps accepted settings, `SettingsWriteSequencer` orders writes by ticket. `ScriptFileManager` key `script_file_{name}`.
- `GlobalSettings`: versioned graphics profiles, grass, control type and smooth camera rotation. See [graphics](graphics.md).
- `WorldState`: stable world UUID and legacy profile migration key; seed, player position, inventory, last save time, `cycleCount` (old saves only), `lineGeneration` (for `WorldItemUI`),
  rule multipliers, player skills, `CodexSave` (laws, opposition, price estimator; see `docs/map/codex.md`), `EconomySave` (see `docs/map/economy.md`).
- `WorldConfiguration`: world name, difficulty, autosave interval, time scale.
- File writes go through `AtomicFile` (`Assets/Scripts/Core/Storage/AtomicFile.cs`): temp file, then move.
- Chunk files are written by `ChunkStore`; see `docs/map/world.md`.
- `WorldRegistry.AvailableWorlds` is observed directly by the UI.
- World names are validated by `WorldRegistry.IsValidWorldName` and `TryGetSafeWorldDirectory` before any delete or move.

## Time

- `SimulationClock.Advance` is called only from `EntityManager.Update`.
- `DayCycle` (`Assets/Scripts/Core/DayCycle.cs`): network day / night, server-written; `FogCycle` (`Assets/Scripts/Core/FogCycle.cs`): fog.
- `DayCycle.ApplyVisuals` multiplies sun intensity by `1 - SkyCover.Value * cloudDim`; `FogCycle.Apply` multiplies density by `1 + SkyCover.Rain * fogBoost`.
- `DayCycle` writes `Value`, `Sun` and `Rate` (days per simulated second) of `WorldDayPhase` (`Assets/Scripts/Core/WorldDayPhase.cs`); `Clear` resets them.
- The server advances the day by elapsed `SimulationClock` time (`DayConstants.NextPhase`); a scene that never advances the clock uses `Time.deltaTime`.
- `DayCycle` publishes the skybox night blend to the backdrop shader as `_WorldNightBlend`. Sunrise 0, noon 0.25, sunset 0.5 (`DayConstants`); creatures go by `nightStart`, `nightEnd`.

## Input

- Generated wrapper: `Assets/Scripts/Core/NewInputSystem/GameInput.cs`. Do not read or edit it.
- Source of the wrapper: `Assets/Scripts/Core/NewInputSystem/InputAction.inputactions`.
- `InputBindingAdapter` (`Assets/Scripts/Core/InputBindingAdapter.cs`) binds a UI button and an input action in one object.
- Player controllers and camera input: `docs/map/player-net.md`.

## Sound

- Folders under `Assets/Scripts/SFX/`: `Audio`, `UISounds`, `AmbientSounds`, `RadioSounds`, `MusicSoudns`, `SFXSounds`.
- `AmbientSystem`: `Assets/Scripts/SFX/AmbientSounds/AmbientSystem.cs`; wind, fire, tornado and wild wind (`VortexLoop`, wind fallback) via `ParametricAmbience`, `AmbienceGate`, `IAmbientEnvironment`.
- `WorldAmbienceProbe` uses local weather and wind. On high ground the wind loop follows wind speed, and lower down it follows gusts above the recent wind average.
- `AudioService` fades in low-pass and chorus on world SFX according to the depth of the listener's ears. Footsteps below the surface use the sand cue.
- `RippleStampSystem.OnSplash` submits a positional `WaterRipple` cue through the world sound intake; `RippleTrigger` gates splash audio with `ShoreGain` and a separate cooldown.
- `AudioService` owns sources, mixer routing and `AudioHandle` leases (a stale handle is inert). Every play goes through `VoiceBudget`.
- `VoiceBudget` (`Assets/Scripts/SFX/Audio/VoiceBudget.cs`): one allocator for categories Ui, Music, Speech, World, Cluster, Ambience. Rules: `VoiceBudgetSettings`.
- Capacity is the real-voice setting minus headroom. A rule has Reserved, Max, CriticalSlots and BaseScore; score 0..1 maps to `AudioSource.priority` by `ToUnityPriority`.
- Protection None, Protected, Critical: an equal-protection voice is displaced only by a higher score plus `replaceMargin`. A music crossfade counts both tracks.
- A speech utterance is admitted as one group (`TryAcquire` with count); a rejected group evicts nothing. `ReleaseGroup` cancels all its scheduled tokens.
- `SpeechAudioPlayer` releases a group when a protected cue displaces it. The world SFX pool is prewarmed (`VoiceBudgetSettings.prewarm`).
- Semantic path: `WorldSoundDirector.Submit(SoundRequest)` from any producer, one `Drain` in `LateUpdate`, listener `WorldAudioListener` at the local body.
- `SoundRequestQueue`: ordinary ring drops new on overflow (diverted to `FootstepClusterField`), critical ring keeps the newest. Reject beyond max hearing radius first.
- `Drain` order: cue radius, `SoundCueTable.Find` (surface falls back to Unknown), `SoundDedupe` by family, `Position2Int.Pack` cell and level, `SoundTopK`, budget.
- The dedupe cooldown is marked only after the voice started. Variant choice runs after dedupe. Data: `SoundCueEntry`, `SoundCueProfile` in `SFXLibrary`.
- `PlayerController` binds the listener (`BindWorldAudio`), calls `NotifyAudioRelocated` on teleport and succession; `Bootstrap` calls `ReleaseWorld` on teardown.
- `WorldAmbienceProbe` combines `WindField` and weather gusts and locates active fires. `EntityManager` binds it even on clients without local weather simulation.
- `WorldContactAudio` submits player and agent contacts with built support or loaded soil compaction. `UIInventory` submits successful gather and place cues.
- Owner contact audio uses `StrideCycle`: walked distance and a minimum step interval, then peak-to-contact height for the landing gain.
- `BoidsBehaviour` calls `AmbientSystem.PlayBirdAlarm` on fire panic; `EntityModel.SubmitDamageCue` emits `Damage`, `Burn`, `WindHit`, `LightningHit` (`AttackCommand`: `Attack`).
- Bird calls use protected voices and linear attenuation. The next interval includes the duration of the entire call.
- `ThunderPlayback` queues presented lightning on DSP time, selects a crack for near strikes, and attenuates the sound at arrival using listener distance.
- Imported cue and loop sources are listed in [audio credits](../audio-credits.txt).
- Tests: `VoiceBudgetTests`, `SoundIntakeTests`. `AudioService` and `WorldSoundDirector` need a scene, so they are not EditMode-tested.
- `NestDebugView` brightens the relocated nest's ring and plays the spatial sting from `AmbientLibrary` when the listener is in range.
- Agent speech synthesis is not here: `docs/map/ai.md`, section Speech.

## Utilities

- `Assets/Scripts/Core/Utilities/`: `PriorityQueue`, `IndexedSet`, `LongDictionary`, `Position2Int`.
- `Position2Int.Pack` is the cell and chunk key used across the project.
- `RavineRandom` is declared in `Assets/Scripts/Model/BehavioursMap/Random/FastRandom.cs`.

## Tooling

- CI: `.github/workflows/unity-tests.yml` compiles the project and runs the EditMode tests on push to `claude/**`; it is skipped without the UNITY_LICENSE secret.

## Invariants

- Simulation code reads time from `SimulationClock`, never from Unity time.
- Simulation code never reads `SkyCover`; it is written and read by visuals only.
- Nothing registers a service by writing into the container directly. `SettingsLedger` shares one initial read and applies pending edits once across controllers.
- `Bootstrap.OnDisable` joins shutdown before releasing its launch. Application services survive. Gameplay input and world autosave start after setup.
- `BreakUp` never frees memory that an `Update` of a still-loaded scene object can reach; it stops work and unsubscribes.
- Shutdown cancels and joins setup before synchronous `BreakUp` in registration order, including a partially started service. A failure is logged and cleanup continues.
- `SceneLoader` checks scene availability before fading and cancellation before activation. In the Editor, an unlisted test scene loads from `Assets/Scenes/TestScene/FreeScene.unity`.

## Hot paths

None in this area. `RavineLogger` is on the server path of refused requests: no string formatting per refused request.
