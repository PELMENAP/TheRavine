# AI: skills and stress

Root: `Assets/Scripts/EntitySystem/AI/`. Assembly: `EntitySystem`. Agent map: `docs/map/ai.md`.
Tests: `Assets/Tests/EditMode/` — `SkillGraphTests`, `SkillGraphAgentTests`, `StressTests`, `SocialReliefTests`, `HelpLogTests`.


## Skills (`Assets/Scripts/EntitySystem/AI/Skills/`)

Design: `docs/design/skill_graph.md`. Rules: `SimulationRules.Skills.cs`; `RulesFrame` mirrors the fields the math reads.

- `SkillAtlas`: ScriptableObject, one per world; points, `PotentialRow` adjacency masks, per-skill curve and XP cost, XP table by `EntityAction` and `SkillEvent`.
  `SkillAtlas.Active` is bound by `SkillAtlas.Bind`; unbound it is `SkillAtlasBuilder.BuildDefault()` with a fixed seed, so every machine builds the same atlas.
- `SkillAtlasBuilder`: Poisson points, Bowyer–Watson Delaunay, flat rim triangles dropped, so no links cross (`HasCrossing`); K5 check (`HasK5`).
  `SkillAtlas.Untangle` (from `Bind`) links a stored atlas with crossings anew; `SkillTopologyPacket.FitTo` drops links the atlas lost from a save.
  Unity upgrades the old 18-node default on editor load. Old saves retain levels and peaks for the first 16 channels and get a new forest. Brain v21 has 199 inputs.
  The editor menu `Tools/TheRavine/Setup/Skills/Build Atlas` is `Assets/Scripts/Editor/SkillAtlasMenu.cs`.
- `SkillGraphTopology` (+ `.Tarjan`): `Active` rows, `IslandMask`, `PrunedMask`, budget;
  `Create`, `TryBuild`, `TryPrune`, `TryRestore`;
  one iterative Tarjan pass rebuilds bridges, `CliqueSize`, `CycleFactor`, `ComponentOf`.
- `SkillGraphMath`: static rules 1–12 of the design, Burst-compatible, rules by `in RulesFrame`.
- `SkillGraphStore`: per-agent SoA (`Levels`, `Peaks`, `LastUsed`, `Talents`, `Roots`, `Dirty`, `XpPool`); `Reset`, `Retarget`, `AddXp`, `Materialize`, `RemoveSwapBack`.
- `SkillInheritance`: levels and peaks of one store block, one bounded copy per succession (`Capture` materialises the decay first, `Apply` clamps and writes);
  `BodyHeir.Skills` carries it and `PlayerSkillGraph.CreateInherited` builds the player graph from it, keeping the heir's skill genes.
- `SkillGraphQuery.Fill` writes a `SkillGraphSnapshot` for a view through `ISkillGraphSource`; `ISkillGraphCommands` is the command side (`PlayerSkillGraph` implements both).
  View: `docs/map/inventory-ui.md`.
- `SkillModifiers`: one multiplier per `SkillChannel`; `From(store, index, topology, atlas)`.
- Skill input: `InputVectorizer.SkillSlots` (`SkillChannel.Count − 1`) slots at `SkillOffset`, before the trait slots. `EntityModel.ApplyTuning` encodes the `SkillModifiers` it already computes
  (`SkillInput.Encode`: slot `c − 1` = `clamp(log(m_c) × skillInputScale, −1, 1)`, neutral 0) into a cached array that `VectorizerFrame.Skills` passes on.
  `SkillInput.ForColony` returns null for a colony of the arm `SkillBlind`: its slots read 0, stats still change.
  `EntityModel.SkillIndex` (mean `|slot|`) feeds the log column `skill_fitness_corr`.
- `SkillGraphXp.Award` adds the XP of a completed `EntityAction`; `EntityCommandRunner.Finish` calls it through `EntityModel.AwardSkillXp` for every creature.
  `SkillPractice` accumulates movement, running and terrain time separately. `MotionSystem` supplies moved seconds for agents. The server samples displacement for players.
  `SkillGraphStore.Invest` spends a fixed step through `AddXp`. Players choose manually. Agents rank reachable skills by need, talent and current level.
  `SkillLevelsPacket` carries hundredths of XP. `PlayerSkillSave` persists the balance. A successor starts with an empty pool.
  With `handleEnabled` a take is taught at the put, and only for a thing moved `handleXpMinDistance` or more.
- `EntityModel.RefreshSkillTuning` re-expresses tuning at the start of a cycle when the store `Dirty` flag is set; `EntityTuning.Express` with `SkillModifiers` and `CasteModifiers.Combine`.
- A paid lesson adds XP to the student's own finished actions: `LessonXp.Apply` from `EntityModel.AwardSkillXp` and `PlayerSkillGraph.Award`,
  through `SkillGraphStore.AddXp` with a level ceiling below the teacher's (`docs/map/economy.md`). No action, no XP.
