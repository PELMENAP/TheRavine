# AI: population checkpoints and colonies

Root: `Assets/Scripts/EntitySystem/AI/`. Assembly: `EntitySystem`. Agent map: `docs/map/ai.md`.
Tests: `Assets/Tests/EditMode/` — `ColonyRegistryTests`, `AgentSnapshotCodecTests`, `NestSiteScoreTests`, `PredatorPressureTests`.

## Population checkpoints

- World authority captures live agents from motion slots and skips pending deaths. Colony IDs identify codex authors and optional brain files.
- Version 19 stores inherited emblems over v18 (fuel, wild founding, cells). Older saves use colony and parent ids. See [biosphere](biosphere.md), [body](body-ui.md).
- Version 16 adds directed experience to version 15 regions, landmarks and failures (`docs/map/spatial.md`). Without spatial records the writer keeps version 14.
- Population version 14 stores `BrainSlot` (`short`, `-1` for v7–v13) and `Stage` (`byte`, `0` for v7–v13) per colony so each colony keeps its assigned `SharedBrainPool` slot and development stage.
- Population version 13 stores colony and agent ID high-water marks, experiment arm, learning genome, nest location, food, hunger and leader.
  Version 13 stores the next building cell and the cell count as 16-bit integers. Versions 7 through 12 store one byte each.
  Version 12 adds the best match of a colony for each recipe number and the quality of a held thing; earlier versions load with no record and a sound thing.
  Version 11 adds the recipes a colony knows (`RecipeMemory`, `docs/map/craft.md`); earlier versions load with none.
  Version 10 adds the formula of an agent and its depth (at most `PopulationSnapshot.MaxBeliefNodes` nodes; `docs/map/lineage-knowledge.md`); earlier versions load without one.
  Version 9 adds the genes `Obedience` and `HandleBias`; versions 7 and 8 hold 64 genes and load with the neutral 1 and 0 (`PopulationSnapshot.FillMissingGenes`).
  Version 8 adds the state of a held food item (energy, maturity, virus; not the seed); version 7 loads without it.
  Version 7 also stores each colony's build sites (`PopulationSnapshot.Site`: anchor, shape, cells with the age of their last repair; `docs/map/buildings.md`); earlier versions are refused whole.
  Held objects came with version 5, help logs with version 3, mate id and compatibility loci with version 4.
- Agent records store identity, parent ID, position, simulation age, caste, phenotype, health, energy, stomach, carried food, stress, the loneliness timer,
  the stress level and the help log (partner id, balance, comfort accumulator and the ages of the last events).
- Startup checks scene capacity and gene ranges, prepares chunks, restores colonies and brains, then registers agent slots and resolves leaders and parents.
- Restore uses current phenotype capacities, without birth or initial energy credit. A missing parent keeps its ancestral ID and has no live target.
- Colony fields, membership, observations, plans, migration votes and skill topology are rebuilt. Attack, caste review and election timers resume on the simulation clock.
- Missing population starts founders. An empty checkpoint starts with zero agents. Missing or incompatible neural weights use initialized brains.

## Colony (`Assets/Scripts/EntitySystem/AI/Colony/` and the Nest, Caste, Population folders next to it)

- `ColonyState`: `Index`, `ColonyId`, `Arm`, `Genome`, `Brain`, `Nest`, `Pois`, `Stats`, members, leader, nest-site quorum.
  A nest-site vote is weighted by `ColonyState.SiteScore` (slope, relative height, food field, distance from the nest).
- Extra colonies (`SimulationRules.Culture.cs`: `extraCivilColonies` default 0, `minColonySpacing`, `extraColonyRadius`, `extraColonyCandidates`):
  at a fresh start `EntityManager.CreateColonies` adds them after `colonyOrigins` or the scenario and before the wild colony;
  `ColonySites.Choose` draws candidates around the spawn point, rejects those closer than `minColonySpacing` to any nest,
  scores the rest with `ColonyState.TerrainSiteScore` (the terrain and food terms of `SiteScore`, food from `ChunkFoodIndex.NestScarcity`) and takes the best;
  terrain that is not loaded counts as unknown and is used only without a scored candidate.
  Each has its own fresh brain and genome and never takes the shared `fallback` model; a saved world restores its colonies unchanged.
