using Unity.Mathematics;

using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;
using TheRavine.SFX.Audio;

public class EatCommand : EntityCommand
{
    private enum Phase { Waiting, Eating }

    private Phase  _phase;
    private float  _portion;
    private float  _eaten;
    private double _start;
    private double _end;
    private float  _toxicity;
    private float  _dose;
    private bool _credited;
    private long _waitingCell;
    private float  _yield;

    public EatCommand(EntityModel model) : base(model) { }

    public override bool CanExecute() => !model.IsSated;

    protected override EntityCommandStatus OnBegin()
    {
        var r = SimulationRules.Active;
        model.Ledger.Flows.Attempts++;
        model.Motor.Stop();
        _credited = false;
        _portion = _eaten = 0f;
        _phase = Phase.Eating;
        _dose = 0f;

        if (model.Carrying > 0f)
            return StartEating(model.TakeCarried(), 0f, FoodKind.Plant);
        ItemQuality quality = model.HeldQuality;
        if (model.TakeHeldFood(out FoodThing held, out FoodKind heldKind)) return EatHeld(ref held, heldKind, quality);

        var nest  = model.Nest;
        var index = model.FoodIndex;
        bool foodNear = index != null && model.CachedFoodValid && model.CachedFoodDistance <= r.EatRange;

        if (!foodNear && nest != null && model.CanEatFromNest && nest.Storage > 0f)
        {
            float cost = math.max(model.CasteMods.NestFoodCost, 1e-3f);
            float take = math.min(nest.Storage, r.NestEatPortion * cost);
            nest.Storage -= take;
            if (model.Colony != null) model.Colony.ConsumedFood += take;
            model.Colony?.Stats.RecordStorageEaten(take);
            model.Ledger.Flows.StoreLoss += take - take / cost;
            return StartEating(take / cost, 0f, FoodKind.Plant);
        }

        if (!foodNear && r.NestRaidPortion > 0f)
        {
            float2 at = model.Position2D;
            var colony = model.Colony;
            float raided = NestRaid.Bite(colony != null ? colony.NestAt(at) : null, colony != null ? colony.ColonyId : -1, at, in SimulationRules.Frame);
            if (raided > 0f) return StartEating(raided, 0f, FoodKind.Plant);
            raided = model.BiteCaravan();
            if (raided > 0f) return StartEating(raided, 0f, FoodKind.Plant);
        }

        if (!foodNear) return Fail(ColonyStats.EatFail.NoFood);

        long cell = model.CachedFoodCell;
        bool hunted = model.CachedFoodIsCritter;
        bool cellFood = model.CachedFoodIsCell;
        model.InvalidateCachedFood();
        if (cellFood)
        {
            var grazing = index.Grazing;
            if (grazing == null || !grazing.TryQueueAgentGraze(ChunkFoodIndex.CellCenter(cell), model))
                return Fail(ColonyStats.EatFail.Claim, 0f);
            _phase    = Phase.Eating;
            _portion  = 0f;
            _eaten    = 0f;
            _toxicity = 0f;
            _start    = SimulationClock.TimeD;
            _end      = _start + math.max(r.EatSecondsPerEnergy * 4f / math.max(model.CasteMods.EatSpeed, 1e-3f), 0.2f);
            WorldContactAudio.SubmitAct(SoundCue.Eat, model.Motor.Position());
            return EntityCommandStatus.Running;
        }
        double now = SimulationClock.TimeD;
        int colonyId = model.Colony != null ? model.Colony.ColonyId : 0;
        if (hunted)
        {
            if (!model.TryHuntCritter(colonyId, out cell)) return Fail(ColonyStats.EatFail.Claim, 0f);
            WorldContactAudio.SubmitAct(SoundCue.Attack, model.Motor.Position(), 0.5f);
        }
        if (!index.TryClaim(cell, model, now, out var claim, true))
        {
            float2 here = model.Position2D;
            if (!index.TryFindNearestFood(here.x, here.y, r.EatRange, out long next, out _, colonyId) || next == cell
                || !index.TryClaim(next, model, now, out claim, true))
                return Fail(ColonyStats.EatFail.Claim, 0f);
            cell = next;
        }
        model.NoteFoodSite(ChunkFoodIndex.CellCenter(cell));
        model.Memory?.Collected(ChunkFoodIndex.CellCenter(cell), claim.Energy / math.max(SimulationRules.Frame.EatEnergyFood, math.EPSILON));
        if (!claim.Pending) model.NoteFoodTaken(cell);

        if (claim.Infected && index.TryTakePayload(cell, out var payload))
        {
            model.Infection?.InfectFromPayload(model, in payload);
            ViralPayloadPool.Release(ref payload);
        }

        if (claim.Pending)
        {
            _waitingCell = cell;
            _phase = Phase.Waiting;
            _end   = HoldUntil(r.LargeFoodWindow);
            model.ConsumeReceivedFood();
            return EntityCommandStatus.Running;
        }

        // The toxin dose of a fruit is read before the gut takes its seed, which frees the origin block.
        if (claim.Origin >= 0) _dose = index.ToxinOf(claim.Origin);

        float seed = model.TakeSeed(claim.Origin, claim.Energy);
        return StartEating(claim.Energy - seed, claim.Toxicity, claim.Kind);
    }