- `SkillDecayJob`: Burst sweep over a sliding window of agents from `EntityManager.SweepSkills`; reads per-colony cycle factors published by `SkillGraphStore.PublishColony`.
- `EntityManager.SolveSkills` runs `SkillGraphSolver.Step` once per colony per `SkillSolverInterval`. It reads members by manager index.
  `EntityModel.ReadSkillNeeds` samples hunger, wounds, stress, exposure, threats, load and role. `FillNeeds` reads shortages, pressure, craft failures, sites and population.
  `skillPersonalShare` blends each body with the colony for spending, and the mean of all bodies with the colony for links. No brain or plan frequencies enter the choice.
  Links that unlock a skill take priority over extra routes to a reachable skill.
  Neural inputs still describe earned effects. Player auto-links use the existing structural preferences in `StepSingle` and leave XP untouched.
  `ColonyState.SkillTopology` is the colony graph, the wild colony owns one too.
- Skill genes (`SkillOriginX/Y`, `Plast*`) are phenotypic: `CopyLearningGenes` never overwrites them. Saved brains do not hold genes.

## Stress

- `EntityModel.Stress` (0..1, raw) is raised by `AddStress(amount, source)` and decays in `RunCycleHead` (`stressTau`, faster at the nest).
  `ColonyStats.RecordStress` adds the amount actually added (after saturation) to the source `Threat` (startle, fire, outnumbered, foreign harm, kin death, leader succession), `Hunger`,
  `Cold`, `Lonely` or `Task`.
- With `stressSourcesEnabled` (`EntityModel.Stress.cs`, `UpdateStress`, called in `RunCycleTail` after the environment drain multiplier):
  hunger `stressHungerRate × (1 − energy / stressHungerThreshold)` below the threshold;
  cold `stressColdRate × max(0, EnvironmentDrainMul − 1)` outside the nest at night or in winter;
  loneliness `stressLonelyRate` once the agent has had no kin within `lonelinessRadius` for `lonelinessWindow` seconds (`SurveyOutput.KinNear`,
  counted by the survey job within `SurveyInput.KinRadius`, set only with the flag;
  timer `EntityModel.LonelySeconds`);
  task failure `stressTaskFailure` when a plan ends `Failed` (`PlanRunner.End` → `NoteTaskFailure`).
  All rates are per second of cycle `dt`.
- Contagion (`stressContagionEnabled`, needs `stressSourcesEnabled`): `SurveyJob` counts creatures within `stressContagionRadius` (`Near`)
  and those at `StressLevel` 2 (`AlarmNear`, grid flag `Alarm` set at `Rebuild`); `CreatureCore.ContagionStressRate` adds `stressContagionRate × AlarmNear / Near` (source `Contagion`).
- `StressSmooth` is an EMA of the raw value (`stressSmoothTau`).
  `StressLevel` (0 calm, 1 stressed, 2 high) uses two pairs of thresholds with hysteresis on the smoothed value: `stressStressedEnter`/`Exit`, `stressHighEnter`/`Exit`.
  `StressEffect` is the smoothed value while the level is above calm and 0 otherwise or with the flag off; all consequences read it.
- Consequences (formulas in `CreatureCore`, all neutral at effect 0): basal drain `× (1 + stressDrainMul × s)`;
  detection radius `× (1 − stressRadiusShrink × s)`;
  discount `gamma ^ (1 + stressDiscountMul × s)` per agent through `EntityBrainContext.Gamma` (coordinator and executor TD, goal return, terminal flush, plan return);
  learning rate of each training ticket `× max(stressLrFloor, 1 − stressLrMul × s)` through `PerceptronContext.LearningScale` (the colony genome is not touched);
  plan abandon chance `stressAbandonChance × s` at each plan step (the plan ends `Interrupted`);
  habit shift (`stressHabitMul`, default 0): every `Urge` rate of `InstinctJob` `× (1 + stressHabitMul × s)`
  (`CreatureCore.StressHabitMul`, `s` in `InstinctInput.StressEffect`); same for every creature.
  `EntityBrainContext.SetStressScales` is written every cycle.
  The input size is unchanged.
- Social relief (`socialReliefEnabled`;
  the pair rules need `helpLogEnabled`): `EntityModel.RelieveStress(amount, kind)` lowers the raw stress and books the amount in `ColonyStats.ReliefSum` (`Comfort`, `Feed`, `Rest`, `Nest`).
  `Nest` is the extra decay at the nest over the ordinary `stressTau`, booked every tick whatever the flags.
