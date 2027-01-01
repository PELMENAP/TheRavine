# Simulation log: column dictionary

The file is `simulation_log_<yyyyMMdd_HHmmss>.csv` in `Application.persistentDataPath/NeuralModels/` (`NeuralModelStorage.BaseDirectory`). It is written by `Assets/Scripts/EntitySystem/AI/Debug/SimulationLog.cs`.

## When rows are written

- Logging is off by default. Turn it on with `SimulationRules.simulationLogEnabled`. The interval is `simulationLogIntervalSeconds` (default 10 s, at least 1 s).
- Only the authority instance writes, because `EntityManager.Update` returns early elsewhere.
- The first sample fires when the simulation starts. Each sample writes one `world` row, then one `colony` row for every colony with `MemberCount > 0`. The wild (predator) colony is included.
- Counter columns are **window deltas**: the cumulative `ColonyStats` counter now, minus its value at the previous sample. The first sample's window starts at zero, so it includes the initial spawns.
- The window length is the difference of `time_s` between two consecutive samples of the same scope. It equals `simulationLogIntervalSeconds`, up to frame granularity.
- The `world` row sums the deltas of **all** colonies, including colonies that have no members now. Snapshot columns (`mean_fill`, `rest_at_nest_share`, `storage_share`) are member-weighted means over colonies with members.
- Numbers use the invariant culture; floats use format `G6`. World-only columns are empty in colony rows.

## Columns

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `time_s` | both | s | `SimulationClock.TimeD` at the sample |
| `season` | both | −1…1 | `SeasonClock.Value(time)` |
| `winter` | both | 0/1 | `SeasonClock.IsWinter(time)` |
| `scope` | both | text | `world` or `colony` |
| `colony_id` | both | id | `ColonyState.ColonyId`; `-1` for the world row |
| `alive` | both | creatures | world: `EntityManager.Entities.Count`; colony: `MemberCount`. A snapshot, not a delta |
| `born` | both | creatures | Δ `ColonyStats.Born` (every spawn, including initial, reseed and predator spawns) |
| `died` | both | creatures | Δ `ColonyStats.Died` |
| `deaths_killed` | both | creatures | Δ `DeathsByCause[Killed]` |
| `deaths_starved` | both | creatures | Δ `DeathsByCause[Starved]` |
| `deaths_virus` | both | creatures | Δ `DeathsByCause[Virus]` |
| `deaths_toxic` | both | creatures | Δ `DeathsByCause[Toxic]` |
| `deaths_age` | both | creatures | Δ `DeathsByCause[Age]` |
| `deaths_burn` | both | creatures | Δ `DeathsByCause[Burn]` |
| `deaths_wind` | both | creatures | Δ `DeathsByCause[Wind]` |
| `deaths_lightning` | both | creatures | Δ `DeathsByCause[Lightning]` |
| `mean_lifespan_s` | both | s | Δ `LifespanSum` / Δ `Died` over the window; 0 when nobody died |
| `<action>_started` | both | commands | Δ `ActionsStarted[action]`, counted in `EntityCommandRunner.Start` |
| `<action>_completed` | both | commands | Δ `ActionsCompleted[action]`, counted in `EntityCommandRunner.Finish` with status `Completed` |
| `<action>_failed` | both | commands | Δ `ActionsFailed[action]`, counted in `EntityCommandRunner.Finish` with status `Failed` |
| `plans_started` | both | plans | Δ of the sum over plan kinds of `PlansStarted`. **Counted when a plan ends** (`PlanRunner.cs:175`), so it is "plans ended in the window" |
| `plans_completed` | both | plans | Δ of the sum over plan kinds of `PlansCompleted`: plans that ended with status `Completed` |
| `brain_share` | both | 0…1 | Δ `CommandsBySource[Brain]` / Δ of all `CommandsBySource`; 0 when no command started |
| `instinct_share` | both | 0…1 | Δ `CommandsBySource[Instinct]` / Δ of all `CommandsBySource` |
| `plan_share` | both | 0…1 | Δ `CommandsBySource[Plan]` / Δ of all `CommandsBySource` |
| `relocations` | both | moves | Δ `ColonyStats.Relocations`, counted in `ColonyState.Relocate` |
| `attacks_own` | both | strikes | Δ `Attacks[Own]` (victim of the same colony) |
| `attacks_foreign` | both | strikes | Δ `Attacks[Foreign]` |
| `attacks_player` | both | strikes | Δ `Attacks[Player]` |
| `foreign_harm_ticks` | both | ticks | Δ `ForeignHarmTicks`: agent ticks in which the nearest foreign creature lost HP |
| `warmth_draw_ticks` | both | ticks | Δ `WarmthDrawTicks`: agent ticks in which a creature paid basal drain from warmth |
| `mean_fill` | both | 0…1 | snapshot of `ColonyStats.MeanFill` (mean stomach fill at the last nest tick); world: member-weighted mean |
| `rest_at_nest_share` | both | 0…1 | snapshot of `RestAtNestShare`; world: member-weighted mean |
| `storage_share` | both | 0…1 | snapshot of `StorageShare` (nest storage / `NestStorageNorm`); world: member-weighted mean |
| `ledger_residual` | world | energy | Δ `EnergyLedger.ResidualSum` over the window: the sum of per-sample residuals |
| `fitness_p10` | world | fitness | `EvolutionService.FitnessP10` at the last fitness update |
| `fitness_p50` | world | fitness | `EvolutionService.FitnessP50` |
| `fitness_p90` | world | fitness | `EvolutionService.FitnessP90` |
| `fitness_max` | world | fitness | `EvolutionService.FitnessMax` |
| `fitness_outliers` | world | creatures | `EvolutionService.FitnessOutliers`: fitness above `median + OutlierSigma · spread` |
| `avg_fitness` | world | fitness | `EvolutionService.AvgFitness` |
| `avg_entropy` | world | nats | `EvolutionService.AvgEntropy`, mean coordinator policy entropy |

`<action>` is every `EntityAction` name in enum order, in snake case: `idle`, `move_to`, `attack`, `eat`, `reproduce`, `signal`, `rest`, `give`, `take`, `put`, `move_nest`. That makes 33 columns for started, completed and failed; the interrupted columns follow in the same order. The header is built by `SimulationLog.BuildHeader`.

## Success metrics

All ratios are computed inside one window, from the deltas of one row.

| Metric | Formula |
|---|---|
| eat success rate | `eat_completed / eat_started` |
| action success rate (any action) | `<action>_completed / <action>_started` |
| action failure rate | `<action>_failed / <action>_started` |
| plan completion rate | `plans_completed / plans_started` |
| idle share | `idle_started / Σ <action>_started` |
| share of an action | `<action>_started / Σ <action>_started` |
| deaths per minute | `died / window length × 60` |
| death cause share | `deaths_<cause> / died` |
| births per minute | `born / window length × 60` |
| net growth | `born − died` |
| attacks on own colony share | `attacks_own / (attacks_own + attacks_foreign + attacks_player)` |
| decision source mix | `brain_share`, `instinct_share`, `plan_share` (they sum to 1 when any command started) |

### Notes on reading the metrics

- A command started near the end of a window can finish in the next one, so per window `completed + failed` can differ from `started`.
- Interrupted commands are counted in `ColonyStats.ActionsInterrupted` but have no column. The remainder `started − completed − failed` approximates interrupted plus still running.
- A command abandoned because its creature was destroyed (`EntityCommandRunner.Abandon`) is not counted as any outcome.
- `plans_started` counts plans when they end, so the plan completion rate has no lag between numerator and denominator.

## Columns added in revision 2

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `<action>_interrupted` | both | commands | Δ `ColonyStats.ActionsInterrupted[action]`, one per action in enum order, after `<action>_failed`. A command that is cancelled by a higher-priority reflex, a plan change or a watchdog ends here. Started = completed + failed + interrupted + still running at the sample |
| `night` | both | 0/1 | `CreatureCore.IsNightPhase(DayPhase, RulesFrame)` at the sample time. A snapshot, not a window share |
| `ledger_residual` | world | energy | Δ of `EnergyLedger.ResidualSum` over the window. Non-zero means energy that the flows do not explain |
| `flow_<name>` | world | energy | Sum over the log window from `EnergyLedger.Window`: every ecology sample (`EcologyTickInterval`) adds its `Last` into `Window`, the log resets it after the world row. One column per `EnergyFlows` field in declaration order (`flow_food_spawn` … `flow_metabolism_credit`) |
| `flow_inflow`, `flow_outflow` | world | energy | `EnergyFlows.Inflow` and `EnergyFlows.Outflow` of `EnergyLedger.Window`, summed over the log window |
| `stock_entities` | world | energy | Snapshot of `EnergyLedger.StockEntities`: body energy of living creatures, since revision 37 with the food in their hands |
| `stock_nest` | world | energy | Snapshot of `EnergyLedger.StockNest`: nest storage of all colonies |
| `stock_food` | world | energy | Snapshot of `EnergyLedger.StockFood`: energy of food chunks. This is the food supply the creatures can reach |
| `stock_corpses` | world | energy | Snapshot of `EnergyLedger.StockCorpses` |
| `stock_soil` | world | energy | Snapshot of `EnergyLedger.StockSoil` |
| `stock_warmth` | world | energy | Snapshot of `EnergyLedger.StockWarmth` |
| `stock_total` | world | energy | Snapshot of `EnergyLedger.Stock`, the sum of the six stocks above |

Metrics added with these columns:

| Metric | Formula |
|---|---|
| interrupted share of an action | `<action>_interrupted / <action>_started` |
| food per creature in stock | `stock_food / alive` (world row) |
| energy residual share | `ledger_residual / flow_outflow` (world row) |
| unexplained growth share | `(stock_total − stock_total_prev − flow_inflow + flow_outflow) / flow_outflow` (world row) |

## Columns added in revision 3

The four columns are appended at the end of every row, after `stock_total`, so no earlier column changes position. They are written in both scopes: in colony rows they follow the empty world-only columns.

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `attack_fail_no_target` | both | commands | Δ `ColonyStats.AttackFailNoTarget`: the attack began without a valid hunt target (`AttackCommand.OnBegin`) |
| `attack_fail_target_lost` | both | commands | Δ `ColonyStats.AttackFailTargetLost`: the target became invalid during the command (outside the lurk check below), or was invalid at the strike |
| `attack_fail_low_energy` | both | commands | Δ `ColonyStats.AttackFailLowEnergy`: energy below the chase budget at the start (`AttackCommand.EnergyBudget`), or below `AttackEnergyCost` at the strike |
| `attack_fail_lurk_timeout` | both | commands | Δ `ColonyStats.AttackFailLurkTimeout`: the ambush lurk ended in failure because the target left `DetectionRadius` before the trigger distance was reached. A lurk that times out (`AmbushMaxHold` × patience) with the target still in range completes and is not counted in any failure column |

Every `Failed` status of `AttackCommand` records exactly one of the four reasons, so per window `attack_fail_no_target + attack_fail_target_lost + attack_fail_low_energy + attack_fail_lurk_timeout = attack_failed`, up to commands that straddle a window boundary.

## Columns added in revision 4

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `<action>_started_brain`, `<action>_started_instinct`, `<action>_started_plan` | both | commands | Δ `ColonyStats.ActionsStartedBySource[action × CommandSource.Count + source]`, counted in `EntityCommandRunner.Start`. Actions, in column order: `move_to`, `attack`, `eat`, `rest`, `signal`, `take`, `put`. The block of 21 columns follows `attack_fail_lurk_timeout` |

The three columns of an action sum to `<action>_started` in the same window.

| Metric | Formula |
|---|---|
| attack failure reason share | `attack_fail_<reason> / attack_failed` |

## Columns added in revision 5

The seven columns are appended at the end of every row, after the last `plan_<name>_completed` column, so no earlier column changes position. They are written in both scopes.

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `eat_fail_no_food` | both | commands | Δ `ColonyStats.EatFails[NoFood]`: `EatCommand.OnBegin` found no food within `EatRange` and no nest food to eat |
| `eat_fail_claim` | both | commands | Δ `EatFails[Claim]`: `TryClaim` refused the cached cell (another creature took it first) and the one retry on the next nearest food within `EatRange` also found nothing or was refused. Finishes with the neutral failure reward (0), not `FailureReward` |
| `eat_fail_empty` | both | commands | Δ `EatFails[Empty]`: the portion to eat was zero (`StartEating`) |
| `eat_fail_large_no_partner` | both | commands | Δ `EatFails[LargeNoPartner]`: large food was claimed, no partner arrived within `LargeFoodWindow` |
| `take_fail_no_food` | both | commands | Δ `TakeFails[NoFood]`: `TakeCommand` found no cached food within `EatRange` |
| `take_fail_kind` | both | commands | Δ `TakeFails[Kind]`: the food kind cannot be taken (large food, or the cell has no kind any more), or the targeted portable object was out of reach, removed or no longer eligible |
| `take_fail_claim` | both | commands | Δ `TakeFails[Claim]`: `TryClaim` refused the cell (neutral failure reward), or the claim gave zero energy (`FailureReward`) |

Every `Failed` status of `EatCommand` records exactly one of its four reasons and every `Failed` status of `TakeCommand` exactly one of its three, so per window `Σ eat_fail_<reason> = eat_failed` and `Σ take_fail_<reason> = take_failed`, up to commands that straddle a window boundary.

| Metric | Formula |
|---|---|
| eat failure reason share | `eat_fail_<reason> / eat_failed` |
| take failure reason share | `take_fail_<reason> / take_failed` |

## Columns added in revision 6

