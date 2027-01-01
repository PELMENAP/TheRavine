using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.EntityControl.Virology;

namespace TheRavine.EntityControl
{
    // The blows of the player by the laws of AttackCommand: its price, cooldown, recovery, dash and allies. Server only.
    public partial class PlayerEntity
    {
        private PlayerPresence presence;

        private bool CanFight => WorldAuthority.IsAuthority && !IsDisposed && IsActive.Value && stats != null && !stats.IsDisposed
            && !mortality.IsDead && body != null && transformComponent != null;

        private float3 Here => transformComponent.GetEntityPosition();

        public FightResult CheckStrike(bool lunge)
        {
            if (!CanFight) return FightResult.Dead;
            var tuning = body.Tuning;
            // Without the tuning of the colonies there is no blow yet.
            if (!(tuning.AttackRange > 0f)) return FightResult.NotReady;
            if (!body.AttackReady) return FightResult.Recovering;
            float cost = body.Hand.StrikeCost(tuning.AttackEnergyCost) + (lunge ? SimulationRules.Frame.DashEnergyCost : 0f);
            return stats.En < cost ? FightResult.Tired : FightResult.Done;
        }

        // Seconds until the act is ready again.
        public float WaitFor(FightAct act)
            => body == null ? 0f : PlayerFight.StanceOf(act) == Stance.None ? body.StrikeWait : body.StanceWait;

        public float StrikeReach => body.Tuning.AttackRange;

        // Pays for the dash and turns the aim to the target it will reach.
        public HuntTarget BeginLunge(float slack, float ownSpeed, ref float2 aim, out float speed)
        {
            ref readonly var r = ref SimulationRules.Frame;
            EndRest(RestResult.Ended);
            stats.En = math.max(0f, stats.En - r.DashEnergyCost);
            energy.Sync();
            var tuning = body.Tuning;
            speed = math.max(tuning.RunSpeed * body.SpeedMul(in r), ownSpeed) * r.DashMul * body.Practice.DashReach;
            body.Train(SkillEvent.Dash);
            body.CommitStance(SimulationClock.TimeD + r.DashRecovery);

            HuntTarget prey = PickTarget(aim, tuning.AttackRange + SimulationRules.Active.LungeDistance + slack, out _);
            if (prey.IsValid) aim = math.normalizesafe(prey.Position2D - Here.xz, aim);
            return prey;
        }

        public bool InContact(in HuntTarget prey)
            => prey.IsValid && math.distance(Here.xz, prey.Position2D) <= body.Tuning.AttackRange * SimulationRules.Active.AttackContactFraction;

        public FightResult Strike(float2 aim, float slack, bool dashed, float held, out StrikeReport report)
        {
            report = default;
            FightResult ready = CheckStrike(false);
            if (ready != FightResult.Done) return ready;

            EndRest(RestResult.Ended);
            var rules = SimulationRules.Active;
            ref readonly var r = ref SimulationRules.Frame;
            var tuning = body.Tuning;
            double recovered = SimulationClock.TimeD + r.DashRecovery;
            body.CommitStance(recovered);
            report.At = Here;

            HuntTarget target = PickTarget(aim, tuning.AttackRange + slack, out bool kin);
            if (!target.IsValid)
            {
                FightResult small = StrikeCritter(aim, tuning.AttackRange, out float2 place);
                if (small == FightResult.Air)
                {
                    // Nothing was struck, so only the swing itself takes time.
                    body.DelayStrike(recovered);
                    return kin ? FightResult.Kin : FightResult.Air;
                }
                body.DelayStrike(SimulationClock.TimeD + tuning.AttackCooldown);
                report.At = new float3(place.x, report.At.y, place.y);
                return small;
            }

            HeldThing hand = body.Hand;
            float damage = CombatLaw.Damage(tuning.AttackDamage, CombatLaw.FrenzyMul(virology, in r), CombatLaw.EnergyScale(stats, rules), dashed,
                body.GroupBonus, PlayerFight.CountAllies(grid, in target, rules), rules, in hand)
                * CombatLaw.ChargeMul(held * body.Practice.ChargeRate, dashed, hand.IsWeapon, rules);
            body.DelayStrike(SimulationClock.TimeD + tuning.AttackCooldown);
            stats.En -= hand.StrikeCost(tuning.AttackEnergyCost);
            energy.Sync();
            report.At = target.Position;

            ServiceLocator.Services.TryGet(out InfectionService infection);
            StatsComponent hurt;
            if (target.Entity != null)
            {
                hurt = target.Entity.Stats;
                report.Blow = target.Entity.TakeBlow(damage, body);
                if (report.Blow.Outcome != BlowOutcome.Dodged) infection?.TryTransmitBite(virology, target.Entity);
            }
            else
            {
                hurt = presence.StatsOf(target.Player);
                VirologyComponent bitten = presence.VirologyOf(target.Player);
                report.Silent = true;
                report.Blow = presence.ReportHit(target.Player, damage, null, body);
                if (report.Blow.Outcome != BlowOutcome.Dodged) infection?.TryTransmitBite(virology, bitten);
            }

            if (report.Blow.Outcome != BlowOutcome.Dodged) body.NoteBlowLanded();
            body.Fitness.Register(EntityModel.FitnessEvent.DamageDealt, damage * report.Blow.Factor);
            body.Colony?.Stats?.RecordAttack(target.IsPlayer ? ColonyStats.AttackTarget.Player
                : ReferenceEquals(target.Entity.Colony, body.Colony) ? ColonyStats.AttackTarget.Own : ColonyStats.AttackTarget.Foreign);
            if (hurt != null)
            {
                skills?.Award(EntityAction.Attack, SimulationClock.Time);
                if (held > 0f && rules.StrikeChargeEnabled) body.Train(SkillEvent.Charge);
            }
            return FightResult.Done;
        }

