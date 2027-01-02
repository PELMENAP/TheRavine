# Player and networking

Root: `Assets/Scripts/EntitySystem/Entities/Player/`, `Assets/Scripts/GameSceneManagerSystem/`.
Assembly: `EntitySystem`; the connection classes are in `Assembly-CSharp`.
Tests in `Assets/Tests/EditMode/`: `RateBudgetTests`, `CourtResultTests`, `JumpChargeLimitTests`, `PlayerSkillGraphTests`, `PlayerLineageTests`.

Read `docs/SECURITY.md` before changing an RPC. Its section 14 is the RPC registry and the only list of RPCs; do not copy it here.

## Entry points

Protocol 17 world snapshots carry build-cell object indices and appearance IDs. One baseline is queued per chunk subscription token; accepted edits queue fresh state.

| Type | File | Role |
|---|---|---|
| `AgentSnapshotStream` | `Assets/Scripts/EntitySystem/AI/Population/AgentSnapshotStream.cs` | Server: agents by area of interest to every remote client |
| `PlayerController` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.cs` | Movement, Combat, Edits, Deeds, Held, Eating, Rest, Inventory, Skills, Profile, Life, Money, Market, Board |
| `PlayerModelView` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerModelView.cs` | Player view model; `OnNetworkSpawn` initialisation; camera request |
| `PlayerEntity` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerEntity.cs` | Player entity; metabolism on the authority; `ApplyServerVitals` on clients; `TryRead` fills `BodyReading` |
| `PlayerItemLedger` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerItemLedger.cs` | Server-side item ledger of a remote player |
| `PlayerBody` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerBody.cs` | `IBreeder` of the player: genes, age, lineage ids, colony, court window, `Tuning`; `CreatureCore` rules |
| `PlayerBlueprint` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerBlueprint.cs` | Pure server path of a blueprint request: budget per cell, reach, `TryPlaceBlueprint`, ledger |
| `CourtGate` | `Assets/Scripts/EntitySystem/Entities/Player/Components/CourtGate.cs` | `CourtResult` codes and the pure order of court refusals; `PlayerEntity.TryCourt` builds its inputs |
| `PlayerFuelDeposit` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerFuelDeposit.cs` | Pure fuel-deposit check; `HeldFlame` and `PlayerEating` beside it; `docs/map/player-needs.md` |
| `PlayerBodyGenes` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerBodyGenes.cs` | New body genes, validated restore from the profile (64 genes suffice), `PlayerBodySave` capture |
| `HumanMind` | `Assets/Scripts/EntitySystem/Entities/Player/Mind/HumanMind.cs` | `ICreatureMind` over an `IController`; `ScriptedMind`; `DecisionExecutor` runs it on `IBodyRequests` |
| `RateBudget` | `Assets/Scripts/Core/Utilities/RateBudget.cs` | GCRA rate limit per player and per client stream |
| `JumpChargeLimit` | `Assets/Scripts/EntitySystem/Entities/Player/Components/JumpChargeLimit.cs` | Caps a jump charge by server time; `StrideCycle`, `DamageTrigger` beside it: owner feedback |
| `PlayerSkillGraph` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerSkillGraph.cs` | Player skill graph: store of capacity 1, own topology, commands, replication packets, save |
| `PlayerStamina` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerStamina.cs` | Stamina integration |
| `TerrainPhysicsResolver` | `Assets/Scripts/EntitySystem/Entities/Player/Components/TerrainPhysicsResolver.cs` | Terrain contact for the player body |
| `PCController` | `Assets/Scripts/EntitySystem/Entities/Player/PCController.cs` | Mouse and keyboard `IController` |
| `JoistickController` | `Assets/Scripts/EntitySystem/Entities/Player/JoystickPack/JoistickController.cs` | Touch `IController` |
| `CameraInputController` | `Assets/Scripts/EntitySystem/CameraInputController.cs` | Camera zoom and 90В° turns |
| `NetworkConnectionManager` | `Assets/Scripts/GameSceneManagerSystem/NetworkConnectionManager.cs` | Commits one launch at `Bootstrap.Start`. Server rechecks the loaded session. |
| `LaunchGate` | `Assets/Scripts/Core/LaunchAttempt.cs` | Owner from fade through scene teardown. Cancellation prevents host fallback and client retry. |
| `NetworkUIController` | `Assets/Scripts/GameSceneManagerSystem/NetworkUIController.cs` | UI over `NetworkTransportConfig`. `MenuMainScript` reads `DedicatedLaunchArgs` before UI setup |
| `WorldEdits` | `Assets/Scripts/ObjectSystem/Map/WorldGeneration/WorldCommandBuffer.cs` | `TryPlace`, `TryPickUp`; `CanPlace` is the read-only probe that `PlacementOutline` (Player folder) draws |

