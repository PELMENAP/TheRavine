# AI experiments: arms, ablations, instrumentation

Root: `Assets/Scripts/EntitySystem/AI/`. Assembly: `EntitySystem`. Agent and colony map: `docs/map/ai.md`.
Tests: `Assets/Tests/EditMode/` — `ExperimentArmTests`, `SkillInputTests`, `ExperimentScenarioTests`, `AnomalyDetectorTests`, `LtcNeuronTests`, `NoveltyProgressTests`, `ReservoirMemoryCapacityTests`.
Log columns: `docs/simulation_log.md`. Analysis: `tools/simlog_analyze.py`.

## Brain modes and arms

- Null policy: when `SharedHierarchicalBrain.NullPolicy` is set (colony arm `NullPolicy`),
  `RunDecisions` replaces the sampled plan by a uniform draw over `PlanCatalog.IsFeasible` plans and the sampled executor verb by a uniform draw over the verbs of `ctx.ExecMask`;
  direction, heading and speech tokens still come from the brain's outputs.
  Both tickets are created with `Trained = true`, so no critic update and no gradient ticket follows, and `_rnd.Collect` is skipped; instincts, plans and rules are untouched.
- Gradient conflict (diagnostic, `SimulationRules.gradientConflictEnabled`, interval `gradientConflictInterval` applications):
  in a conflict cycle `PerceptronTrainJob` additionally accumulates each executor ticket's scaled gradient into per-thread,
  per-caste buffers (`TrainTicket.Group` = `PerceptronContext.Group`, set by `EntityBrainContext.SetGroup` in `EntityModel.AssignCaste`;
  juveniles and the wild colony have group -1 and are skipped).
  `SharedHierarchicalBrain.ApplyPendingGradients` reduces them in `DelayedPerceptron.AccumulateGroupConflict` into `GradientConflict` (`Cos` of each caste pair over all four executors,
  `Norm` = norm of the summed gradients divided by the caste's ticket count) before the real apply, which is unchanged.
  With the flag off nothing is allocated.
- LTC update mode (`LtcMode`, math in `Assets/Scripts/EntitySystem/AI/SharedAI/LtcNeuron.cs`, called by `NeuralKernels.Layer` and the backward pass): `Legacy` is `h' = (h + dt·f)/(1 + dt/tau)`;
  `Bounded` (arm `BoundedLtc`) is `z = dt/(tau + dt)`, `h' = (1 − z)·h + z·f`, whose state stays in [-1, 1], with the exact backward pass (no `tau` gradient where `tau` is clamped).
  `tau` is clamped to `[ltcTauMin, ltcTauMax]` (defaults `TauEpsilon` and `float.MaxValue`, so `Legacy` is unchanged).
  The mode and clamp live in `KernelLayout` (`LtcBounded`, `TauMin`, `TauMax`) per `DelayedPerceptron`, set by `SetLtc`.
- Novelty mode: `Error` is the raw `RandomNetworkDistillation` error;
  the arm `ProgressNovelty` replaces it in `SharedHierarchicalBrain.ReadIntrinsic` by `max(0, slow − fast)` of two EMAs of the error per agent (`NoveltyProgressSystem`,
  SoA by `ManagerIndex`, rates `noveltyFastRate`, `noveltySlowRate`;
  `EntityBrainContext.NoveltyIndex` is set in `EntityModel.SubmitDecision`).
  The system is registered in the `ServiceLocator` by `EntityManager`.
- Reservoir init: the arm `OrthogonalReservoir` replaces the recurrent block of each gate of a newly created `LSTMMemory` by a random orthogonal matrix scaled to `reservoirSpectralRadius`
  (`LSTMMemory.OrthogonalizeRecurrent`);
  a brain loaded from a file keeps its saved reservoir.
- Neuron recycling (`Assets/Scripts/EntitySystem/AI/DelayedPerceptron/NeuronRecycler.cs`, `DelayedPerceptron.Plasticity.cs`):
  with `PlasticitySettings.Track` (`simulationLogEnabled` or the arm `NeuronRecycling`) `PerceptronApplyJob` writes for each neuron the mean absolute gradient of its parameters
  over the applied contributions (`GradMag`, untouched neurons 0); `DelayedPerceptron.StepPlasticity` keeps an EMA per hidden neuron (`plasticityUtilityDecay`) and its age in applications.
  Every `plasticityCheckInterval` applications a hidden neuron whose EMA is at most `plasticityDormantRatio` times its layer mean is dormant (`DormantNeurons`; a layer with zero mean is not judged).
  In the arm `NeuronRecycling` at most `ceil(plasticityRecycleShare × layer size)` dormant neurons of at least `plasticityMaturity` applications per layer, lowest EMA first,
  are recycled (`NeuronRecycler.Recycle`): incoming weights and τ weights redrawn from the initial distribution (`InitIncoming`, also used at construction), bias redrawn, τ bias 0,
  outgoing weights and τ weights of the next layer zeroed; age 0, `NeuronsRecycled`, `WeightVersion` incremented.
  A neuron whose next layer is residual still passes its output through the residual connection.
  Output neurons, the reservoir, the critics and the RND net are never recycled. Utility and age are not saved; the coordinator and the four executors are covered.
  `SharedHierarchicalBrain.DormantShare` (−1 before any check) and `TakeNeuronsRecycled` feed the log columns `dormant_share` and `neurons_recycled`.
- Experiment arm (`ColonyArm` in `Assets/Scripts/Core/Settings/WorldData/ColonyArm.cs`):
  `Control`, `SpeechMuted`, `SpeechShuffled`, `NullPolicy`, `BoundedLtc`, `ProgressNovelty`, `OrthogonalReservoir`, `NeuronRecycling`, `SkillBlind`.
  `ColonyState` draws it once in its constructor through `ColonyArms.Draw` from `SimulationRules.arm<Name>Fraction` (`SimulationRules.ArmFraction`;
  all 0: every colony is `Control`);
  the wild colony is always `Control`.
  Population checkpoints store the arm as a byte. Restored colonies keep it. New colonies use `Assets/Scripts/EntitySystem/AI/Colony/ColonyArms.cs` for the draw.
  The arm reaches the speech bus through `SpeechBus.Reset(..., arm)` per agent and the brain through `SharedHierarchicalBrain.SetArm` (called by `ColonyState` for a new brain and by `ReplaceBrain`);
  the log column is `arm`.
  `SkillBlind` (`skill_blind`, `armSkillBlindFraction`) zeroes the skill slots of the input of every member of the colony (`SkillInput.ForColony`); stats are unchanged.
- Crossover mode (`CrossoverMode` in `Assets/Scripts/Core/Settings/WorldData/CrossoverMode.cs`, `CrossoverModes` in `Assets/Scripts/EntitySystem/AI/Colony/CrossoverModes.cs`):
  a second factor independent of the arm, so the two combine. `ColonyState.Crossover` (`Uniform` or `Linked`) is drawn once with chance `linkedCrossoverFraction` (0.5; wild is `Uniform`),
  saved in the colony record (`PopulationSnapshot.Version` 6) and kept by fission. Reseed and fission donors (`ColonyPopulation.PickDonor`, `PickFissionParent`) must match arm and mode.
  Log columns `crossover` and `recombination_rate`; comparison recipe in `docs/simulation_log.md`, revision 20.
  The older per-agent `speechMuteSampling` (listener deafness) is separate and unchanged.
- Transplant (`transplantSchedule`, `transplantTrainGuests`): `ColonyPopulation.TickTransplants` from `CloseTickWindow`;
  `EntityModel.GuestOfColonyId`, `ColonyState.GuestCount`, `EntityBrainContext.TrainOff` (read in `RunDecisions` and `EnqueueDecision`), `ColonyStats.Guest*`.
  Details and columns: `docs/simulation_log.md`.

## Speech ablation

- Arms in the bus: `SpeechBus.ApplyArm` runs on the main thread over the batch before the credit pass and the deliver job.
  A `SpeechMuted` speaker's utterance gets `Len = 0` (nothing is delivered or made audible; the speaker still pays and emits).
  A `SpeechShuffled` speaker's utterance keeps time, loudness, length, position and speaker;
  each token slot is replaced by the same slot of a random entry of the colony's ring (`SimulationRules.SpeechShuffleRing`,
  fixed arrays by colony index) and the context byte by the context of another random entry;
  an empty ring gives a uniform token.
  The ring stores the true tokens, so it follows the colony's own distribution.
  Listeners of other colonies get the changed utterance.
