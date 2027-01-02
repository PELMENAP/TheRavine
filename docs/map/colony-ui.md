# Colony needs view

Root: `Assets/Scripts/UI/Colony/`, `Assets/Scripts/EntitySystem/AI/Colony/`. Assemblies: `UIInventory`, `EntitySystem`. Style rules: `docs/UI_STYLE.md`.
Tests: `ColonyNeedsReadingTests`, `ColonyNeedsCodecTests`, `ColonyNeedsViewTests`, `ColonyBoardTests` in `Assets/Tests/EditMode/`.

## Entry points

| Type | File | Role |
|---|---|---|
| `ColonyNeedsReading` | `Assets/Scripts/EntitySystem/AI/Colony/ColonyNeedsReading.cs` | Blittable reading: nearest live task and nearest site that needs work; `Fill` is the one source |
| `ColonyNeedsPacket`, `ColonyNeedsCodec` | `Assets/Scripts/EntitySystem/AI/Colony/ColonyNeedsPacket.cs` | Wire form, quantum, `TryEncode`, `TryDecode`, `IsValid`, `Same` |
| `PlayerController.Needs` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Needs.cs` | Server fill each `needsReplicateInterval`, `ColonyNeedsClientRpc`, `TryReadNeeds` |
| `ColonyNeedsView` | `Assets/Scripts/UI/Colony/ColonyNeedsView.cs` | Pure: rows, sector glyph, texts under `MaxText`, label keys, accent, mark positions |
| `ColonyNeedsPanel`, `ColonyNeedsLauncher` | `Assets/Scripts/UI/Colony/ColonyNeedsPanel.cs`, `ColonyNeedsLauncher.cs` | Non-modal panel, made by `Terminal.Setup`, bound to the local player |
| `ColonyNeedsMarks` | `Assets/Scripts/UI/Colony/ColonyNeedsMarks.cs` | Two pooled ground brackets (eight `LineRenderer`), moved by the panel refresh |
| `ColonyActPresenter` | `Assets/Scripts/UI/Inventory/ColonyActPresenter.cs` | Build, mark, deposit, court, rest: success to the event log, refusal to `HudMessage` |
| `ColonyBoard`, `ColonyBoardPacket` | `Assets/Scripts/EntitySystem/AI/Colony/ColonyBoard.cs` | Boards in sight, who may read one (`Check`), and what a board shows with its checked wire form |
| `PlayerController.Board` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Board.cs` | Server: `PublishBoards`, `BoardWatchServerRpc`; owner: `BoardPlaces`, `ColonyBoardEvent` |
| `ColonyBoardLauncher`, `ColonyBoardPosts` | `Assets/Scripts/UI/Colony/ColonyBoardLauncher.cs`, `ColonyBoardPosts.cs` | Key `J`; the boards as objects in the world |
| `ColonyBoardPanel`, `ColonyBoardMap` | `Assets/Scripts/UI/Colony/ColonyBoardPanel.cs`, `ColonyBoardMap.cs` | The window: map, tasks, sites, known places |
| `ColonyBoardView` | `Assets/Scripts/UI/Colony/ColonyBoardView.cs` | Pure: texts of the board, extent and projection of the map |

## Data flow

1. `ColonyNeedsReading.Fill(colony, position, materialHeld, now, rules, withTarget)`: `ColonyTaskBoard.TryPickNearest`, `BuildSiteBoard.TryNearestNeeding`, `BuildSite.TryTarget`.
2. An agent: `EntityModel.ComputeTask` fills it with `HasBuildingMaterial` and no target; the task slots and `BuildNeed` of the vectorizer come from it, unchanged.
3. A player body: the server fills it in `FixedUpdate` with the ledger stock as the material and the target on, and keeps the last reading for the host.
4. A remote owner gets `ColonyNeedsPacket` through `ColonyNeedsClientRpc` (row in `docs/SECURITY.md` section 14); it sends nothing back.
5. `ColonyNeedsPanel` reads `PlayerEntity.TryReadNeeds` every 250 ms; a label is rewritten only when its key changed; the box fades by opacity.
6. Marks: a bracket at the task place and one at the next target cell, hidden outside `MarkRange` or the view; no `Update`.
7. `BuildResultEvent` and `MarkResultEvent` reach `ColonyActPresenter` through `UIInventory`; `HudText.BuildResult` and `MarkResult` decode server codes only.
8. The hint row `Build or mend a colony building` (`N`) is marked done by a placed or mended cell.

## Invariants

- The view shows what an agent of the colony perceives: the nearest task and the nearest site, never the whole board.
- One need is shown, the accented one: the task by its time left, the site by how open it still is; a lone need takes it. The rest is read at the board.
- Quantum: position 0.25, distance 0.5, seconds 1, share 0.05; an unchanged quantized reading is not sent again.
- UI tuning is `ColonyNeedsSettings` on `ColonyNeedsLauncher`: `BottomOffset`, `UrgentSeconds`, `MarkHalfSize`, `MarkArm`, `MarkLift`, `MarkRange`, `MarkWidth`.
- Agent code never reads `ViewOrientation`; only the panel does, to turn a world direction into a sector.

## Colony board

- A board stands in the middle of every civil nest with members. The server names those within `boardSight` of a player; the owner draws them and nearby standing site banners without colliders.
- `J` within `boardReach` of a board opens `ColonyBoardPanel` (a `WindowPanel`); farther away the reason is shown.
- The server decides again: only a live member of the colony, standing at its board, gets the packet; anyone else gets the reason and nothing more.
- It holds `ColonyTaskBoard`, `BuildSiteBoard`, `ColonyPoiBoard`, storage, hunger, alarm and the member count: what the colony knows, never other creatures or colonies.
- The packet is built every `boardViewSeconds` only while the window is open and is sent on change. The map is turned as the camera is.
- `boardReach`, `boardSight`, `boardViewSeconds`, `boardPlacesSeconds` are `[SerializeField]` on `PlayerController`.
- The label of `NestDebugView` names the colony only; its `showDetails` brings the full statistics back for debugging.