- `GiveCommand`: with the flag on the branch order is feed (a kin in range needs food and the giver has some), groom (a sick kin), comfort (`EntityModel.FindMostStressedKin`:
  stress above `comfortMinStress`, pair cooldown, ties within `comfortTieEpsilon` broken by the help-log balance).
  Comfort costs `comfortEnergyCost` at the start (booked as `EnergyFlows.Social`) and `comfortDuration`;
  at the end, if the partner is still alive and in range, `SocialRelief.Comfort` gives the partner `comfortRelief × stress × (1 − accumulator / comfortPairCap)`
  (never above the remaining room under the cap), the giver `comfortSelfShare` of that, and updates both help logs and `AnomalyDetector.NoteRelief`.
  The accumulator is the pair's decayed relief over `comfortPairWindow`, kept in both logs, so a loop between two agents is bounded by `comfortPairCap`.
  With the flag off the old two branches run unchanged.
- Feeding: `SocialRelief.Feed` (called for every transfer, the player path would call the same method with the player's `CodexAuthor` id) writes the receiver's and giver's logs,
  counts the transfer (`GiveTransfers`, `GiveReciprocal`), calls `AnomalyDetector.NoteTransfer` and, with the flag on,
  relieves the receiver by `feedRelief × closed share of need × stress` (the giver gets `giveSelfShare` of it);
  a transfer is reciprocal when the same pair transferred the other way within `helpReciprocalWindow`, and then gives no relief.
  `giveTransferLoss` of every portion is lost and booked in `EnergyFlows.Social`.
  Without a help log the relief is not given.
- Joint rest: while the `Rest` plan runs, each `RestCommand` step relieves `min(restReliefCap, restReliefRate × resting kin)` per second;
  resting kin are those counted by `RestingKin` (neighbour query, kin running `Rest`), not the survey kin count.
- `HelpLog` (`Assets/Scripts/EntitySystem/AI/Social/HelpLog.cs`, only with `helpLogEnabled`, registered in the `ServiceLocator`):
  SoA `NativeArray<HelpEntry>` of `helpLogSize` entries per `ManagerIndex`;
  an entry holds the partner id (`EntityId`, `CodexAuthor.ForPlayer` for players), balance (received minus given, decayed lazily by `helpBalanceTau`),
  comfort accumulator and the times of the last comfort, gift given, gift received and meeting.
  A new partner replaces the free slot or the entry with the oldest meeting.
  `Reset` at spawn, `RemoveSwapBack` through the `AgentSoaRegistry`, saved in the agent record.
- `PlanHint.KinStressed` (bit 34) is set while the nearest creature is a stressed kin; it only opens `Give` in the `Court` plan.
- Player stress (`playerStressEnabled`): `PlayerStress` uses the same `CreatureCore` hunger, cold and contagion rates (`EntitySpatialGrid.CountAlarmed`) and raises basal drain; it is not saved.

## Will: holding a reflex back (`willEnabled`)

Files: `Assets/Scripts/EntitySystem/AI/Entity/EntityModel.Will.cs`, `Assets/Scripts/EntitySystem/AI/Instinct/InstinctSystem.cs`. Tests: `WillPriceTests`, `WillContestTests`, `WillLearningTests`.

1. `InstinctJob` meets a new reflex: `InstinctOutput.Contest`. `EntityModel.TryAskBrain` interrupts the plan and the command; the brain is asked in the same tick.
2. `EntityBrainContext.Will` is `max(0, aux)` of the coordinator output `SharedHierarchicalBrain.WillAux`, given with the new plan.
3. `EndCycle`, `AnswerReflex`: will above the force and energy to pay: the plan starts. Otherwise the reflex starts in the same tick.
4. `InstinctSystem.Answer` keeps the answer in `InstinctState` (`Held`, `Will`, `HeldPlan`, `NextContest`).
5. While the plan runs, every reflex weaker than the will stays held. A stronger one opens a contest. An answer stands at least `willContestCooldown`.

- Force: `willForce` by reflex, `CreatureCore.WillForce` adds stress (`willStressForce`). Brain input: `InputVectorizer.DemandOffset`, four groups of `InstinctBits.GroupOf`.
- Price: `CreatureCore.PayWill` of the strongest held reflex that presses this tick, booked as `EnergyFlows.Will` and `StressSource.Will`.
  Energy at or below `starvationThreshold` pays nothing: every reflex is obeyed.
- A held urge presses while its condition lasts, without a draw: otherwise holding a rare draw would cost almost nothing.
- Learning: `YieldToReflex` marks the coordinator ticket forced (the plan does not learn, the will does), `CompleteYield` closes it when the reflex ends. No reward term names the choice.
- A decision nobody asked about a reflex has zero will noise, so it teaches the will nothing.
- Not contested: `TrySummit`, a reflex the body cannot carry out (`CanExecute`), any reflex of a `NullPolicy` colony.
- The player: `docs/map/player-needs.md`, Panic. Columns: `docs/simulation_log.md`, revision 38.
