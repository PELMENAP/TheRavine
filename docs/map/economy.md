# Economy: money
Root: `Assets/Scripts/EntitySystem/Economy/`. Assembly: `EntitySystem`. Save type: `Assets/Scripts/Core/Settings/WorldData/EconomySave.cs`.
Flag: `SimulationRules.economyEnabled` (off). Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Economy.cs`.
Tests: `MoneyAccountsTests`, `WorldEconomyTests` in `Assets/Tests/EditMode/`.

## Entry points
| Type | File | Role |
|---|---|---|
| `MoneyAccounts` | `Assets/Scripts/EntitySystem/Economy/MoneyAccounts.cs` | `long` balances by `CodexAuthor` id, `Vault`, `Escrow`; `TryTransfer`, `Decay` |
| `MoneyLedger` | `Assets/Scripts/EntitySystem/Economy/MoneyLedger.cs` | Mint, join, leave, restored stock; volume by `MoneyReason` |
| `WorldEconomy` | `Assets/Scripts/EntitySystem/Economy/WorldEconomy.cs` | Founding, reseed, budding, extinction, inheritance, decay rounds, `Load` / `Capture` |
| `EconomySave` | `Assets/Scripts/Core/Settings/WorldData/EconomySave.cs` | Vault, treasuries and `NestState.Stone` by `ColonyId`, decay counters; `WorldState.economy` |

`WorldEconomy` is made by `EntityManager.CreateEconomy` only with the flag on, and is registered in `ServiceLocator`. Server only.

## Data flow
1. A world without a saved block mints `vaultStartMoney`; colonies founded in it get `colonyStartMoney` in `Bind`.
2. A new owner gets `playerStartMoney` from the vault, not from a mint.
3. A reseeded colony is funded from the vault; a daughter gets `buddingStorageShare` of the parent's treasury.
4. The treasury of a colony without members goes to the vault (`ColonyPopulation.CheckExtinctions`).
5. A dead player body with an heir keeps the account; without one the money goes to its colony, else to the vault (`PlayerEntity.ApplySuccession`).
6. Every `moneyDecayInterval` each account pays `moneyDecayShare` to the vault, rounded down.
7. A player joins with its saved balance and pays the rounds it missed; `PlayerController.Money.cs` mirrors the balance to the owner in `CurrencyComponent`.
8. Saved balances: remote player in `PlayerProfileData.Money`, host in `WorldState.currency`, everything else in `WorldState.economy`.

## Invariants
- `stock = opening + mint + join - leave` (`MoneyLedger.Residual` is zero).
- No rule branches on the kind of owner; `Vault` and `Escrow` are the only accounts that do not pay decay.
- Nothing is captured before `Bind`; an invalid block loads as an empty economy with a warning.
- The population checkpoint format carries no economy data.

## Hot paths
None.
