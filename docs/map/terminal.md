# Terminal, Rive, gestures

Root: `Assets/Scripts/Terminal/`. Assemblies: `Rive` for `Assets/Scripts/Terminal/Rive/Core/`; everything else is `Assembly-CSharp`.
Namespace: `TheRavine.Base`. Tests: `Assets/Tests/EditMode/RiveInterpreterSecurityTests.cs`, `Assets/Tests/EditMode/RiveLanguageTests.cs`,
`Assets/Tests/EditMode/DebugCommandArgsTests.cs`, `Assets/Tests/EditMode/CommandHistoryTests.cs`,
`Assets/Tests/EditMode/RiveEventTests.cs`, `Assets/Tests/EditMode/LiveRulesTests.cs`, `Assets/Tests/EditMode/RiveSampleTests.cs`.

The language guide for script authors is `docs/RIVE.md`: a change of syntax, functions, sensors, events or limits updates it in the same commit.

Read `docs/SECURITY.md` section 8 before changing the interpreter.
`RiveParser.cs` is over 500 lines: take the member's line from `docs/map/LARGE_FILES.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `Terminal` | `Assets/Scripts/Terminal/Terminal.cs` | Console UI with history; the key that opens it; registers commands in `Setup`; `ProcessInput` |
| `CommandManager` | `Assets/Scripts/Terminal/CommandManager.cs` | Commands by name and alias |
| `ICommand`, `IValidatedCommand` | `Assets/Scripts/Terminal/ICommand.cs` | Terminal command contract |
| `CommandContext` | `Assets/Scripts/Terminal/CommandContext.cs` | Resolves players and the current map on demand without retaining a previous scene |
| `RiveRuntime` | `Assets/Scripts/Terminal/Rive/Core/RiveRuntime.cs` | Program registry, run limits, cancellation |
| `RiveSchedule` | `Assets/Scripts/Terminal/Rive/Core/RiveRuntime.Schedule.cs` | Repeated run of one script: interval, run and skip counts |
| `RiveEvent`, `RiveHandler` | `Assets/Scripts/Terminal/Rive/Core/RiveRuntime.Events.cs` | An event scripts can answer; a script bound to an event |
| `RiveWorldSensors`, `RiveBodySensors` | `Assets/Scripts/Terminal/Rive/RiveWorldSensors.cs`, `RiveBodySensors.cs` | Register the readings of `sense(name)`: place and weather; body and food |
| `RiveWorldEvents` | `Assets/Scripts/Terminal/Rive/RiveWorldEvents.cs` | Defines the events from the sensors and the player's event bus; ticked by `Terminal` |
| `CommandHistory` | `Assets/Scripts/Core/Utilities/CommandHistory.cs` | Input history (up, down) and name completion (Tab); pure, tested |
| `RiveParser` | `Assets/Scripts/Terminal/Rive/Core/RiveParser.cs` | Source → AST, with limits |
| `RiveExecutor` | `Assets/Scripts/Terminal/Rive/Core/RiveExecutor.cs` | Executes the AST; no mutable fields |
| `RiveRun`, `RiveFrame` | `Assets/Scripts/Terminal/Rive/Core/RiveRun.cs` | State of one top-level run; scopes of one script call |
| `GestureRecognizer` | `Assets/Scripts/Terminal/PDollar/Scripts/GestureRecognizer.cs` | Drawn gesture → command |
| `GameInitializer` | `Assets/Scripts/Terminal/GameInitializer.cs` | Global start-up; described in `docs/map/core.md` |

## Opening

- The key left of `1` (`<Keyboard>/backquote`, "ё" in the Russian layout) opens the console while the Gameplay map is active and closes it from any map.
- Shift types `~`. `Terminal.EditLine` consumes the opening press, Up/Down, Tab and Enter. Escape closes the editor first, then the console.
- `Terminal` and `ScriptEditorPresenter` share a UI Toolkit document and `Assets/Resources/UI/Terminal.uss`. Only the UI map is enabled while typing.
- `CommandContext` buffers 256 lines of 512 characters with markup disabled. Newest entries appear at the top; scroll down for history.
- Background output stays in the console. While the editor is open, `.terminal-log` is collapsed by default behind the header console toggle.
  Script output and errors live in the collapsible `.rive-status` pane (`ScriptEditorPresenter.Editing.cs`, colors in `RiveEditorPalette`).
- `RiveInputUI` submits integers for waiting readers. The editor numbers source lines up to `RiveParser.MaxSourceLength` and shows parser or runtime errors.

## Commands