`PlayerController.cs` is over 500 lines: take the member's line from `docs/map/LARGE_FILES.md`.

## Agent replication

- Agents are not `NetworkObject`s (`EntityManager.snapshotStream`): the server sends each remote client the agents inside `snapshotRadius` of its player.
- `AgentSnapshotStream` (server, `Assets/Scripts/EntitySystem/AI/Population/AgentSnapshotStream.cs`): named message `ravine.agents`, unreliable sequenced, at most 64 agents of 13 bytes each.
- `AgentSnapshotCodec` v3 adds the pattern byte per agent. Player emblems use the server-written `netPattern`. The 22-byte agent header carries a 32-bit lifetime in milliseconds;
  `AgentPuppets` (client) validates every message, keeps a bounded pool of bodies and removes a body when its time to live passes.
- The host sees the real bodies. Clients send nothing: the area of interest is taken from the server's own position of the player.
- World and fire replication: `SnapshotSubscriptions` (request message `ravine.fire.request`), `WorldSnapshotStream`, `FireSnapshotStream`; rules in `docs/map/world.md`, section Replication.
- Every change of a subscribed chunk reaches every subscribed client, whoever made it; there is no edit notification.

## Data flow

1. Architecture: host = server + client (listen server), Netcode for GameObjects.
   `GameStateMachine` supplies admission limits for every launch. Offline and test launches request a host. Failed admission returns to menu with replica status held through teardown.
2. A client sends intent only: direction, charge, cell, craft mix. The server computes the result.
3. `MoveServerRpc` stores the validated intent; the server integrates stamina, acceleration and velocity in `FixedUpdate`.
4. Intent older than `intentTimeout` counts as zero; state is broadcast every `sendInterval`, skipped when unchanged.
5. `StopMoveServerRpc` clears the intent; speed decays at the server `Deceleration`.
6. `JumpServerRpc(charge)`: force from `baseJumpForce` and `jumpForceCurve`; the charge is capped by `JumpChargeLimit`.
7. Place and pick-up: `editRate` / `editBurst` budget, then shared `WorldEdits` reach, stock, level and occupancy checks.
8. A remote player's placement is debited from `PlayerItemLedger`; pick-ups credit it, a craft does both (`docs/map/craft.md`).
   Layout submissions are checked against the server's slot schema, item catalogue and ledger totals.
9. Fuel deposit (`PlayerController.Deeds.cs`, key `H`, act `CreatureAct.Deposit` with the active hotbar item id): `depositRate` / `depositBurst` budget, then `PlayerFuelDeposit.Try`;
   the same `CreatureCore.DepositFuel` as `PutCommand` makes the heat, the ledger flows and the colony interactions; the host skips the stock check (`UsesLedger`).
   Non-toxic food goes to the nest storage (`PlayerFuelDeposit.TryFood`, completes `BringFood`). The owner gets `DepositResultEvent`; the UI reserves before the send, consumes on Ok.
   Blueprint (`PlayerController.Blueprints.cs`, key `B` at the aim cell, `CreatureAct.Blueprint`): `PlaceBlueprintRequestServerRpc`, one `editRate` unit per cell; `PlaceBlueprintResultEvent`.
   Task mark (keys `T` fuel, `Y` food, act `CreatureAct.Mark`): `markRate` / `markBurst`, kind in range, then `PlayerBody.TryPostTask` (`ColonyTaskBoard.TryPost`); result `MarkResultEvent`.
10. Returning players receive a one-use challenge on a preflight connection and prove their profile secret during connection approval.
11. The server restores the verified profile's position, vitals and inventory; new players receive a profile after admission.
12. Health and energy are published by the server (`ApplyServerVitals`); so is the thing in the hands (`netHeldObject`, `netHeldFlame`, `SetHeldServerRpc`, `HeldFlame.Validate`).
13. Refusals are counted; one summary line per `refuseLogInterval`, no formatting per refusal.

## Body and lineage

