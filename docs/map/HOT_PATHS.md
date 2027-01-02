# Hot paths

Apply section 2 of `docs/OPTIMIZATION.md` to the methods below and their callees. Add new tick methods in the same commit.
Section 9 excludes menus, editor code, loading, UI and debug views.
## Agent tick

`ExploreRegion` surveys one candidate per window. `WorldEconomy.Observe` drains counters at close and capture. `UpdateBreathing` uses the ranked queue.
Driver: `EntityManager.Update` in `Assets/Scripts/EntitySystem/AI/EntityManager.cs`. Order inside one frame:
1. `SimulationClock.Advance`.
2. Periodic, not per agent: `UpdateDiagnostics`, `DecayWarmth`, `SampleEnergy`, `SimulationLog.Sample`.
3. `TickAgents`: `TickWindowBudget.Take` decides the batch. `StepAtBoundary` publishes rules before the first batch or empty-world ecology.
4. At the start of a window: `RebuildTickSnapshot` (snapshot, spatial grid, flocking) and `SpatialMemory.Navigation.BeginWindow` (resume budgeted searches).
5. `RunTickBatch`, first loop: `EntityModel.BeginCycle` (phase A), then `SurveySystem.Write` into the next `BatchMap` slot (agents that skipped get none); `SurveySystem.Run`, one `Complete`.
6. For started cycles only, run `EntityModel.ContinueCycle`, `InstinctSystem.Write`, `UtilityPriorSystem.Write`, `ActiveRowList.TryAdd` and both `Schedule(ActiveRowList)` calls with one `Complete`.
7. Third loop: `ApplyUtilityPrior`, `ApplyInstinct` (pays for held reflexes, `EntityModel.Will.cs`), `SubmitDecision` (combines the plan bias).
8. `SharedBrainPool.RunDecisions` runs each configured slot once, including training for slots with no decision rows.
9. Fourth loop: `EntityModel.EndCycle` (the view is notified only while the agent is visible), then `InstinctSystem.Answer` for a contested reflex.
10. `MovePlanner.Flush`, then `InfectionCoordinator.Spread` on the batch.
11. At the end of a window, `CloseTickWindow`: deaths, extinctions, predators, `ApplyPendingGradients`, nests, castes, `SweepSkills`, `SolveSkills`, visibility.
12. Every frame after the tick: `EntityManager.ApplyFireHeat` (once per fire step), `EntityManager.ApplyWildWind` (once per wind step while active),
    `EntityManager.ApplyLightning` (once per weather step with ground strikes), `EntityManager.ApplyTornado` (once per weather step with a tornado),
    `SpeechBus.Flush`, `MovePlanner.Flush`, `MotionSystem.Step`, `StampAndTreadAgents`, `AgentSnapshotStream.Tick`.

| Area | File | Hot methods |
|---|---|---|
| Tick driver | `Assets/Scripts/EntitySystem/AI/EntityManager.cs` | `Update`, `TickAgents`, `RunTickBatch`, `RebuildTickSnapshot`, `TickPromotion.Promote`, `RunFlocking`, `CloseTickWindow` |
| Distant colonies | `Assets/Scripts/EntitySystem/AI/Colony/ColonyApproximator.cs`, `ColonyDevelopment.cs` | `EntityManager.UpdateColonyLod`, `UpdateRange`, `Step`, `MaterializeSites` |
| Buildings | `Assets/Scripts/EntitySystem/AI/Buildings/BuildingShield.cs`, `BuildSite.cs` | `Decay`, `TryNextMissing`, `MarkStanding` |
| Agent cycle | `Assets/Scripts/EntitySystem/AI/Entity/EntityModel.Cycle.cs` | `BeginCycle`, `ContinueCycle`, `EndCycle`, `SubmitDecision`, `StartDecision`, `ComputePlanHints` |
| Agent behaviour | `Assets/Scripts/EntitySystem/AI/Entity/` | Other `EntityModel.*.cs` partial files when called from the cycle; `StrangerMemory` whole file |
| Agent commands | `Assets/Scripts/EntitySystem/AI/Entity/Commands/` | The tick method of every command; `EntityCommandRunner` |
| Plans | `Assets/Scripts/EntitySystem/AI/Plans/PlanRunner.cs`, `PlanBias.cs` | `Tick`, `Advance`, `ResolveDestination`; `PlanBias` whole file |
| Vectorisation | `Assets/Scripts/EntitySystem/AI/InputVectorizer.cs` | whole file; marker `Perception.Vectorize` in `Vectorize` |
| Metabolism | `Assets/Scripts/EntitySystem/AI/Entity/CreatureCore.cs` | `Metabolize`, `StepWarmth`, `AtNest`, `Sheltered`, `StepVirology`, `ReadVitals`, `StepResidence`, `CheckAgeDeath` |
| Knowledge | `Assets/Scripts/EntitySystem/AI/Knowledge/KnowledgeSystem.cs`, `KnowledgeMath.cs` | `Observe`, `Search`, `Teach`, `Evaluate`; `EntityModel.StepKnowledge` |
| Virology | `Assets/Scripts/EntitySystem/Virology/VirologyComponent.cs`, `Assets/Scripts/EntitySystem/Virology/Ribosome.cs` | `VirologyComponent.Step`, `Ribosome.Step`, `Relax` |
| Infection | `Assets/Scripts/EntitySystem/Virology/InfectionService.cs`, `VirologyEvents.cs` | `ProcessSpread` and the `TryTransmit` family; `VirologyEvents.Note*` (integer increments) |

