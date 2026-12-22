# Body UI: readings, hints, stack, age milestones

Root: `Assets/Scripts/UI/Body/`, `Assets/Scripts/UI/Hints/`, `Assets/Scripts/UI/Inventory/`. Assembly: `UIInventory`. Style rules: `docs/UI_STYLE.md`.
Tests: `BodyReasonsViewTests`, `AmbientCueTests`, `ControlHintsViewTests`, `BodyStackRuleTests`, `AgeMilestoneRuleTests`, `ColdHintRuleTests`.
Colony tests: `ColonyPhenotypeTests`, `KinObserverTests`, `NestZoneCueRuleTests`. The colony needs view: `docs/map/colony-ui.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `ControlHintsPanel` | `Assets/Scripts/UI/Hints/ControlHintsPanel.cs` | Non-modal bottom-left strip: control hints and the ambient body cue (section Control hints and ambient cue) |
| `BodyStackPanel`, `BodyStackLauncher` | `Assets/Scripts/UI/Body/BodyStackPanel.cs`, `BodyStackLauncher.cs` | Bottom-right lines for health, energy and cold, present only while a value deviates |
| `BodyStackRule` | `Assets/Scripts/UI/Body/BodyStackRule.cs` | Pure: a `BodyReading` and the previous state give the visible rows and their numbers |
| `AgeMilestoneRule` | `Assets/Scripts/UI/Body/AgeMilestoneRule.cs` | Pure: which age threshold is newly crossed, once per life |
| `ColonyPhenotype` | `Assets/Scripts/EntitySystem/AI/Entity/ColonyPhenotype.cs` | Pure: pigment by colony id, age weathering, packed tint key, colony code and hex |
| `CreatureTint`, `KinObserver` | `Assets/Scripts/EntitySystem/AI/Entity/CreatureTint.cs`, `KinObserver.cs` | Cached `MaterialPropertyBlock` tint writer; the observed body's colony for the kin mark |
| `NestZoneCueRule` | `Assets/Scripts/UI/Body/NestZoneCueRule.cs` | Pure: fires once on entering the own nest zone, with hysteresis and cooldown |
| `ColonyCuePresenter` | `Assets/Scripts/UI/Inventory/ColonyCuePresenter.cs` | Writes the nest cue to `EventJournal`; feeds `KinObserver` |
| `AgeMilestonePresenter` | `Assets/Scripts/UI/Inventory/AgeMilestonePresenter.cs` | Writes the milestone to `EventJournal`, the last one through `HudMessage`; a click sound |

## Body readings view

- Runtime UI Toolkit, assembly `UIInventory`, `Assets/Scripts/UI/Body/`; style `Assets/Resources/UI/BodyReasons.uss` over `Assets/Resources/UI/DesignTokens.uss` (tokens only).
- `BodyReasonsLauncher` (made by `Terminal.Setup`): a runtime `InputAction`, key `R` (`KeyBinding`; no other binding takes it); no button, no `Update`.
- `BodyReasonsPanel.ToggleLocal` opens only on the Gameplay map and switches maps like `SkillGraphPanel`; the panel is destroyed on close, so a closed panel runs nothing.
- Data: `PlayerEntity.TryRead(BodyReading)` fills the vitals and `CreatureReasons` rows of the local authoritative body;
  a remote owner, a dead or a loading body gives a `BodyReadStatus` and one notice line.
- `BodyReasonsView` is the pure part: fixed name tables, one format per quantity, `MaxText` cap, refusal tone only for unmet hunger and court rows,
  `CourtResultText` and `BirthText` decode server codes only. Tests: `Assets/Tests/EditMode/BodyReasonsViewTests.cs`.
- `BodyReading.AgeFraction` (0..1) and `SpeedMul` (the factor movement already uses) are filled with the vitals and reset to 0 when the status is not Ok; the VITALS section shows them.
- A label is rewritten only when its displayed key changed (`BodyReasonsView.Key`); refresh is a scheduled item every 250 ms; the panel sends no RPC.

## Control hints and ambient cue

- Runtime UI Toolkit, `Assets/Scripts/UI/Hints/`, style `Assets/Resources/UI/ControlHints.uss` over the tokens sheet; sort order 20, below the modal panels.
- `ControlHintsLauncher` (made by `Terminal.Setup`) owns `ControlHintsState`, the `F1` toggle, the event subscriptions and the panel; it binds when the local player registers.
- `KeyHints.All` is the single table: label, fallback key text, input map action name or the launcher that owns a hard-coded key; one `PlayerPrefs` key per action (`PlayerPrefsHintStore`).
- Keys of map rows are read from the binding display string of the Gameplay action; `R`, `I`, `C`, `H`, `B`, `T / Y`, `Z`, `N`, `J`, `L`, left Ctrl, mouse aim are table constants.
- Done marks: `PlaceEvent`, `PickUpEvent`, `DepositResultEvent`, `PlaceBlueprintResultEvent`, `MarkResultEvent`, `RestResultEvent`, `CourtResultEvent`,
  `BodyReasonsPanel.Opened`, `SkillGraphPanel.Opened`, `ColonyBoardPanel.Opened`, `EventLogPanel.Opened`, map action `performed` (move, jump, inventory) and left Ctrl polled in the 250 ms refresh.
- First `firstWindowSeconds` of a session: every hint not performed this session; after it only hints never performed in this install, dimmed.
- `ControlHintsView` (pure): tables, length caps `MaxKeys` and `MaxLabel`, `ControlHintsState.VisibleMask`. Tests: `ControlHintsViewTests`.
- `AmbientCue.Select(BodyReading, hurtBelow)` gives Hungry (hunger row not met), Cold (drain above 1, no warmth here), Hurt (health below `hurtBelow`) in that order.
- The cue reuses `BodyReading.Status` and the `CreatureReasons` rows; it hides at rest and is not part of the `F1` toggle. Tests: `AmbientCueTests`.
- The panel takes no pointer events (`pickingMode = Ignore`) and never switches input maps; text is rewritten only when the visible set changes.

## Body stack and age milestones

- Runtime UI Toolkit, style `Assets/Resources/UI/BodyStack.uss` over the tokens sheet; sort order 10, below the hints strip.
- `BodyStackLauncher` (made by `Terminal.Setup`) binds to the local player like `ControlHintsLauncher`; it owns `BodyStackSettings` as a `[SerializeField]` (UI tuning, not `SimulationRules`).
- `BodyStackRule.Evaluate(reading, ref state, now, settings)` takes a reading, not a player, so any creature's reading can feed it; empty when `Status != Ok`.
- Health row: below `HealthBelow` (0.95) or changed by more than `ChangeEpsilon` within `HoldSeconds` (1.5). Energy row: the same with `EnergyBelow` (0.85). Hysteresis `Hysteresis` 0.03.
- A change is measured from the last anchor value, so a slow drift adds up to one.
- Thermal row: exactly when `AmbientCue.Select` returns Cold; the number is the `ColdDrain` row, the line is that drain over `ThermalFullDrain`.
- Corner: bottom-right, 16 px inset (hints strip bottom-left, F3 overlay top-left, skills button top-right, `HudMessage` centre); `pickingMode = Ignore`, never switches input maps.
- A row is a code (`HP`, `EN`, `TH`), a 2 px line in the vitality, energy or thermal token, and the number in ink tokens.
- A row fades in and out by opacity only (LitMotion, 120 ms `Ease.OutCubic`, unscaled time); refresh is a scheduled item every 250 ms.
- Text and line width are rewritten only when the displayed integer changes; with no row present the container is `display: none`.
- `AgeMilestoneRule.Evaluate(age, thresholds, displayBusy, ref state)` returns the highest newly reached threshold index or `None`; `Reset` on a new body.
- The last milestone met while a message is shown goes to `EventJournal` only, so a message in progress is never cut.
- `AgeMilestonePresenter` is ticked from `UIInventory.LateUpdate` once a second and reports `HudText.AgeMilestone` with `UISoundSystem.PlayClick`.
- `UIInventory.OnBodyChanged` resets it; `ageMature`, `ageOld`, `ageNearLimit` and `ageMessageSeconds` are `[SerializeField]` on `UIInventory`.

## Colony belonging and weathering

- `BodyReading.ColonyId` is `ColonyState.PhenotypeId` of the body colony (`-1` for none or wild).
- The `R` panel shows it as the row `Colony` (`BodyReasonsView.ColonyText`: two digits or `None`).
- `BodyReading.NestDepth` is `ColonyState.NestDepth`: 1 at the nest centre, 0 at its radius; both reset when the status is not Ok.
- `ColonyPhenotype` lives in `EntitySystem`: `EntityView` and `PlayerController` use it, and `UIInventory` depends on `EntitySystem`, not the reverse.
- Eight muted pigments of similar luminance, indexed by `(colonyId - 1)` modulo eight, stone for `-1`.
- `Weather` lerps toward `AshSlate` along a smoothstep from `WeatherStart` (0.35) to `WeatherFull` (0.95).
- `EntityView.Render` calls `CreatureTint.Apply`; the packed key (colony, one of `AgeSteps` age buckets) gates the `SetPropertyBlock` calls on `_Color` and `_BaseColor`.
- `CreatureTint.Bind` creates the shared material block on the first nonempty renderer binding.
- The player body is tinted the same way by `PlayerController.UpdateBodyTint` (`PlayerController.Tint.cs`), on the server only, since colony and age are not replicated.
- The label tag is `C` plus `ColonyPhenotype.Code`; `LabelKey.Kin` is folded into the key; kin gets the pigment hex, everyone else neutral ink.
- `ColonyCuePresenter` publishes `KinObserver.ColonyId` every 0.25 s while the status is Ok; `UIInventory` clears it on destroy.
- `NestZoneCueRule.Evaluate` fires once on entering above `EnterThreshold`; leaving below `ExitThreshold` starts `ReenterCooldownSeconds`.
- The first reading, a colony change and `Reset` (new body) never fire; an entry met while the display is busy is consumed.
- The setting is `nestCue` on `UIInventory`.

## Invariants

- The body UI reads `BodyReading` only and sends no RPC; the server stays the source of truth for vitals.
- A hidden view costs nothing; visible text is rewritten only when its displayed value changes.
- `AmbientCue` is the single selection of Hungry, Cold and Hurt; the stack reuses it for the thermal row.

## Hot paths

None.