- `GraphicsCommand` in `Assets/Scripts/Terminal/GraphicsCommand.cs`: local graphics overrides, experimental GI, SSR resolution and surfaces via `~gfx` ([graphics](graphics.md)).
- Base: `HelpCommand`, `ClearCommand`, `PrintCommand` in `Assets/Scripts/Terminal/BaseCommands.cs`.
- `TeleportCommand` and `SetValueCommand` (`SetPlayerCommand.cs`) are registered when `Debug.isDebugBuild` is true.
- `GiveCommand` (`~give <itemId> [amount]`) and `SpawnCommand` (`~spawn <1..64>`) share this gate in `Assets/Scripts/Terminal/DebugWorldCommands.cs`.
  `~give` adds through `IInventoryGrant` (the pick-up path of `UIInventory`), up to the stack limit.
  `~spawn` calls `ColonyPopulation.SpawnEntity` near the local player with default genes.
  Argument parsing is `DebugCommandArgs` (`Assets/Scripts/Core/Utilities/DebugCommandArgs.cs`, pure, tested).
- `~tp x z` puts the body on the ground, `~tp x y z` at a height never below it; `~` and `~10` are offsets from the body. Only the host can do it.
  Over an unloaded chunk `PlayerController.TeleportTo` arrives above `RavineProfile.Elevation` plus `maxTerrainHeight` and waits for the chunk.
- `WeatherCommand` (`~weather`), `IgniteCommand` (`~ignite`), `TimeCommand` (`~time`) in `Assets/Scripts/Terminal/DebugEventCommands.cs` share the same gate.
  They call `MapGenerator.SpawnWeather`, `WeatherEvent.RequestStrike`, `WeatherEvent.Disperse`, `MapGenerator.IgniteAround`, `DayCycle.SetPhase`.
- `Assets/Scripts/Terminal/DebugLifeCommands.cs`, same gate: `InfectCommand` (`~infect`), `SeedCommand` (`~seed`), `KillSpeciesCommand` (`~kill`),
  `ColonyCommand` (`~colony`, read only), `SeasonCommand` (`~season`), `RulesCommand` (`~rules`).
- `~season` shifts `SeasonClock` and leaves simulation time alone; `SeasonClock.Reset` runs when the world is left.
- `~rules set` goes through `SimulationRules.SetLive`: it writes a run-time copy under the laws, never the asset, and only float rules,
  because integers and switches size buffers and create systems when the world starts.
- `DebugCommandGate.TryEnter` requires `Debug.isDebugBuild` and refuses unless `WorldAuthority.IsSoloAuthority` (an authority with no remote peer).
- `RotateCommand`: `Assets/Scripts/Terminal/GeneratorCommands.cs`; turns the local camera through `CameraInputController.Turn`.
- `SkillGraphCommand` (`~skills`, `~sk`): `Assets/Scripts/Terminal/SkillGraphCommand.cs`; toggles `SkillGraphPanel` for the local player; a normal command, not a debug one.
  Key `I` and a button do the same, see `docs/map/inventory-ui.md`.
- `GuideCommand` (`~guide on | off | reset`, `~gd`): `Assets/Scripts/Terminal/GuideCommand.cs`; the player guide, see `docs/map/guide.md`.
- `CodexCommand` (`~codex`, `~cx`): `Assets/Scripts/Terminal/CodexCommand.cs`;
  `list`, `explain`, `propose`, `vote`;
  a normal command refused unless `WorldAuthority.IsSoloAuthority`;
  author is the local player's `CodexAuthor`, see `docs/map/codex.md`.
- `MarketCommand` (`~market`, `~mk`): `Assets/Scripts/Terminal/MarketCommand.cs`; sends the local player's market requests and prints the answers,
  see `docs/map/economy.md`.
- Script commands: `Assets/Scripts/Terminal/Rive/RiveRedactorCommands.cs` (ten classes), `Assets/Scripts/Terminal/Rive/InteractorCommands.cs`.
- `~every <ms> <script> [args]` repeats a script, `~stop <script>` ends the repeat, `~stop all` cancels every run.
- `~on <event> <script> [args]` and `~off` (`Assets/Scripts/Terminal/Rive/RiveEventCommands.cs`) bind scripts to events; `ScriptFileManager` stores the bindings.
- Ready-made scripts: `Assets/Resources/Rive/Player`, `Assets/Resources/Rive/Developer` (debug builds only); `RiveSamples` (`Assets/Scripts/Terminal/Rive/Core/RiveSamples.cs`)
  copies each once into the player's files. A sample starts with a comment that describes it and is listed in `docs/RIVE.md`.