        public FightResult TryBrace(Stance kind)
        {
            if (!CanFight) return FightResult.Dead;
            ref readonly var r = ref SimulationRules.Frame;
            if (!body.StanceReady) return FightResult.Recovering;
            if (!body.TryRaiseStance(kind, in r)) return FightResult.Tired;
            EndRest(RestResult.Ended);
            energy.Sync();
            return FightResult.Done;
        }

        // A blow of another creature or player; called on the server only, where agents run.
        public BlowResult TakeBlow(float amount, EntityModel attacker, PlayerBody striker = null)
        {
            if (!CanFight || !(amount > 0f)) return default;
            ref readonly var r = ref SimulationRules.Frame;
            // Before the blow: a death may hand the body over to an heir at once.
            if (striker != null) body.ReportHazard(new float2(striker.Position.x, striker.Position.z), in r);
            else body.NoteAttacker(attacker);
            body.NoteStruck();
            float3 at = Here;
            float2 from = striker != null ? new float2(striker.Position.x, striker.Position.z) : (attacker != null ? attacker.Position2D : at.xz);
            float2 pushDir = at.xz - from;
            BlowResult blow = body.MeetBlow(amount, in r);
            if (blow.Outcome != BlowOutcome.Dodged)
            {
                float taken = body.TakeHit(blow.Damage, striker != null ? striker.Colony : attacker?.Colony, rest.Resting, in r);
                SoundHarm(DeathCause.Killed, taken);
                blow = blow.WithDamage(taken);
                if (!mortality.IsDead && !IsDisposed && blow.Factor > 0f)
                {
                    body.Train(SkillEvent.Impact);
                    playerController.ApplyKnockback(pushDir, r.BlowKnockbackSpeed * blow.Factor * body.Practice.KnockbackTaken, r.BlowKnockbackSeconds);
                }
            }
            playerController.ShowBlow(blow.Outcome, at, blow.Damage, true);
            return blow;
        }

        private HuntTarget PickTarget(float2 aim, float reach, out bool kin)
        {
            if (grid == null) ServiceLocator.Services.TryGet(out grid);
            if (presence == null) ServiceLocator.Services.TryGet(out presence);
            return PlayerFight.Pick(body, grid, presence, Here, aim, reach, PlayerFight.ArcCos(SimulationRules.Active.StrikeArcDegrees),
                in SimulationRules.Frame, out kin);
        }

        // The nearest critter by the law of the hunt at hand; it falls as a corpse and is left to be eaten.
        private FightResult StrikeCritter(float2 aim, float reach, out float2 place)
        {
            place = float2.zero;
            if (foodIndex == null && !ServiceLocator.Services.TryGet(out foodIndex)) return FightResult.Air;
            float2 here = Here.xz;
            var critters = foodIndex.Critters;
            if (critters == null || !critters.TryFindNearest(here, reach, out _, out place, out _)) return FightResult.Air;
            if (PlayerFight.Score(here, aim, place, reach, PlayerFight.ArcCos(SimulationRules.Active.StrikeArcDegrees)) < 0f) return FightResult.Air;
            if (!body.StrikeCritter(foodIndex, here, in SimulationRules.Frame, out _)) return FightResult.Escaped;
            chronicle.Note(Deed.Hunt);
            return FightResult.Critter;
        }

        // The blow the local player holds now.
        public bool TryReadCharge(out StrikeCharge charge)
        {
            charge = default;
            return playerController != null && playerController.TryReadCharge(out charge);
        }

        // The jump the local player holds now.
        public bool TryReadJumpCharge(out JumpCharge charge)
        {
            charge = default;
            return playerController != null && playerController.TryReadJumpCharge(out charge);
        }

        public bool RequestFight(FightAct act) => playerController != null && playerController.RequestFight(act);
    }
}