The three columns are appended at the end of every row, after `take_fail_claim`, so no earlier column changes position. They are written in both scopes. The ten gradient columns follow them only when `SimulationRules.gradientConflictEnabled` is on at the moment the file is opened.

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `arm` | colony | text | `ColonyArms.Name(ColonyState.Arm)`: `control`, `speech_muted`, `speech_shuffled`, `null_policy` or another arm of `ColonyArms` (`skill_blind`, `knowledge_blind` among them). Drawn once at colony creation from `armSpeechMutedFraction`, `armSpeechShuffledFraction`, `armNullPolicyFraction` (all 0 by default). The wild colony is `control`. Empty in the world row |
| `crossover` | colony | text | `uniform` or `linked`: the reproduction mode of the colony (`CrossoverModes.Name(ColonyState.Crossover)`). Drawn once at colony creation, independently of `arm`, with chance `linkedCrossoverFraction` (0.5 by default); the wild colony is `uniform`. A restored colony keeps its saved mode. Empty in the world row |
| `recombination_rate` | colony | 0.02…0.5 | Mean of the gene `RecombinationRate` over the living members (`EvolutionService.MeanGene`). Empty in the world row and when the colony has no member |
| `speech_mi_bits` | both | bits | Mutual information between the speaker's `SpeechContextBits` context (64 values) and the emitted token, from the window's context×token count table of the colony (one sample per token slot of every non-reflex utterance, counted in `SpeechBus.ApplyArm` before mute or shuffle changes it). Plug-in estimate minus the Miller–Madow term `(Kc−1)(Kt−1)/(2N ln 2)` (Kc, Kt: used contexts and tokens), clamped at 0; 0 for an empty table. World row: the sum of the colony tables |
| `listener_shift` | both | 0…1 | Total variation distance `½ Σ |P(action | fresh token) − P(action | no token)|` over the actions started by agents of the colony in the window. "Fresh token" is `SpeechComponent.HasLoudest` at the moment the command starts (`EntityCommandRunner.Start`, every source); 0 when either side has no sample. World row: the sum of the colony tables. In a `speech_muted` colony the colony's own speech never arrives, so it measures only what other colonies' speech does |
| `grad_cos_<a>_<b>` | world | −1…1 | Only with `gradientConflictEnabled`. Cosine similarity of the summed executor gradients of caste `<a>` and caste `<b>` (`worker`, `soldier`, `scout`, `nurse`; pairs in the order worker–soldier, worker–scout, worker–nurse, soldier–scout, soldier–nurse, scout–nurse), taken over all four executors as one vector. Measured in one training application out of `gradientConflictInterval`; the world value is the mean over colonies measured since the previous row; empty when none was measured or a caste had no contribution |
| `grad_norm_<caste>` | world | gradient units | Only with `gradientConflictEnabled`. L2 norm of the caste's summed executor gradients (already scaled by the clip and the learning-rate multiplier of the ticket) divided by the caste's number of contributing tickets; same sampling and averaging as the cosines |

The split gradients are a diagnostic copy made in the train job; the applied update is the unchanged sum of all contributions. Adult agents are grouped by `Caste`; juveniles before `AssignCaste` and the wild colony are not in any group.

