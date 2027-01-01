# Economy: money and exchange
Root: `Assets/Scripts/EntitySystem/Economy/`. Assembly: `EntitySystem`. Save type: `Assets/Scripts/Core/Settings/WorldData/EconomySave.cs`.
Flag: `SimulationRules.economyEnabled` (off in the asset). World switch: `featureEconomy`, on in new worlds, off in worlds saved before it.
It turns on economy, bounties, caravans, knowledge trade and loans (`OpenEconomy`); without a loaded world it is off. Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Economy.cs`.
Tests: `MoneyAccountsTests`, `WorldEconomyTests`, `ExchangeTests`, `GoodsCensusTests`, `MarketMakerTests`, `PlayerMarketTests`, `ColonyTraderTests`, `MarketViewDataTests`, `MarketViewTests`,
`SiteServicesTests`, `LobbyTests`, `SlotLawTests`, `SlotMachineTests`, `SlotPacketTests`, `BountyTests`, `KnowledgeTradeTests`, `CaravanTests`, `LoanTests`, `DealPanelViewTests`, `PeddlerTests`,
`TransitNetworkTests`, `TransitServiceTests` in `Assets/Tests/EditMode/`.

## Entry points
| Type | File | Role |
|---|---|---|
| `MoneyAccounts` | `Assets/Scripts/EntitySystem/Economy/MoneyAccounts.cs` | `long` balances by `CodexAuthor` id, `Vault`, `Escrow`; `TryTransfer`, `Decay` |
| `MoneyLedger` | `Assets/Scripts/EntitySystem/Economy/MoneyLedger.cs` | Mint, join, leave, restored stock; volume by `MoneyReason` |
| `WorldEconomy` | `Assets/Scripts/EntitySystem/Economy/WorldEconomy.cs` | Founding, reseed, budding, extinction, inheritance, decay rounds, `Load` / `Capture` |
| `EconomySave` | `Assets/Scripts/Core/Settings/WorldData/EconomySave.cs` | Vault and its stock, treasuries, `NestState.Stone`, host returns, averages, counters |
| `OrderBook` | `Assets/Scripts/EntitySystem/Economy/OrderBook.cs` | `BookLot` slots, sides of each good in price-time order |
| `ExchangeService`, `ITradeParty` | `Assets/Scripts/EntitySystem/Economy/ExchangeService.cs` | `Place`, `Cancel`, `Step` (expiry), escrow, fee, `LotEnd` |
| `GoodsCensus` | `Assets/Scripts/EntitySystem/Economy/GoodsCensus.cs` | Density per chunk of each good in the NAL rings and its slow average |
| `MarketMaker` | `Assets/Scripts/EntitySystem/Economy/MarketMaker.cs` | `ReferencePrice`, one buy and one sell quote per good from the vault and its stock |
| `ColonyTrader` | `Assets/Scripts/EntitySystem/Economy/ColonyTrader.cs` | Once per `tradeWindow` per civil colony: orders by need, the colony as `ITradeParty` |
| `ColonyTradeGenes` | `Assets/Scripts/EntitySystem/Economy/ColonyTradeGenes.cs` | Heritable `MoneyReserve` and `PriceTolerance` (`ColonyState.TradeGenes`) |
| `GoodsBag` | `Assets/Scripts/EntitySystem/Economy/GoodsBag.cs` | Counts by object id |
| `PlayerMarket` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerMarket.cs` | Pure request validation, `MarketResult` |
| `PlayerController.Market.cs` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Market.cs` | Market RPCs, the player as `ITradeParty` |
| `MarketCommand` | `Assets/Scripts/Terminal/MarketCommand.cs` | `~market status / settlements (solo debug) / list / book / buy / sell / cancel` |
| `SiteServices`, `GuestRest` | `Assets/Scripts/EntitySystem/Economy/SiteServices.cs` | Trading post test, fee of a place, house of a slot machine, guest of a nest, paid stay |
| `MarketTerminals` | `Assets/Scripts/EntitySystem/Economy/MarketTerminals.cs` | Trade beside a standing `ObjectInfo.IsMarketTerminal`; every place where a player may trade |
| `Lobby` | `Assets/Scripts/EntitySystem/Economy/Lobby.cs` | Money offered to a colony for a codex act; price of the energy |
| `SlotMachine` | `Assets/Scripts/EntitySystem/Economy/SlotMachine.cs` | Money of a spin: cover of the house, cost to it, win from it |
| `SlotLaw`, `SlotSet`, `SlotSymbol` | `Assets/Scripts/EntitySystem/Economy/SlotLaw.cs` | Pure law of the game: lines, pays, scatters, free games, top win, exact return |
| `SlotPacket` | `Assets/Scripts/EntitySystem/Economy/SlotPacket.cs` | Answer to a request at a machine; `Encode`, `TryDecode`, `CasinoResultEvent` |
| `CasinoSlots` | `Assets/Scripts/EntitySystem/Casino/CasinoSlots.cs` | Grid dimensions used by the legacy `CalculateWin` |
| `IDealBook`, `DealDesk` | `Assets/Scripts/EntitySystem/Economy/Deals.cs`, `DealDesk.cs` | Verbs and results of deals; request dispatch and list rows |
| `BountyBoard` | `Assets/Scripts/EntitySystem/Economy/BountyBoard.cs` | Money in escrow for energy brought to a colony |
| `DealPacket` | `Assets/Scripts/EntitySystem/Economy/DealPacket.cs` | Rows of one deals tab; `Encode`, `TryDecode`, events |
| `PlayerController.Deals.cs` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Deals.cs` | Deal RPCs |
| `DealCommand`, `DealView` | `Assets/Scripts/Terminal/DealCommand.cs`, `Assets/Scripts/UI/Market/DealView.cs` | Deal commands and words: `~bounty`, `~lesson`, `~news`, `~caravan`, `~loan` |
| `LessonBook`, `LessonXp` | `Assets/Scripts/EntitySystem/Economy/LessonBook.cs` | Paid lessons: offers, escrow by time together, extra XP to a cap |
| `NewsMarket` | `Assets/Scripts/EntitySystem/Economy/NewsMarket.cs` | News of places with trust in sellers; paid predictions |
| `EntityManager.EconomyWorld` | `Assets/Scripts/EntitySystem/AI/EntityManager.Economy.cs` | What deals read of the living world (`ILessonWorld`, `INewsWorld`, `ICaravanWorld`, `IPeddlerWorld`) |
| `CaravanTrade`, `CaravanRaid` | `Assets/Scripts/EntitySystem/Economy/CaravanTrade.cs` | Cargo on its way between nests, movement, raids, guards, settlement |
| `Traveller`, `Wayfinder` | `Assets/Scripts/EntitySystem/Economy/Traveller.cs` | Way of a caravan or peddler: A* on a coarse grid, walking, `CanReach` |
| `PeddlerTrade`, `IPeddlerWorld` | `Assets/Scripts/EntitySystem/Economy/PeddlerTrade.cs` | Peddlers bring goods from far places to the maker's stock |
| `CaravanSnapshotCodec`, `CaravanSnapshotStream` | `Assets/Scripts/EntitySystem/AI/Population/CaravanSnapshotCodec.cs`, `CaravanSnapshotStream.cs` | `ravine.caravans` named message |
| `CaravanViews` | `Assets/Scripts/EntitySystem/AI/Population/CaravanViews.cs` | Pooled pictures with cargo and guard count; art: `EntityManager.caravanPrefab` |
| `TransitNetwork`, `TransitService` | `Assets/Scripts/EntitySystem/Economy/TransitNetwork.cs`, `TransitService.cs` | 2-opt catenary loop, equal `TryBoard`/`TryAlight`, Vault fares |
| `TransitSnapshotCodec/Stream`, `TransitViews` | `Assets/Scripts/EntitySystem/AI/Population/TransitSnapshotCodec.cs` (+Stream, Views) | `ravine.transit.net`, paged `ravine.transit` |
| `LoanBook` | `Assets/Scripts/EntitySystem/Economy/LoanBook.cs` | Loans to young colonies, repayment, credit history |
| `DealsPane`, `DealPanelView` | `Assets/Scripts/UI/Market/DealsPane.cs`, `DealPanelView.cs` | Deal tabs of the market panel and their pure texts and requests |
| `PriceHistory` | `Assets/Scripts/EntitySystem/Economy/PriceHistory.cs` | Per good a ring of `PriceBucket`: weighted price, range, volume, density |
| `MarketPacket` | `Assets/Scripts/EntitySystem/Economy/MarketPacket.cs` | What one panel shows; `Build`, `Encode`, `TryDecode`, `MarketViewEvent` |
| `MarketPanel`, `MarketLauncher` | `Assets/Scripts/UI/Market/MarketPanel.cs`, `MarketLauncher.cs` | Runtime UI Toolkit panel, key M, sheet `Assets/Resources/UI/Market.uss` |
| `MarketView`, `MarketChart` | `Assets/Scripts/UI/Market/MarketView.cs`, `MarketChart.cs` | Pure scaling and texts; the `Painter2D` price chart |

