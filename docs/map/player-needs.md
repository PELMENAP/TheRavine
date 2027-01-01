# Player: eating at hand, rock for the nest, chronicle of the line

Root: `Assets/Scripts/EntitySystem/Entities/Player/`. Network rules: `docs/map/player-net.md`; RPC checks: `docs/SECURITY.md`, section 14.
Tests: `PlayerForagingTests`, `PlayerCarriedFoodTests`, `LineChronicleTests`, `FuelDepositTests` in `Assets/Tests/EditMode/`.

| Type | File | Role |
|---|---|---|
| `PlayerForaging` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerForaging.cs` | Eating what is at hand, `ForageResult` |
| `PlayerCarriedFood` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerCarriedFood.cs` | Server-authoritative `FoodThing` queue for carried food/meat |
| `LineChronicle` | `Assets/Scripts/EntitySystem/Entities/Player/Components/LineChronicle.cs` | `Deed` bits and generation of the player's line, `ChronicleEvent`, `DeedEvent` |
| `ChronicleView`, `ChroniclePanel` | `Assets/Scripts/UI/Chronicle/ChronicleView.cs`, `ChroniclePanel.cs` | Texts of the deeds and of the stake; the window (key `K`, `ChronicleLauncher`) |

## Eating and rock

1. Key `G`: an edible active item goes to `RequestEat`; otherwise `CreatureAct.Eat` sends `ForageRequestServerRpc`.
2. `PlayerForaging.Try` keeps the order of `EatCommand`: food in `eatRange` (not toxic, not large), the own nest store, the bite of a foreign store (`NestRaid`).
   With none of them a critter in `AttackRange` is struck (`PlayerBody.StrikeCritter`) and bitten.
3. The own store gives the portion of an agent and keeps the juvenile reserve. Food that a player eats leaves the energy stocks as `StoreLoss`.
4. Key `H` with a rock (`ObjectSensor.IsStone`): `PlayerFuelDeposit.TryStone` adds to `NestState.Stone`, as `EntityModel.DepositStone` does.
5. Meals and stored food count in `PlayerBody.SelectionFitness`, as for agents.

## Panic

1. `PlayerBody.StepWill`, once per body tick on the server: the agents' panic latch (`InstinctBits.PanicLatch`) with the genes of the body.
2. The threat is the last attacker where it is now (`NoteAttacker`), else the last hazard sensed (`ReportHazard`), both for `warnWindow`.
3. A panicking body that does not move away from the threat pays `CreatureCore.PayWill` as an agent does; the controls are never taken.
   At `starvationThreshold` an agent flees, a player only stops paying. The energy of a player is in no stock, so the ledger books nothing.

## Chronicle

1. The server keeps `PlayerEntity.Chronicle`. `PlayerEntity.StepChronicle` feeds it once per body tick; acts call `LineChronicle.Note`.
2. An heir passes it on (`Pass`); a death without an heir ends it (`End`). No rule reads it: it gives no power.
3. Thresholds: `SimulationRules.Chronicle.cs`. Saved in the player profile from version 7. New deeds go to the end of `Deed`.
4. `PlayerController.Chronicle.cs`: `DeedEvent` for every new deed; `ChronicleEvent` while the window is open, with `ColonyPopulation.PreviewHeir`.