1. `PlayerEntity` owns one `PlayerBody` component; a new profile gets `GeneticParameters.Default.GetMutatedGeneticParameters()`, and `PlayerSkillGraph.Create` receives those genes.
2. On the authority `TickMetabolism` ages the body on `SimulationClock` through `CreatureCore`; past `MaxAge` the body dies with `DeathCause.Age`.
   Metabolism runs through `CreatureCore.StepWarmth` as for agents (cached `WarmthField`); `night && !atNest` sets the exposed drain (`PlayerBody.StepAtNest`).
   Warmth is not in `EnergyLedger` (no player ledger path). Hunger latches as for agents (`PlayerBody.StepHunger`); `WellFed` also grows at `wellFedActiveFill` fill.
   Budget, eating, healing as an agent: `EntityTuning.Express`, `CreatureCore.Ingest`, `StepPassiveHeal`; rest (`Z`, `CreatureAct.Rest`, `PlayerRest`) digests slowly, heals by `StepRestHeal`.
3. Staying at a nest for `colonyJoinSeconds` joins the colony (`CreatureCore.StepResidence`, as `EntityModel.StepColonyJoin`).
   Presence, food, sickness, hazard and harm marks go through `ColonyMarks`; `PlayerBody.MarkFood` finds the nearest food within `DetectionRadius` through `ChunkFoodIndex` as the agent tick does.
   The trail is not marked: an agent deposits it in `PutCommand` on a delivery, and a body carries nothing.
4. `PlayerController.Move` asks `HumanMind.Decide` each frame and `DecisionExecutor` sends the move; key `C` or `RequestCourt` queues the `Court` act.
5. `CourtServerRpc` replies `CourtResultClientRpc` (`CourtGate`) and queues `QueueChildOf`; the birth reports `BirthOutcome` (`CourtOutcomeClientRpc`); `FindBreeders` seats bodies in tournaments.
6. Death: `ColonyPopulation.QueueSuccession` leaves a corpse (`ColonyFood.DropCorpse`), notes colony stats and the life log.
   The heir is the nearest living descendant (`LineageStore.IsDescendant`; ties: youngest).
7. The heir leaves silently (`ReleaseSilently`) and the body takes its genes, age, loci, ids, colony, position and skill levels and peaks;
   `SkillInheritance` is captured in `ColonyPopulation.PassAway` before the release and applied by `PlayerSkillGraph.CreateInherited`.
   Without an heir the body gets new genes and no colony at the world spawn point.
8. `PlayerController.ChangeBody` drops the inventory as world objects (`MapGenerator.TryPlaceSnapped`) and moves the body.
   The owner is told by `BodyChangedClientRpc` (heir found, cause; the host owner too) and `ProfilePositionClientRpc`; without an heir the skill graph is new.
9. Profile version 5 and later store `PlayerBodySave` (genes, age, loci, body id, parent, mate, colony id); versions 1 to 4 still load without a body.

## Skill graph

- `PlayerSkillGraph` is an `IComponent` of `PlayerEntity`; the rules are those of `SkillGraphMath`, `SkillGraphSolver` and `SkillGraphXp` that agents use (`docs/map/ai.md`, Skills).
- The graph is authoritative where `WorldAuthority.IsAuthority`; a client owner holds a mirror filled by `SkillTopologyClientRpc` and `SkillLevelsClientRpc`.
- `PlayerEntity.UpdateEntityCycle` runs `PlayerSkillGraph.Tick` (decay sweep, solver in auto mode) and re-applies `SkillModifiers` to maximum health and energy.
- `PlayerStress` (authority, `playerStressEnabled`): the same `CreatureCore` stress rates as agents, contagion from `EntitySpatialGrid.CountAlarmed`; raises basal drain.
- `PlayerController.StepServerMovement` multiplies speed by the `Speed` and `RunSpeed` modifiers; reach compensation uses the same scale.
- `SkillPractice` awards movement XP every `skillMoveXpSeconds` of movement. Running and difficult terrain have separate clocks. `Invest` spends stored XP through the same level calculation.
- Commands: `PlayerController.RequestSkillCommand`; the host applies them directly through `PlayerSkillGraph.TryExecute`, a client sends `SkillGraphCommandServerRpc`.
- Save: `WorldState.playerSkills` (`PlayerSkillSave`), written by `PlayerEntity.CaptureSkills` before autosave for the host player only.

