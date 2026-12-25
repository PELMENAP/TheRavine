# Mining: rock that needs a tool
Root: `Assets/Scripts/EntitySystem/`. Assemblies: `EntitySystem`, `ObjectSystem`, `UIInventory`. RPC checks: `docs/SECURITY.md`, section 14.
Tests: `Assets/Tests/EditMode/MiningTests.cs`, `Assets/Tests/EditMode/CritterInteractionTests.cs`, `Assets/Tests/EditMode/CraftDataTests.cs`.

## Entry points
| Type | File | Role |
|---|---|---|
| `ObjectInfo` | `Assets/Scripts/ObjectSystem/ObjectInfo/ObjectInfo.cs` | `needsTool` on a rock, `mineSpeed` on a tool |
| `MiningLaw`, `MiningWork` | `Assets/Scripts/EntitySystem/AI/Entity/MiningLaw.cs` | What a tool mines, for how long; one block under work |
| `WorldEdits` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldCommandBuffer.cs` | `TryPickUp` refuses with `NeedsTool`; `TryMine` is the end of the work |
| `PlayerController` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Mining.cs` | The look that starts the work, the server's `TickMining` |
| `MineBar` | `Assets/Scripts/UI/Inventory/MineBar.cs` | The time left over the block; `UiElement.MiningBar`, look in `MineBarStyle` of `UIInventory` |
| `StoneToolsMenu` | `Assets/Scripts/Editor/StoneToolsMenu.cs` | `Tools/Ravine/World/Create Stone Tools`: writes the three things, the maul recipe, the slab profile, `needsTool` of `RockMass` |

## Data flow
1. A raised aim with a tool in the active cell looks for a block with `needsTool` first, then for a place to put the tool down.
2. `MineRequestServerRpc` names the cell, the level and the tool. The server checks them and starts `MiningWork` on `SimulationClock`; `MineStateClientRpc` returns the seconds.
3. The time is `SimulationRules.MineSeconds` divided by `ObjectInfo.MineSpeed`.
4. `TickMining` ends the work when the body dies, leaves the reach or loses the tool, or the block changes. `MineStopServerRpc` ends it when the look leaves the block.
5. A finished work takes the whole block through `TryMine` and answers with the result of a pick-up, so the inventory has one path for both.

## Materials
- `RockSlab` is 2 x 1 x 1 cells and lies loose in every climate by its own spawn profile, apart from the outcrops. Its `StoneSize` lets creatures carry it to the nest.
- `Thread` is left beside the body of a struck critter whose diet has at least `critterGnawMinDiet` of wood (`CritterSystem.TryStrike`), whoever strikes.
  Rules `critterThreadId`, `critterThreadUnits`. It rots on the ground by `decaySeconds`.
- `StoneMaul` is recipe 4 of [craft](craft.md). One slab, two branches and two threads make a sound one; any other mix near the target will do.
  In the hands it strikes harder and wears out; taken apart it can give back a `RockChunk`.

## Invariants
- The menu sets `needsTool` on `RockMass` only after the recipe and its materials are written, so rock is never out of reach.
- `needsTool` binds every body: `ObjectTraits.CanLift` is false for it, and `TryPickUp` is the only way to lift by hand.
- A creature that held such a block in an old checkpoint keeps it.
- A mined block is one use of the tool (`PlayerController.WearTool`), with every defect taken from its life.
- The bar never decides anything: it runs the seconds of the server and waits full.

## Hot paths
None. `TickMining` returns at once without a work.