`WorldEconomy` is made by `EntityManager.CreateEconomy` only with the flag on, registered in `ServiceLocator`. Server only. Shadow market: `docs/map/shadow-market.md`.

## Data flow
1. A world without a saved block mints `vaultStartMoney`; founded colonies get `colonyStartMoney` in `Bind`. New owners get `playerStartMoney` from the vault.
3. A reseeded colony is funded from the vault; a daughter gets `buddingStorageShare` of the parent's treasury; a merged colony's goes to the colony its members join (`ColonyMerged`).
4. The treasury of a colony without members goes to the vault (`ColonyPopulation.CheckExtinctions`).
5. A dead player body with an heir keeps the account; without one the money goes to its colony, else to the vault (`PlayerEntity.ApplySuccession`).
6. Every `moneyDecayInterval` each account pays `moneyDecayShare` to the vault, rounded down.
7. A player joins with its saved balance and pays the rounds it missed; `PlayerController.Money.cs` mirrors the balance to the owner in `CurrencyComponent`.
8. Saved balances: remote player in `PlayerProfileData.Money`, host in `WorldState.currency`, everything else in `WorldState.economy`.
9. `economyGoods` lists the tradable object ids with their base prices; a sell lot holds goods, a buy lot holds money in `Escrow`.
10. An incoming order trades against older lots at their price. Each side pays the fee of the place its lot was made at (`TradeFee`):
    the seller out of the proceeds, the buyer on top of the price, reserved with the lot.
