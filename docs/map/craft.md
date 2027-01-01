# Craft by likeness of properties
Root: `Assets/Scripts/EntitySystem/AI/Craft/`. Assemblies: `EntitySystem`, `ObjectSystem`, `Inventory`, `UIInventory`. RPC checks: `docs/SECURITY.md`, section 14.
Tests in `Assets/Tests/EditMode/`: `CraftLawTests.cs`, `CraftDataTests.cs`, `CraftRequestTests.cs`, `ItemQualityTests.cs`, `PlayerItemLedgerTests.cs`,
`HeldThingTests.cs`, `RecipeMemoryTests.cs`, `CraftViewTests.cs`, `CraftCreatureTests.cs`; shared data `CraftFixtures.cs`.

## Entry points
| Type | File | Role |
|---|---|---|
| `CraftLaw` | `Assets/Scripts/EntitySystem/AI/Craft/CraftLaw.cs` | `Evaluate` a mix; `Settle`, `Breaks`, `Salvage`, `Loss` of a flawed unit; random numbers come in as arguments |
| `CraftMix`, `CraftOutcome` | `Assets/Scripts/EntitySystem/AI/Craft/CraftMix.cs`, `CraftOutcome.cs` | What goes in; what a creature learns from the attempt, refusals included |
| `CraftCatalog` | `Assets/Scripts/EntitySystem/AI/Craft/CraftCatalog.cs` | Materials by object id and recipes by number as plain arrays; rebuilt with `ObjectTraitsTable` |
| `CraftAttractor`, `MaterialVector` | `Assets/Scripts/ObjectSystem/ObjectInfo/CraftAttractor.cs`, `MaterialVector.cs` | A recipe: target, axis weights, radius; the six axes |
| `HeldThing` | `Assets/Scripts/EntitySystem/AI/Craft/HeldThing.cs` | One unit in the hands of any creature: strength and cost of a blow, heat of a flame, wear |
| `RecipeMemory` | `Assets/Scripts/EntitySystem/AI/Craft/RecipeMemory.cs` | What a line or a colony knows how to make, a bit for each recipe number |
| `ItemQuality` | `Assets/Scripts/Model/BehavioursMap/ItemQuality.cs` | `Flaw` and `Defect` of a unit; the default is sound |
| `CraftSurroundings` | `Assets/Scripts/EntitySystem/AI/Craft/CraftSurroundings.cs` | Strength of the hearth and of the frost at a body, a byte each, as the owner is told |
| `CraftPanel`, `CraftView` | `Assets/Scripts/UI/Craft/CraftPanel.cs`, `CraftView.cs` | The readout below the craft cells, sheet `Craft.uss`; the pure part: what is known, texts, tone |
| `IItemStock` | `Assets/Scripts/Model/InventoryModel/IItemStock.cs` | Things by quality: the ledger of a remote player, the inventory of the host |
| `PlayerCraft` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerCraft.cs` | One attempt of a player body on the server; `TakeApart` of one made thing |
| `CraftCommand` | `Assets/Scripts/EntitySystem/AI/Entity/Commands/CraftCommand.cs` | The verb `Craft` of the other creatures: waits, then `EntityModel.TryFinishCraft` |
| `CraftReach`, `CraftSense` | `Assets/Scripts/EntitySystem/AI/Craft/CraftReach.cs`, `CraftSense.cs` | The nearest materials on the ground as a mix; what the brain is told about making |
| `BlueprintUnits` | `Assets/Scripts/EntitySystem/Entities/Player/Components/BlueprintUnits.cs` | Rolls the flawed units of a plan before anything is placed |
| `CraftMenu`, `ThingTool`, `WorldBalanceSetup` | `Assets/Scripts/Editor/CraftMenu.cs`, `ThingTool.cs`, `WorldBalanceSetup.cs` | Craft setup, helpers, balance (`ThreadWad` recipe 7) |

## Data flow
1. `CraftService` reads the first five craft cells as a mix, waits the time of the attempt and calls `PlayerEntity.RequestCraft`; the sound units are reserved.
2. `CraftRequestServerRpc` names object ids, units and the surroundings. `PlayerCraft.Try` checks body, mix, stock, room, surroundings, energy and time, in this order.
3. `CraftLaw.Evaluate` blends the vectors by weight, adds the shift of the surroundings and finds the nearest recipe. Its match gives scrap, a flawed thing or a sound one.
4. The ledger is debited and credited; `CraftResultClientRpc` tells the owner the outcome and what came back. The owner's inventory changes only then, for the host too.
5. Lost food goes to the soil (`ChunkFoodIndex.ReturnToSoil`), booked as `EnergyFlows.CraftReturn`: an inventory is in no tracked stock.

## The other creatures
- `Craft` is a step of the plan `Handle` (`EntityModel.Crafting.cs`). The mix is the held material and the nearest ones on the ground within `eatRange`, at most five things;
  a pile goes in whole or not at all. Cells of any building site are left out. Nobody names the mix: a creature prepares it with `Take` and `Put`. Empty hands may work too.
- The offset of the step chooses the surroundings: upper third the hearth, lower third the frost, none where they are absent.
- Cost, time, evaluation and salvage are those of the player (`CraftLaw.Prepare`, `SecondsOf`, `Evaluate`, `Returned`). Work is paid at its end: broken off, or with a changed mix, it costs nothing.
- The first unit goes into the hands with its quality, the others to the ground by `CraftLaw.Settle`. The energy of lost food goes to the soil as in `ReturnFood`; the work is `EnergyFlows.Craft`.
- Ten inputs (`InputVectorizer.CraftOffset`): last match and error, fading over `craftMemorySeconds`; hearth, frost; the match to expect, only for a recipe the colony knows.
- Reward (`ColonyState.NoteCraft`): `craftSoundReward` for the first sound result of a recipe in the colony, `craftGainReward` times the gain over the best match so far. A repeat earns nothing.
  A player's attempt raises the best match of its colony too. Buds and reseeded colonies take the record with the recipes, a merge keeps the higher.
- An external mind sends `CreatureAct.Craft` through `IBodyRequests.RequestCraft` and reads the same `CraftOutcome`.

## Readout
- `CraftService` owns `CraftPanel`. It shows while the craft cells are in view (`CraftPresenter.ShownChanged`)
  and hold something, an attempt runs, or a result came since the inventory was opened.
- Before an attempt it shows the vector of the mix, a tick for the target of a known recipe, and nothing of an unknown one (`CraftView.Read`).
  An axis no recipe weighs has no row (`CraftCatalog.Weighs`).
- `PlayerController.netSurroundings` tells the owner what is at the body (`CraftSurroundings`); only that can be chosen,
  and the choice falls back to `None` when it is gone. The request names the choice and the server reads the strength again.
- The element `UiElement.CraftReadout` switches it (`docs/map/view-ui.md`). Without it results and refusals go to `HudMessage` and no surroundings can be chosen.
- Every result has one tone (`CraftView.ToneOf`): confirm for a sound thing, click for a flawed one, denial for scrap and refusals.
- A flawed unit in a slot has a duller icon and a notch (`UIInventoryItem.Mark`), its description a line with match and defect (`ItemDescriptionRegistry.WithQuality`).

## Taking apart
- `TakeApartRequestServerRpc` names a thing and its quality. Each unit of the recipe's `Salvage` comes back with the chance `CraftLaw.ShareOf` the thing.
- It takes no energy or time, only free slots for the parts. The recipe becomes known at any quality. A thing no recipe makes is refused (`NotProduct`).
- The list weighs at most `craftSalvageShare` of `UnitWeight`; a heavier one gives nothing. The validator reports it.

## Things in the hands
- `ObjectInfo` holds `strikeMul`, `expectedUses`, `flameSeconds`. A flaw takes from life, effect or cost, whichever the defect names (`CraftLaw.Loss`).
- Wear is a chance, not a counter: one roll for each landed blow, heat step of a flame or mined block, so units still stack. The mean life is `expectedUses` times the share.
- The server rolls. `ThingBrokeEvent` tells the owner, whose inventory changes only then. An agent loses the unit it holds.

## Knowing a recipe
- A sound result or a thing taken apart teaches the line of the player and its colony. The player knows what either knows (`PlayerEntity.KnownRecipes`).
- A bud, a fission and a reseeding copy the memory of the donor, `ReseedMode.Fresh` empties it, a merge joins both. A line without an heir forgets.
- For a known recipe the readout shows the match to expect and the target before the attempt (`CraftLaw.Foresee`); without the readout a short `HudMessage` does.

## The slot machine
- `SlotMachineMenu` (`Assets/Scripts/Editor/SlotMachineMenu.cs`, `SlotMachineMeshBuilder.cs`): `Tools/TheRavine/Setup/World Objects/Create Slot Machine` writes the thing and recipe 6.
- Sound of one `RockSlab` or two `RockChunk`, two `Branch` and three `Resin`, away from a hearth and frost. It weighs the most one body lifts (`handleMaxWeight`).
- What it does while it stands: `docs/map/economy.md`; its window: `docs/map/view-ui.md`; the nearest one is found by `StandingObjects`.

## Adding a material or a recipe
- A material: `isMaterial` and the vector in `ObjectInfo`. Its weight in a mix is `ObjectTraits.Weight`. An editor menu writes it with `ThingTool.WriteMaterial`.
- A recipe: a `CraftAttractor` asset in `Assets/Resources/CraftInfo`, by `ThingTool.WriteAttractor` or the Create menu. No code lists them.
- `Number` is given once and never reused; the validator reports a repeated one, a target inside another radius and a result without an item.
- A product that is burnt or eaten has `yieldMul`; `isCrafted` keeps the ground from sprouting it.

## Quality
- Units stack only with equal item, flaw and defect. Qualities are never averaged.
- A flawed unit gives `CraftLaw.ShareOf` of the use of a sound one; the defect decides where the loss falls (`CraftLaw.Loss`).
- Where nobody names a unit, the most flawed one is spent first, on the server and at the owner.
- The world keeps no quality. A flawed unit put down stays whole with the chance of its share and is sound from then on, else it is gone (`WorldEditResult.FellApart`).
- The exchange, the nest stores and colony buildings take sound units only; the fire takes any fuel.
- `SlotKind.CraftSpare` marks the craft cells past the fifth: they give back what an old save left there and are hidden when empty.

## Invariants
- `CraftMix.TryNormalise` sorts the parts, or the order of the slots would change the sum.
- The flaw is stored, not the match: an old save and a default struct read as sound.
- `ItemQuality.IsValid` asks no rule, so a changed border or step never makes a save unreadable.
- A product holds no more weight, heat or food than its materials, and neither do its parts: a mix has to hold the larger of the two (`CraftCatalog.Attractor`).
- The refusal `NoRoom` comes before the result is known, so it tells nothing about the mix.

## Hot paths
`HeldThing` is read in the agent tick while something is held: a struct, no allocation. An attempt is a rare event over a handful of recipes; `Evaluate` allocates nothing.
`CraftReach` is filled by the object scan of an agent and is one shared buffer: it holds the surroundings of the last body that looked.