- Reseed (`ColonyPopulation.CheckExtinctions`, `ReseedColony`): rule `reseedMode` (`ReseedMode`): `CloneBest` (default;
  copy of the best same-arm donor's brain and genome, founders from its mutated genes),
  `MutatedClone` (the same plus Gaussian weight noise of `reseedWeightSigma` times each layer's weight RMS, `SharedHierarchicalBrain.AddWeightNoise`;
  weights only, not taus, biases or the reservoir), `Fresh` (new brain of the same architecture, `ColonyState.ResetGenome`, default founders).
  `ColonyState.BrainDonorId` is the donor colony of the last replacement (0 for fresh); `BrainOrigin` is `reseeded`, `fission` or `bud`, followed by `_mutated` or `_fresh` for those modes.
  The old brain is disposed after every agent that still uses it (a guest of another colony) is re-pointed to the new one.
- Fission (`fissionEnabled`, `fissionMembers`, `fissionShare`): when an extinct slot waits for reseed,
  `PickFissionParent` takes the same-arm colony with the most adults above `fissionMembers` (`ColonyState.AdultCount`) instead of the best colony;
  the slot is reseeded from it in the selected mode and `fissionShare` of its members are moved (`ColonyPopulation.MoveMember`, rebound to the new brain, placed near the new nest).
  Without a parent the ordinary reseed runs.
  No branch on caste or player.
- Hungry agents (`PlanCatalog`, `EntityModel.Cycle.cs`): hint `StoredFood` is `ComputeStoredFood`, the portion rule and juvenile reserve of `ComputeNestFood` from anywhere
  (a store under the reserve counts only while the colony has no juveniles). A hungry `Seek` with no food in sight and `StoredFood` walks home (`Nest` direction, not a search leg)
  and eats where `NestHasFood` holds; with an empty store it explores as before. A hungry `Seek` fails by legs at `seekHungryMaxLegs` (a sated one at the drawn `Legs`);
  after the remembered directions it goes `Frontier` `seekFrontierLegs` times, then one `Levy`. `PlanCatalog.ExecMask` replaces `EntryMask` in the brain: a hungry agent in any plan but `Rest`
  with no action open but `Idle` gets `MoveTo` toward `Frontier`; with another action open its `Idle` is advised against (`ExecAgainst`).
  `Idle` was never in `EntryMask`: the dead end was an infeasible plan that
  skipped the executor and started no command. Measures: `NoteHungryTime`, the Hunger section of `docs/simulation_log.md`.
- Plan bias (`Assets/Scripts/EntitySystem/AI/Plans/PlanBias.cs`, hot): `CoordBias = CoordOwn + HintWeight × CoordAdvice` in `EntityBrainContext`, combined by `EntityModel.SubmitDecision`.
  Own terms (`PlanBias.Own`: virus modifiers, `GeneticParameters.PlanBias`) are never scaled.
  Advice (`PlanBias.Advice`, `LeaderPrior`, `UtilityPrior`): alarm, night rest, winter harvest, hunger, foreign land, scarcity, quorum, pressure, caste hunt bias and affinity, leader, utility.
  `EntityBrainContext.HintWeight` is the rule `hintWeight` × `HintMul`, the gene `Obedience` of the agent (0 to 2, `ExpressObedience`). A new term that is an opinion of the rules goes to advice.
  `obedienceGeneEnabled` (default on): off, the multiplier is 1 and `HandleBias`, the inborn taste for `Handle`, is silent; both genes still pass on and mutate.
  `Obedience` does not touch reflexes, their force or the will. Tests: `ObedienceTests`.
- Law and opinion (`PlanCatalog`): `EntryMask`, `IsFeasible`, `ExecMask` say what the body can do and cost `planMaskBias`.
  `IsAdvisedAgainst` (grazing walk when sated, `Seek` when neither hungry nor low on storage, `Flee` without a threat) and `ExecAgainst` cost `hintMaskBias` (4) × `HintWeight`,
  divided like every bias by the agent's softmax temperature: a price, not a ban.
  A plan started against advice runs; `ColonyStats.PlansAgainstAdvice` counts it (`plan_against_advice_share`). Tests: `PlanAdviceTests`.
- Things (`handleEnabled`, default on; `EntityModel.Objects.cs`): `PlanKind.Handle` is one step, `Take`, `Put` or `Craft`, on any side, with no advice.
  Only `Craft` (`docs/map/craft.md`) and a coin in a slot machine can earn a reward. The hands keep the quality of the thing; nest, stone stock and building take sound units only.
  Every body, wild or with full hands, sees the nearest thing it can lift (`handleMaxWeight` × carry) and feels the one it holds: ten inputs from `ObjectTraits`.
  `ObjectTraitsTable` derives weight, heat, nutrition, toxicity and solidity from `ObjectInfo`; food never burns. The own put cell is overlooked for `objectRevisitSeconds`.
  `PutCommand`: at the nest the side `Nest` deposits, any other side is the ground; elsewhere always the ground, first cell clear of the body, or a failure.
  With bare hands and no load, `Put` beside a slot machine is a spin of one coin (`EntityModel.CanSpin`): the machine is the nearest thing seen, within `eatRange`,
  the wallet holds the coin and the house covers it. It takes `slotSpinSeconds`, then `TryFinishSpin` settles it by `SlotMachine` with the entity id; broken off it costs nothing.
  The hint is the same `CanPut`, without advice. Reward: net coins × `bountyRewardPerCoin` within ± `bountyRewardCap`, below zero on average. Tests: `SlotCreatureTests`.
  A bare load becomes a pile (`ChunkFoodIndex.TryAddCorpse`). Food keeps its state in the hands: `FoodThing`, `TryLiftThing`, `SettleThing`; `HeldEnergy` counts as body energy in the ledger.
  Take and Put teach together at the put, when the thing came `handleXpMinDistance` or more; the player the same through `PlayerHandling`. `HandleLog` serves the log only.
  Tests: `HandleThingsTests`, `HandleLogTests`.
- Budding (`buddingEnabled`, default off): `ColonyState.NestScore` is `ColonySites.Quality` of the nest place, set once per window by `EntityManager.RefreshNestScore`.
  Exploratory arrivals vote through `ColonyState.CastSiteVote` outside `Migrate` when the site beats `NestScore + BuddingMargin`; a site's quality is the mean of its voters' scores.
  They count for budding only: `TryGetQuorumSite(migrateOnly: true)` (`RefreshQuorum`, `MoveNestCommand`) reads votes cast in `Migrate`.
  `ColonyPopulation.TickBudding` (once per window, authority only) asks `ColonyBudding.CanBud`: a quorum site better by the margin, `buddingMinAdults`, `buddingMinStorage`, `buddingCooldown`.
  From `buddingMinAdults` to `buddingCrowdAdults` (`ColonyState.Crowding`) the margin falls to 0 and the cooldown to `buddingCrowdCooldown` of its length.
  A site is at least `buddingMinDistance` from every other civil nest, for a bud also from the parent's (`ColonyState.HasSpace`).
  Slot: `ColonyBudding.PickExtinctSlot` (same arm and crossover; `ColonyState.Found`), else `EntityManager.AddRuntimeColony` below `buddingMaxCivilColonies`; the brain is `AdoptDonor` (origin `bud`).
  `ColonyBudding.PlanMove` moves `buddingShare` of adults and juveniles with `MoveMember` (the parent keeps `buddingMinAdults / 2`); `MoveStorage` moves `buddingStorageShare`; `NoteBud` clears votes.
  An extinct slot waits `buddingSlotWait` more before the reseed. `nestRelocationEnabled` off keeps `QuorumReady` unset (`RefreshQuorum`): `MoveNest` is never chosen; brain layouts are unchanged.
- Merging (`colonyMergeEnabled`): `ColonyPopulation.TickMerging` (once per window) takes the smallest colony with fewer than `colonyMergeMembers` for `colonyMergeDelay`,
  older than `colonyMergeGrace` (`ColonyMerging.PickSmall`); one member per window joins the nearest colony of the same arm and crossover and walks there.
  The last one takes storage, stone and treasury (`MoveBelongings`, `WorldEconomy.ColonyMerged`); the slot is then extinct. Player bodies are not moved.
- `ColonyPopulation.MoveMember(model, to, bindToTargetBrain)`: the one place that changes an agent's colony:
  leader cleared, caste bucket and member slot moved, `EntityModel.Rebind` (interrupts plan and command, sets `Colony` and `Nest`), `SpeechBus.SetColony`,
  skill block reset against the new colony graph, grid marked stale, position near the new nest.
  The brain binding is separate: `BrainComponent` holds its own brain reference, so an agent can live in colony B and decide with the brain of colony A.
- Joining by residence: `CreatureCore.StepResidence` accumulates `NestResidence` seconds while a creature stays inside a civil nest radius; at `colonyJoinSeconds` it is a join.
  A wild agent queues `EntityModel.OnJoinColony`; `ColonyPopulation.ProcessPendingJoins` (tick window close) runs `JoinColony` (free slot, `Transfer`, worker caste).
  A player body takes the same call from `PlayerEntity` and is accepted when `HasFreeSlot` holds; it is not a member slot of the colony.
- `ColonyMarks`: the one writer of presence, food, sickness, hazard, harm and trail marks into `NestState`, used by `EntityModel` and `PlayerBody` (the trail only by `EntityModel`, on a delivery).
- Migration votes require dry ground within the configured distance band. The final site must be dry and within one nest radius of the agent committing the move.
- Colony genome (`ColonyGenome` in `Assets/Scripts/EntitySystem/AI/Colony/ColonyGenome.cs`):
  `BaseLearningRate`, `MaxGradientNorm`, `EntropyRegularization`, the genes that only the shared training reads (`DelayedPerceptron.EnqueueTraining`).
  `ColonyState` starts it at the middle of the `GeneticParameters.ParameterRanges` of each gene, moved towards a random point by `colonyGenomeInitialSpread` (0 by default,
  so colonies do not differ before selection;
  1 is the full range), and pushes it to the brain (`SharedHierarchicalBrain.SetLearningGenes`) for a new brain and in `ReplaceBrain`;
  when an extinct colony is re-founded from the best donor colony of the same arm (`ColonyPopulation.PickDonor`, `ReseedColony`;
  without such a donor the colony keeps its brain and gets default founders) `ColonyState.InheritGenome` copies the donor genome with mutation (`colonyGenomeMutationChance`,
  step from `ParameterRanges`).
  The per-agent copies of these three genes stay in `GeneticParameters` but the training no longer reads them while the brain has a colony genome.
  Behavioural genes (including `SoftmaxTemperature` and `EntropyAlpha`) stay per agent.
- Crossover mode: `ColonyState.Crossover` decides how a child of this colony is recombined
  (`BirthRule.Resolve`: parent colony, else mate colony, else uniform; `EvolutionService` learning-gene refresh: the refreshed colony).
  Linked crossover (`GeneticParameters.LinkedCrossover`) is described in `docs/map/lineage-knowledge.md`; the draw and donor rule in `docs/map/ai-experiments.md`.
- Trading genes: `ColonyState.TradeGenes` (`ColonyTradeGenes`), drawn with the genome, inherited by `InheritGenome`; see `docs/map/economy.md`.
  `LendReadiness` is the risk up to which the colony and its creatures lend (`LoanBook`); a young colony's credit history passes to its bud.
- Money deals reach a creature through `ColonyTaskBoard` funded tasks and `EntityModel.Recruit` (caravan guards); hunger and threat override both.
- `ColonyState.Pressure`: 0..1, raised by damage from a foreign attacker and by `Killed` deaths, decays with `pressureTau`.
  It raises the soldier stimulus in `EntityManager.ChooseCaste`, lowers the vote weight the quorum needs (`pressureQuorumRelief`),
  adds to the nest danger term of migration and to the `Migrate` plan bias.
- Wild colony: `ColonyState.PackCentre` and `PackCount` are refreshed once per window by `EntityManager.UpdatePack`;
  the instinct `InstinctBits.Pack` pulls a creature farther than `packRadius` back toward the pack (`DirectionKind.Kin`);
  predators spawn within `predatorPackSpread` of a pack member;
  boid weights come from `packBoid*`.
  `CasteModifiers.Fear` (`predatorFearMul`) scales outnumbered, startle and foreign-harm stress; `CasteModifiers.HuntBias` (`predatorHuntBias`) biases the `Hunt` plan.
- `NestState` (`Assets/Scripts/EntitySystem/AI/Nest/NestState.cs`): channel fields in `NativeArray`, read through `ColonyFieldView`.
  A mark wakes the decay job; once the total mass is under `nestIdleMass` the field is cleared and no job is scheduled until the next mark. Markers `NestState.BeginTick`, `EndTick`, `DecayComplete`.
- Channels (`ColonyChannel`): `Food`, `Danger`, `Trail`, `KinDeath`, `Explored`, `Sickness`, `Territory`.
- Panic (`InstinctJob`): threat is the larger of the felt danger and stress x `panicStressWeight`, so stress alone does not hold an agent in flight. Hunger never interrupts an attack under way.
  A growing body, agent or player, pays `juvenileUpkeepMul`..1 of the upkeep (`CreatureCore.GrowthUpkeepMul`).
- Flight and raids: a panicking agent with a cause outside the danger field (`EntityModel.SensesThreat`: attacker, stranger, hazard, warning)
  marks `Danger` through `ColonyMarks.Flight` (`flightDangerMark` per second), as a fleeing critter does; `NestRaid.Bite` (`nestRaidPortion`,
  `nestRaidDangerMark`) lets a body in another colony's nest take its storage: `EatCommand` for agents, critters by `ICritterEnvironment.TryRaidNest`; the loss is `ColonyStats.StorageStolen`.
- `ColonyTaskBoard` (`ColonyState.Tasks`, `Assets/Scripts/EntitySystem/AI/Colony/ColonyTaskBoard.cs`): fixed-capacity shared task marks, ephemeral (never saved, cleared on `Relocate`).
  A task is a position, a `TaskKind` (`BringFuel`, `BringFood`), a remaining budget of completions and an expiry on `SimulationClock`; rules `task*` in `SimulationRules.Colony.cs`.
  One posting rule for everyone, `ColonyTaskBoard.TryPost`: civil colony, position inside its nest, `Need` of the kind above zero, per-poster cooldown `taskPostCooldown` (a refusal starts none).
  `Need` reads the warmth in the poster's cell and the nest storage fraction, the same values for an agent and a player body.
  `SignalCommand.BeginMark` and `RequestMark` share the cooldown. A threat signal uses `ColonyMarks.TryWarn` instead of a task (`EntityModel.PostTask` checks `SensesThreat`).
  A mark merges within `taskMergeRadius` of the same kind: the expiry extends, the budget is `min(left, taskBudget)`; a full board drops the task that expires first; no priority, owner or order.
  `Complete` pays `taskReward` to the brain of an agent finishing the matching deed (`PutCommand`) within `taskRadius`, once per completion.
  It lowers the budget; a player fuel deposit lowers it too.
  The board creates and pays no energy.
- `ColonyNeedsReading` (`Assets/Scripts/EntitySystem/AI/Colony/ColonyNeedsReading.cs`): one blittable reading of the nearest live task and the nearest building site that needs work, by `Fill`.
  `EntityModel.ComputeTask` takes the task values and the `BuildNeed` slot from it (`withTarget` off: no scan for the next cell); a player body fills the same reading with the target on.
  `docs/map/colony-ui.md` shows it to the player; a wild colony or none gives an empty reading.
- `ColonyPoiBoard`: shared points of interest; `Offer` merges, `ReportEmpty` lowers `EnergyEma` of a point within the merge radius and never creates one.
  `ColonyStats`: counters per colony.
  `EnergyLedger`: energy flows of the world.
- `SeasonClock`: season value and winter test from `SimulationRules.Frame`; `WinterApproach` feeds agents, `WinterTint` (smooth both ways) feeds the grass shader.
- `CasteThresholdSystem` (`Assets/Scripts/EntitySystem/AI/Caste/CasteThresholdSystem.cs`): per-agent caste thresholds, SoA.
- `ColonyFood`: food regrowth and corpses. `EvolutionService`: fitness statistics, partner selection, crossover.
  `EvolutionService.TournamentPick`: `TournamentSize` picks with replacement among the consenting same-colony candidates; a decline needs a same-colony candidate and none consenting.
  `ColonyPopulation.TryBirth` books `ColonyStats.BirthsSexual` (with a mate) or `BirthsClonal`.
- `InfectionCoordinator`: wrapper over `InfectionService`; see `docs/map/virology.md`.
