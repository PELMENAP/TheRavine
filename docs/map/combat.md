# Combat: strikes, stances, signals

Root: `Assets/Scripts/EntitySystem/`. Assembly: `EntitySystem`. Tests: `Assets/Tests/EditMode/CombatTests.cs`, `DashOnGroundTests.cs`. RPC checks: `docs/SECURITY.md`, section 14.

| Type | File | Role |
|---|---|---|
| `CombatLaw` | `Assets/Scripts/EntitySystem/AI/Entity/CombatLaw.cs` | Strength of a blow, one law for agents and players |
| `ChargeCurve`, `ChargeShape` | `Assets/Scripts/EntitySystem/AI/Entity/ChargeCurve.cs` | Strength of a blow by the time it was held; four shapes with one peak each |
| `CombatStance`, `BlowResult` | `Assets/Scripts/EntitySystem/AI/Entity/CombatStance.cs` | Guard and dodge of any body, what is left of a blow |
| `AttackCommand` | `Assets/Scripts/EntitySystem/AI/Entity/Commands/AttackCommand.cs` | The strike of an agent |
| `EntityModel` | `Assets/Scripts/EntitySystem/AI/Entity/EntityModel.Combat.cs` | `Brace`, `TakeBlow`, the player as an aggressor (`RecentStriker`) |
| `PlayerFight` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerFight.cs` | `FightAct`, `FightResult`, the target by direction |
| `StrikeClicks` | `Assets/Scripts/EntitySystem/Entities/Player/Components/StrikeClicks.cs` | One press or two, and how long each was held |
| `WaitingBlow` | `Assets/Scripts/EntitySystem/Entities/Player/Components/WaitingBlow.cs` | A blow let go too early, until the body is ready |
| `PlayerEntity` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerEntity.Combat.cs` | Server: `Strike`, `BeginLunge`, `TryBrace`, `TakeBlow` |
| `PlayerController` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Combat.cs` | Clicks, RPCs, the dash in `StepLunge` |
| `FightView` | `Assets/Scripts/EntitySystem/Entities/Player/FightView.cs` | Pooled numbers and ground lines; off with nothing to show |
| `FightButtonsLauncher` | `Assets/Scripts/UI/Hints/FightButtonsLauncher.cs` | Block and dodge buttons of a touch player (`TouchButton`) |

## Data flow

1. `ViewClick` without a raised aim and not over the interface is a blow; with the aim raised it places or picks up as before. A drag is never a click.
   A press held for `cameraHoldSeconds` becomes a drag only after `cameraHeldDragThresholdPixels`, so a shaking hand does not lose the blow.
2. `ViewPress` begins the hold, `ViewPressLost` (a drag) ends it without a blow. A press held for `doubleClickSeconds` or longer is `FightAct.Strike` at its release;
   a shorter one waits that long for a second press, whose release is `FightAct.Lunge`.
   With `Left Shift` held the click is `FightAct.Guard`, with `Q` `FightAct.Dodge`. A tap and a double tap strike on touch.
3. The act goes through `HumanMind.QueueFight` and `DecisionExecutor` to `FightRequestServerRpc`: the act, a direction and the seconds of the hold.
   The direction leads to the creature under the pointer (`PlayerFight.UnderPointer`), else to the clicked ground.
   A blow let go during the recovery waits on the client and leaves when the body is ready (`WaitingBlow`), as an agent's does; a new press replaces it.
4. The server picks the target in `AttackRange` inside `strikeArcDegrees` around the direction. The own colony is no prey, as for agents; a critter is struck when no creature is there.
5. A strike costs `AttackEnergyCost` and `AttackCooldown` of the body's tuning. A weapon in the hands (`HeldThing`, `docs/map/craft.md`) multiplies the damage,
   may raise the cost by its defect and wears with each blow that was not dodged. Without a target only `dashRecovery` passes and no energy is spent.
6. A lunge is the dash of agents: `dashEnergyCost`, `dashMul`, `dashStrikeMul`. Its speed is `dashMul` times the faster of `RunSpeed` and the body's own speed, its way `lungeDistance`.
   `StepLunge` moves the body along the ground until contact, then the blow falls. A slope does not slow it: `TerrainPhysicsResolver.HugsGround` keeps it down, `AlongGround` measures the way.
7. The victim meets the blow with its stance (`CombatStance.Meet`), then the usual law of harm runs. A dodged blow carries no infection.
   Any landed blow (`blow.Factor > 0`) pushes the victim horizontally by `blowKnockbackSpeed * blow.Factor`, decaying linearly over `blowKnockbackSeconds`
   (`PlayerController.ApplyKnockback`, `MotionSystem.ApplyKnockback`).
8. `FightResultClientRpc` tells the owner the seconds until the act is ready (`PlayerEntity.WaitFor`); `RecoveryPanel` and the ring of `FightView` show it: `docs/map/view-ui.md`.
9. `FightPoseClientRpc` and `FightBlowClientRpc` show the act and the outcome to every client. Fights between agents send nothing.

## Charge of a blow

- Rules: `SimulationRules.Combat.cs`. `CombatLaw.ChargeMul` runs from `chargeMinMul` (a bare click) to `chargeMaxMul` (the peak) by `ChargeCurve.ShareAfter`; `strikeChargeEnabled` off gives 1.
- Curves: strike `Hill`, lunge `Spike`, strike with a weapon `TwoHills`, lunge with a weapon `Waves` (`SimulationRules.ChargeOf`). Every shape is 1 only at `peak`.
- Player: the server cuts the hold to the time since the last blow (`AllowedHold`, `JumpChargeLimit`) and takes the curve of the thing it knows in the hands.
- Agent: the hold is the `Duration` the brain chose for the attack, between the limits of the act (`AttackCommand.Patience`). It runs from the start of the attack, and the blow waits for its end.
  The reward follows the damage, so the timing is learned; the shape of the brain does not change.
- Critters and the block and dodge are not touched by the charge.
- View: `StrikeChargeEvent`, `PlayerEntity.TryReadCharge`, `ChargePanel` (`docs/map/view-ui.md`).

## Stances

- Rules: `SimulationRules.Combat.cs`. A guard holds for `guardSeconds`; a dodge is spent on the first blow (`dodgeChance`, else `dodgeFailMul`).
- A strike lowers the stance until `dashRecovery` passed; two stances are `stanceCooldown` apart.
- Agents pay and gain the same (`agentStancesEnabled`): while the next strike is not ready, `AttackStyle.Stalk` guards and `AttackStyle.Ambush` dodges.
  The style is already an output of the brain, so nothing in its shape changes. Only a body struck within `warnWindow` pays. The cost is in the `Strike` flow.
- The attacker is rewarded for the damage that got through (`BlowResult.Factor`).

## Strangers and trust

- A player is a stranger only to other colonies: `PlayerPresence.TryFindNearest` passes over the players of the agent's own civil colony, as the survey does with agents.
  A frenzied agent spares nobody when `frenzyTargetsOwnColony` is on, by the law of `PlayerFight.IsPrey`.
- `StrangerMemory` (`Assets/Scripts/EntitySystem/AI/Entity/StrangerMemory.cs`): familiarity of the last four strangers, agent or player; not saved.
- It grows with `familiarityTau`, up to `familiarityNearMul` times faster at arm's length, and fades out of sight with `familiarityForgetTau`.
- A blow clears it in the struck one and its kin near and blocks it for `familiarityGrudge`.
- Above `familiarityCalm` the stranger is no threat; with `familiarityTruce` a sated civil creature does not hunt it either (`EntityModel.InTruce`). Wild creatures keep no truce.

## Invariants

- Every blow of a creature goes through `TakeBlow`; `EntityModel.TakeDamage` is for harm without an aggressor.
- The position of a struck player is read before the harm: a death may move the body to an heir at once.
- A struck player reports the blow itself (`StrikeReport.Silent`), otherwise the number would show twice.

## Hot paths

`EntityModel.Brace` and `TakeBlow` run in the agent tick: no allocation, rules through `SimulationRules.Frame`.
