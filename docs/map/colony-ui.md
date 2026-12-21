# Colony needs view

Root: `Assets/Scripts/UI/Colony/`, `Assets/Scripts/EntitySystem/AI/Colony/`. Assemblies: `UIInventory`, `EntitySystem`. Style rules: `docs/UI_STYLE.md`.
Tests: `ColonyNeedsReadingTests`, `ColonyNeedsCodecTests`, `ColonyNeedsViewTests` in `Assets/Tests/EditMode/`.

## Entry points

| Type | File | Role |
|---|---|---|
| `ColonyNeedsReading` | `Assets/Scripts/EntitySystem/AI/Colony/ColonyNeedsReading.cs` | Blittable reading: nearest live task and nearest site that needs work; `Fill` is the one source |
| `ColonyNeedsPacket`, `ColonyNeedsCodec` | `Assets/Scripts/EntitySystem/AI/Colony/ColonyNeedsPacket.cs` | Wire form, quantum, `TryEncode`, `TryDecode`, `IsValid`, `Same` |
| `PlayerController.Needs` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Needs.cs` | Server fill each `needsReplicateInterval`, `ColonyNeedsClientRpc`, `TryReadNeeds` |
| `ColonyNeedsView` | `Assets/Scripts/UI/Colony/ColonyNeedsView.cs` | Pure: rows, sector glyph, texts under `MaxText`, label keys, accent, mark positions |
| `ColonyNeedsPanel`, `ColonyNeedsLauncher` | `Assets/Scripts/UI/Colony/ColonyNeedsPanel.cs`, `ColonyNeedsLauncher.cs` | Non-modal panel, made by `Terminal.Setup`, bound to the local player |
| `ColonyNeedsMarks` | `Assets/Scripts/UI/Colony/ColonyNeedsMarks.cs` | Two pooled ground brackets (eight `LineRenderer`), moved by the panel refresh |
| `ColonyActPresenter` | `Assets/Scripts/UI/Inventory/ColonyActPresenter.cs` | One `HudMessage` line per build and mark result; refusals add the denial sound |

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
- The accent goes to one row: the task by its time left, the site by how open it still is; a lone row takes it.
- Quantum: position 0.25, distance 0.5, seconds 1, share 0.05; an unchanged quantized reading is not sent again.
- UI tuning is `ColonyNeedsSettings` on `ColonyNeedsLauncher`: `BottomOffset`, `UrgentSeconds`, `MarkHalfSize`, `MarkArm`, `MarkLift`, `MarkRange`, `MarkWidth`.
- Agent code never reads `ViewOrientation`; only the panel does, to turn a world direction into a sector.