11. `GoodsCensus.Step` counts `censusChunksPerStep` chunks every `censusStepInterval`; a finished pass updates density and average.
12. Every `makerInterval` the maker replaces its quotes around base price × (average / density) ^ `priceElasticity`, inside the price bounds.
13. A player places and cancels at a trading place; death and disconnect cancel all its lots (`PlayerEntity.OnDied`, `CloseMarket`).
14. Goods for a player go through `IInventoryGrant` (host) or the server ledger and `MarketGoodsClientRpc` (remote); what does not fit stays owed.
15. `ColonyTrader.Tick` runs after `_legislator.Tick` at window close: it cancels the colony's lots, sells blocks, then buys food and blocks.
16. Food: ordered by `ColonyTaskBoard.Need(BringFood)`, plant goods only, the cheapest offer. A bought unit adds `PlayerEating.Nutrition(Plant)` to storage
    and is booked as `EnergyFlows.TradeIntake`; picking an item up books no flow, so its energy left the stock unbooked.
17. Blocks: bought for the missing cells of active sites beyond `NestState.Stone` (one block is one unit); surplus stone is sold, each block paid
    `stoneBlockEnergy` from storage (`flow_build`), given back when the lot ends unsold.
18. A buy limit is reference × (1 + tolerance × need), a sale limit reference / (1 + tolerance × surplus share); the reserve share of the holdings is not spent.
19. `ColonyState.InheritGenome` copies the trading genes with mutation; `EconomySave` keeps them per colony.
20. Every trade goes to `PriceHistory`; a bucket closes every `priceBucketSeconds`, without trades it keeps the last price.
    The save retains closed and open buckets. `MarketActivity` separates shadow fills, other vault fills and living exchanges in that order.
