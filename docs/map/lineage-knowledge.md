# Lineage and knowledge
Roots: `Assets/Scripts/EntitySystem/AI/Lineage/`, `Assets/Scripts/EntitySystem/AI/Knowledge/`. Assembly: `EntitySystem`.
Rules: `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Lineage.cs`, `Assets/Scripts/EntitySystem/AI/Rules/SimulationRules.Knowledge.cs`.
Tests: `Assets/Tests/EditMode/LineageTests.cs`, `Assets/Tests/EditMode/PlayerLineageTests.cs`, `Assets/Tests/EditMode/KnowledgeTests.cs`, `Assets/Tests/EditMode/BeliefTests.cs`,
`Assets/Tests/EditMode/SoaSwapBackTests.cs`.

## Entry points
| Type | File | Role |
|---|---|---|
| `LineageStore` | `Assets/Scripts/EntitySystem/AI/Lineage/LineageStore.cs` | Two-parent records by entity id; `Relatedness`; held by `ColonyPopulation.Lineage` |
| `MateLoci` | `Assets/Scripts/EntitySystem/AI/Lineage/MateLoci.cs` | 32 inherited compatibility loci: `Cross`, `Mutate`, `Pair`, `Conflicts`, `Viability`, `Divergence` |
| `GeneticDistance` | `Assets/Scripts/EntitySystem/AI/Lineage/GeneticDistance.cs` | Normalised distance of two `GeneticParameters` over fixed gene ranges |
| `GeneticParameters` | `Assets/Scripts/EntitySystem/AI/GeneticParameters.cs` | `Crossover` (uniform), `LinkedCrossover` over 8 `LinkageGroups` (gene `RecombinationRate`); mode: `CrossoverModes` |
| `KnowledgeSystem` | `Assets/Scripts/EntitySystem/AI/Knowledge/KnowledgeSystem.cs` | Per-agent SoA: samples, best and taught expression, depth, `Observe`, `Search`, `Teach`, `Predict`, `Belief` |
| `KnowledgeMath` | `Assets/Scripts/EntitySystem/AI/Knowledge/KnowledgeMath.cs` | Postfix expressions of at most 16 nodes: `IsValid`, `Evaluate`, `Mutate`, `ModelCost`, `DataCost` |

## Lineage data flow
1. `ColonyPopulation.RegisterEntity` writes `LineageStore.Birth` for every spawn and restore; `ProcessPendingDeaths` writes `Death`.
2. `EntityModel.MateId` and `EntityModel.MateLoci` are set once in `RegisterEntity` (`SetLineage`); founders have loci 0.
3. With `mateLociEnabled`, `SpawnChild` crosses the parent and mate loci, mutates them and rolls `Viability` of the `Conflicts` count.
4. An inviable embryo costs the parent the reproduction energy (`EnergyFlows.Reproduce`) and counts as `BirthFailure.Inviable`.
5. Conflicts are Dobzhansky–Muller pairs: a pair hurts only when both derived alleles meet, so diverged lines clash only in hybrids.
6. `EvolutionService.LociDivergence` compares sampled allele frequencies of two colonies (diagnostic only).
7. Population checkpoint version 4 stores `Mate` and `MateLoci` per agent. The ten building genes are one linkage group: `docs/map/buildings.md`.
8. `IBreeder` is the creature contract of birth (`EntityModel`, `PlayerBody`); `BirthRule.CheckParent` and `Resolve` hold the reserve, consent, incompatibility, loci and transfer checks.
9. `EvolutionService.SelectMate` pools nearby agents and `PlayerPresence` bodies; `TournamentPick` runs its tournament among the candidates with `CreatureCore.AcceptsMate`.
   `AcceptsMate`: courting and energy above `mateConsentMinEnergy`; `BirthRule.ParentReserveHolds` is the reserve arithmetic of `CheckParent`; `CreatureReasons` reads both.
   `CreatureCore.CanReproduce`: the initiator predicate of `PlanHint.CanReproduce`, `CourtGate` and `CreatureReasons`.
10. A tournament with same-colony candidates and no consenting one is `BirthFailure.NoConsent`; `mateConsentEnabled = false` restores the old unconditional choice.
11. `LineageStore.IsDescendant` finds descendants within `MaxDepth`; `ColonyPopulation.QueueSuccession` uses it to choose the heir of a player body.
    `BodyHeir` also carries the heir's `SkillInheritance`.

## Knowledge data flow
1. `EntityModel.StepKnowledge` runs in `RunCycleTail` after `UpdateStress`, only with `knowledgeEnabled`.
2. Every `knowledgeObserveInterval` the agent records its own features (day phase, season, at nest, food proximity, energy, stress, weight of the held thing, proximity of the nearest thing).
3. The target of a sample is the energy rate measured until the next sample, so a prediction never sees its own outcome.
4. `Search` mutates the best expression (or tries a taught one), fits on the oldest 75 % and confirms on the newest 25 %.
5. Score is `ModelCost + DataCost` (MDL proxy); acceptance needs a `knowledgeMinGain` gain on fit data and no loss on held-out data.
6. Reward is the held-out improvement over the incumbent, bounded by `knowledgeRewardCap`, and only when it beats the mean baseline.
7. `Teach` copies the best expression to the nearest kin within `knowledgeTeachRadius` with copy errors; the receiver revalidates it.
8. With `knowledgeTradeEnabled` an agent may pay one of another colony for `Teach` (`paid`); `TryTakeVerdict` tells whether its own `Search`
   accepted the expression, and the second half of the price follows only then (`NewsMarket`, `docs/map/economy.md`). A player has no knowledge row.
9. Beliefs (`beliefsEnabled`, default on): `KnowledgeSystem.Belief` holds three brain inputs (`InputVectorizer.BeliefOffset`): `tanh` of the prediction now,
   `tanh` of its difference between at the nest and away, and 1 with an expression. Refreshed by `Observe`,
   an accepted `Search` and `TryRestore`; the tick copies them (`BeliefInput.ForColony`).
   Off: the slots, the two features about things and the trust below are 0.
10. Trust: a freely taught expression is judged with an allowance of `knowledgeTaughtSlack` × the expressed `Obedience` in both comparisons; a paid one and the creature's own mutations without it.
   Accepting on trust earns nothing. The formula it replaced is kept (not saved): until the creature does better than it on its present samples, a gain is paid only above it.
11. `KnowledgeSystem.Depth`: hand-overs since the expression was found. An accepted mutation of its own is a new find with depth 0; hearing an identical expression changes nothing.
12. The best expression and its depth are saved with the agent (`docs/map/ai-colony.md`); observations are not. `TryRestore` checks `KnowledgeMath.IsValid`; an invalid one is dropped with a warning.
13. `BeliefCensus` (`Assets/Scripts/EntitySystem/AI/Debug/BeliefCensus.cs`) counts beliefs for the `belief_*` columns of the simulation log; nothing else reads it.

## Invariants
- No sensor reads lineage records, relatedness or loci; they are diagnostics and inheritance only.
- The knowledge reward is extrinsic reward. A belief is never rewarded for being shared or held.
- `KnowledgeSystem.Search`, `Observe` and `Teach` allocate nothing after construction.
- `KnowledgeSystem` exists only when `knowledgeEnabled` was set at `EntityManager.Awake`.

## Hot paths
`EntityModel.StepKnowledge` is part of the agent tick: `docs/map/HOT_PATHS.md`, section Agent tick.
