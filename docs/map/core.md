# Core: lifecycle, services, saves, input, sound

Root: `Assets/Scripts/Core/`, `Assets/Scripts/GameSceneManagerSystem/`, `Assets/Scripts/SFX/`.
Assemblies: `Core`, `Audio`; `Assets/Scripts/GameSceneManagerSystem/` is in `Assembly-CSharp`.
Tests: `Assets/Tests/EditMode/ServiceContainerTests.cs`, `Assets/Tests/EditMode/AtomicFileTests.cs`,
`Assets/Tests/EditMode/RavineLoggerTests.cs`, `Assets/Tests/EditMode/WorldRegistryPathTests.cs`, `Assets/Tests/EditMode/WorldAuthorityTests.cs`, `Assets/Tests/EditMode/FpsWindowTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `Loc` | `Assets/Scripts/Core/Loc.cs` | UI language, TSV tables, fallback and panel bindings. Tests in `Assets/Tests/EditMode/LocTests.cs` |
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
| `RavineTween` | `Assets/Scripts/Core/RavineTween.cs` | Minimal zero-allocation float tween runner (`TweenHandle`, `TweenEase`, `TweenBuilder`) |
| `WorldRegistry` | `Assets/Scripts/Core/Settings/WorldRegistry.cs` | Create / load / unload / delete / rename / save worlds |
| `AutosaveCoordinator` | `Assets/Scripts/Core/Settings/WorldData/AutosaveCoordinator.cs` | Autosave loop, `SubscribeBeforeSave` hooks |
| `ActionMapController` | `Assets/Scripts/Core/NewInputSystem/ActionMapController.cs` | Switches action maps: Gameplay / Pause / Inventory / UI |
| `PoolManager` | `Assets/Scripts/Core/PoolManager.cs` | Object pool by prefab id |
| `AudioService` | `Assets/Scripts/SFX/Audio/AudioService.cs` | Sound playback by channel |

## Lifecycle

1. `GameInitializer.Awake` registers storage and `RavineLogger`, `ActionMapController`, `GlobalSettingsController`, `WorldRegistry`, `AutosaveCoordinator`, `WorldSettingsController`.
2. Main menu: `Assets/Scripts/GameSceneManagerSystem/MainSceneManagerSystem/MenuMainScript.cs`; world list UI in `Assets/Scripts/UI/Settings/`.
3. `SceneLaunchService` delegates local game requests to `NetworkConnectionManager`. All launches and returns share one `SceneLoader` in `Assets/Scripts/Core/SceneTransition.cs`.
4. `Bootstrap` bounds local registration and setup separately. Dedicated servers wait for the first player without a deadline. Test scenes start setup immediately.
5. The three arrays on `GameStateMachine` run in serialized order. Main: `ObjectSystem`, `MapGenerator`, `EntitySystem` → `DayCycle`, `UIInventory` → `PauseUI`.
6. `AmbientSystem` starts with its GameObject. `EntityManager` owns the simulation warmup and the ambient probe. Mob services run where included in a scene list.
7. `Bootstrap.SwitchToMainMenu` and `GameInitializer` (Unity wantsToQuit, including a running dedicated server) join the same exit checkpoint. The authority drains autosave
   and freezes simulation before capture. A failed checkpoint resumes the scene and permits retry.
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
- The locator reads typed slots. Only `ServiceContainer.Shared` writes them, clearing removed slots before disposal. Other containers index their own registrations by type.
- `ServiceContainer.Register` returns `false` on a repeated type or on `null`; it never replaces.
- `ServiceLocator.Register` logs a failure through `RavineLogger`. Simulation startup uses `ServiceContainer.RegistrationScope` to fail on conflicts and withdraw only its own slots.
- Failed `SceneSession` initialization awaits shutdown of the started services before propagating the error.
- Scene services leave through `ServiceContainer.Unregister(instance)`, which removes only that instance.
- `Replace` returns the previous instance.
- `ServiceContainer.Clear` removes all registrations and disposes container-owned `IDisposable` services other than Unity objects.
- Register scene-owned disposables with `disposeOnClear: false` so their owner can free them after scene teardown work.

## Saves

- Storage layer: `IAsyncPersistentStorage` in `Assets/Scripts/Core/Storage/IAsyncPersistentStorage.cs`.
- `EncryptedPlayerPrefsStorage` wraps `SaveCodec` in the existing AES-CBC envelope. `EncryptionUtility` provides obfuscation only.
- `Assets/Scripts/Core/Storage/SaveArchive.cs` uses little-endian magic 0x565352FA, version 1 and a root tag. Legacy headerless records use positional fields and UTF-16 or complemented UTF-8 lengths.
- `Assets/Scripts/Core/Storage/SaveCodec.cs` covers settings, configuration, world state, inventory slots, scripts and string lists. Unsupported roots and trailing bytes are errors.
- Successful saves migrate old data. Failed reads block replacement of the key until a successful read or explicit deletion. Tests in `Assets/Tests/EditMode/SaveCodecTests.cs`.
- Repository layer: `IFileManager` in `Assets/Scripts/Core/Storage/IFileManager.cs`.
- `WorldRegistry` serializes checkpoint requests (autosave, save, pause, scene exit); chunk and `population.bin` files are written on a worker. Before-save hooks bind to the loaded world session.
- `Assets/Scripts/Core/Settings/WorldRegistry.Checkpoint.cs` admits scene saves after setup and population startup. Synchronous captures run before worker writes. The gate
   stays held until all writers finish.
- `Assets/Scripts/Core/Settings/WorldStorage.Checkpoint.cs` stages changed chunks, explored land, profiles and population in a unique directory. It flushes typed metadata and
   a file manifest to PlayerPrefs before writing `checkpoint.commit`. Interrupted publication replays under the gate, checking staged or already moved files before loading.
   Acknowledgements follow publication.
- `Assets/Scripts/Core/Settings/WorldRegistry.Catalogue.cs` serializes catalogue edits. The persisted list selects rollback or completion of a directory move. A unique marker
   identifies the source. Case-only renames and occupied destinations are refused.
- `PopulationRepository` writes `worlds/{worldId}/population.bin`. Format and compatibility are in `docs/map/ai-colony.md`.
  Seed and world creation time bind the file across renames.
- A missing file is legacy state only without a population digest. World records with 20 fields include this digest and readers also accept 18 and 19 fields. Invalid bounds,
   references or versions cause a load error and preserve the file. A valid empty file is a saved population.
- `WorldStateRepository` key `world_data_{id}`; `WorldConfigRepository` key `world_settings_{id}`.
- `WorldRegistry` owns the current world’s `PlayerProfileSessions`; checkpoints flush detached pending profiles before publishing the world.
- Loading or unloading a world is refused while player profile sessions are attached.
- `PlayerProfileStore`: version 10 reads versions 1–10. It stores token hashes, skills, inventory, body, money, chronicle and recipes. Earlier versions default stored XP to zero.
  versions below 5 carry no body, below 4 no layout flag, below 3 no stack limits, and version 1 no skills. An unreadable or invalid file loads as absent.
- `GlobalSettingsRepository` key `global_game_settings`; `SettingsLedger` keeps accepted settings, `SettingsWriteSequencer` orders writes by ticket. `ScriptFileManager` key `script_file_{name}`.
- `GlobalSettings`: versioned graphics profiles, grass, control type and smooth camera rotation. See [graphics](graphics.md).
- `WorldState`: stable world UUID and legacy profile migration key; seed, player position, inventory, last save time, `cycleCount` (old saves only), `lineGeneration` (for `WorldItemUI`),
  rule multipliers, player skills, `CodexSave` (laws, opposition, price estimator; see `docs/map/codex.md`), `EconomySave` (see `docs/map/economy.md`).
- `WorldConfiguration`: world name, difficulty, autosave interval, time scale.
- File writes go through `AtomicFile` (`Assets/Scripts/Core/Storage/AtomicFile.cs`): temp file, then move.
- Chunk files are written by `ChunkStore`; see `docs/map/world.md`.
- `WorldRegistry.AvailableWorlds` (`List<string>`) notifies the UI via `WorldRegistry.AvailableWorldsChanged`.
- World names are validated by `WorldRegistry.IsValidWorldName` and `TryGetSafeWorldDirectory` before any delete or move.

## Time

- `SimulationClock.Advance` is called only from `EntityManager.Update`.
- `DayCycle` (`Assets/Scripts/Core/DayCycle.cs`): network day / night, server-written; `FogCycle` (`Assets/Scripts/Core/FogCycle.cs`): fog.
- `DayCycle.ApplyVisuals` multiplies sun intensity by `1 - SkyCover.Value * cloudDim`; `FogCycle.Apply` multiplies density by `1 + SkyCover.Rain * fogBoost`.
- `DayCycle` writes `Value`, `Sun` and `Rate` (days per simulated second) of `WorldDayPhase` (`Assets/Scripts/Core/WorldDayPhase.cs`); `Clear` resets them.
- The server advances the day by elapsed `SimulationClock` time (`DayConstants.NextPhase`); a scene that never advances the clock uses `Time.deltaTime`.
- `DayCycle` publishes the skybox night blend to the backdrop shader as `_WorldNightBlend`. Sunrise 0, noon 0.25, sunset 0.5 (`DayConstants`); creatures go by `nightStart`, `nightEnd`.

## Input

- `Assets/Scripts/Core/UiFocus.cs` tracks interaction owners, Escape consumption and gameplay-only layers. The fader owns input until removal.
- `UiLayer` owns the document and panel assets. `UiKit` builds controls. `Assets/Scripts/Core/UiStyle.cs` supplies styles and checks pointer hits on attached panels for `CameraInputController`.
- Tools/TheRavine/UI/Migrate to UI Toolkit (`Assets/Scripts/Editor/UiToolkitMigration.cs`) moves controllers, reconnects services and removes unused UI prefabs.
- `MenuMainScript` builds the world list, global settings and `NetworkUIController`. Only a loaded world can start a server.
- Desktop builds and startup validation use `Assets/Scripts/Editor/ReleaseBuild.cs` and `tools/release.py`. See [RELEASE.md](../RELEASE.md).
- `WorldManagerUI` saves the last local launch UUID in PlayerPrefs (`ravine.lastPlayedWorld`). Without the key it uses the newest player save. `WorldItemUI` supplies metadata from the world list.
- `UiKit.Scroll` updates its thumb on geometry and scrolling. `SlavicMotifs` draws point-filtered tiles on pixel boundaries and samples a seasonal tint from `SeasonClockSource` during world sessions.
- `MenuMainScript` uses `titleLogo` or the two birds in `Assets/Scripts/Core/RavineMark.cs`. The primary action shows the saved world when available.
- `PauseUI` switches the player control mode and action maps. Only the authority can save. Leaving goes through `Bootstrap.SwitchToMainMenu`.

- Generated wrapper: `Assets/Scripts/Core/NewInputSystem/GameInput.cs`. Do not read or edit it.
- Source of the wrapper: `Assets/Scripts/Core/NewInputSystem/InputAction.inputactions`.
- `InputBindingAdapter` (`Assets/Scripts/Core/InputBindingAdapter.cs`) binds a UI button and an input action in one object.
- Player controllers and camera input: `docs/map/player-net.md`.

## Sound

- `docs/map/sound.md`.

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
- `SceneLoader` checks scene availability before fading and cancellation before activation. The menu launches the configured game index only.

## Hot paths

None in this area. `RavineLogger` is on the server path of refused requests: no string formatting per refused request.