21. An open panel names its good (`MarketWatchServerRpc`); the server sends a `MarketPacket` every `marketViewSeconds` while it differs from the last.
22. A standing site with `StorageShare` and standing cells above the rules is a trading post. A body in its footprint or in the nest of its
    colony pays `postFee` to that colony, elsewhere `nestFee` to the vault; a colony trades from its nest by the same `FeeAt`.
    Within `terminalReach` of a market terminal a body trades as in a nest, with `nestFee` to the vault away from posts. Terminals stand in trade hubs ([structures](structures.md)).
23. Nobody pays a fee to itself. Lots of an extinct owner's customers pay the vault (`RedirectFees`).
24. A resting body with something to heal in a foreign civil nest pays `guestRestFee` per `guestRestInterval` (`GuestRest`), from its own
    account or its colony's treasury, and heals as a member; without the money rest is unchanged.
25. A player offers the colony of the nest it stands in money (`~codex lobby`). The colony takes it when it covers the energy at the cheapest
    plant food price plus `PriceTolerance` and storage stays at `codexMinColonyStore`; it acts as author and pays its own energy.
26. `casinoEnabled` (on in the asset, off by default in code): any standing object with `ObjectInfo.IsSlotMachine` is a slot machine without owner, bank or state.
27. The house follows from its cell (`SiteServices.HouseAt`): the colony of the post there, else of the civil nest, else the vault.
28. A spin costs lines × coins per line, goes to the house and pays by `SlotLaw`; no win is above `slotTopWin` costs.
29. The house takes only a cost whose top win fits in `slotMaxWinShare` of its money, so a win is never cut because it is poor.
30. The return (0.94 with the start values) is the same for every number of lines; `SlotLaw.Return` gives it before the top win. Its window, key `U`: `docs/map/view-ui.md`.
31. A creature plays one line and one coin through `PutCommand` by the same `SlotMachine` and house (`docs/map/ai-colony.md`, Things).

## Deals
- Every held sum is in `MoneyAccounts.Escrow` and has one owner. `IDealBook.Close` returns it at death, disconnect and extinction;
  `Holdings` counts what a save gives back (`Refundable`).
- A creature's money is saved by entity id. At death it goes to its colony, else the vault; a creature that becomes a player's body leaves it
  to the player; a wallet without a living owner goes to the vault on load.
- `bountiesEnabled`: any account funds a rate per unit of energy for a colony's `BringFood` or `BringFuel`. A delivery is paid by amount,
  rounded down, from the best open bounty not funded by the performer, only while `ColonyTaskBoard.Need` of the kind is above zero.
  An agent also gets a bounded brain reward. A colony funds one bounty per need out of the money above its reserve;
  its task stands on the board only while the need does. Bounties are not saved.
- `knowledgeTradeEnabled` covers lessons, news and predictions. A lesson gives no level: the student's own actions give extra XP in one skill
  (`LessonXp`, from `AwardSkillXp` and `PlayerSkillGraph.Award`) to `teacher level - lessonCapGap`; the price leaves escrow with the time together.
  A creature teaches at the rule price raised by its record; a player offers its own prices. Creatures with money look for lessons (`Seek`).
- News: half of the price at once, half in escrow until a body of the buyer stands there (`INewsWorld.Visited`). Trust rises with a claim that holds,
  falls with a false one, less with one that was true when sold, and drifts to neutral. One buyer learns one place once. A colony sells what its
  `ColonyPoiBoard` holds and buys by need (`TradeFor`, in the trade window).
