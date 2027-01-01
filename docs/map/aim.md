# Raised aim: placing and picking up

Root: `Assets/Scripts/EntitySystem/Entities/Player/`. Assembly: `EntitySystem`. Tests: `Assets/Tests/EditMode/AimTraceTests.cs`, `Assets/Tests/EditMode/BuildGridEditTests.cs`.

| Type | File | Role |
|---|---|---|
| `AimStand` | `Assets/Scripts/EntitySystem/Entities/Player/AimTrace.cs` | The height a body works at and the level of a cell at that height |
| `AimTrace` | `Assets/Scripts/EntitySystem/Entities/Player/AimTrace.cs` | The cell and level the look meets |
| `AimSnap` | `Assets/Scripts/EntitySystem/Entities/Player/AimSnap.cs` | Point to cell, with hysteresis |
| `PlacementOutline` | `Assets/Scripts/EntitySystem/Entities/Player/PlacementOutline.cs` | The outline of the aimed cells |
| `PlayerController` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Edits.cs` | `Aim`, `TryLookAt`, `UpdateAimLevel`, the requests; owner only |

## Rules

- A level is counted from the ground of its own cell, so one level is a different height on uneven ground. `AimStand.LevelAt` gives the level of a cell from the height the body stands at.
- On a structure (`SupportObstacles` above the ground) the level keeps the height of the feet over any ground.
  On the ground it is 0 down to `MaxWalkableSlope`; past a steeper drop it keeps the height.
- `AimTrace` walks the build cells under the look inside `CrosshairDistance`. A face counts only when the body sees it too: its side, below the head, no block against it.
- With a placeable in hand it stops at a block (beside its side, on its top), else at the height of the feet. With none it stops at a thing that can be taken, else at the ground.
- After a wheel step the aim is manual until it is lowered: only the plane moved by the steps counts, objects do not stop it.
- A look that meets nothing in reach, and the joystick, use the direction and `LevelAt`. The highest level is `ObjectInfo.MaxLevels - 1` over the ground of the cell.
- The server checks reach in the plane, level bounds and occupancy, not the height.