- `ColonySpeechTables` (`Assets/Scripts/EntitySystem/AI/Speech/ColonySpeechTables.cs`, one per colony inside `SpeechBus`, cleared by `SimulationLog` after each sample):
  context×token count table of the speakers, filled in `ApplyArm` from the true utterance (reflex cries excluded), and fresh/no-token × action table of the listeners,
  filled by `EntityModel.NoteCommandStart` from `EntityCommandRunner.Start`.
  It gives `speech_mi_bits` and `listener_shift` of the log.

## System flags, masks and the control scenario

- `SimulationRules.Systems.cs`: bools `stressSourcesEnabled`, `socialReliefEnabled`, `sheltersEnabled`, `stressContagionEnabled`,
  `playerStressEnabled` (on, set per world); `helpLogEnabled` (off); ablation masks `maskStressInput`, `maskTaskSignal` (off).
  World switches: `EntityManager.Awake` applies the `WorldConfiguration` fields `featureKnowledge` ... `featurePeriodicGenotype`
  (main-menu panel `WorldSettingsUI`, on by default) via `ApplyWorldFeatures`; asset values of these flags are ignored in a loaded world.
  `RulesFrame` mirrors only the masks.
  `SystemFlagsLabel()` is the flag set written to the run file.
  The same file holds `stressHighThreshold` and the `anomaly*` rules.