    private EntityCommandStatus EatHeld(ref FoodThing held, FoodKind kind, ItemQuality quality)
    {
        float spoilt = held.Energy * (1f - CraftLaw.YieldOf(quality, CraftLaw.FoodChannels));
        model.ReturnFood(model.Position2D, spoilt);
        held.Energy -= spoilt;
        if (held.Infected && held.Payload.Codons != null) model.Infection?.InfectFromPayload(model, in held.Payload);
        ViralPayloadPool.Release(ref held.Payload);
        if (held.Origin >= 0) _dose = model.FoodIndex.ToxinOf(held.Origin);
        float seed = model.TakeSeed(held.Origin, held.Energy);
        float toxicity = CraftLaw.Poisons(quality, CraftLaw.FoodChannels, RavineRandom.RangeFloat()) ? 1f : SimulationRules.Frame.TraitsOf(kind).Toxicity;
        return StartEating(held.Energy - seed, toxicity, kind);
    }

    private EntityCommandStatus StartEating(float portion, float toxicity, FoodKind kind)
    {
        if (portion <= 0f) return Fail(ColonyStats.EatFail.Empty);

        var r = SimulationRules.Active;
        _phase    = Phase.Eating;
        _portion  = portion;
        _eaten    = 0f;
        _toxicity = toxicity;
        _yield    = model.EatYield(kind);
        _start    = SimulationClock.TimeD;
        _end      = _start + math.max(r.EatSecondsPerEnergy * portion / math.max(model.CasteMods.EatSpeed, 1e-3f), 1e-3f);
        WorldContactAudio.SubmitAct(SoundCue.Eat, model.Motor.Position());

        float2 here = model.Position2D;
        if (kind == FoodKind.Meat && !model.Points.HasPointNear(in here, SimulationRules.Frame.PoiVisitRadius))
            model.Points.TryRemember(in here, r.RememberPointMinSpacing);
        model.MealPending = portion;
        return EntityCommandStatus.Running;
    }

    protected override EntityCommandStatus OnTick(float dt)
    {
        if (_phase == Phase.Waiting)
        {
            if (model.ConsumeReceivedFood())
            {
                return Complete();
            }
            if (!Elapsed(_end)) return EntityCommandStatus.Running;
            model.FoodIndex?.CancelMeal(_waitingCell, model);
            return Fail(ColonyStats.EatFail.LargeNoPartner);
        }

        Deliver();
        if (!Elapsed(_end)) return EntityCommandStatus.Running;

        Poison();
        return Complete();
    }

    private void Poison()
    {
        float harm = (_toxicity > 0f ? SimulationRules.Active.ToxicDamage : 0f) + CreatureCore.ToxinCost(_dose, in SimulationRules.Frame);
        _dose = _toxicity = 0f;
        if (harm > 0f) model.TakeDamage(harm, null, DeathCause.Toxic);
    }

    private void Deliver()
    {
        double span = _end - _start;
        float frac  = span > 0d ? (float)math.saturate((SimulationClock.TimeD - _start) / span) : 1f;
        float due   = _portion * frac - _eaten;
        if (due <= 0f) return;
        float taken = model.IngestFood(due, _yield);
        _eaten = frac >= 1f ? _portion : _eaten + due;
        model.MealPending = math.max(0f, _portion - _eaten);
        if (taken > 0f)
        {
            model.CreditMeal(taken, !_credited);
            _credited = true;
        }
    }

    private EntityCommandStatus Fail(ColonyStats.EatFail reason)
    {
        model.Colony?.Stats.RecordEatFail(reason);
        return Fail();
    }

    private EntityCommandStatus Fail(ColonyStats.EatFail reason, float reward)
    {
        model.Colony?.Stats.RecordEatFail(reason);
        return Fail(reward);
    }

    protected override void OnCancel()
    {
        if (_phase == Phase.Waiting) model.FoodIndex?.CancelMeal(_waitingCell, model);
        float remainder = model.MealPending;
        model.MealPending = 0f;
        if (remainder > 0f)
        {
            model.Ledger.Flows.CancelledFood += remainder;
            model.ReturnFood(model.Position2D, remainder);
        }
        if (_eaten > 0f && !model.IsDisposed && !model.IsDeathPending) Poison();
        _portion = 0f;
        _eaten   = 0f;
    }
}