| Metric | Formula |
|---|---|
| speech sensitivity of a colony | `listener_shift` of a `control` colony against the same column of `speech_shuffled` and `null_policy` colonies |
| speech information against the zero model | `speech_mi_bits` of `control` against `speech_shuffled` (should be near 0 for the shuffled channel as listeners see it, but the column counts the speakers' intent, so it stays comparable to `control`) |

## Behavioural descriptor file

With `simulationLogEnabled` and `behaviourDescriptorsEnabled`, every `simulation_log_<stamp>.csv` sample is followed by one row per living agent in `behaviour_descriptors_<stamp>.csv` (same directory, same stamp). Counters are window counters of the agent: they start at spawn and are cleared at each sample. With the flag off nothing is allocated and no row is written.

| Column | Unit | Meaning and computation |
|---|---|---|
| `time_s` | s | `SimulationClock.TimeD` at the sample |
| `colony_id`, `arm` | id, text | `ColonyState.ColonyId`, `ColonyArms.Name(ColonyState.Arm)` |
| `caste` | text | `worker`, `soldier`, `scout`, `nurse`; `juvenile` before the caste is fixed or while `IsJuvenile`; `wild` for the predator colony |
| `age_s` | s | `EntityModel.TimeAlive` |
| `<action>_share` | 0…1 | commands of this action started in the window / all commands started (all sources); 0 when none started. One column per `EntityAction` in enum order |
| `goal_<goal>_share` | 0…1 | share of the started commands by `Brain.Context.CurrentGoal` at the start (`survive`, `hunt`, `forage`, `social`) |
| `distance` | cells | path length: sum of the distances between consecutive cycle positions (`RunCycleTail`) in the window; the first cycle after spawn adds 0 |
| `speech_rate` | 1/s | utterances emitted in the window / `min(window length, age)` |
| `attacks` | strikes | `FitnessEvent.DamageDealt` events in the window |
| `food_eaten` | bites | `FitnessEvent.FoodEaten` events in the window |
| `energy_surplus` | 0…1 | `SharedHierarchicalBrain.EnergySurplus(En / MaxEnergy, CuriosityEnergyFloor)` at the sample |

Since revision 12 `agent_id` (`EntityModel.EntityId`) is the second column, after `time_s`: a descriptor row joins `life_log_<stamp>.csv` on `agent_id`.

## Offline analysis

`python3 tools/simlog_analyze.py simulation_log_<stamp>.csv [behaviour_descriptors_<stamp>.csv]` (standard library and numpy). Per arm it prints the population curve (sum of `alive` of the arm's colonies), births, deaths, mean lifespan, entropy of the action mix (bits, from the summed `<action>_started`), `brain_share`, mean `speech_mi_bits` and `listener_shift`, and the mean gradient-conflict columns of the world rows. With the descriptor file it z-scores the behavioural columns (`log1p` of `distance`, `attacks`, `food_eaten`; wild rows dropped unless `--include-wild`), runs k-means (k-means++ start, 5 restarts) for k = 2…8 on each arm with the silhouette score, prints the silhouette difference to the `null_policy` arm at each k, and then clusters all arms together at the k with the best mean silhouette and prints each arm's cluster mix with its total variation distance from the null arm. Silhouette uses at most `--max-rows` rows per arm (random sample, `--seed`).

## Columns added in revision 7 (stage 2 experiments)

Appended after `listener_shift` and before the optional `grad_*` columns, in this order; written in both scopes (colony rows leave the saturation columns empty).

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `h_saturated_<arm>` | world | 0…1 | One column per arm name in enum order (`control`, `speech_muted`, `speech_shuffled`, `null_policy`, `bounded_ltc`, `progress_novelty`, `orthogonal_reservoir`, `neuron_recycling`, `skill_blind`, `knowledge_blind`). Share of hidden states `h` of the coordinator and the four executors with `|h| > 0.95`, over all living agents of colonies of that arm, at the sample (`PerceptronContext.CountSaturated`). Empty when the arm has no agent. In `bounded_ltc` colonies `|h| ≤ 1` always |
| `predisposition_dist` | both | distance | Mean Euclidean distance between the inherited predisposition vectors of colony members: all pairs of at most 64 members taken at an even stride (`EvolutionService.MeanPredispositionDistance`); world row: member-weighted mean over colonies with at least 2 members |

The descriptor file gets `predisposition_0 … predisposition_<PredispositionSize−1>` after `energy_surplus`. `tools/simlog_analyze.py` prints `h_sat` and `pre_dist` per arm, and, with the descriptor file, the correlation ratio η² of each predisposition dimension on the shared cluster label (pooled and per arm) and its strongest Pearson correlation with a behavioural feature.

## Columns added in revision 8 (stage 3: evolutionary dynamics)

The columns are the last ones of every row, after the optional `grad_*` columns, in the order below. World-only columns are empty in colony rows and the other way round.

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `colony_lr`, `colony_grad_norm`, `colony_entropy_reg` | colony | — | `ColonyState.Genome`: `BaseLearningRate`, `MaxGradientNorm`, `EntropyRegularization` that train the colony's shared brain. Empty in the world row |
| `perturbation_active` | both | entries | `WorldCodexService.PerturbationActive` at the sample: schedule entries whose window contains the time |
| `is_wild` | colony | 0/1 | `ColonyState.IsWild`; empty in the world row |
| `strike_success` | both | 0…1 | (Δ `Attacks[Foreign]` + Δ `Attacks[Player]`) / Δ `attack_started` of the row; empty when no attack started. In the wild colony row it is the predators' success |
| `escape_rate` | both | 0…1 | (Δ `attack_fail_target_lost` + Δ `attack_fail_lurk_timeout`) / Δ `attack_started`: attack commands that ended because the target was lost or left the detection radius; empty when no attack started |
| `gene_speed_mean`, `gene_detect_mean` | colony | multiplier | Mean `MoveSpeedMul` and `DetectionRadiusMul` genes of the colony's living agents at the sample |
| `virus_strains`, `virus_lineages` | world | count | Distinct `StrainId` and `LineageId` of non-endogenous segments over the hosts in `EntityManager.Entities` (`VirologyCensus`) |
| `virus_strains_new`, `virus_strains_lost` | world | count | Strains present now and not at the previous sample, and the reverse |
| `virus_dominant_strain` | world | id | `StrainId` carried by the most hosts (lowest id on a tie); 0 when none |
| `virus_dominant_prevalence` | world | 0…1 | Hosts carrying the dominant strain / hosts |
| `virus_immune_dominant_share` | world | 0…1 | Hosts for which `VirologyComponent.IsImmune(signature of the dominant strain)` / hosts |
| `virus_mean_integrity` | world | 0…1 | Mean `Segment.Integrity` of non-endogenous segments |
| `virus_infections`, `virus_recoveries`, `virus_infections_blocked` | world | count | Window deltas of `VirologyEvents`: viral segments inserted, hosts left without a viral segment by an excision, insertions refused by immunity |

## Life log

With `lifeLogEnabled` the file `life_log_<yyyyMMdd_HHmmss>.csv` has one row per event: `event` (`birth` or `death`), `time_s`, `agent_id` (`EntityModel.EntityId`), `parent_id` and `mate_id` (births from reproduction; empty for founders, reseeds and predator spawns), `colony_id`, `cause` (`DeathCause` on death), `age_s` (death), then one column per gene of `GeneticParameters` except the three colony learning genes, including `Predisposition0…2` and, since revision 39, `Obedience` and `HandleBias`; gene columns are filled in birth rows only. The descriptor cluster of an agent is not in the file: clusters are computed offline from `behaviour_descriptors_<stamp>.csv`.

## Offline analysis of stage 3

`python3 tools/simlog_analyze.py simulation_log.csv [descriptors.csv] [--life life_log.csv]` prints, in addition to the earlier sections:

- predator–prey: lagged cross-correlation `corr(a[t], b[t+lag])`, lags ±`--max-lag` samples, of the predators' `strike_success` with `escape_rate` and with the civil colonies' `deaths_killed` per member, and the slope per 1000 s of the predator and prey trait means (prey is the member-weighted mean of civil colonies); both slopes positive marks an arms race;
- virus–immune: the lagged correlation of `virus_immune_dominant_share` with `virus_dominant_prevalence`, strain turnover (share of consecutive samples in which the dominant strain changed, mean dominant tenure, mean `(new + lost) / alive`);
- perturbation: for each window with `perturbation_active > 0`, the recovery time after the window end of each colony's population and of the world `avg_fitness` to stay within `--band` of the mean of the `--pre-window` samples before the shock for `--hold` samples, medians per arm; "not recovered" when it never does;
- Bedau–Packard (with `--life`): gene values are cut into `--bins` equal bins between their observed minimum and maximum, a component is a (gene, bin) pair; on a grid of `--life-steps` times the activity of a present component grows by one per step, `new activity` counts components whose activity first exceeds `--activity-threshold`, diversity is the number of present components, and the abundance-weighted activity adds the share of living agents carrying the component. The neutral shadow replays the same births and deaths of the same agent slots by colony, but every newborn with a known parent copies a random living agent of its colony and re-draws each gene bin with the per-gene rate at which real children differ from their parents. Real and shadow are printed side by side.

## Training, reproduction, codex and interactions

- `civil_alive` and `civil_limit` give the world population and cap. `brain_origin` and `wide_social` describe the current brain of each colony.
- `train_coord` and `train_<goal>` count actual training steps in the window. The colony total continues across brain replacements.
- `birth_fail_*` counts rejected spawn requests; `birth_fail_no_consent` counts requests where no neighbour was courting with enough energy (`mateConsentEnabled`). `flow_birth_transfer` is the internal transfer, excluded from inflow and outflow. `flow_reproduce` is the energy cost that remains after the transfer. In legacy mode the full debit and initial child inflow are reported separately.
- `codex_nest_stock` and `codex_nest_threshold` are civil colony values. World columns `codex_law_count`, `codex_price_windows` and `codex_multiplier_*` are snapshots. `codex_proposals`, `codex_accepted`, `codex_refused_*` and `flow_codex` are window totals. Proposal counters include terminal and colony calls. Effective multipliers include active scheduled perturbations.
- `interaction_*` counts positive gifts, groomings, utterances, new marks, threats and cargo deliveries, with separate feed and groom refusal reasons. Gift and delivery energy are totals. Divide `interaction_delivery_seconds` by `interaction_delivered` for mean food carry duration.
- `interaction_rare_action_*` reports direct brain commands selected by the rare branch and their command rewards. Started and completed describe commands, not the full plan.
- `interaction_objects_taken` and `interaction_objects_placed` count portable fuel stacks picked up and deposited. `interaction_object_delivery_energy` measures heat released in the nest. `flow_fuel_heat` includes any fuel released at death when a stack cannot be placed on the map.

For a birth comparison, use matching worlds with `reproductionTransferEnabled` on and off, and enable `lifeLogEnabled`. Keep the same population cap. For exploration, set `rareActionChance` in the rules asset. A value of 0.05 gives up to 5% additional selection probability at full energy; the chance falls to zero at `curiosityEnergyFloor`. Selection frequencies are tracked per plan and only use opportunities where a verb is in the current mask.

For an architecture comparison, set `wideSocialExecutor` in the rules asset. Its Social widths are 96, 48 and 48. Set `useSavedBrain` off in EntityManager for a fresh start. Compare the two profiles at equal `train_social` totals, including task metrics, survival, and agent tick time. Wide model filenames include `_wide_social`; they cannot be loaded by the standard profile.

## Columns added in revision 9 (stage 0: baseline telemetry)

The thirteen columns are the last ones of every row, after the `interaction_*` columns, in the order below. "Window" columns are sums or ratios over the interval since the previous sample of the same scope; "snapshot" columns are read at the sample. World-only columns are empty in colony rows.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `tick_ms_mean` | world | ms | window | Mean wall time of one `EntityManager.TickAgents` call, one sample per frame after the tick loop has started (`SimulationLog.NoteTick`, timed in `EntityManager.Update` around the call, only while the log exists). Frames in which the window budget lets no agent tick are included, so the value is per frame, not per agent batch. Empty when no frame was timed |
| `tick_ms_p95` | world | ms | window | 95th percentile of the same samples from a 0.1 ms histogram (0…100 ms, the last bin collects the rest); the value is the upper edge of the bin, so the resolution is 0.1 ms |
| `gc_alloc_bytes` | world | bytes | window | `GC.GetAllocatedBytesForCurrentThread` difference over the window: main-thread allocation (not net heap growth, not worker threads). The allocation of the log's own sample is excluded: the counter is re-read after the rows are written |
| `stress_mean` | both | 0…1, dimensionless | snapshot | Mean `EntityModel.Stress` of the living agents of the colony; world: civil colonies only (the wild colony is excluded). Empty with no agents |
| `stress_p90` | both | 0…1, dimensionless | snapshot | 90th percentile of `Stress` from a 100-bin histogram, upper edge of the bin (resolution 0.01) |
| `stress_high_share` | both | 0…1 | snapshot | Share of agents with `Stress >= SimulationRules.stressHighThreshold` (default 0.6) |
| `social_action_share` | both | 0…1 | window | Δ `give_started` / Σ Δ `<action>_started` of the row; empty when no command started |
| `delivery_energy_per_agent_min` | both | energy per agent per minute | window | Δ `interaction_delivered_energy` / agents / window length in minutes. Agents: colony row `MemberCount`, world row the civil population at the sample. The window length is the difference of sample times (the first window starts at 0). Empty when there are no agents |
| `starvation_death_share` | both | 0…1 | window | Δ `deaths_starved` / Δ `died`; empty when nobody died |
| `population_capped` | both | 0/1 | window | 1 when Δ `birth_fail_capacity` is above 0: at least one spawn request was refused in the window because the population cap (`maxPopulation`, or the slot capacity, or the predator count for the wild colony) left no free slot |
| `anomaly_transfer_loops` | world | loops | window | A transfer A→B followed by transfers B→A within `anomalyLoopWindow` seconds whose amounts add up to at least the first one (net transfer A→B not positive). Fed by `GiveCommand` (energy actually ingested by the receiver) through `AnomalyDetector.NoteTransfer`; each return amount cancels the open transfers of the opposite direction, newest first, and one cancelled transfer counts once |
| `anomaly_relief_farm` | world | pairs | window | Ordered pairs whose accumulated relief (`AnomalyDetector.NoteRelief`) in the window exceeded `anomalyReliefPairThreshold`; a pair counts once per window. |
| `anomaly_vote_concentration` | world | 1/n…1, dimensionless | snapshot | Mean over living laws of the Herfindahl index `Σ s²` of the authors' shares `s` of the energy invested in the law (proposal cost plus `TryInvest`, recorded by `WorldCodexService.Anomalies`). Laws with less than `anomalyMinInvestment` in total are skipped; empty without laws. Only investments recorded since startup are counted |

The anomaly counters only count: they never block a transfer, relief or vote. Their tables are preallocated with `anomalyPairCapacity` entries; entries beyond it are dropped (`AnomalyDetector.DroppedPairs`, `DroppedVotes`).

Reading a stall: `population_capped = 1` with a low `starvation_death_share`, low `hungry_share` and non-zero `birth_fail_capacity` is a cap stall; `population_capped = 0` with a high `starvation_death_share`, high `hungry_share` and low `stock_food` per creature is a food shortage.

## Run file

When the log is opened (first sample), `run_<yyyyMMdd_HHmmss>.json` is written next to `simulation_log_<same stamp>.csv`. Fields: `stamp`, `scenario` (`ExperimentScenario` asset name, `none` without one), `rules` (name of the active `SimulationRules` asset, so runs with `--rules` variants can be told apart), `flags` (the ten system flags and signal masks of `SimulationRules` as `name=0/1`), `time_s`, `season_value` (−1…1), `season_phase` (0…1 of `seasonPeriod`), `winter`, `brain_origin` (`fresh`, `loaded`, `mixed` or `none` over the civil colonies; per colony the raw `ColonyState.BrainOrigin`), and `colonies`: `colony_id`, `wild`, `nest_x`, `nest_z`, `arm`, `brain_origin` and, for civil colonies of a scenario, the food modifier of that colony (`food_multiplier`, `food_radius`, `food_start_s`, `food_active_s`, `food_inactive_s`).

## Columns added in revision 10 (stage 1a: stress)

The six columns follow `anomaly_vote_concentration`. Window columns are deltas of `ColonyStats` since the previous sample; the world row sums all colonies, the wild colony included.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `stress_src_hunger`, `stress_src_cold`, `stress_src_lonely`, `stress_src_task`, `stress_src_threat` | both | stress units (dimensionless, sum of 0..1 increments) | window | Stress actually added to creatures by the source, summed over creatures: after saturation at 1, so a creature at 1 adds 0. `threat` is every older source (startle, fire, outnumbered, foreign harm, kin death, leader succession). The five columns add up to the total stress added in the window, without the sources `Contagion` and `Will`. `hunger`, `cold`, `lonely` and `task` are 0 while `stressSourcesEnabled` is off |
| `stress_high_time_share` | both | 0…1 | window | Creature-seconds at `StressLevel` 2 / creature-seconds measured. Measured once per cycle while `stressSourcesEnabled` is on; empty otherwise |

## Columns added in revision 11 (stage 1b: social relief)

The nine columns follow `stress_high_time_share`. Window columns are deltas of `ColonyStats` counters; the world row sums all colonies. All are 0 for the relief kinds that are switched off, so a run with `socialReliefEnabled` off and one with it on can be compared column by column at the same `maxPopulation`.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `relief_comfort`, `relief_feed`, `relief_rest` | both | stress units (dimensionless) | window | Stress removed by comfort (partner and giver), by feeding (receiver and giver) and by joint rest. 0 with `socialReliefEnabled` off |
| `relief_nest` | both | stress units | window | Extra stress decay at the nest over the ordinary `stressTau`; it exists whatever the flags |
| `comfort_started`, `comfort_completed` | both | commands | window | `Give` commands that began the comfort branch, and those that reached the end with the partner alive and in range |
| `give_reciprocal_share` | both | 0…1 | window | Transfers counted as reciprocal (same pair, opposite direction, within `helpReciprocalWindow`) / all transfers with a positive amount; empty with no transfer. Counted with the help log on or off |
| `help_balance_asym` | both | energy | snapshot | Mean of `|balance|` over all help-log entries of the living agents of the colony, each balance decayed to the sample time; empty without a help log |
| `flow_social` | world | energy | window | `EnergyLedger.Window.Social`: comfort energy cost plus the transfer loss (`giveTransferLoss`); also part of `flow_outflow` |


## Columns added in revision 12 (stage 4: lineage and composition)

The fourteen columns are the last ones of every row, after `flow_social`, in the order below. `brain_donor` and the caste shares are empty in the world row.

| Column | Scope | Unit | Meaning and computation |
|---|---|---|---|
| `brain_donor` | colony | colony id | `ColonyState.BrainDonorId`: id of the colony whose brain was copied at the last brain replacement of this colony (`ColonyPopulation.ReseedColony`, every reseed mode). Empty for a fresh brain, a brain loaded from the colony's own file and a `fallback` load (a copy of the shared model file, not of a colony). It stays until the next replacement |
| `caste_worker_share`, `caste_soldier_share`, `caste_scout_share`, `caste_nurse_share` | colony | 0…1 | `ColonyState.CasteCounts[caste]` / sum of the four counts at the sample: adult members only; juveniles and the wild colony are not counted. Empty when the colony has no adult with a fixed caste |

| `goal_survive_started`, `goal_hunt_started`, `goal_forage_started`, `goal_social_started` | both | commands | Δ `ColonyStats.GoalsStarted[goal]`: commands started in the window by `Brain.Context.CurrentGoal` at the start (all sources), counted in `EntityModel.NoteCommandStart`. Follow the caste shares. World row: sum over all colonies |
| `guests_alive` | colony | creatures | snapshot | `ColonyState.GuestCount`: living members of this colony that came from another colony by a transplant and still decide with the brain of their origin colony. Empty in the world row |
| `guest_deaths` | both | creatures | window | Δ `ColonyStats.GuestDeaths`: deaths of guests of this colony. Also counted in `died` and the `deaths_*` columns |
| `guest_mean_lifespan_s` | both | s | window | Δ `GuestLifespanSum` / Δ `guest_deaths`; 0 when no guest died. Also counted in `mean_lifespan_s` |
| `guest_interactions_failed` | both | commands | window | Δ `GuestFailed`: commands of guests that ended with status `Failed`, any action. Also counted in `<action>_failed` |

The four guest columns follow the goal columns. The guest values are included in the colony's own totals, so the residents' values are the difference: residents' deaths = `died − guest_deaths`; residents' mean lifespan = `(mean_lifespan_s · died − guest_mean_lifespan_s · guest_deaths) / (died − guest_deaths)`; residents' failed commands = `Σ <action>_failed − guest_interactions_failed`. A guest is a member of the colony it was moved to (membership, nest, food, caste bucket, speech colony, skill graph) and decides with the brain of the colony it came from (`BrainComponent` keeps its own brain reference). It keeps the experiment arm of its origin colony. Guest status is not saved: a restored world has no guests.

`brain_origin` of the colony row is `fresh`, `saved` (the colony's own model file), `fallback` (a copy of the shared model file after the colony's own file was missing), `reseeded` (`CloneBest`) or `fission`; the modes `MutatedClone` and `Fresh` append `_mutated` and `_fresh`. `run_<stamp>.json` has `brain_donor` per colony and `brain_fallback_colonies`, the number of civil colonies that started from the shared file; the top-level `brain_origin` of the run file still reads `loaded` for `saved` and `fallback` together.

### Per-colony speech tables and brain distance (stage 4)

Both files are written at each sample next to `simulation_log_<stamp>.csv`, with the same stamp, only while `simulationLogEnabled` is on and their own flag is. Like the other logs they are append-only streams (an atomic replace cannot append); whole-file writes (`run_<stamp>.json`, the canvas PNG files) go through `AtomicFile`.

| File | Flag | Rows |
|---|---|---|
| `speech_tables_<stamp>.csv` | `colonySpeechTableEnabled` | One row per colony with members and at least one emitted token in the window: `time_s`, `colony_id`, `arm`, `tokens` (sum of the cells) and `cells`, the window's non-zero context×token counts of `ColonySpeechTables` as `context:token:count` joined by `;`. The table is the one behind `speech_mi_bits`: one count per token slot of every non-reflex utterance, taken from the true utterance before mute or shuffle |
| `brain_distance_<stamp>.csv` | `brainDistanceEnabled` | One row per pair `colony_a < colony_b` of civil colonies (at most `brainDistanceMaxColonies`, in registry order) per sample: `time_s`, `colony_a`, `colony_b`, `distance` = 1 − cosine similarity of the flattened executor weights (weights and tau entries of the four executors; biases and the reservoir are not included). Computed on the main thread at the log interval, off the tick; independent initialisations give a value near 1, a copy gives 0. A pair file is used instead of world columns because the number of pairs grows with the square of the colony count |

## Offline analysis of stage 4

`python3 tools/simlog_analyze.py simulation_log.csv [descriptors.csv] [--speech-tables speech_tables.csv] [--brain-distance brain_distance.csv] [--div-block N] [--div-min-count M]` prints, in addition to the earlier sections:

- inter-colony divergence of the action mix (`<action>_started`), the goal mix (`goal_<goal>_started`) and the token-given-context distribution (speech tables; per context the Jensen–Shannon divergence of the two colonies' token distributions, weighted by the mean share of the context in the two colonies, over contexts used by both). Samples are pooled into blocks of `--div-block` (default 1: the log's own windows); a block with fewer than `--div-min-count` events in either colony is skipped. Each modality prints the colony×colony matrix (bits, `*` marks a `null_policy` colony) and three references: the mean pair divergence of colonies that are not `null_policy`, the same colonies against themselves one block earlier (the noise reference: sampling noise plus drift) and against the `null_policy` colonies. The ratios pair / self-lag and pair / null_policy follow. A ratio pair / self-lag near 1 means colonies differ no more than one colony differs from itself between two blocks; the windows are finite samples, so every value includes a positive sampling bias that is equal in the pair and in the self-lag values;
- `--brain-distance`: mean pair distance at the first sample, the last sample and over the run, and the pair matrix of the last sample.

## Transplant schedule (stage 4)

`SimulationRules.transplantSchedule` is empty by default. Each entry `{time, fromColonyId, toColonyId, count}` runs once when `SimulationClock` reaches `time` (checked at the end of each tick window, `ColonyPopulation.TickTransplants`): `count` random adult residents (fixed caste, not juvenile, not already a guest) of the `from` colony are moved to the `to` colony by `ColonyPopulation.MoveMember` and placed near its nest. Their decisions come from the brain of the `from` colony. `transplantTrainGuests` (default off) decides whether guests train that brain: with it off their decision tickets are created trained, as in the `NullPolicy` arm (no critic update, no gradient, no novelty-predictor sample); with it on they train it like residents. The rule is read when a guest is moved.

Controls: an entry between two colonies that hold copies of one lineage (a colony and its reseed or fission clone, see `brain_donor`) is the same-lineage transplant; an entry between independent lineages is the foreign one. Compare the guest columns of the receiving colony with the residents' values (formulas above) in both cases. When the colony that owns a guest's brain is reseeded, its guests are re-pointed to the new brain.

## Behavioural motifs (stage 4)

With `simulationLogEnabled` and `motifTopK` above 0 (at most 32), every sample is followed by rows in `behaviour_motifs_<stamp>.csv` (same directory and stamp): `time_s`, `agent_id` (`EntityModel.EntityId`, joins `life_log`), `colony_id`, `motifs` = the agent's `motifTopK` most frequent motifs of the window as `id:count` joined by `;`, highest count first. Agents with no motif in the window have no row. With `motifTopK` 0 nothing is allocated and no row is written.

- A motif is an action trigram plus the coarse context at the start of the trigram. Every command started in `EntityCommandRunner.Start` (all sources) is one action. When an agent starts its third action in a row, `BehaviourMotifLog` counts `(first, second, third, bucket)`, where `bucket` is the context bucket recorded when `first` started. The id is `((first · 11 + second) · 11 + third) · 16 + bucket`, with actions in `EntityAction` order.
- The bucket is taken from `EntityModel.SpeechContext()` (the `SpeechContextBits`): bit 0 threat, bit 1 food visible, bit 2 carrying, bit 3 `AtNest`; the sick and can-reproduce bits are dropped. That gives 16 buckets.
- State per agent (SoA by `ManagerIndex`, `RemoveSwapBack`): the last two actions with their buckets, and a fixed table of 32 slots (key, count) with linear probing. A new motif in a full table replaces the slot with the lowest count, so the counts of rare motifs are approximate; the table is cleared at each sample, the last two actions are not. The history is reset at spawn and a new agent has no motif until its third command.
- The motif space is finite: 11 · 11 · 11 · 16 = 21 296 ids, of which only the triples that the goal subsets and plans allow can occur. It is far larger than the set of motifs a run observes in practice; the analysis prints the number of distinct motifs seen, so saturation would show as a flat diversity curve.

`python3 tools/simlog_analyze.py simulation_log.csv --life life_log.csv --motifs behaviour_motifs.csv [--motif-k K]` adds a second Bedau–Packard section after the gene one. An agent's motif set is its `K` most frequent motifs over all its rows (default: as many as the file has per row). A component is a motif id; it is present at a time step if a living agent carries it; activity, new activity, diversity and abundance-weighted activity are computed as for gene bins, on the same time grid. The neutral shadow replays the same births and deaths by colony: a newborn with a known parent takes the motif set of a random living agent of its colony and re-draws each motif, at the rate at which real children's motifs are absent from their parents' sets, from the motifs seen in the run; founders keep their real sets. Real and shadow values are printed side by side.

## Colony canvas (stage 4)

An observer view, not a column set. `ColonyCanvas` builds one 100×100 RGBA image per civil colony with members, with one layout and one normalisation for all colonies, in `SimulationLog.Sample` (so only with `simulationLogEnabled`). It runs only while `ColonyCanvasView` has its window open or `canvasExportEnabled` is on; otherwise there is no accumulation, no texture and no work. The buffers are allocated once per colony (lazily, at the first build), textures only by the open view. No creature or player perceives the canvas and it changes nothing in the world.

| Quadrant (50×50) | Content |
|---|---|
| top-left, language | x = speech context (64 contexts merged into 50 columns), y = token (16, three pixel rows each). Colour = P(token \| context) on a viridis colormap; brightness = log(1 + count of the column) over the log of the largest column count of any colony |
| top-right, habits | 11×11 matrix of 4×4 pixel blocks, row = previous action, column = next action (`EntityAction` order), colour = P(next \| previous), brightness by the row count as above |
| bottom-left, rhythm | x = 50 bins of `DayCycle.NormalizedTime`, rows 0–39 = the four goals (10 px each; green survive, red hunt, yellow forage, blue social), brightness = P(goal \| bin); rows 40–49 = season band: cool to warm by `SeasonClock.Value` at the sample, brightness = bin count over the largest bin |
| bottom-right, territory | 50×50 samples of the colony fields around the nest (north up), span `canvasTerritorySpan` (0: the nest map extent): R = `Food`, G = `Trail`, B = `Territory`, each divided by the maximum of that channel over all colonies at this sample |

Data: the language table is the window of `ColonySpeechTables` (the table behind `speech_mi_bits` and the speech table file); the action, goal, bigram and rhythm counts are the deltas of the cumulative `ColonyStats` counters since the previous build (`ActionsStarted` and `GoalsStarted` are the counters behind `<action>_started` and `goal_<goal>_started`; `ActionBigrams` counts consecutive commands of one agent, `GoalPhase` the goal at each command start by day-phase bin). Language, habits and rhythm are accumulated with a decay of `canvasDecay` per build (default 0.9; 0 makes each canvas one window); the territory quadrant is the current field. The first build after the view opens only primes the counters, so history before the opening is not shown.

The view shows every canvas in a grid (left click selects colony A, right click colony B), A now, A one sample earlier, the first `null_policy` colony, B now and the difference |A − B| (gain `differenceGain`), and under the difference six Jensen–Shannon values in bits, each as pair A–B, A against its previous sample and A against the `null_policy` canvas: language (token given context), habits (action mix and P(next | previous)), rhythm (goal mix and goal × phase), territory (the three channels as one distribution). Token given context, action mix and goal mix use the formulas of the analysis script (`tools/simlog_analyze.py`: the context-weighted divergence and the plain divergence of the counts), so with `canvasDecay` 0 the canvas values equal the script's values at `--div-block 1` for the same sample. P(next | previous), goal × phase and the territory value have no counterpart in the script.

With `canvasExportEnabled` each build also writes one PNG per colony to `canvas_<stamp>/colony_<colony_id>_<time_s, 8 digits>.png` in the log directory through `AtomicFile`, ready for a time-lapse.

## Columns added in revision 13 (stage A-cells: biosphere)

The eleven columns are the last ones of every row, after `guest_interactions_failed`, in the order below. They are written only in the `world` row and only while `biosphereEnabled` is on and the `BiosphereSystem` exists; they are empty in every colony row and in every row while the flag is off. The element names in `chem_mass_<element>` are `SimulationRules.biosphereElements` in lower case (default `c`, `h`, `o`, `n`; four slots, a missing symbol reads `e<index>`).

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `cell_count` | world | cells | snapshot | Sum over the simulated chunks of the live cells at the end of the last `BiosphereSystem.Tick` (`ChunkBiosphere.CellCount`) |
| `cell_chunks` | world | chunks | snapshot | Chunks that hold a biosphere: `BiosphereSystem.ChunkCount`, one `BiosphereStepJob` slot each; sits after `cell_count`, empty with the biosphere off |
| `cell_divisions` | world | divisions | window | Cells born by division since the previous sample (`ChunkBiosphere.Births` summed per tick in `BiosphereSystem.Divisions`, reset after the row is written). Founders are not counted |
| `cell_deaths` | world | cells | window | Cells removed since the previous sample, by energy at or below zero or by an apoptosis gene (`BiosphereSystem.Deaths`) |
| `cell_energy_mean` | world | energy per cell | snapshot | `BiosphereSystem.EnergyStock` / `cell_count`, the same stock that the ledger adds to `stock_total`; empty with no cell |
| `fruit_eaten` | world | items | window | Δ `ChunkFoodIndex.FruitEaten`: fruit items taken through `ChunkFoodIndex.TryClaim`. A fruit that wilts, is removed with its chunk or is spoiled is not counted |
| `chem_mass_<element>` (four columns) | world | atoms | snapshot | Σ over substances of `count of the element in the substance × amount`, over every field cell of every simulated chunk plus the content of every cell, as measured at the end of the cell job of the last tick. The field exchanges substances with its reference concentrations (`SubstanceRule.exchange`) and chunks enter and leave with the simulated square, so the value is not constant; it is constant inside a chunk with `exchange` 0 |
| `cell_species_alive` | world | species | snapshot | Number of `SimulationRules.cellSpecies` entries with at least one live cell. A species is the founder genome tag a cell inherits by division; it never changes behaviour |
| `cell_species_dominant_share` | world | 0…1 | snapshot | Cells of the most numerous species / `cell_count`; empty with no cell. 1 means one species holds the world |
| `cell_emigrated` | world | cells | window | Children that left their chunk by division across a border since the previous sample (`BiosphereSystem.Emigrated`); spores are not counted here |
| `cell_emigrant_refused` | world | cells | window | Emigrants and spores that found no place (water, unloaded, occupied or full target): their energy returned to the soil of the source chunk |
| `cell_spores` | world | cells | window | Spores emitted by a firing `Spore` gene since the previous sample |
| `cell_chunks_contested` | world | chunks | snapshot | Loaded chunks with two or more living species (`BiosphereSystem.ChunksContested`) |

The ledger gains seven flows that are not written as columns: inflow `CellSoilIntake`, `CellYield` (signed net energy of the reactions run inside cells), `CellSeed`; outflow `CellBasal` (maintenance and morphogen production), `CellDivision`, `CellFruitCost`, `CellDeath` (energy of dying cells that does not go to the soil). Their sum is already inside `flow_inflow`, `flow_outflow` and `ledger_residual`, and the energy of the cells is inside `stock_total` (`EnergyLedger.StockCells`). Soil taken by cells is booked as `flow_soil_release`, the share of dying cells' energy stored in the soil as `flow_soil_return`, fruit as `flow_food_spawn`.


## Valley Without Food

1. Open a gameplay scene and run **Tools → TheRavine → Experiments → Scenarios → Apply Valley Without Food to Scene**. This creates the asset only if missing and sets the scene's scenario field. Run Play in a fresh world. For CLI-only setup, use **Create Valley Without Food** instead.
2. Run two independent batches with the same scene and rules. Use a fresh checkout or isolated profile without a restored population. Choose separate empty output folders.

```bash
bash tools/headless_run.sh --out /tmp/valley-control --seconds 360 --replicates 5 --scenario Assets/ValleyWithoutFood.asset --arm control
bash tools/headless_run.sh --out /tmp/valley-null --seconds 360 --replicates 5 --scenario Assets/ValleyWithoutFood.asset --arm null_policy
```

The `scenario_site` object in the run JSON records the first site's centre, radius, multiplier and start time. The `scenario_site_visitors` column counts living non-wild agents standing in chunks covered by that active site at the sample. This measures arrival, not food consumption, and is blank without an independent site.

Check each run JSON for the intended arm and fresh brain origin. Compare the first positive visitor sample after the configured shock and the original colony's final `alive`; keep no-arrival runs in the denominator. The visitor column is sampled, not an exact arrival timestamp. Check any missing colony row: zero-member colonies are not logged. Analyse independent replicates as the unit, not individual agents.

## Columns added in revision 14 (stage 1: resilience, perception cost, plan termination)

The columns are appended after `scenario_site_visitors`, in the order of the sections below. Window columns are deltas since the previous sample of the same scope; the world row sums all colonies. The first three are written in both scopes (the world row leaves `coverage` empty).

### Recovery columns

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `coverage` | colony | 0…1 | snapshot | Share of the nest field cells (`nestMapSize`² cells around the nest) whose `ColonyChannel.Explored` value is at least `SimulationRules.coverageExploredThreshold` (default 0.02): `NestState.ExploredShare`. The channel is marked by every civil agent's presence and decays with its tau, so it is the share of the nest map walked over recently, not a count over the sample window. Empty for the wild colony and for the world row |
| `reseeds` | both | events | window | Δ `ColonyStats.Reseeds`: brain replacements after an extinction (`ColonyPopulation.ReseedColony`, every reseed mode and fission) |
| `food_eaten_energy` | both | energy | window | Δ `ColonyStats.FoodEatenEnergy`: energy ingested by `EatCommand` (`Deliver` and `Finish`, from world food, carried food and nest storage). A large-food portion received from a partner (`Phase.Waiting`) is not counted |

Resource renewal already exists as `flow_food_spawn + flow_food_maturation` (world row, `EnergyLedger.Window`), and the stock as `stock_food`. Renewal over consumption is `(flow_food_spawn + flow_food_maturation) / food_eaten_energy` of the world row; the analyzer prints its median before and after each shock. Extinction events are the `reseeds` column; an extinct colony has no colony row at the sample, so `alive` is absent there and the analyzer counts it as 0.

### A shock without code

The perturbation is the food window of an `ExperimentScenario` colony (`foodStartSeconds`, `foodActiveSeconds`, `foodInactiveSeconds`, `foodMultiplier`, `foodRadius`). The zone multiplies food regrowth near the nest while it is on; `FoodZone.IsOn` is true from `foodStartSeconds`, and with active 0 or inactive 0 it stays on.

- Food collapse at time T: `foodStartSeconds = T`, `foodActiveSeconds = 0`, `foodMultiplier` below 1 (0 removes regrowth near the nest).
- End of a bonus at time T: `foodMultiplier` above 1, `foodStartSeconds = 0`, `foodActiveSeconds = T`, `foodInactiveSeconds` very long (for example 1e9): the zone is on until T and off afterwards.

Give the colonies of one arm the same window; the replicates are the colonies of an arm (several colonies per arm in the scenario, or several runs concatenated by arm). Print the section with

`python3 tools/simlog_analyze.py simulation_log_<stamp>.csv --perturb-at T [--perturb-at T2] [--baseline-window 6] [--recover-frac 0.9] [--hold 2]`

Population recovery is measured by `alive` and births per sample (`born`). The `coverage` metric measures the nest's explored area and may retain traces from before a reseed.

For each shock, arm and metric (`alive`, births per sample = `born`, `coverage`) it prints, as median [min..max] over the arm's colonies:

- baseline: median of the `--baseline-window` samples before T;
- depth: minimum of the samples from T (to the next shock) divided by the baseline;
- latency: seconds from T to the first sample from which the metric stays at or above `--recover-frac` × baseline for `--hold` samples; the search starts at the trough when the metric fell below the threshold, so a drop that comes later than T is not read as an instant recovery; `censored` counts the colonies that never recovered;
- extinction rate: colonies with `alive` 0 (or no row) at any sample from T to the next shock, over the colonies that had a baseline.

A colony with no row at a sample counts 0 for every metric. `python3 tools/simlog_analyze.py --self-check` runs the section on a synthetic series with a known drop (depth 0.4, latency 40 s), a never-recovering colony (`censored`) and an extinct one.

### Perception cost columns

World row only; the colony rows leave them empty. The counters are plain `static int` increments in `PerceptionCounters` (main thread), reset after every sample, so each is a window sum.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `sense_food_calls` | world | calls | window | `ChunkFoodIndex.TryFindNearestFood` calls: the per-agent food lookup of the cycle and the re-lookup of `EatCommand` |
| `sense_grid_calls` | world | calls | window | `EntitySpatialGrid.FindNearest` and `FindInRadius` calls, plus one per agent written to the survey batch (`SurveySystem.Write`, the query that `SurveyJob` answers in Burst) |
| `sense_terrain_calls` | world | calls | window | `TerrainSensor.TrySample` calls (the per-agent terrain read of the cycle and the colony-site scoring) |
| `sense_object_calls` | world | calls | window | `ObjectSensor` scans (`EntityModel.ScanObject`) |
| `sense_vectorize_calls` | world | calls | window | `InputVectorizer.Vectorize` calls: one per agent cycle |

Time columns exist only while `SimulationRules.perfColumnsEnabled` is on (off in the main asset, `perf_columns` in `SystemFlagsLabel()` and the run file). They are the last columns of the row. With the flag off, the header has no `perf_*` column and no recorder is created.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `perf_perception_terrain_ms` | world | ms | window | Mean time of one `Perception.Terrain` marker call (`TerrainSensor.TrySample`) |
| `perf_perception_object_ms` | world | ms | window | Mean time of one `Perception.Object` call (`ObjectSensor.Scan`; `TryFindNearest` with `handleEnabled` off) |
| `perf_perception_vectorize_ms` | world | ms | window | Mean time of one `Perception.Vectorize` call (`InputVectorizer.Vectorize`) |
| `perf_perception_survey_jobs_ms` | world | ms | window | Mean time of one `Perception.SurveyJobs` call: `SurveySystem.Run`, scheduling and completing the survey job of one tick batch |
| `perf_entity_manager_tick_agents_ms` | world | ms | window | Mean time of one `EntityManager.TickAgents` marker call (one per frame) |
| `perf_entity_manager_run_tick_batch_ms` | world | ms | window | Mean time of one `EntityManager.RunTickBatch` marker call (one per tick window) |
| `perf_colony_food_tick_ms`, `_p95` | world | ms | window | Mean and 95th percentile of one `ColonyFood.Tick` call (one per frame): critter tick, ecology tick and biosphere tick together |
| `perf_chunk_food_index_tick_ecology_ms`, `_p95` | world | ms | window | `ChunkFoodIndex.TickEcologyFrame`, marker `ChunkFoodIndex.TickEcology`: the ecology of one frame, a slice of the chunks and, once per `ecologyTickInterval`, the global part (meat, claims) |
| `perf_biosphere_system_tick_ms`, `_p95` | world | ms | window | `BiosphereSystem.Tick`, the whole tick; in deferred mode it excludes the wait of the chains |
| `perf_biosphere_system_sync_ms`, `_p95` | world | ms | window | `SyncChunks`: chunk creation and disposal, land masks |
| `perf_biosphere_system_reseed_ms`, `_p95` | world | ms | window | `Reseed`: founder budgets and seed requests |
| `perf_biosphere_system_schedule_ms`, `_p95` | world | ms | window | The slot writes and the one `BiosphereStepJob.Schedule` call for all chunks |
| `perf_biosphere_system_wait_ms`, `_p95` | world | ms | window | The `Complete` call only: the time the main thread waits for the chains. Near 0 when the chains were done before the call |
| `perf_biosphere_system_collect_ms`, `_p95` | world | ms | window | `Collect`: flows to the ledger, soil draws, fruit |
| `perf_biosphere_system_view_ms`, `_p95` | world | ms | window | `UpdateView`: creates or destroys the view and tools objects (the view's own draw is outside the marker) |
| `perf_critter_system_tick_ms`, `_p95` | world | ms | window | `CritterSystem.Tick` marker: sync, reseed and scheduling of one tick (and the close in non-deferred mode) |
| `perf_critter_system_sync_ms`, `_p95` | world | ms | window | `CritterWorld.Sync`: slots, land masks, food snapshot |
| `perf_critter_system_reseed_ms`, `_p95` | world | ms | window | `CritterReseeder.Reseed` |
| `perf_critter_system_schedule_ms`, `_p95` | world | ms | window | Observer copy and scheduling of the chain |
| `perf_critter_system_wait_ms`, `_p95` | world | ms | window | The `Complete` of the chain only |
| `perf_critter_system_resolve_ms`, `_p95` | world | ms | window | The managed pass: predation, eating, reproduction |
| `perf_critter_system_finish_ms`, `_p95` | world | ms | window | Removal with swap-back, corpses, recount |
| `perf_critter_system_view_ms`, `_p95` | world | ms | window | `UpdateView` of the critter view object |
| `perf_frame_ms_p95`, `perf_frame_ms_max` | world | ms | window | 95th percentile and maximum of the main-thread frame time (`ProfilerCategory.Internal`, "Main Thread") over the frames of the window |
| `perf_gc_alloc_bytes` | world | bytes | window | Sum of "GC Allocated In Frame" (`ProfilerCategory.Memory`) over the frames of the window |

The `_p95` column is the nearest-rank 95th percentile of the same samples as the mean (`PerfRecorders.Percentile`, partial selection in a buffer allocated once). The column order is: the six columns above, then mean and `_p95` per phase marker in the order of this table, then the three frame columns; they are the last columns of the row.

Each value is read from the samples that a `Unity.Profiling.ProfilerRecorder` (category Scripts, capacity 8192, created once with the log and disposed with it) holds for its marker at the sample; the recorder is reset after reading. The recorder runs with the default options, which sum all invocations of a marker within one frame into one sample; that sample carries the summed time (`Value`) and the number of invocations (`Count`). Semantics of the columns:

- Mean columns (`perf_*_ms` without a suffix) are per invocation: the sum of `Value` over the window divided by the sum of `Count` (`PerfAggregation.TryMeanPerInvocation`), so a frame with 200 `Perception.Terrain` calls weighs 200 times a frame with one. Total time of a marker in the window = mean × the number of invocations (the `sense_*` counters above for the perception markers).
- `_p95` and `perf_frame_ms_max` are per frame: the nearest-rank percentile and the maximum of the time a marker accumulated in one frame, over the frames in which it was invoked. For a marker invoked once per frame this equals the time of one call; for a marker invoked several times per frame it is the frame total, not one call.
- `perf_frame_ms_p95` is over the frames of the "Main Thread" counter; `perf_gc_alloc_bytes` is the sum of the frames of the "GC Allocated In Frame" counter.
- A window holds the newest 8192 frames at most: a full recorder wraps around and drops the oldest samples, and a longer window reports only its newest part.
- A cell stays empty when the recorder is invalid (player build without profiler data, removed `BiosphereSystem.*` markers), when it holds no sample, or, for a marker, when no sample carries an invocation. Zero is written only for a measured zero.

Historical comparison: before this correction the mean columns divided the per-frame sums by the number of frames, not of invocations. For a marker invoked once per frame (`ColonyFood.Tick`, `ChunkFoodIndex.TickEcology`, `EntityManager.TickAgents`, the life phases) nothing changes. For a marker invoked several times per frame (`Perception.Terrain`, `Perception.Object`, `Perception.Vectorize`, `Perception.SurveyJobs` and `EntityManager.RunTickBatch` when more than one tick window fits in a frame) an old mean is the mean time per frame in which the marker ran, i.e. (time per call × calls per frame); divide it by the calls per frame (window `sense_*` count divided by the number of frames) to compare with a new mean. The `_p95`, `perf_frame_ms_*` and `perf_gc_alloc_bytes` columns are unchanged. The header and the column order are unchanged. Recording the markers makes them slower: use the flag for profiling runs only.

### Plan termination columns

One block per plan kind (`PlanCatalog.Names` in enum order, snake case), after the `sense_*` columns, written in both scopes (the world row sums all colonies). `plan_<name>_started` and `_completed` keep their meaning: a plan is counted when it ends. All counters are updated in one place, `PlanRunner.End` → `ColonyStats.RecordPlan`, with no allocation.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `plan_<name>_planned_s` | both | s | window | Δ sum over the ended plans of `BrainDecision.PlanEnd − start of the plan`: the duration the brain chose at decision time (`DurationFromLogit`, clamped by `PlanMinSecondsByPlan` / `PlanMaxSecondsByPlan`) |
| `plan_<name>_actual_s` | both | s | window | Δ sum of `SimulationClock.TimeD` at the end − start of the plan, whatever the status |
| `plan_<name>_achieved_idle_s` | both | s | window | Δ sum of seconds between `PlanProgress.Achieved` becoming true (read after each `PlanCatalog.Next`) and the end of the plan. 0 for a plan that never achieved, or whose `Next` returned `Complete` at once. `Achieved` turning false again clears the mark |
| `plan_<name>_int_stress` | both | plans | window | Plans ended with status `Interrupted` by `AbandonUnderStress` (`InterruptCause.Stress`) |
| `plan_<name>_int_reflex` | both | plans | window | Interrupted by an instinct reflex (`InterruptCause.Reflex`: `ApplyInstinct` with `output.Reflex` set) |
| `plan_<name>_int_urgent` | both | plans | window | Interrupted by `output.Interrupt` without a reflex (`InterruptCause.Urgent`) |
| `plan_<name>_int_other` | both | plans | window | `InterruptCause.Other` plus `InterruptCause.Membership`: a new decision replacing the plan (`StartDecision`), hibernation, the summit climb, death, a creature that is no longer alive for the plan, and a colony change (`Rebind`). `ColonyStats` keeps `Membership` apart; the log folds it in |
| `plan_<name>_failed` | both | plans | window | Plans ended with status `Failed` |

Per plan kind and row, `completed + failed + int_stress + int_reflex + int_urgent + int_other = started`: every plan is counted once, when it ends, with exactly one status.

Reading the block: `Σ actual_s / Σ planned_s` is the actual/planned ratio of the plan kind; `Σ achieved_idle_s / Σ actual_s` is the idle share. A high idle share means that plans keep running after their goal is reached (stale persistence). A high early-interrupt share (`int_*` over `started`) with a low completion rate means that plans are replaced before they finish (premature replanning). `python3 tools/simlog_analyze.py simulation_log_<stamp>.csv` prints the "Plan termination" section per arm and plan kind: completion, failure and interrupt rates, the share of each cause, the actual/planned ratio and the idle share.

### Exploration schedule column

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `exploration_scale` | both | 0…1 | snapshot | `SharedHierarchicalBrain.ExplorationDecayNow`, a read-only view of `ExplorationDecay()`: the factor of the epsilon of `Decide` and of the curiosity weight of the goal return. With `epsilonScheduleMode` Exponential it is `exp(−total training steps × epsilonDecayPerStep)`; with plateau mode it is the plateau scale that drops each time the mean fitness passes the plateau threshold (`ReportMeanFitness`). Equals 1 before any training step. Colony row: the colony's brain; world row: mean over the civil colonies with a brain; empty without a brain. Nothing in the schedule changed |

`python3 tools/simlog_analyze.py` prints `exploration_scale` per arm (start, before and after each `--perturb-at` shock, end) in the Recovery section, or in an "Exploration schedule" section when no shock is given.

Comparison recipe, Exponential against plateau: make two `SimulationRules` assets that differ only in `epsilonScheduleMode` (and nothing else: the plateau parameters keep their values in both), run the same `ExperimentScenario` (same food window, same colonies per arm and the same number of colonies, that is seeds, per arm) for the same simulated time and the same compute budget (`simulationTimeScale`, `maxPopulation`, same machine and tick settings). Run the analyzer on both logs with the same `--perturb-at` and compare `exploration_scale`, the depth and latency of `alive`, births per sample and `coverage`, and the extinction rate. A plateau run whose `exploration_scale` stays at 1 never passed its fitness threshold; read that together with `avg_fitness`.

## Columns added in revision 15 (stage 2: reproduction)

The three columns follow `exploration_scale` (before the `perf_*` columns). Window columns are deltas of `ColonyStats` since the previous sample; the world row sums all colonies, the wild colony included. They are written in both scopes.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `birth_sexual` | both | births | window | Δ `ColonyStats.BirthsSexual`: births with a mate (`ColonyPopulation.TryBirth`, after `SpawnEntity` succeeded, the child has two parents and crossover ran) |
| `birth_clonal` | both | births | window | Δ `ColonyStats.BirthsClonal`: births without a mate (one parent, mutated copy of its genes). Initial, reseed and predator spawns do not pass `TryBirth` and are in neither column |
| `rest_fail_blocked` | both | commands | window | Δ `ColonyStats.RestFailBlocked`: `rest` commands that ended `Failed` because `EntityModel.RestBlockedByHunger` was true (`RestCommand.FailBlocked`, at the start and during the command). It is a part of `rest_failed` |

Per window `birth_sexual + birth_clonal` is the number of organic births (`life_log` births of `TryBirth`), and `reproduce_started` is the number of attempts, so the outcome shares are:

| Metric | Formula |
|---|---|
| sexual birth share | `birth_sexual / reproduce_started` |
| clonal birth share | `birth_clonal / reproduce_started` |
| no consent share | `birth_fail_no_consent / reproduce_started` |
| parent reserve share | `birth_fail_parent_reserve / reproduce_started` |
| rest failure rate | `rest_failed / rest_started` |
| blocked share of rest failures | `rest_fail_blocked / rest_failed` |

`python3 tools/simlog_analyze.py simulation_log_<stamp>.csv` prints the "Reproduction" section: per arm, over the civil colonies (the replicates of one log), the median and the range [min..max] of the attempts, of the shares above (with `other`, the remainder: attempts still running at the end of the run and the other `birth_fail_*` reasons), of the rest failure rate and of the blocked share.

### Consent variants

Two settings next to the asset as it is, given to `tools/headless_run.sh` with `--set` (a temporary copy of the rules, the asset is never written):

- consent low: `--set "rules.mateConsentMinEnergy=0.3"`;
- consent off: `--set "rules.mateConsentEnabled=false"` (every available same-colony neighbour consents).

Comparison recipe: run `tools/headless_run.sh --out <dir> --seconds S --replicates N` three times, without `--set`, with consent low and with consent off, with the same `S`, the same `N` and the same `--scenario` (or none). Print the "Reproduction" section of each run's log, and compare the sexual and clonal shares, the no consent share, the rest failure rate and the blocked share between the arms; the population (`alive`) and `born` curves give the effect on the population.

## Columns added in revision 16 (plasticity)

The two columns follow `rest_fail_blocked` (before the `perf_*` columns) and are written in both scopes.
The measurement runs only while `simulationLogEnabled` is set or the colony's arm is `neuron_recycling` (`docs/map/ai-experiments.md`, Neuron recycling).

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `dormant_share` | both | 0…1 | snapshot | `SharedHierarchicalBrain.DormantShare`: dormant hidden neurons of the coordinator and the four executors at their last check, divided by their hidden neurons; world: mean over civil colonies with members; empty before the first check |
| `neurons_recycled` | both | neurons | window | `SharedHierarchicalBrain.TakeNeuronsRecycled`: neurons recycled since the previous sample; 0 outside the `neuron_recycling` arm; world: sum over all colonies |

Comparison recipe: set `armNeuronRecyclingFraction` to 0.5 in an experiment rules asset with `simulationLogEnabled`, run long enough for several `plasticityMaturity` periods,
and compare `dormant_share`, `avg_fitness`, births and lifespan of the `neuron_recycling` colonies with the `control` colonies of the same log.

## Columns added in revision 17 (stress habit shift)

The two columns follow `neurons_recycled` (before the `perf_*` columns) and are written in both scopes. They are window columns: the world row sums the counters of all colonies, the wild colony included.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `instinct_share_stressed` | both | 0…1 | window | Δ `ColonyStats.StressedInstinctCommands` / Δ `ColonyStats.StressedCommands`: commands with source `Instinct` among all commands started in the window by creatures whose `StressLevel` was above calm when the command started (`EntityCommandRunner.Start`); empty when no such command started |
| `instinct_share_calm` | both | 0…1 | window | The same for creatures at `StressLevel` calm: Δ `CalmInstinctCommands` / Δ `CalmCommands`; empty when no such command started |

The sum of the two denominators equals the sum of all `CommandsBySource` of the window, so `instinct_share` is their weighted mean. With `stressSourcesEnabled` off nobody leaves calm and `instinct_share_stressed` stays empty.

### Habit shift

Rule `stressHabitMul` (default 0, neutral) multiplies every urge rate of the instinct job (night home, nurse leash, nursery, tether, pack) by `1 + stressHabitMul × StressEffect` (`CreatureCore.StressHabitMul`). It models the shift from goal-directed to habitual behaviour under stress; rules without priority (panic, carry, eat) and the reflex priorities are unchanged. `stressDiscountMul` and `stressLrMul` stay rules.

Habit setting: `--set "rules.stressSourcesEnabled=true;rules.stressDiscountMul=0;rules.stressLrMul=0;rules.stressHabitMul=1"`.

Comparison recipe: run `tools/headless_run.sh --out <dir> --seconds S --replicates N --set <settings>` twice, with `rules.stressSourcesEnabled=true` only (discount and learning-rate effects, `stressHabitMul` 0) and with the habit setting, with the same `S`, `N` and `--scenario`. Compare between the arms:

- `instinct_share_stressed` − `instinct_share_calm`: the habit shift raises the instinct share of stressed creatures, the difference is the measure of the shift;
- `stress_mean`, `avg_fitness`, `born`, `mean_lifespan_s` and the shares of the death causes.

## Columns added in revision 18 (earned skills as input)

`skill_fitness_corr` sits right after `avg_fitness` (before `avg_entropy`), in both scopes. It is computed in the log pass only, from reused accumulators (`CorrelationAccumulator`); nothing is added on the tick path.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `skill_fitness_corr` | both | −1…1 | snapshot | Pearson correlation, over the living members at the sample, between the skill index `mean_c |slot_c|` (`EntityModel.SkillIndex`: the encoded skill input, computed for blind colonies too) and `EntityModel.GetFitness()`. Colony row: the colony's members; world row: all living members pooled, the wild colony included. Empty with fewer than 5 members or when either variance is 0 |

Sample sizes are small (a colony holds tens of members), so read the median over the samples of a run and over replicates, not single cells.

### Skill input and the `skill_blind` arm

The brain input has `SkillSlots` (16) more slots at `SkillOffset`: for channel `c`, `clamp(log(m_c) × skillInputScale, −1, 1)` of the creature's `SkillModifiers` multiplier (0 for a neutral creature). `SharedBrainSnapshot.Version` is 14, saved brains of version 13 and older are incompatible. The arm `skill_blind` (`armSkillBlindFraction`) is a law for the whole colony: its members read 0 in the skill slots while skills change their stats exactly as before.

Comparison recipe: run `tools/headless_run.sh --out <dir> --seconds S --replicates N --set "rules.armSkillBlindFraction=0.5"` with the same scenario; use enough colonies per run (or replicates) that both arms are drawn. Per arm (`arm` column, colony rows) compare:

- `skill_fitness_corr`: if the policy uses skills, the correlation between skill and fitness is higher in `control` than in `skill_blind`;
- `born` and `mean_lifespan_s` (colony rows).

`avg_fitness` exists only in the world row and does not split by arm: for it, run two separate logs with `armSkillBlindFraction` 0 and 1 and compare the world `avg_fitness` of the two runs.

## Columns added in revision 19 (critters)

Behind `crittersEnabled`; with the flag off every critter column is empty and the new flow and stock columns are 0. The five critter flows sit before `flow_inflow` (they are part of it and of `flow_outflow`), `stock_critters` before `stock_total`. The columns below sit after `instinct_share_calm` and before `perf_*`. They are world-row columns; colony rows leave them empty.

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `flow_critter_seed` | world | energy | window | Founder energy placed by `CritterReseeder` (inflow) |
| `flow_critter_eat` | world | energy | window | Nutrition taken from food and not digested, plus overflow beyond the body capacity (outflow) |
| `flow_critter_drain` | world | energy | window | Basal, movement and attack cost of critters (outflow) |
| `flow_critter_birth` | world | energy | window | Birth cost; the child's share is not a flow (outflow) |
| `flow_critter_death` | world | energy | window | Energy of a dead critter that corpse and soil could not hold (outflow) |
| `flow_gut_hold` | world | energy | window | Seed energy taken from eaten fruit into a gut of a critter or agent (outflow) |
| `flow_gut_release` | world | energy | window | Seed energy that came out of a gut and was refused or orphaned, returned to the soil (inflow) |
| `stock_critters` | world | energy | snapshot | Energy held by living critters; part of `stock_total` |
| `critters` | world | count | snapshot | Living critters |
| `critter_born` | world | count | window | Births of critters (not founders) |
| `critter_died_hunger` | world | count | window | Deaths at zero energy |
| `critter_died_age` | world | count | window | Deaths at max age |
| `critter_killed_by_critter` | world | count | window | Critters killed by another critter |
| `critter_killed_by_creature` | world | count | window | Critters killed by an agent or the player through `TryStrike` |
| `critter_mean_energy` | world | energy | snapshot | Mean energy per living critter; empty when none |
| `critter_diet_plant`, `critter_diet_cell`, `critter_diet_meat` | world | 0…1 | snapshot | Genome means of the normalized diet genes (plant, cell fruit, meat); sum 1; empty when none |
| `critter_species_alive` | world | count | snapshot | Species with at least one living critter |

Diet drift: read `critter_diet_plant`, `critter_diet_cell`, `critter_diet_meat` over time: with selection and mutation the means move away from the founder templates.

## Columns added in revision 20 (linked crossover)

Two colony columns sit right after `arm`: `crossover` and `recombination_rate` (meaning in the table of the colony columns above). Both are empty in the world row. The log revision number is the one of this section; revision 19 is the critter columns.

Mode: a colony reproduces by uniform crossover (`GeneticParameters.Crossover`, each gene from either parent) or by linked crossover (`GeneticParameters.LinkedCrossover`: seven linkage groups, source parent switches between neighbouring genes of a group with probability `0.5 × (a.RecombinationRate + b.RecombinationRate)`). The mode is a law of the colony that receives the child, independent of the arm, so it combines with any arm. Reseed and fission donors share both arm and mode.

Comparison recipe: one `tools/headless_run.sh` run (`linkedCrossoverFraction` 0.5 by default, so about half of the colonies are linked; use several `--replicates` or a larger colony count). Split the colony rows by `crossover` and compare `linked` against `uniform` on `avg_fitness`, `born`, `mean_lifespan_s`, the death-cause shares and the drift of `recombination_rate` over time. `recombination_rate` is a heritable gene in both modes but only the linked mode reads it, so its drift in `uniform` colonies is neutral and serves as the baseline.

Saves: population checkpoints carry the mode as a byte in the colony record and `PopulationSnapshot.Version` is 6 (`MinVersion` 6): saves of version 5 and older are refused whole. Saved brains are unaffected.

## Life load

Rule `lifeJobsDeferred` (default true): the biosphere and critter chains are scheduled in one frame and closed later (`CompletePending`): the critter tick before the next agent batch, the biosphere tick at the next ecology tick or at the first reader (energy sample, log sample). With false both systems complete inside their tick. The critter tick never shares a frame with the ecology tick; no constant is involved.

Load setting, given with `--set`: `biosphereMaxCellsPerChunk` and `biosphereReseedMaxCells` are the target divided by 49 chunks (7 × 7, `retainRadius` 3), at most 4095, so 49 chunks hold at most 200,655 cells. The 100k load is
`rules.biosphereMaxCellsPerChunk=2041;rules.biosphereReseedMaxCells=2041;rules.biosphereFoundersPerChunk=510;rules.biosphereReseedRate=1;rules.biosphereReseedEmptyOnly=false;rules.critterCapacity=8192;rules.critterFoundersPerChunk=16;rules.critterReseedMaxPerChunk=32;rules.critterReseedRate=0.5;rules.perfColumnsEnabled=true`.
For 50k use 1021 cells, 255 founders, `critterCapacity` 4096, 12 critter founders and a reseed maximum of 24; for 200k use 4095, 512, 16384, 24 and 48. The sync load is the 100k load with `rules.lifeJobsDeferred=false`.

Recipe, one run per load: `tools/headless_run.sh --out <dir> --set <load> --seconds 600 --replicates 3 --fps 30`. Read from the world rows: `cells` and `critters` (report the count actually reached next to the target), `perf_frame_ms_p95`, `perf_frame_ms_max`, `perf_gc_alloc_bytes`, and the phase columns (`perf_biosphere_system_wait_ms_p95`, `perf_critter_system_wait_ms_p95`, `perf_colony_food_tick_ms_p95`). Compare the 100k load against the sync load for the effect of the deferred completion: the wait columns and the frame p95 should drop, `cells`, `critters` and the energy flow columns should stay within the noise of the replicates.

Rule `lifeLeversEnabled` (default true in the game, `life_levers` in `SystemFlagsLabel()`): cheaper evaluation of critters and cells (docs/map/critters.md, Levers). Headless runs switch it off so that measurements stay comparable.
Recipe to measure it: run the load twice, as it is and with `rules.lifeLeversEnabled=true` added to `--set`; a single lever is measured with the others set to 1 (`critterFoodSearchTicks`, `critterThinkTicks`, `critterTreadSample`, `critterFarTicks`, `biosphereFarTicks`).
Compare the phase columns, and `critters`, `cells`, `critter_count_<species>`, `critter_attacks`, `critter_killed_by_critter` and `critter_mean_energy`: they should stay within the noise of the replicates.

## Columns added in revision 21 (life performance)

Only the perf columns above: with `perfColumnsEnabled` the header gains the phase and frame columns (mean and `_p95` per phase marker, `perf_frame_ms_p95`, `perf_frame_ms_max`, `perf_gc_alloc_bytes`). With the flag off the header is unchanged.

## Columns added in revision 22 (batched biosphere, sliced ecology)

One world column: `cell_chunks`, right after `cell_count` (meaning in the table of the biosphere columns above); the colony rows leave it empty like the other biosphere columns.

What the perf columns now measure: `perf_biosphere_system_schedule_ms` is one `BiosphereStepJob` schedule for all chunks (it was one chain per chunk), and `perf_chunk_food_index_tick_ecology_ms` is sampled every frame (a slice of the chunks) instead of once per `ecologyTickInterval`; its mean is lower and its `_p95` shows the frames that also carry the global part. Compare before and after on the same load:

`tools/headless_run.sh --out <dir> --set <100k load> --seconds 600 --replicates 3 --fps 30`, then read `cell_chunks`, `cells`, `perf_biosphere_system_schedule_ms_p95`, `perf_chunk_food_index_tick_ecology_ms_p95` and `perf_frame_ms_p95`. Scheduling cost is inflated by the editor safety checks and the job debugger: run the same recipe in a development player as well and report both.

## Columns added in revision 23 (critter lattice, dung, seeds)

Two world flow columns, `flow_gut_hold` and `flow_gut_release`, right after `flow_critter_death` (meaning in the flow table above); the colony rows leave them empty. A seed that is planted is a `CellSeed` inflow, so the identity closes: fruit energy = intake + seed (`gut_hold`), and the seed ends as `cell_seed` or as `gut_release` plus soil.

## Columns added in revision 24 (critter interactions)

World columns after `critter_species_alive` (the colony rows leave them empty, except `storage_stolen`): `critter_died_toxic` (window deaths from a toxin cost, count), `critter_infected` (critters with a viral load now, count),
`critter_viral_transmissions` (window infections of critters by food, corpse or contact, count). Colony and world rows: `storage_stolen` (window, energy taken from nest storage by bodies of other colonies and critters,
`ColonyStats.StorageStolen`; the world row sums the colonies), the last column before the perf columns.

Recipes: toxicity drift: a rules variant with `toxicity` above 0 on one substance and `cellGrazeFraction` above 0, critters with `dietCell` above 0; read `critter_died_toxic`, `cell_count` and the species counts.
Raids: `nestRaidPortion` 0 turns them off; compare `storage_stolen` with 0 and with the default. Flight marks: `flightDangerMark` 0 turns off the mark of panicking agents and fleeing critters.

## Columns added in revision 25 (tick scheduling)

Nine world columns, written only while `perfColumnsEnabled` is on, after the last `perf_*` column (so `perf_gc_alloc_bytes` is no longer the last column of the row; header names are the key). The colony rows leave them empty. They are window sums of the tick batches (`SchedulingCounters`, plain integer adds in `EntityManager.RunTickBatch`, off while no log with perf columns is open, reset after every sample).

| Column | Scope | Unit | Kind | Meaning and computation |
|---|---|---|---|---|
| `sched_batches` | world | batches | window | Tick batches that scheduled at least one instinct and utility row |
| `sched_active_agents` | world | agents | window | Sum over those batches of the agents that finished the cycle head and tail (`ContinueCycle` true): the rows whose inputs were written |
| `sched_instinct_rows` | world | rows | window | Rows `InstinctJob` ran over (one per active agent) |
| `sched_utility_rows` | world | rows | window | Rows `UtilityPriorJob` ran over |
| `sched_survey_rows` | world | rows | window | Survey queries of the batches (agents that began a cycle) |
| `sched_range_rows` | world | rows | window | Rows a contiguous range from the lowest to the highest active `ManagerIndex` would cover; what the schedule did before revision 25 (`sched_range_rows` / `sched_instinct_rows` is the saving) |
| `sched_batches_dense` | world | batches | window | Batches whose active rows form an interval without gaps (scheduled as a plain range) |
| `sched_batches_sparse` | world | batches | window | Batches with gaps (scheduled through the row list) |
| `sched_rows_per_active` | world | ratio | window | (instinct rows + utility rows) / (2 × active agents); 1 by construction since revision 25, empty without active agents |

Semantic change for historical comparison: before revision 25 `InstinctJob` and `UtilityPriorJob` ran over every row between the lowest and the highest active `ManagerIndex` of a batch, so inactive rows in between (agents that did not tick, other batches, free slots) were evaluated from stale inputs and their persistent `InstinctState` (latches, hunger interrupt time, startle cooldown) was rewritten. Urgent promotion makes such batches common: a promoted agent from the far end of the population widened the range to nearly all rows. Since revision 25 only the active rows run; runs from earlier revisions can show different latch and interrupt timing for agents that were skipped by a batch. Survey inputs are packed into consecutive batch slots; results do not change.

## Columns added in revision 26 (genetic buildings)

Present only when `buildingsEnabled` is on, after `storage_stolen` and before the perf columns, in this order. Window deltas unless stated.
`cells_placed` (`ColonyStats.CellsPlaced`: cells put in place by bodies of the colony; mending a worn cell is not counted), `cells_decayed` (cells the upkeep sweep took down, `CellsDecayed`),
`cells_taken_by_others` (cells of the colony's sites lifted by a body of another colony or by the player, `CellsTaken`), `sites_living` (sites with a standing cell now; a snapshot),
`sheltered_night_share` (member-seconds under a roof at night over member-seconds at night, from `NightSeconds` and `NightShelteredSeconds`; empty when no night second passed),
`flow_build` (world row only: `EnergyLedger.Window.Build`, the energy paid per placed or mended cell; part of `flow_outflow`),
then the means over the living members of the ten genes `build_radius`, `build_elongation`, `build_wall_density`, `build_roof_share`, `build_height`, `build_openings`, `build_opening_angle`,
`build_storage_share`, `build_symmetry`, `build_material` (the world row weights colonies by members; empty for the wild colony).
The action `Build` adds its own action columns like every verb.

Recipe: run `Tools/TheRavine/Setup/Initialize Buildings` in the editor (it sets `buildingsEnabled` and `sheltersEnabled` in `SimulationRules.asset` and lists the founder templates),
then `bash tools/headless_run.sh --out <dir> --seconds 1800 --replicates 3`.
Read `cells_placed`, `cells_decayed`, `sites_living`, `sheltered_night_share` and the gene means over time; `ledger_residual` must stay within its noise with `flow_build` in the outflow.
Cells need building material: bodies lift the items of `buildingMaterialIds` from the ground (`ObjectSensor.IsMaterial`), so the world must hold some (player-placed items or dismantled cells).

## Columns added in revision 27 (food and healing)

One world column, `heal_passive` (`EnergyLedger.Window.HealPassive`, energy per log window), written inside the flow block right after `flow_rest_heal`; every later flow, stock and residual column moves one place to the right, so read by header name.
It is the energy a well-fed body paid for healing outside rest: `CreatureCore.StepPassiveHeal` heals `wellFedHealRate × WellFed × dt` health while `WellFed ≥ wellFedHealMin`, at `restHealEnergyCost` per health point, only from energy above `starvationThreshold + restMinEnergyReserve`.
It is part of `flow_outflow`, so `ledger_residual` stays balanced. A player body heals the same way but is outside the ledger, so its energy is not in this column.
Semantic change for historical comparison: since revision 27 `EntityTuning.Express` takes the health and energy budget from `baseMaxHealth` and `baseMaxEnergy` instead of the prefab (`experiment.prefab` had 300 and 300), and a well-fed agent heals while idle; runs from earlier revisions have fewer healed agents and, with `baseMaxHealth` 200, less health.
Recipe: run `tools/headless_run.sh` with `--set "rules.starvationDamage=12"` and with `--set "rules.starvationDamage=3"`; compare `starvation_death_share`, `hungry_share`, `heal_passive` and the `deaths_*` columns.

## Columns added in revision 28 (critter pursuit)

Four world columns between `critter_viral_transmissions` and `storage_stolen`; every later column moves four places to the right, so read by header name. Colony rows leave them empty.
`critter_attacks` (window, critter attack intents that passed the reach re-check in `CritterSystem.Predation`, count; agent and player strikes are not counted),
`critter_speed_meat` and `critter_speed_plant` (snapshot, mean of gene `Speed` over living critters weighted by `DietMeat` and `DietPlant`; empty when no critter has that diet),
`critter_leg_share` (snapshot, share of living critters with an active movement leg, `LegTime` above 0; empty with no critters).
Semantic change: an attack reaches the neighbouring cells (`critterReachCells`, Chebyshev) instead of the own cell only, and `critterReach` is gone, so `critter_killed_by_critter` of earlier revisions is lower.
Recipe: run `tools/headless_run.sh` with `--set "rules.critterLegMaxCells=8"` and with another leg length;
read `critter_killed_by_critter / critter_attacks`, `critter_speed_meat` against `critter_speed_plant` over time (drift by diet) and `critter_leg_share`.

## Columns added in revision 29 (biosphere spread)

Four world columns after `cell_species_dominant_share` (`cell_emigrated`, `cell_emigrant_refused`, `cell_spores`, `cell_chunks_contested`); every later column moves four places to the right, so read by header name.
Ledger flows `CellEmigrate` (outflow: child energy leaving a chunk) and `CellEmigrantReturn` (inflow: a refused child's energy stored back in the soil) have no column of their own; they are inside `flow_inflow` and `flow_outflow`, and a landing is a `CellSeed`.
Semantic change for historical comparison: cells divide across chunk borders, `biosphereMaxCellsPerChunk` defaults to 1024, `biosphereReseedRareBias` to 0 and reseeding founds only empty chunks (`biosphereReseedEmptyOnly`), so `cell_count` and `cell_species_alive` of earlier revisions are lower or more mixed.
Recipe: run `tools/headless_run.sh` with `--set "rules.biosphereTimeScale=1"` and with `--set "rules.biosphereTimeScale=4"`;
read `cell_chunks_contested`, `critter_species_alive`, `cell_species_alive` and the species counts over time, `cell_emigrated` against `cell_emigrant_refused`.

## Columns added in revision 30 (colony budding)

Five columns after `storage_stolen` (before the building and perf columns): `nest_score` (snapshot, `TerrainSiteScore` of the nest place; the world row is the member-weighted mean of civil colonies), `site_votes_outside_migrate` (window, votes of exploratory moves outside the `Migrate` plan),
`buds` (window, daughter colonies founded by the colony), `bud_members_moved` (window, members that went to daughters), `colonies_civil` (world row only, snapshot, civil colonies including runtime ones). Later columns move five places, so read by header name.
`BrainOrigin` of a daughter reads `bud`, `bud_mutated` or `bud_fresh`. Votes outside `Migrate` and budding need `buddingEnabled` (default off); `nestRelocationEnabled` off keeps `QuorumReady` unset, so the colony never moves its nest.
Recipe: run `tools/headless_run.sh` with `--set` `rules.buddingEnabled=false`, `rules.buddingEnabled=true;rules.nestRelocationEnabled=false` and `rules.buddingEnabled=true;rules.nestRelocationEnabled=true`;
read mean `nest_score` over time, colonies alive (`colonies_civil`, colony rows), deaths by starvation and population; `buds` against `bud_members_moved`.

## Columns added in revision 31 (agent hunger)

Nine plus columns after `colonies_civil` (before the building and perf columns), in this order: `hungry_s`, `hungry_idle_s`, `hungry_plan_<name>_s` for every plan kind, `hungry_no_food_known_s`, `seek_fail_legs`. Later columns move, so read by header name. Seconds are window sums over agents.
Counted only while the agent is hungry (`IsHungry`): `hungry_s` all of it; `hungry_idle_s` with no command running or an `Idle` command (an infeasible plan skips the executor and starts none, so this is where standing still shows);
`hungry_plan_<name>_s` under the plan kind that runs (time with no plan is in neither); `hungry_no_food_known_s` with no visible food, no food peak, no POI (own or colony) and no stored food (`StoredFood`);
`seek_fail_legs` (count) `Seek` plans that failed by running out of legs. Colony rows hold the colony, the world row the sum.
`python3 tools/simlog_analyze.py <log>` prints a "Hunger" section per arm: the shares of hungry time by plan, in idle and with no food known, and `seek_fail_legs` per `Seek` started.
Recipe: run `tools/headless_run.sh` with `rules.starvationDamage` 12 and 3 (`--set`) before and after this stage;
compare `starvation_death_share`, `hungry_share`, the Hunger section and population.

## Columns added in revision 32 (food web)

After the building columns, before the perf columns, world row only (colony rows leave them empty): `critter_count_<species>` for every species of `critterSpecies` (living, snapshot); `wood_bites`, `wood_removed`, `stone_bites`,
`stone_removed` (window counts); `fertility_mean` (mean over indexed chunks); `flow_wood_intake` (window, energy inflow of wood bites); `plant_species_counts` (snapshot, `asset=count` joined by `|`).
Then `trees` (wooden objects in indexed chunks, snapshot), `tree_sprouts` (saplings grown from the seed bank, window), `critter_strains` (strains that arose in critters, window), `wetness_mean` (mean surface wetness 0…1 over indexed chunks, snapshot).
Then the bodies of bonded cells, snapshots: `cell_bonded_share` (cells in a body of two or more / `cell_count`), `cell_body_mean` (mean cells per body; empty with no body), `cell_body_max` (largest body).
A body is measured inside one chunk. `cell_body_mean` near 2 with a falling `cell_bonded_share` means that bonding does not pay (`cellAdhesionCost`, `cellBondDrainSave`, `cellBondGuard`).
A wrong default shows as: `critter_count_*` of a species at 0 (diet or breeding), `wood_removed` rising without end (`critterWoodBitePortion`), `fertility_mean` pinned at the ceiling (`critterStoneFertility`),
one plant taking all of `plant_species_counts` (`plantImmigrationWeight`), `flow_food_spawn` near 0 for whole winters (`foodGrowthWinter`).

## Column of the craft

One world flow column, `flow_craft_return`, right after `flow_trade_intake` (inflow, energy, window): food lost in failed crafts of players that the soil took up.
The same amount is in the soil return, so the residual stays zero: an inventory is in no tracked stock.

## Columns added in revision 33 (economy)

One world flow column, `flow_trade_intake`, right after `flow_gut_release` (inflow, energy, window): food a colony bought on the exchange, added to nest storage.
Picking an item up books no flow, so this energy left `stock_food` as `ledger_residual` earlier. A block a colony dresses for sale is in `flow_build`, given back there if unsold.
The columns below follow `seek_fail_legs` (before the building and perf columns). All are 0 while `economyEnabled` is off. `<id>` is an object id of `economyGoods`.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `money_stock` | world | coins | snapshot | Sum of every live account, escrow included |
| `money_residual` | world | coins | snapshot | `MoneyLedger.Residual`: stock not explained by restored balances, mint, join and leave |
| `money_vault` | world | coins | snapshot | Vault balance plus the escrow of the market maker's lots |
| `money_treasury` | colony | coins | snapshot | Colony balance plus the escrow of its lots |
| `trades` | world | trades | window | Settlements of the exchange |
| `trade_volume` | world | coins | window | Sum of price × quantity of those trades |
| `price_<id>` | world | coins | snapshot | Reference price of the market maker; 0 before its first quote |
| `density_<id>` | world | objects per chunk | snapshot | Density of the good in the last finished census pass |

## Columns added in revision 34 (buildings that serve)

Three columns after `density_<id>`, in world and colony rows, all 0 while `economyEnabled` is off.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `income_post` | colony, world | coins | window | Fees paid by others for trading at the colony's post (`postFee`) |
| `income_rest` | colony, world | coins | window | Fees paid by guests resting in the colony's nest (`guestRestFee`) |
| `build_upkeep` | colony, world | energy | window | Energy spent placing and mending the colony's buildings |

## Columns added in revision 35 (deals)

After `build_upkeep`, world row only (colony rows leave them empty). Each group exists only while its flag is on, so other logs keep their columns.
`stock_total` includes `stock_caravans` and the outflow includes `flow_caravan_out`.

| Column | Flag | Unit | Kind | Meaning |
|---|---|---|---|---|
| `creature_money` | any of the four | coins | snapshot | Sum of creature accounts |
| `bounty_pay` | `bountiesEnabled` | coins | window | Paid for energy delivered |
| `lessons` | `knowledgeTradeEnabled` | lessons | window | Lessons taken to their end |
| `news_true`, `news_false` | `knowledgeTradeEnabled` | claims | window | Checked claims that held or did not |
| `caravans_sent`, `caravans_arrived`, `caravans_lost` | `caravansEnabled` | caravans | window | Ordered, delivered to the buyer, lost with cargo |
| `cargo_stolen` | `caravansEnabled` | energy | window | Food bitten off caravans |
| `guard_pay` | `caravansEnabled` | coins | window | Paid to guards |
| `stock_caravans` | `caravansEnabled` | energy | snapshot | Food on the way |
| `flow_caravan_out` | `caravansEnabled` | energy | window | Food lost with a caravan or eaten by a player (outflow) |
| `debt` | `loansEnabled` | coins | snapshot | Owed by all colonies |
| `repaid` | `loansEnabled` | coins | window | Repaid to lenders |
| `defaulted` | `loansEnabled` | loans | window | Loans that passed their due time or died with the colony |
| `peddlers_arrived`, `peddlers_lost` | `peddlersEnabled` | peddlers | window | Reached a nest with their load, or lost it (no way, no nest left) |
| `peddler_goods` | `peddlersEnabled` | units | window | Units of goods put into the stock of the market maker |

## Columns added in revision 36 (one weight for advice)

One column after `seek_fail_legs` (before the economy, building and perf columns), in world and colony rows. Later columns move one place, so read by header name.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `plan_against_advice_share` | colony, world | 0…1 | window | Δ `ColonyStats.PlansAgainstAdvice` / `plans_started`: the share of plans that an opinion mask advised against when they were chosen. Empty when no plan ended |

An opinion is `PlanCatalog.IsAdvisedAgainst` (`Graze` when sated, `Seek` when neither hungry nor low on storage, `Flee` without a threat) or a verb of `PlanCatalog.ExecAgainst` (`Idle` of a hungry agent; no plan offers `Idle` as a first step now, so it adds nothing).
Like `plans_started`, a plan is counted when it ends. The choice is softmax((logits + bias) / temperature), so with `hintMaskBias` 30 (the default until revision 39, 4 since) the share is near 0 but not exactly 0 for agents with a high `SoftmaxTemperature`.
Semantic change: before revision 36 such a rare draw skipped the executor and cost `planInfeasibleReward`; now the plan runs. `NullPolicy` colonies draw from law and opinion together, so their share stays 0.
Recipe, the same `S`, `N` and `--scenario` for both runs:

```bash
bash tools/headless_run.sh --out runs/advice_ban --seconds 3600 --replicates 3 --set "rules.hintMaskBias=30"
bash tools/headless_run.sh --out runs/advice_cost --seconds 3600 --replicates 3 --set "rules.hintMaskBias=4"
```

Compare `plan_against_advice_share` (near 0 in the first run, clearly above it in the second), `plan_flee_started`, `plan_graze_started` and `plan_seek_started` for what the freedom is used on,
and `starvation_death_share`, `alive` and `mean_lifespan_s` for what it costs. `rules.hintWeight=0` in a third run removes all advice and leaves the laws, the virus and the inborn taste.

## Columns added in revision 37 (free handling of things)

Five columns after `plan_against_advice_share` (before the economy, building and perf columns), in world and colony rows. The plan `Handle` also adds one more column to every per-plan group
(`plan_handle_*`, `hungry_plan_handle_s`), so read by header name.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `things_put` | colony, world | things | window | Things and loads put on the ground away from the nest by `Handle` (`HandleLog.NotePut`). A deposit in the nest is not counted |
| `things_moved_mean` | colony, world | world units | window | Mean straight distance between where these were picked up and where they were put. Empty when none was put |
| `things_retaken_self` | colony, world | things | window | Of the things and piles put before, those picked up, gathered or eaten by the one who put them |
| `things_retaken_other` | colony, world | things | window | The same by any other creature or the player |
| `piles_eaten_critter` | colony, world | piles | window | Piles and food items put before that a critter ate |

All counts belong to the colony of the one who put the thing. The last `HandleLog.Capacity` (256) puts are remembered; a retake after that is not counted, and one put is answered once.
The log only reads this memory: no sense, reward or rule does.
Semantic change with `handleEnabled`: `plans_started` includes `Handle`; experience for `Take` and `Put` comes at the put and only for a thing moved `handleXpMinDistance` or more; `stock_entities` includes food held in the hands.
Recipe, the same `S`, `N` and `--scenario` for both runs:

```bash
bash tools/headless_run.sh --out runs/handle_off --seconds 3600 --replicates 3 --set "rules.handleEnabled=false"
bash tools/headless_run.sh --out runs/handle_on --seconds 3600 --replicates 3 --set "rules.handleEnabled=true"
```

Compare `plan_handle_started`, `things_put` and `things_moved_mean` (0, 0 and empty in the first run), `things_retaken_self` against `things_retaken_other` for whether a thing left behind is of use to its owner or to others,
and `starvation_death_share`, `alive` and `mean_lifespan_s` for the cost. The same pair measures the scan: `perf_perception_object_ms` (mean time of one call) is the old sensor in the first run and the new one in the second,
with `;rules.perfColumnsEnabled=true` added to `--set` in both. `sense_object_calls` is higher in the second run, where wild creatures and full hands look too, so also compare calls × ms.

## Columns added in revision 38 (the brain may hold a reflex back)

Eleven columns after `piles_eaten_critter` (before the economy, building and perf columns), in world and colony rows. Later columns move, so read by header name.
Groups (`InstinctBits.GroupOf`): `flight` is panic; `home` is night, leash, nursery, sick; `food` is carry, seek, eat; `kin` is tether, pack, feeding kin, recruit.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `will_contests_flight`, `will_contests_home`, `will_contests_food`, `will_contests_kin` | colony, world | contests | window | Times the brain was asked about a reflex of the group. The same reflex is asked about at most once per `willContestCooldown` |
| `will_held_flight`, `will_held_home`, `will_held_food`, `will_held_kin` | colony, world | contests | window | Of these, those the brain won. Weaker reflexes held along with it are not counted |
| `will_energy` | colony, world | energy | window | Energy paid for holding (`EnergyLedger` flow `Will`, part of `flow_outflow`) |
| `will_held_deaths` | colony, world | creatures | window | Deaths of creatures that held a reflex back on their last tick |
| `will_survived_share` | colony, world | 0…1 | window | Creatures alive 30 s (`ColonyStats.WillSurvivalSeconds`) after they last held a panic back / those and the ones that died within it. Counted when the outcome is known. Empty when there was none |

All columns count creatures, not players. Everything is 0 (the share empty) with `willEnabled` off and in `NullPolicy` colonies.
Semantic change with `willEnabled`: `plans_started` grows, because a contest ends the running plan and may start another; the interrupted plan is counted under the cause `Reflex` as before.
Brains saved before version 17 are refused.
Recipe, the same `S`, `N` and `--scenario` for both runs:

```bash
bash tools/headless_run.sh --out runs/will_off --seconds 3600 --replicates 3 --set "rules.willEnabled=false"
bash tools/headless_run.sh --out runs/will_on --seconds 3600 --replicates 3 --set "rules.willEnabled=true"
```

In the second run read held / contests per group over time: a share that goes to 0 or to 1 in every colony means the price is wrong, not that the choice was learned.
Compare `will_survived_share` and `will_held_deaths` with `will_energy` for what courage costs, and `alive`, `mean_lifespan_s` and `starvation_death_share` between the runs.

## Columns added in revision 39 (obedience is a gene)

Three columns after `will_survived_share` (before the economy, building and perf columns), in world and colony rows. Later columns move, so read by header name.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `obedience_mean` | colony, world | 0…2 | snapshot | Mean gene `Obedience` of the living members. The world row pools all colonies, the wild one included. Empty without members |
| `obedience_sd` | colony, world | 0…2 | snapshot | Standard deviation of the gene over the same members (divided by their number). Founders drawn from the whole range have about 0.58 |
| `obedience_fitness_corr` | colony, world | −1…1 | snapshot | Pearson correlation of the gene with `EntityModel.GetFitness()`, computed like `skill_fitness_corr`: empty with fewer than 5 members or when either variance is 0 |

The columns show the gene also with `obedienceGeneEnabled` off, when it has no effect: that run is the neutral drift to compare with. Players are not counted.
The birth row of the life log carries the `Obedience` and `HandleBias` of the newborn.
Semantic change: `hintMaskBias` defaults to 4 instead of 30, so `plan_against_advice_share`, `plan_seek_started`, `plan_flee_started` and `plan_graze_started` grow with the gene on or off.
`rules.obedienceGeneEnabled=false;rules.hintMaskBias=30` gives the plan choice of revision 38.
Populations saved before checkpoint version 9 load with `Obedience` 1 in every creature: `obedience_sd` starts at 0 and only mutation and new founders widen it, so start this comparison from a new world.
Recipe, the same `S`, `N` and `--scenario` for both runs, at least 3 replicates:

```bash
bash tools/headless_run.sh --out runs/obedience_off --seconds 3600 --replicates 3 --set "rules.obedienceGeneEnabled=false;rules.lifeLogEnabled=true"
bash tools/headless_run.sh --out runs/obedience_on --seconds 3600 --replicates 3 --set "rules.obedienceGeneEnabled=true;rules.lifeLogEnabled=true"
```

Plot `obedience_mean` and `obedience_sd` against `time_s` per colony and replicate. Selection acts when the mean moves the same way in the replicates of the second run, or its colonies settle apart, by more than in the first run.
A mean that wanders as in the first run is drift; an `obedience_sd` near 0 within the first generations usually means a few founders left all the descendants, not that a value won.
Read `obedience_fitness_corr` for the direction, and `alive`, `starvation_death_share` and `plan_against_advice_share` for what the freedom costs.

## Columns added in revision 40 (beliefs take part in decisions)

Five columns after `obedience_fitness_corr` (before the economy, building and perf columns), in world and colony rows. The arm `knowledge_blind` adds one more `h_saturated_*` column, so read by header name.
A belief is the best expression of `KnowledgeSystem`: a formula that predicts the energy rate of its holder.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `belief_share` | colony, world | 0…1 | snapshot | Creatures with a formula / all creatures. Empty without creatures |
| `belief_distinct` | colony, world | formulas | snapshot | Different formulas by structure: operations and features in their order, constants left out (`KnowledgeMath.Structure`). The world row counts a formula held in two colonies once |
| `belief_taught_share` | colony, world | 0…1 | snapshot | Held formulas that came from another creature (depth above 0) / held formulas. Empty when none is held |
| `belief_depth_mean` | colony, world | hand-overs | snapshot | Mean number of hand-overs since the formula was found (`KnowledgeSystem.Depth`), 0 for the finder. Empty when none is held |
| `belief_wrong_share` | colony, world | 0…1 | snapshot | Held formulas whose squared error on the holder's newest quarter of samples is above that of the mean of its older samples / formulas that can be judged. A holder with fewer than `KnowledgeSystem.MinObservations` samples is not judged. Empty when none can be |

A formula that its holder improves by its own search counts as found by the holder: depth 0. A pair that hands copies with changed constants back and forth raises the depth at every accepted copy; an identical copy changes nothing.
The columns are filled also with `beliefsEnabled` off and in `knowledge_blind` colonies. Without `knowledgeEnabled` they are empty, and `belief_distinct` is 0.
Rules: `beliefsEnabled` (default on: the three brain inputs, the two features about things, trust in a teacher), `knowledgeTaughtSlack` (default 2, times the gene `Obedience`; 0 judges a lesson as before).
Saves: brains before version 18 are refused; population checkpoints from version 10 keep the formulas, versions 7 to 9 load without them. Observations are not saved, so after a load `belief_wrong_share` is empty for about `MinObservations` × `knowledgeObserveInterval` seconds.
Recipe, the same `S`, `N` and `--scenario` for all runs:

```bash
bash tools/headless_run.sh --out runs/belief_arms --seconds 3600 --replicates 3 --set "rules.armKnowledgeBlindFraction=0.5"
bash tools/headless_run.sh --out runs/belief_strict --seconds 3600 --replicates 3 --set "rules.knowledgeTaughtSlack=0"
bash tools/headless_run.sh --out runs/belief_off --seconds 3600 --replicates 3 --set "rules.beliefsEnabled=false"
```

In the first run compare `alive`, `starvation_death_share` and `mean_lifespan_s` of the `knowledge_blind` colonies with the `control` ones (column `arm`); use enough colonies or replicates that both arms are drawn.
Compare `belief_wrong_share` and `belief_depth_mean` of the second run with the first for what trust lets through. Two means do not show that the wrong formulas are the deep ones: they only make it possible.

## Columns added in revision 41 (creatures make things)

One world flow column, `flow_craft`, right before `flow_inflow` (outflow, energy, window): what creatures spent on the work of making things. Players are in no tracked stock and are not counted.
Four columns after `belief_wrong_share` (before the economy, building and perf columns), in world and colony rows. Read by header name.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `craft_attempts` | colony, world | attempts | window | Finished attempts of creatures. A work broken off or refused is not one |
| `craft_scrap` | colony, world | attempts | window | Attempts that gave no thing |
| `craft_flawed` | colony, world | attempts | window | Attempts that gave a flawed thing |
| `craft_sound` | colony, world | attempts | window | Attempts that gave a sound thing |

`craft_attempts` = `craft_scrap` + `craft_flawed` + `craft_sound`. The brain gets a reward only for what is new to its colony, so many `craft_sound` do not mean much reward.
Zero attempts everywhere: no recipe assets (`Tools/TheRavine/Setup/World Objects/Create Craft Things`, `Create Stone Tools`), or `craftEnabled` or `handleEnabled` is off.
Rules: `craftMemorySeconds` (120), `craftSoundReward` (1), `craftGainReward` (1).
Saves: brains before version 19 are refused, colonies learn anew. Population checkpoints from version 12 keep the best matches and the quality of held things, versions 7 to 11 load without them.
Recipe, the same `S`, `N` and `--scenario` for both runs:

```bash
bash tools/headless_run.sh --out runs/craft_on --seconds 3600 --replicates 3
bash tools/headless_run.sh --out runs/craft_unpaid --seconds 3600 --replicates 3 --set "rules.craftSoundReward=0;rules.craftGainReward=0"
```

A rising share `craft_sound` / `craft_attempts` in the first run and a flat one in the second means that the reward teaches; the same rise in both means that the use of the things does.

## Columns added in revision 42 (creatures at slot machines)

Two columns after `craft_sound` (before the economy, building and perf columns), in world and colony rows. Read by header name.

| Column | Scope | Unit | Kind | Meaning |
|---|---|---|---|---|
| `slot_spins` | colony, world | spins | window | Finished spins of creatures, one coin each. Spins of players are not counted, a spin broken off is not one |
| `slot_net` | colony, world | coins | window | What those spins won less what they cost; the money of a colony that is the house is not in it |

`slot_net` / `slot_spins` tends to -0.06 with the start values: the machine returns 0.94 of what it takes. The brain gets `slot_net` × `bountyRewardPerCoin`, at most `bountyRewardCap` either way.
Falling `slot_spins` with standing machines: creatures learn to leave them. Zero everywhere: no machine near them, `casinoEnabled`, `economyEnabled` or `handleEnabled` off, or empty wallets.
No save changed: brains and population checkpoints stay valid.
