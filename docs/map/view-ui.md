# View: which windows and indicators show

Root: `Assets/Scripts/Core/Interface/`, `Assets/Scripts/UI/View/`, `Assets/Scripts/UI/Fight/`. Assemblies: `Core`, `UIInventory`. Tests: `Assets/Tests/EditMode/UiElementsTests.cs`.

## Entry points

| Type | File | Role |
|---|---|---|
| `UiElement`, `UiLook` | `Assets/Scripts/Core/Interface/UiElements.cs` | Every window and indicator; the choice for one: shown, size, strength, place |
| `UiElementState`, `UiElements` | `Assets/Scripts/Core/Interface/UiElements.cs` | Choices of this install (`PlayerPrefs`, one integer per element) and what is available |
| `ViewPanel`, `ViewText` | `Assets/Scripts/UI/View/ViewPanel.cs`, `ViewText.cs` | The window with the switches, sheet `View.uss` |
| `ViewLauncher` | `Assets/Scripts/UI/View/ViewLauncher.cs` | Key `F2`, made by `Terminal.Setup` |
| `RecoveryPanel`, `RecoveryLauncher` | `Assets/Scripts/UI/Fight/RecoveryPanel.cs`, `RecoveryLauncher.cs` | Lines above the hotbar while an act of the fight is not ready |
| `ChargePanel`, `ChargeGraph` | `Assets/Scripts/UI/Fight/ChargePanel.cs`, `ChargeGraph.cs` | The curve of a held blow and the moment on it; made by `RecoveryLauncher` |
| `RecoveryClock` | `Assets/Scripts/UI/Fight/RecoveryClock.cs` | Pure: the wait the server told and the share still ahead |
| `WeatherReading`, `ArtifactGating` | `Assets/Scripts/UI/View/WeatherReading.cs` | Local `AirField` sample and artifact UI/optics gating |

## Rules

- `Assets/Resources/UI/Overlay.uss` styles non-picking HUD feedback, the F3 readout and touch controls. `TouchButton` shares a document for the actions of `FightButtonsLauncher`.
- `CraftPanel` mounts above the inventory craft slots and pauses its refresh while hidden.

- An element is on when the player shows it and it is available. `UiElementState.SetAvailable` is the entrance for whatever grants an element; everything is available until it is withheld.
  Availability is not saved, and the choice of the player is kept while an element is withheld.
- A window that is off has no tab, no row in the `F1` list and no guide lesson; its key and the terminal command do not open it. An open one closes at its next refresh.
- `ViewPanel` has no tab. F2 and display settings mount `Assets/Scripts/UI/View/HudEditor.cs` with a temporary draft. Apply writes only available elements.
- `Assets/Scripts/UI/Inventory/SeasonWheel.cs` samples the bound season provider and animates only an adjacent transition or succession.
- Views compare `UiElementState.Revision` and apply a changed look once.
- A recovery shows on the screen, as a ring at the feet (`FightView.ShowRecovery`), or both. The default is both for the strike and the screen for the block and the dodge.
- The charge of a blow or jump shows above the hotbar; a press shorter than `showAfter` shows nothing. `ChargePanel` holds one `ChargeGraph` per element, side by side.
- `ChargePanel` accepts `Begin(element, reader)` for `StrikeCharge` and `BeginJump(element, reader)` for `JumpCharge`, ending with `End(element, seconds)`.
- A blow let go before the last one is over renames its recovery row to "Next strike" (`BlowWaitsEvent`).
- The block and the dodge share one cooldown: the row belongs to the act that was asked for.
- The group Sound switches music, radio and braams; they have a strength, which is their loudness, and no size (`ViewText.HasSize`).
- A new window or indicator: a value at the end of `UiElement`, its name and group in `ViewText`, a row in `WindowTab.All` for a window. The names of the values are the keys of the store.

## Laws window

- `Assets/Scripts/UI/Laws/LawsPanel.cs` and its partials use `Assets/Resources/UI/Laws.uss`. `LawsArt` draws the tree and zero-centred bars.
- `LawsKey` in `Assets/Scripts/UI/Hints/LawsKey.cs` selects O, V or X in F2. Apply updates the hints and binding, reset restores O.
- `UiElement.LawsWindow` remains available for an empty codex. The tab follows Colony. See `docs/map/codex.md` for ownership and payments.

## Slot machine window

- `Assets/Scripts/UI/Slot/`, sheet `Assets/Resources/UI/Slot.uss`; tests `SlotViewTests`, `SlotSpinTests`. The game and its money: `docs/map/economy.md`.
- `SlotLauncher` (made by `Terminal.Setup`, key `U`) opens `SlotPanel` beside a machine and refuses elsewhere; the element is `UiElement.SlotWindow`.
- `PlayerEntity.TryFindSlotMachine` finds the machine by the reach of a pick-up. It runs when a window opens, once a second in the open one and in the guide until its lesson is learned.
- The window closes when the machine is out of reach or the body is dead. `SlotView` holds the texts and the reasons, `SlotLines` draws the winning line.
- `SlotSpin` is the order of a spin: the reels turn until the server answers, settle, free games follow, the winning lines take turns once. `SlotLaw.LinePay` marks the lines.
- Balance and outcome change when the last grid stands. A skip shows it at once; without an answer in `AnswerSeconds` the reels stop on the old grid and the balance is asked for again.
- `Spin` waits `slotSpinSeconds` of `SimulationClock` after an answer, as the server does.
- Sounds: a coin sound when a spin is sent, a click for each settled reel of the paid grid and one for a free game, success when free games are awarded, and reward only for a win above the cost.

## Hot paths

None. `RecoveryPanel` steps every 16 ms only while something recovers, `ChargePanel` only while a blow is held and shortly after,
`SlotPanel` only while a spin is shown or the machine works.