## Decide, forward pass, train

| Area | File | Hot methods |
|---|---|---|
| Shared brains | `Assets/Scripts/EntitySystem/AI/SharedAI/SharedBrainPool.cs` | `BeginDecisionBatches`, `RunDecisions`, `ApplyPendingGradients` |
| Brain decisions | `Assets/Scripts/EntitySystem/AI/SharedAI/SharedHierarchicalBrain.Decide.cs` | `EnqueueDecision`, `RunDecisions`, `ScheduleTraining` |
| Brain learning | `Assets/Scripts/EntitySystem/AI/SharedAI/SharedHierarchicalBrain.Learning.cs` | `GiveReward`, `CompleteDecision`, `ApplyPendingGradients` |
| Kernels and jobs | `Assets/Scripts/EntitySystem/AI/SharedAI/NeuralKernels.cs`, `NeuralJobs.cs`, `LtcNeuron.cs` | whole files |
| Batch and contexts | `Assets/Scripts/EntitySystem/AI/SharedAI/` | `PerceptronBatch`, `EntityBrainContext`, `LSTMContext`, `PerceptronContext`, `DecisionRing`, `ContextSlabs`, `FloatSlabPool` |
| Networks | `Assets/Scripts/EntitySystem/AI/DelayedPerceptron/DelayedPerceptron.cs`, `Assets/Scripts/EntitySystem/AI/LSTM/` | forward and backward passes |
| Critic and novelty | `Assets/Scripts/EntitySystem/AI/SharedAI/ValueCritic.cs`, `RandomNetworkDistillation.cs`, `NoveltyProgressSystem.cs` | whole files; `SharedHierarchicalBrain.ApplyProgress` |
## Perception, instincts, colony blackboard