- `maskStressInput`: `InputVectorizer.Vectorize` writes 0 into the stress slot (`StateOffset + 12`); input size and layout are unchanged.
  The stress that instincts read (`InstinctInput.Stress`) is not masked.
- `ExperimentScenario` (`Assets/Scripts/EntitySystem/AI/Population/ExperimentScenario.cs`): ScriptableObject assigned to `EntityManager.scenario`.
  Per civil colony: nest offset from the spawn point and a food maturation modifier (`foodMultiplier` inside `foodRadius` of the nest, on in the window `foodStartSeconds`,
  `foodActiveSeconds` on / `foodInactiveSeconds` off, in `SimulationClock` time;
  active 0 or inactive 0 means always on after the start).
  `foundersPerColony` founders are spawned per civil colony.
  Without a scenario `colonyOrigins` and `initialCount` work as before.
  Only initial conditions: no behaviour is scripted.
- `FoodZone` (same file): a modifier built by `ExperimentScenario.BuildZones` and given to `ChunkFoodIndex.SetFoodZones`;
  `TickEcology` multiplies the maturation rate of existing food by the product of the active zones that contain the chunk centre.
  Zones stay at the nest positions of the scenario even if a nest relocates.
  Colonies with multiplier 1 build no zone.
- `AnomalyDetector` (`Assets/Scripts/EntitySystem/AI/Debug/AnomalyDetector.cs`): counts transfer loops, relief farming and law-investment concentration; never blocks.
  Created by `EntityManager` only with `simulationLogEnabled`, bound as `AnomalyDetector.Current` (null otherwise), also set as `WorldCodexService.Anomalies`.
  Fed by `GiveCommand` (`NoteTransfer`), `WorldCodexService.TryPropose/TryInvest` (`NoteInvestment`); `NoteRelief(giverId, receiverId, amount)` is the entry point for relief systems.
  `SimulationLog` calls `ConsumeWindow` and `SampleConcentration` once per sample.

## Valley Without Food
- `ValleyWithoutFoodMenu` creates an editable scenario asset; its Apply command assigns it to the open scene without saving the scene.
- `ScenarioFoodSite` describes fixed food zones independent of nests. The asset caps them at 16; the first site is sampled by the log.
- The preset stops food growth near a nest after 75 simulation seconds and raises carrying capacity at a separate site. Existing food is not removed.
- The preset does not author terrain or guarantee that a specific route crosses a river. Check land and reachability in the chosen scene.
- Headless `--scenario` temporarily overrides the scene asset. `--arm` forces control or null policy for civil colonies, disables saved brain loading and leaves the original rules asset unchanged.

## Logs and headless runs

- Headless run: `HeadlessSimulation.Run` (`Assets/Scripts/Editor/HeadlessSimulation.cs`, `-batchmode -nographics -executeMethod`) plays a scene, flushes `SimulationLog` and stores it per replicate;
  wrapper `tools/headless_run.sh`; `-simSet` overrides and `-simMeta` metadata: [benchmarks](benchmarks.md).
- Debug, off the hot path: `SimulationDebugDashboard`, `SimulationLog`, `BehaviourDescriptorLog`, `NestDebugView` in `Assets/Scripts/EntitySystem/AI/Debug/`.
- `SimulationDebugDashboard` samples only while `showDashboard` is on and debug is allowed (`ShouldSample`): hidden, no population pass or ranking; the first visible frame samples at once.
- Dashboard top list: `BoundedTopK<EntityModel>`, K = 5. `PerfAggregation` (`Assets/Scripts/EntitySystem/AI/Debug/PerfAggregation.cs`): mean per invocation, p95 and max per frame.
- Tests: `PerfAggregationTests`, `BoundedTopKTests`, `DashboardSamplingTests`.
- `SimulationLog` writes `h_saturated_<arm>` (share of hidden states with `|h| > 0.95` over the coordinator and executor contexts of the agents of each arm,
  via `PerceptronContext.CountSaturated`) and `predisposition_dist` (`EvolutionService.MeanPredispositionDistance`).
- `LifeEventLog` (flag `lifeLogEnabled`, independent of `simulationLogEnabled`): created by `EntityManager`, held by `ColonyPopulation.LifeLog`;
  one row per birth (`SpawnEntity`, with parent and mate ids) and per death (`ProcessPendingDeaths`) in `life_log_<stamp>.csv`.
- `VirologyCensus` (`Assets/Scripts/EntitySystem/AI/Debug/VirologyCensus.cs`): strain, lineage and immunity census over the host list at log time;
  event counters come from `VirologyEvents` (`docs/map/virology.md`).
