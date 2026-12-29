# Shadow colonies of the market
Root: `Assets/Scripts/EntitySystem/Economy/`. Assembly: `EntitySystem`. Tests: `Assets/Tests/EditMode/ShadowMarketTests.cs`.
A deliberate exception to "everything in the world is real", asked for by the author, so a market of few traders moves.
Flag: `shadowMarketEnabled`; it needs `economyEnabled`.

## Entry points
| Type | File | Role |
|---|---|---|
| `ShadowMarket` | `Assets/Scripts/EntitySystem/Economy/ShadowMarket.cs` | Accounts, common shelf, offers, mood of prices |
| `SimulationRules` | `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.ShadowMarket.cs` | The flag and the numbers |

## Data flow
- On the first tick of a new economy, `marketWarmupSteps` runs the exchange, base quotes, shadows and price history before game time. Saved balances skip this step. Zero disables it.
- They trade only in a loaded world (`ShadowMarket.Allowed`, set in `EntityManager.CreateEconomy`); headless runs have none.
- `shadowColonies` accounts next to `MoneyAccounts.Escrow`; every `shadowInterval` on average each replaces its offers on all goods.
- Their money is lent by the vault (`MoneyReason.Shadow`) up to `shadowPurse` each, and what is above it goes back; nothing is minted.
- Their goods are one common shelf, made and used up one unit of each good per `shadowSupplyInterval` towards `shadowShelf`.
  This is the one place that makes goods; the pace bounds what living traders can take. Food a colony buys is booked as `TradeIntake`.
- They never trade with the maker: offers stay inside its quotes, and `MarketMaker.Quoting` takes back what a new quote would meet.
- They leave a good alone while living owners hold `shadowYieldLots` lots of it.
- `MarketMaker.Sentiment` moves the reference price by up to `shadowPriceSwing`: up when their shelf is empty, down when it is full, with some
  wandering. Everything that reads the reference price (colonies, caravans, bounties) follows it.
- A save counts their money as the vault's and keeps the shelf, so a reload does not refill it. Turned off, they return all money to the vault.

## Hot paths
None. `WorldEconomy.Tick` steps it; the bags are reused.