| Area | File | Hot methods |
|---|---|---|
| Neighbours | `Assets/Scripts/EntitySystem/AI/Perception/EntitySpatialGrid.cs` | `Rebuild`, `NoteDeath`, `NoteHp`, `FindNearest`, `FindInRadius`, `CountAlarmed`; `PerceptionCounters` |
| Survey | `Assets/Scripts/EntitySystem/AI/Perception/SurveySystem.cs` | `Write`, `Schedule`, `Run`, `Output`, `SurveyJob`, `BatchMap`; marker `Perception.SurveyJobs` in `Run` |
| Food | `Assets/Scripts/EntitySystem/AI/Perception/ChunkFoodIndex.cs` | `TryFindNearestFood`, `TryLocate`, `TryClaim`, `BiteMeat`, `TryTakePayload`, `TryLeaveObject`, `TryAddCorpse` |
| Personal geography | `Assets/Scripts/EntitySystem/AI/Perception/SpatialMemory.cs`, `SpatialMemory.Places.cs`, `SpatialMemory.Routes.cs` | `Observe`, `Explore`, `Select`, `Route`, `Outcome` |
| Terrain | `Assets/Scripts/EntitySystem/AI/Perception/TerrainSensor.cs`, `Assets/Scripts/EntitySystem/AI/Perception/TerrainSteering.cs` | whole files; marker `Perception.Terrain` in `TrySample` |
| Objects | `Assets/Scripts/EntitySystem/AI/Perception/ObjectSensor.cs`, `ObjectTraits.cs` there, `EntityModel.Objects.cs` | `Scan`, `TryFindNearest`, `ScanObject`, `CanSpin`; `Perception.Object` |
| Craft of agents | `Assets/Scripts/EntitySystem/AI/Craft/CraftReach.cs`, `EntityModel.Crafting.cs`, `CraftCommand.cs` | `Offer`, `Mix`, `SenseCraft`; the attempt itself allocates nothing either |
| Fields | `Assets/Scripts/EntitySystem/AI/Perception/WarmthField.cs`, `Assets/Scripts/EntitySystem/AI/Perception/PlayerPresence.cs` | `Read`, `Add`, `Protect`, `DecayProtected`, `TryFindNearest` |
| Instincts | `Assets/Scripts/EntitySystem/AI/Instinct/InstinctSystem.cs` | `Write`, `Schedule` (rows list), `Output`, `InstinctJob`; `ActiveRowList` |
| Utility | `Assets/Scripts/EntitySystem/AI/Utility/UtilityPriorSystem.cs` | `Write`, `Schedule` (rows list), `Output`, `UtilityPriorJob` |
| Flocking | `Assets/Scripts/EntitySystem/AI/Flock/BoidSystem.cs` | `Write`, `Run`, `Output`, `BoidJob` |
| Castes | `Assets/Scripts/EntitySystem/AI/Caste/CasteThresholdSystem.cs` | `Get`, `Reinforce` |
| Skills store | `Assets/Scripts/EntitySystem/AI/Skills/SkillGraphStore.cs`, `SkillGraphXp.cs` | `AddXp`, `Invest`, `Award`, `Materialize`, `SkillPractice.Move` |
| Skills math | `Assets/Scripts/EntitySystem/AI/Skills/SkillGraphMath.cs` | math functions; `EntityModel.RefreshSkillTuning` |
| Skill sweep | `Assets/Scripts/EntitySystem/AI/Skills/SkillDecayJob.cs` | `SkillDecayJob`, `SkillGraphStore.ScheduleDecay`; marker `EntityManager.SkillDecaySweep` |
| Skill solver | `Assets/Scripts/EntitySystem/AI/Skills/SkillGraphSolver.cs` | `Step`, `ReadSkillNeeds`, stack buffers per colony; marker `SkillGraphSolver.Step` |
| Colony fields | `Assets/Scripts/EntitySystem/AI/Nest/NestState.cs` | `Mark`, `MarkPair`, `FieldAt`, `SampleDirection`, decay and shift jobs; markers `NestState.BeginTick`, `EndTick` |
| POI, tasks | `Assets/Scripts/EntitySystem/AI/Colony/ColonyPoiBoard.cs`, `ColonyTaskBoard.cs`, `ColonyNeedsReading.cs` | `Offer`, `TryPickBest`, `TryPost`, `TryPickNearest`, `Complete`, `Fill` |
| Speech | `Assets/Scripts/EntitySystem/AI/Speech/SpeechBus.cs`, `ColonySpeechTables.cs` | `Emit`, `TryStartCooldown`, `InboxAt`, `Flush`, `ApplyArm`, `SpeechDeliverJob`, `RecordListen` |
| Behaviour logs | `Assets/Scripts/EntitySystem/AI/Debug/BehaviourDescriptorLog.cs`, `BehaviourMotifLog.cs` | `Note*`, `NoteAction` (null-checked, off by default) |
| Colony stats | `Assets/Scripts/EntitySystem/AI/Colony/ColonyStats.cs` | `RecordHabit` |
| Gradient conflict | `Assets/Scripts/EntitySystem/AI/SharedAI/GradientConflict.cs` | `DelayedPerceptron.AccumulateGroupConflict` only in a conflict cycle |