- `BehaviourDescriptorLog` (flag `behaviourDescriptorsEnabled`, needs `simulationLogEnabled`): created by `EntityManager` (`AgentExperimentLogs`) when both are on, registered in the `ServiceLocator`;
  per-agent window counters in SoA `NativeArray` by `ManagerIndex` (actions started, goal at start, path length from `RunCycleTail`, utterances, strikes, foods eaten),
  fed from `EntityModel.NoteCommandStart`, `Emit`, `RegisterFitnessEvent`;
  `SimulationLog.Sample` calls `Sample`, which writes one row per living agent to `behaviour_descriptors_<same stamp>.csv` and clears the counters.
  Analysis: `tools/simlog_analyze.py`.
- `ColonySpeechTableLog` (flag `colonySpeechTableEnabled`) and `BrainDistanceLog` (flag `brainDistanceEnabled`, `SharedHierarchicalBrain.ExecutorDot`,
  `ExecutorNormSq`) are created by `SimulationLog` and written in `Sample` before the speech tables are cleared;
  files and analysis: `docs/simulation_log.md`.
- `BehaviourMotifLog` (flag `motifTopK` above 0, needs `simulationLogEnabled`): created by `EntityManager` (`AgentExperimentLogs`, only the enabled logs), registered in the `ServiceLocator`;
  per-agent SoA by `ManagerIndex` (last two actions, buckets, 32-slot motif hash), fed from `EntityModel.NoteCommandStart`, written by `SimulationLog.Sample` to `behaviour_motifs_<stamp>.csv`.
- `ColonyCanvas` (`Assets/Scripts/EntitySystem/AI/Debug/ColonyCanvas.cs`) and `ColonyCanvasView` (IMGUI window, off by default, component next to `SimulationDebugDashboard`):
  observer view of each civil colony, a 100×100 RGBA image rebuilt in `SimulationLog.Sample` only while the view is open or `canvasExportEnabled` is on (`ColonyCanvas.IsActive`);
  nothing runs otherwise.
  Inputs: `ColonySpeechTables` window counts, `ColonyStats` (`ActionsStarted`, `GoalsStarted`, `ActionBigrams`, `GoalPhase`, filled in `EntityModel.NoteCommandStart`) and `NestState` fields.
  Layout and numbers: `docs/simulation_log.md`.
  Nothing in the world reads it.
- Revision 14 (stage 1): `PerceptionCounters` (sensor call counters, reset by `SimulationLog` per sample), `PerfRecorders` (`ProfilerRecorder` per marker, only with `perfColumnsEnabled`).
  `NestState.ExploredShare` feeds `coverage`; `ColonyStats.RecordPlan` and `FoodEatenEnergy` feed the plan termination and `food_eaten_energy` columns;
  `SharedHierarchicalBrain.ExplorationDecayNow` feeds `exploration_scale`. Tests: `PlanTerminationTests`. Analysis: `--perturb-at`, `--self-check` of `tools/simlog_analyze.py`.
- Reproduction variants: menu `Tools/Ravine/Rules/Create Reproduction Variants` (`Assets/Scripts/Editor/ReproductionRulesMenu.cs`) writes `SimulationRules.ConsentLow` (`mateConsentMinEnergy` 0.3)
  and `SimulationRules.ConsentOff` (`mateConsentEnabled` false) next to the main asset, via `SerializedObject`.
  Columns `birth_sexual`, `birth_clonal`, `rest_fail_blocked`; recipe: `docs/simulation_log.md`.
- Stress variant: menu `Tools/Ravine/Rules/Create Stress Variants` (`Assets/Scripts/Editor/StressRulesMenu.cs`) writes `SimulationRules.StressHabit` (`stressDiscountMul` 0, `stressLrMul` 0,
  `stressHabitMul` 1, stress sources and the log on). Columns `instinct_share_stressed`, `instinct_share_calm`; recipe: `docs/simulation_log.md`. Tests: `StressHabitTests`.
- Life load variants: `Tools/Ravine/Rules/Create Life Load Variants` (`LifeRulesMenu.cs`): `SimulationRules.LifeLoad50k` … `1M`, `LifeLoad100kSync`, perf columns on; recipe: `docs/simulation_log.md`.
- Budding variants: `Tools/Ravine/Rules/Create Budding Variants` (`BuddingRulesMenu.cs`): `Budding` (relocation off), `BuddingAndRelocation`; compare `nest_score`, colonies, deaths, population.
- Fed variant: `Tools/Ravine/Rules/Create Fed Variant` (`FedRulesMenu.cs`): `SimulationRules.Fed`, `starvationDamage` 3; compare `starvation_death_share`, `hungry_share`, `heal_passive`, deaths.
- Log columns: `docs/simulation_log.md`.
