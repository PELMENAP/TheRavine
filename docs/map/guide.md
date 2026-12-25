# Player guide

Root: `Assets/Scripts/UI/Guide/`. Assembly: `UIInventory`. Tests: `Assets/Tests/EditMode/GuideTests.cs`. Style rules: `docs/UI_STYLE.md`.

## Entry points

| Type | File | Role |
|---|---|---|
| `GuideLauncher` | `Assets/Scripts/UI/Guide/GuideLauncher.cs` | Made by `Terminal.Setup`; owns `GuideState`, the panel and the result events that teach a topic |
| `GuideReader`, `GuideItems` | `Assets/Scripts/UI/Guide/GuideReader.cs`, `GuideItems.cs` | Fill `GuideFacts` from `BodyReading`, `ColonyNeedsReading`, the boards in sight and the bag |
| `GuideRule` | `Assets/Scripts/UI/Guide/GuideRule.cs` | Pure: facts and closed topics give one `GuideLesson`; needs of the body before needs of the colony |
| `GuideState` | `Assets/Scripts/UI/Guide/GuideState.cs` | Learned topics (`IGuideStore`, one `PlayerPrefs` integer) and the pace |
| `GuideView` | `Assets/Scripts/UI/Guide/GuideView.cs` | Pure: the reason and the act of a lesson; keys come from `KeyHints` |
| `GuidePanel` | `Assets/Scripts/UI/Guide/GuidePanel.cs` | Non-modal box at the top centre, sheet `Assets/Resources/UI/Guide.uss` |
| `GuideCommand` | `Assets/Scripts/Terminal/GuideCommand.cs` | `~guide on`, `off`, `reset` |

## Data flow

1. `GuidePanel` refreshes every 250 ms: `GuideReader.Read`, `GuideState.Step`, then the text, rewritten only when `GuideView.TextKey` changes.
2. A topic is learned by the act itself: a result event with success, an opened window, a held move key or a joined colony.
3. A lesson shown for `ShowSeconds` without progress rests for `RestSeconds` and lets the next one speak. Time on the way to a target does not count.
4. A stay in a nest that begins again without a colony (no room in it) rests as well.
5. The guide is hidden in every input map except Gameplay and Inventory; the time of a lesson stops there.
6. Tuning is `GuideSettings`, a `[SerializeField]` of `GuideLauncher`.

## Invariants

- The guide reads what other views already show and sends no RPC; it never gives, opens or blocks anything.
- A new mechanic is taught by a new `GuideLesson` and its row in `GuideRule.Select`, not by another panel.
- `GuideTopic` values are bits of the saved mask: append, never reorder.
- `BodyReading` is empty for a remote owner, so a client is taught moving, picking up and building only.
- The lessons `Terminal` and `SlotMachine` speak only beside the thing; the search for it stops once the topic is learned.
- Fuel is asked for only while some is in sight or an object of the registry drops it on death (`GuideItems`).

## Hot paths

None.