## Motion

| Area | File | Hot methods |
|---|---|---|
| Agent motion | `Assets/Scripts/EntitySystem/Job/MotionSystem.cs` | `Step`, `MotionJob`, `MotionApplyJob`, `PositionOf`, `SetPosition`, `VelocityBySlot`, `SyncAtlas` |
| Move planning | `Assets/Scripts/EntitySystem/Job/MovePlanner.cs` | `Enqueue`, `Flush`, `PlanJob` |
| Obstacles | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Collision/ObstacleQuery.cs` | whole file (`Resolve`, `ResolveSwept`, `Support`, `Walk`); agents, mobs: frame; player: physics step |
| Player ground | `Assets/Scripts/EntitySystem/Entities/Player/Components/TerrainPhysicsResolver.cs` | `Resolve`, `ResolveObstacles`, `TryResolveTerrain`, `ResolveGround` |
| Map obstacle queries | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.Terrain.cs` | `MapGenerator.ResolveObstacles`, `MapGenerator.SupportObstacles` |
| Mobs | `Assets/Scripts/EntitySystem/Entities/Mob/MobController.cs` | `Update`, `LateUpdate`, `MoveMobsJob`; `HeightAtlas.Covers`, `MotionSystem.PrepareAtlas` |
| Mimic legs | `Assets/Scripts/EntitySystem/Entities/Mimic/Scripts/MimicLegJob.cs` | whole file |

## Birds

`Assets/Scripts/EntitySystem/Job/BoidsBehaviour.cs` (`Update`, `LateUpdate`), `AccelerationJob.cs`, `MoveJob.cs`, `BirdHeightField.cs`,
`BirdPerchIndex.cs` in the same folder. Description: `docs/map/jobs.md`.

