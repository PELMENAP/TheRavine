# Combat: strikes, stances, signals

Root: `Assets/Scripts/EntitySystem/`. Assembly: `EntitySystem`. Tests: `Assets/Tests/EditMode/CombatTests.cs`. RPC checks: `docs/SECURITY.md`, section 14.

| Type | File | Role |
|---|---|---|
| `CombatLaw` | `Assets/Scripts/EntitySystem/AI/Entity/CombatLaw.cs` | Strength of a blow, one law for agents and players |
| `CombatStance`, `BlowResult` | `Assets/Scripts/EntitySystem/AI/Entity/CombatStance.cs` | Guard and dodge of any body, what is left of a blow |
| `AttackCommand` | `Assets/Scripts/EntitySystem/AI/Entity/Commands/AttackCommand.cs` | The strike of an agent |
| `EntityModel` | `Assets/Scripts/EntitySystem/AI/Entity/EntityModel.Combat.cs` | `Brace`, `TakeBlow`, the player as an aggressor (`RecentStriker`) |
| `PlayerFight` | `Assets/Scripts/EntitySystem/Entities/Player/Components/PlayerFight.cs` | `FightAct`, `FightResult`, the target by direction |
| `StrikeClicks` | `Assets/Scripts/EntitySystem/Entities/Player/Components/StrikeClicks.cs` | One click or two |
| `PlayerEntity` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerEntity.Combat.cs` | Server: `Strike`, `BeginLunge`, `TryBrace`, `TakeBlow` |
| `PlayerController` | `Assets/Scripts/EntitySystem/Entities/Player/PlayerController.Combat.cs` | Clicks, RPCs, the dash in `StepLunge` |
| `FightView` | `Assets/Scripts/EntitySystem/Entities/Player/FightView.cs` | Pooled numbers and ground lines; off with nothing to show |
| `FightButtonsLauncher` | `Assets/Scripts/UI/Hints/FightButtonsLauncher.cs` | Block and dodge buttons of a touch player (`TouchButton`) |

## Data flow

1. `ViewClick` without a raised aim and not over the interface is a blow; with the aim raised it places or picks up as before. A drag is never a click.
2. One click is `FightAct.Strike`, sent when `doubleClickSeconds` passed without a second one; two clicks are `FightAct.Lunge`.
   With `Left Shift` held the click is `FightAct.Guard`, with `Q` `FightAct.Dodge`. A tap and a double tap strike on touch.
3. The act goes through `HumanMind.QueueFight` and `DecisionExecutor` to `FightRequestServerRpc`: the act and a direction, nothing else.
4. The server picks the target in `AttackRange` inside `strikeArcDegrees` around the direction. The own colony is no prey, as for agents; a critter is struck when no creature is there.
5. A strike costs `AttackEnergyCost` and `AttackCooldown` of the body's tuning. A weapon in the hands (`HeldThing`, `docs/map/craft.md`) multiplies the damage,
   may raise the cost by its defect and wears with each blow that was not dodged. Without a target only `dashRecovery` passes and no energy is spent.
6. A lunge is the dash of agents: `dashEnergyCost`, `dashDistance`, `dashMul`, `dashStrikeMul`. `StepServerMovement` moves the body until contact, then the blow falls.
7. The victim meets the blow with its stance (`CombatStance.Meet`), then the usual law of harm runs. A dodged blow carries no infection.
8. `FightResultClientRpc` tells the owner the seconds until the act is ready (`PlayerEntity.WaitFor`); `RecoveryPanel` and the ring of `FightView` show it: `docs/map/view-ui.md`.
9. `FightPoseClientRpc` and `FightBlowClientRpc` show the act and the outcome to every client. Fights between agents send nothing.

## Stances

- Rules: `SimulationRules.Combat.cs`. A guard holds for `guardSeconds`; a dodge is spent on the first blow (`dodgeChance`, else `dodgeFailMul`).
- A strike lowers the stance until `dashRecovery` passed; two stances are `stanceCooldown` apart.
- Agents pay and gain the same (`agentStancesEnabled`): while the next strike is not ready, `AttackStyle.Stalk` guards and `AttackStyle.Ambush` dodges.
  The style is already an output of the brain, so nothing in its shape changes. Only a body struck within `warnWindow` pays. The cost is in the `Strike` flow.
- The attacker is rewarded for the damage that got through (`BlowResult.Factor`).

## Invariants

- Every blow of a creature goes through `TakeBlow`; `EntityModel.TakeDamage` is for harm without an aggressor.
- The position of a struck player is read before the harm: a death may move the body to an heir at once.
- A struck player reports the blow itself (`StrikeReport.Silent`), otherwise the number would show twice.

## Hot paths

`EntityModel.Brace` and `TakeBlow` run in the agent tick: no allocation, rules through `SimulationRules.Frame`.