- Script files: `ScriptFileManager`; editor UI: `ScriptEditorPresenter`, `RiveInputUI`.

## Rive

- Values are `int` and `int` arrays. No access to files, network, reflection or Unity objects.
- Constructs: `if` / `elif` / `else` / `end`, `for`, `while`, `break`, `continue`, `wait`, `log`, `get`, `send`, `sense`; a line starting with `~` runs a terminal command.
- `%` and `/` by zero give 0; `&&` and `||` skip the right side when the left one decides.
- A failed call (unknown function, bad argument) stops the script; the error reads `script:line: message`, lines as in the editor.
- `sense(name)` reads the world at the player's own place as an `int`: shares and phases in percent, distances in metres, `fire` is -1 without a fire in range.
- AST node types are all in `Assets/Scripts/Terminal/Rive/Core/RiveHelpStructs.cs`.
- Built-ins: `Assets/Scripts/Terminal/Rive/Core/RiveBuiltInFunctions.cs`. Puzzles (`InteractorRegistry`): `RiveInteractors.cs` next to it.
- Input for `get`: `InputStreamManager`.

## Limits (names of the constants)

- Parser: `MaxSourceLength`, `MaxTokens`, `MaxNestingDepth`, `MaxArrayLiteralLength`, `MaxCallArguments`.
- Executor: `MAX_OPERATIONS`, `MaxCallDepth`, `MaxStackDepth`, `MaxInputWaitMs`, `MaxTotalWaitMs`.
- Runtime: `MaxConcurrentRuns`, `MaxSchedules`, `MinScheduleIntervalMs`, `MaxHandlers`, `MinHandlerGapMs`.
- A run gives the frame back after `MaxSliceOperations` operations or half a millisecond (`SliceTicks`).

## Data flow

1. `Terminal.ProcessInput` validates and runs a typed command; scripts reach commands through `ExecuteTerminalCommandAsync`.
2. `RiveRuntime.ExecuteScriptAsync` creates a `RiveRun`; a script-to-script call gets a new `RiveFrame` sharing that run.
3. A budget breach sets `RiveRun.AbortMessage`; every statement list checks it, so callers stop too.
4. A schedule starts a new top-level run per interval by script name, so a saved edit works from the next run; a failed run ends the schedule.
   With no free run slot the interval is skipped.
5. `RiveWorldEvents.Tick` polls the states every `pollSeconds`; `RiveRuntime.PollEvents` raises an event when its state begins.
   Bus events (`OwnerDamagedEvent`, `BodyChangedEvent`) only set a flag, so a script never runs inside the body's own update.
6. `RiveRuntime.CancelAll` fires when the current world changes; `Dispose` when the terminal is destroyed.

## Gestures (`Assets/Scripts/Terminal/PDollar/Scripts/`)

- `PointCloudRecognizerPlus` and `Geometry` in `PointCloudRecognizer.cs`; `GestureRepository` uses `SaveArchive` with 256 gestures, 64 samples each and a 1 MiB file limit.
- `PointCloudRecognizerPlus` compares both ways: unmatched template points add to the distance. Below `minScore` nothing is dispatched.
- Entries of one name are samples of one gesture (`MaxSamples`); the closest sample decides.
- `GestureLibraryView` keeps one `GestureEntryItem` row per name; `GesturePreview` draws the sample on show, with Painter2D in a pooled row.
- `GestureRecognizer` uses left Alt. Tap to open or close the library. Hold to toggle the drawing pad, then tap to recognise strokes. Sheet `Assets/Resources/UI/GestureEditor.uss`.
- `GestureDefaults.cs` seeds a missing library. Restore adds only missing names. Renames and deletions persist, including an empty library.
- `GestureCommandBus` dispatches to `Terminal.ProcessGesture`. Numbers answer `get`, `rive:` runs a loaded script and terminal lines keep their command validation.
- `GestureBinding` in `Assets/Scripts/EntitySystem/Entities/Player/Mind/GestureBinding.cs` goes through `HumanMind.QueueGesture` and `DecisionExecutor`. Tests in `PlayerLineageTests`.

## Invariants

- One operation budget per top-level run, shared by nested calls, never reset.
- Execution state belongs to a run; two runs never share a counter or a scope.
- A script acts with its author's authority: its terminal commands pass the same `Validate` as typed ones.
- Script output is text from a stranger: bounded length, no rich text (`CommandContext.DisplayPlain`).
- `sense` gives no reading from afar: only what a creature at that place could know.

## Hot paths

None. The interpreter is budgeted, not optimised.