## Player tick
- `PlayerUiInput` switches local control to `PlayerControlMode.Dialogue` while typing so direct keyboard reads stop along with the gameplay actions.
- `TerrainPhysicsResolver.Resolve` first pushes the body out of object shapes (`MapGenerator.ResolveObstacles`, swept from the previous resolved position), then resolves the ground.
- Terrain contact samples the same triangle split as the near terrain mesh. The resolver checks intervening positions
  before resolving vertical contact. An uphill crossing into a steep face or into terrain above the allowed step or airborne trajectory clips horizontal movement.
- Ground is `max(terrain surface, MapGenerator.SupportObstacles)`. Nearby walkable ground can follow an already grounded body down small drops.
  An unloaded terrain sample stops movement at the last resolved position until data is available.
- Landing on walkable ground or on an obstacle top grants jump support. The server can consume it once, including within `coyoteTime` after leaving support.
  Contact with a steep terrain face does not grant support.
- Feet for both queries are `pos.y - halfHeight + GroundOffset`: the surface height at the body centre, the same frame as the shape bottoms.
- A displacement beyond `ObstacleQuery.SweepReach` or a `SetActive` call counts as a relocation: no sweep, the previous position is dropped; `NotifyAudioRelocated` resets `WorldSoundDirector`.
- `StepServerMovement` removes the velocity component directed into the obstacle or terrain face (`ClipVelocity`), so the player slides along it.
- Body size: `bodyRadius` and `characterHalfHeight` of `PlayerController`. Collision data: `docs/map/world.md`, section Collision.

- `PlayerEntity` ticks in `EntitySystem.FixedUpdate`: every player on the server, only its own on a client.
- Metabolism runs only where `WorldAuthority.IsAuthority`; input runs only for the active owner.
- `PlayerEntity.SetControlMode` switches synchronously. Leaving Active cancels movement, aim, jump and double tap before the inventory or pause action map disables gameplay.

## Camera

- `PlayerModelView.RequestCameraServerRpc` spawns one camera visible to its owner. The host disables remote cameras and listeners.
- `CameraComponent` exists only for the local player and is the only writer of `ViewOrientation`:
  yaw, pitch and distance, a rigid orbit around a smoothed pivot (player plus `AimAddition`), never below the terrain.
- The mouse wheel changes only the camera distance (`CameraInputController`); `WheelCaptured` and `ConsumeWheelStep` serve the aim level (`docs/map/aim.md`).
- Dragging the left button (on mobile a single touch that did not start on the joystick) inside the central square of 0.9 of the short screen side turns the view; a press over UI is not a drag.
  The rules are in `ViewDragGesture` and are tested.
- A press that stays within `CameraDragThresholdPixels` is a click: `ViewClick` on release places at a raised aim, otherwise ends a held blow (`docs/map/combat.md`); a drag suppresses it.
- Tuning is in `SimulationRules`: `CameraYawDegreesPerSide`, `CameraPitchDegreesPerSide`, `CameraPitchMin`, `CameraPitchMax`, `CameraDistanceMax`, `CameraDistanceMin`,
  `CameraTerrainClearance`, `CameraPivotHeight` (height of the look-at point above the player), `CameraInvertDragYaw`, `CameraInvertDragPitch`.
- Movement goes to the server as a world vector (`ViewOrientation.ToWorld` on the client); the server does not know the view.
- What the view changes in the world: `docs/map/world.md`, section Camera view.

## Invariants

- RPC arguments are intent, never values such as force, position or currency.
- Requests use the transport owner; a profile UUID is accepted only with its token and is bound to that connection.
- Profile challenges are bounded, expire and can be consumed only once; admission has serialized capacity, timeout and request budget.
- A saved world UUID selects local credentials across renames; legacy name-keyed credentials are copied after successful authentication.
- Every RPC has a server budget and its row in `docs/SECURITY.md` section 14. The player gets no special path (`PHILOSOPHY.md`).
- Dedicated server: load the world first, from the menu (Edit) or `-ravineServer <world>`; no world is chosen or created, otherwise nothing starts.
- Without a graphics device (`GraphicsDeviceAvailability`) no fader camera, `FarObjectRenderer`, grass or ripple buffer exists; chunks, collision, soil and splashes stay.
- Player input and physics may use Unity time where the file already does; agent logic may not. `DayCycle` and currency variables are written by the server only.

## Hot paths

RPC handlers are a server hot path: no allocation and no string formatting on the success path.