- A creature pays one of another colony for `KnowledgeSystem.Teach`; the second half follows only if its own `Search` accepts it.
- Trust is kept per account, for a player by its profile key; a creature's record of lessons and the trust are saved, open deals are not.
- `caravansEnabled`: cargo leaves the seller's nest at once, the price waits in escrow, the seller is paid for the share that arrives.
  Food on the way is in the energy stock (`EnergyLedger.StockCaravans`); lost or eaten by a player it is `CaravanOut`, once.
  Its way around water and ravine walls is planned (`Wayfinder`, cell `caravanPathCell`, looking `caravanDetour` beyond both ends); without a way it feels ahead,
  turns back when stuck or when the buyer dies, and is lost when both are gone. A colony orders only from a nest there is a way from.
  With `transitEnabled`, caravans ride the loop above bite reach (walking on `NoMoney`); phase and carriage id are saved and reattached. `TryBoard`/`TryAlight` are equal for all bodies.
- `peddlersEnabled`: while the maker holds fewer goods than `peddlerShelf`, every `peddlerInterval` a peddler sets out in a loaded place
  at least `peddlerAway` from every nest. It walks from good to good and picks them up by `WorldEdits` (rocks count as blocks, standing blocks
  are left alone), leaves `peddlerLeaveShare` to grow and carries the load to the nearest nest it can reach. The load goes to
  `MarketMaker.Stock`; the vault pays that colony `peddlerToll` of its value. A peddler is not saved, its load is saved as stock.
  Clients see it as a caravan of `CargoKind.Goods`.
- Food on a caravan is bitten by any body outside the two colonies and not paying for it, with the portion of a nest raid: agents from
  `EatCommand`, wild critters through `TryRaidNest`, players by request. Each guard near it cuts the bite (`caravanGuardShield`).
- The guard fund is the seller's share plus sponsors'. A body that stays near takes a slot: half of the slot's share is paid with the way
  covered, half on arrival by the cargo kept; a guard that raided gets nothing more. Idle fed creatures are recruited through `Recruit`.
- A colony with food under `caravanFoodWant` of the norm (at least `caravanMinFood` missing) or short of blocks orders from the largest surplus in its
  trade window, before it goes to the exchange, once per `caravanInterval` for each cargo. A seller keeps `caravanFoodKeep`. Caravans are saved; one a player pays for is saved
  turned back, with the price returned.
- `loansEnabled`: a colony younger than `loanYoungSeconds`, free of debt and with a treasury under `loanWantBelow` borrows from a colony or
  creature whose `LendReadiness` covers its risk, a player (`~loan lend`) or the vault. The second part waits in escrow and is paid only if members
  or standing cells grew. Interest per part grows with hunger, `Pressure`, small numbers and overdue loans. Repayment takes money above the
  reserve after grace, everything after the due time; a dying colony pays what it has before its treasury goes to the vault.
- A claim follows the lender's account to its heir; repayments of a player that is away wait in escrow and are paid at its next join by
  profile key. Loans and credit histories are saved.
- An open deals tab of the panel names itself (`DealViewServerRpc`); its rows are sent only while it is open and only when they change.

## Invariants
- `stock = opening + mint + join - leave` (`MoneyLedger.Residual` is zero).
- No rule branches on the kind of owner; `Vault` and `Escrow` are the only accounts that do not pay decay.
- Nothing is captured before `Bind`; an invalid block loads as an empty economy with a warning.
- The population checkpoint format carries no economy data.
- A save is written as if every open lot were cancelled: money in the holder's balance, goods in stone, vault stock or owed goods, block energy in storage.
- A party never places or cancels from an `ITradeParty` callback: the book is matching.
- Money never turns into codex support; a lobby payment and the colony's act happen together or not at all.
- The slot machine is rolled and paid on the server; a spin only moves money between who plays and the house.

## Hot paths
None. `ExchangeService`, `GoodsCensus` and `ColonyTrader` allocate only while their arrays grow and for a colony's first trade.
