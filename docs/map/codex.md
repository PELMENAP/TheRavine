# Codex: laws over rule axes
Root: `Assets/Scripts/EntitySystem/AI/Codex/`. Assembly: `EntitySystem`. Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Codex.cs`.
Tests: `Assets/Tests/EditMode/CodexMathTests.cs`, `Assets/Tests/EditMode/WorldCodexServiceTests.cs`.

## Entry points
| Type | File | Role |
|---|---|---|
| `WorldCodexService` | `Assets/Scripts/EntitySystem/AI/Codex/WorldCodexService.cs` | Laws, opposition, θ; `TryPropose`, `TryInvest`, `TryOppose`, `Step`, `Capture`, `Restore` |
| `CodexMath` | `Assets/Scripts/EntitySystem/AI/Codex/CodexMath.cs` | Pure formulas: `Aggregate`, `Cost`, `VoteGain`, `StakeGain`, `Pushes`, `Decay`, `Multipliers` |
| `LawRecord` | `Assets/Scripts/EntitySystem/AI/Codex/LawRecord.cs` | Blittable law: delta per `VarianceAxis`, author, support, creation time |
| `CodexPriceEstimator` | `Assets/Scripts/EntitySystem/AI/Codex/CodexPriceEstimator.cs` | Recursive least squares of net energy balance on θ |
| `ColonyLegislator` | `Assets/Scripts/EntitySystem/AI/Codex/ColonyLegislator.cs` | SPSA per civil colony over `WorldCodexService` public API |
| `EntityCodexPurse`, `ICodexPurse` | `Assets/Scripts/EntitySystem/AI/Codex/EntityCodexPurse.cs` | Whose energy pays: colony nest storage, creature, player |
| `CodexAuthor` | `Assets/Scripts/EntitySystem/AI/Codex/CodexAuthor.cs` | Author id ranges: player < 0, creature > 0, colony ≥ `ColonyBase` |
| `CodexError`, `CodexErrorText` | `Assets/Scripts/EntitySystem/AI/Codex/CodexError.cs` | Refusal codes and their messages |
| `CodexSave` | `Assets/Scripts/Core/Settings/WorldData/CodexSave.cs` | Persisted codex inside `WorldState.codex` |
| `CodexCommand` | `Assets/Scripts/Terminal/CodexCommand.cs` | `~codex list / explain / propose / vote` (solo), `lobby` (any player) |
| `Lobby` | `Assets/Scripts/EntitySystem/Economy/Lobby.cs` | A player's money for a colony's act; see `docs/map/economy.md` |

`WorldCodexService` is registered in `ServiceLocator`.
`WorldCodexService.Anomalies` is an optional read-only sink of successful investments (`AnomalyDetector`).
## Data flow
1. A law is a log-multiplier vector over `VarianceAxis`; `θ_k = clamp(Σ S_j δ_jk / (S0_k + inertia + Σ S_j), L_k, U_k)`; the multiplier is `exp(θ)`.
2. `TryPropose` and `TryInvest` debit the author through `ICodexPurse` once and add the same amount to `EnergyFlows.Codex`; support grows by
   `codexVoteScale · (sqrt(E + energy) − sqrt(E))`, where `E` is the author's stake behind the same push (`StakeGain`).
   A push is an axis and a direction; a law takes the gain of the push the author already backs most. `TryOppose` stakes per axis the same way.
   Stakes decay at twice `codexSupportDecay`, are pruned with `codexPruneSupport`, are saved, and are at most `codexStakeCapacity` (then `CodexFull`).
3. `StepAtBoundary` steps laws at startup, at window open and with zero agents. It publishes dirty rules before ecology. An open window keeps its frame.
4. `SimulationRules.CreateLawApplied` makes one instance per world; `ApplyLaws` copies the axis fields from its base (the world variant) and runs `ApplyVariance`; all-ones θ is a plain copy.
5. Price per axis: `EntityManager.SampleEnergy` feeds `NoteEnergy` (net balance over turnover, own spending excluded);
   at each `codexWindow` the pair (mean θ, balance) goes to the estimator;
   until `codexPriceMinSamples` the prior is used.
6. A law is admissible if every delta is inside `[L, U]` and `Cost = p·δ ≤ codexFreeBudget`; the same check runs again on `TryInvest`.
7. `ColonyLegislator.Tick` runs at window close: per window it compares `ColonyState.Score`, proposes a Rademacher perturbation, invests while the trend is positive,
   otherwise tries the mirrored perturbation once.
8. Save: world checkpoint hook writes `WorldState.codex`; on load `Restore` validates and θ is recomputed by the first `Step`. A missing or invalid block loads an empty codex.

## Laws panel

- `Assets/Scripts/EntitySystem/AI/Codex/CodexReading.cs` reads public records in id order, the applied multipliers, limits, prices and the owner's eligible colony.
- `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Codex.cs` serves owner reads while open. A replica expires stale data and rejects packets from earlier openings.
- `Assets/Scripts/UI/Laws/LawsView.cs` converts signed percentages and log deltas. The effective value includes temporary changes. SeasonAmplitude has no field in ApplyVariance.
- `Assets/Scripts/UI/Laws/LawPayment.cs` captures the reviewed action once. The panel calls the service only in solo play and sends colony offers through the market RPC.
- `Assets/Scripts/EntitySystem/AI/Codex/CodexSession.cs` separates read openings from payment serials and rejects duplicate paid requests.
- A lobby receipt belongs to the requesting owner across window close, ends on despawn and never triggers a retry.
- Tests in `Assets/Tests/EditMode/CodexReadingTests.cs` and `Assets/Tests/EditMode/LawsViewTests.cs`. Window preferences in `docs/map/view-ui.md`.

## Perturbation schedule
`SimulationRules.PerturbationSchedule` (`PerturbationEntry`: `startTime`, `duration`, `axis`, `multiplier`;
empty by default) is applied inside `WorldCodexService.Step`, the same window-open path as the laws:
`UpdatePerturbation` sums `log(multiplier)` of the entries active at `SimulationClock.Time` per axis, `Reaggregate` applies `exp(θ + perturbation)` through `SimulationRules.ApplyLaws`.
Entries with a non-positive or non-finite multiplier or an unknown axis are ignored.
The perturbation is not part of `Theta`, of the laws or of the price estimate.
`WorldCodexService.PerturbationActive` is the number of active entries (log column `perturbation_active`).

## Invariants
- The frame never changes inside a tick window: `Step` is the only writer of the law-applied rules and runs at window open.
- Spent energy leaves the investor and appears once in `EnergyFlows.Codex`; a refused call changes neither energy nor laws.
- Bounds, `codexMaxDeltaPerAxis` and `codexFreeBudget` are read from rules and no law can change them.
- Players and creatures use the same methods; only `CodexAuthor` differs.
- However one author splits an energy total over calls or laws, the support it buys in one push is at most that of one call.
- `EnergySamplingRequired` is true while any law exists, so prices cost nothing in a world without laws.

## Hot paths
None. `Step` allocates nothing after warm-up; `Capture` and `Restore` allocate and run on save and load.