## World
| Area | File | Hot methods |
|---|---|---|
| Frame | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.cs` | `Update`, `ApplyWorldCommands` |
| World snapshots | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldSnapshotScheduler.cs` | `Scan`, `Cancel`, `Pump`, `BuildPacket` |
| Chunk supply | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.Window.cs`, `MapGenerator.Persistence.cs` | `SupplySimSquare`, `FlushDirty` |
| Height and occupancy queries | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/MapGenerator.Terrain.cs`, `MapGenerator.Objects.cs` | height sampling, `IsOccupiedAt`, `TryGetObject` |
| Random ticks | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/Ticks/RandomTickService.cs` | `Update`, `Tick`, `FillSources`, `RunTickJob`, `Dispatch`; `RandomTickJob` |
| Tick handlers | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/NAL_PC.cs`, `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Fire/FireEvent.cs` | `OnRandomTick`, `Step`, `Spread`, `HeatDamageAt` |
| Map events | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/GlobalMapEvents.cs` | `Tick` |
| Fire rendering | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Fire/FireView.cs` | `Render`, `Rebuild`, `UpdateLights` |
| Weather | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherEvent.cs` | `Step`, `RainAt`, `WetnessAt`, `WindAt`, `ChargeAt`, `CloudCoverAt` |
| Weather field, air field | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherFieldJob.cs`, `AirField.cs`, `AirMath.cs` | `WeatherFieldJob`, `AirFieldJob` (Burst), `SurveyLowland` |
| Lightning, tornadoes | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherEvent.Lightning.cs`, `WeatherEvent.Tornado.cs` | `StrikeStep`, `GrowTornadoes`, `TornadoDamageAt` |
| Weather math | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherMath.cs` | whole file; test `WeatherFieldJobTests.WeatherMathDoesNotAllocate` |
| Weather rendering | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/WeatherView.cs` | `Render`, `UploadMap`, `RebuildShafts`, `UpdateSky`, `UpdateShadowMap` |
| Cloud meshes, shadow | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/CloudFieldView.cs`, `CloudField.cs`, `CloudShadowMap.cs` | `Update`, `Draw`, `Rebuild` |
| Lightning rendering | `Assets/Scripts/ObjectSystem/Map/GlobalEvents/Weather/LightningView.cs` | `Render`, `Consume`, `AddBolt`, `UpdateFlash`, `UpdateLight` |
| Chunk jobs | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/ChunkJobs/` | Burst jobs; budgeted by `FrameBudget`, not per frame |

## Biosphere

Behind `biosphereEnabled`; driven from `ColonyFood.Tick` (cells every `ecologyTickInterval`, the ecology slice every frame), not per agent.
Zero allocation: Burst jobs over preallocated `NativeArray`s, no `List`, no LINQ, no closures.

| Area | File | Hot methods |
|---|---|---|
| Driver | `Assets/Scripts/EntitySystem/AI/Biosphere/BiosphereSystem.cs` | `Tick` (one batch job), `CompletePending`, `Collect`, `CollectEmigrants`, `SyncChunks` |
| Cells | `Assets/Scripts/EntitySystem/AI/Biosphere/CellTickJob.cs`, `ChunkSlot.cs`, `CellGene.cs` in the same folder | whole files |
| Chemistry | `Assets/Scripts/EntitySystem/AI/Biosphere/ChemistryJobs.cs`, `ChemistryMath.cs`, `ChemistryField.cs` in the same folder | whole files |
| Food index | `Assets/Scripts/EntitySystem/AI/Perception/ChunkFoodIndex.cs` | `TickEcologySlice`, `DrawSoil`, `TryAddFruit`, `CopyChunkKeys`, `MapGenerator.CopyLoadedChunkKeys`, `TryClaim` |

Allocation tests: `CellTests.SchedulingTheChunkTickAllocatesNothing`, `CellTests.MyceliumInstancesFiltersByRadiusBondsAndAllocatesNothing`, `CellViewTests` (`CellRenderer.LateUpdate`).
## Rendering
`EntityManager.Patterns.cs` and `ColonyPatternRenderer` submit fixed batches for the main camera. `ColonyPatternTests` covers palette generation.
`FarObjectRenderer`, `GrassSystem`, `EndlessTerrain`, `EndlessLiquids`, `RavineBackdrop`, `ExploredRelief`, `FarLand`, `ParticleService`, `Frustum6`, `AgentVisibilityCuller`: zero-alloc per frame.
`GrassSystem.Update` also runs `ApplySector` and `BuildFar` (at most `lodBlocksPerFrame` far blocks per frame) and `DispatchNear` when the camera moved: no allocation.
`EntityView.Render` (per visible agent): `CreatureTint.Apply` writes its `MaterialPropertyBlock` only when the packed tint key changes; the label only when `LabelKey` changes.
`StampCreature`, `EntityManager.StampAndTreadAgents`, `ChunkFoodIndex.TreadMoving`, `GroundSpeedAt`, `SoilShaderFeed.Publish`: no allocation; tests `GrassTrampleFieldTests`, `SoilGroundTests`.

## Replication

`Assets/Scripts/EntitySystem/AI/Population/AgentSnapshotStream.cs`: `Tick` on the server per `snapshotInterval`; `AgentPuppets.Tick` on a client per frame.
`AgentSnapshotCodec`: whole file. Allocation test: `AgentSnapshotCodecTests`.

## Server request path

RPC handlers in `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.cs` and its partial files: no allocation and no formatting on the success path.
`PlayerSkillGraph.Award` (called from the place, pick-up and speak handlers and from `StepServerMovement`) and `PlayerSkillGraph.TryExecute` (`SkillGraphCommandServerRpc`) are on that path.

## Guards

- `AllocationAssert.Zero` in `Assets/Tests/EditMode/AllocationAssert.cs`; used by `BrainAllocationTests`.
- `SoaSwapBackTests` covers each per-agent table, `AgentRowsLifecycleTests` removal through `AgentRows`; contract: `docs/OPTIMIZATION.md` section 6.
- Sound intake per frame: `WorldSoundDirector.Submit`, `Drain`, `UpdateClusters`, `SoundRequestQueue`, `SoundDedupe`, `SoundTopK`, `FootstepClusterField`; `SoundIntakeTests`.

Critters (`crittersEnabled`): `docs/map/critters.md`; `CritterSystem.Step`, `CompletePending`, `CritterJobs`, `TreadBatch`: one chain per `critterTickInterval`; `CritterInstances.Rebuild` per frame.
