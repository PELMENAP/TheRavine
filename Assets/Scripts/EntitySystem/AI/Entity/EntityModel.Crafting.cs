using System;
using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Extensions;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.SFX.Audio;

// Making a thing out of others by CraftLaw. The mix is never named by the brain: it is what the hands hold and what lies nearest, so a creature
// prepares it by taking and putting.
public partial class EntityModel
{
    private static readonly CraftReach Around = new();
    private static readonly Func<float> CraftRoll = () => RavineRandom.RangeFloat();

    private CraftMix _craftMix;
    private CraftOutcome _craftOutcome;
    private double _craftTime = double.NegativeInfinity;

    public bool CanCraft => _craftMix.Count > 0;

    // What came out of the last attempt; a refused one leaves it as it was.
    public ref readonly CraftOutcome LastCraft => ref _craftOutcome;

    // Null when this body cannot make anything now: its hands are full with what goes into no mix.
    private CraftReach BeginReach(in float2 self, in SimulationRules.RulesFrame r)
    {
        if (!r.CraftEnabled || !r.HandleEnabled || _map == null || _objectRegistry == null) return null;
        CraftCatalog catalog = CraftCatalog.For(_objectRegistry);
        if (catalog.AttractorCount == 0) return null;
        if (HasHeldObject && (!HeldQuality.IsSound || !catalog.IsMaterial(HeldObject) || (HoldsFood && HeldAmount != 1))) return null;
        return Around.Begin(catalog, Colony?.Registry, in self, r.EatRange, _foodIndex != null);
    }

    private CraftMix MixOf(CraftReach reach, in SimulationRules.RulesFrame r)
        => reach != null ? reach.Mix(HeldObject, HasHeldObject ? HeldAmount : 0, in r) : default;

    // Looks again: the sources of the mix stay in Around until another body looks.
    private bool TryGather(in SimulationRules.RulesFrame r, out CraftMix mix)
    {
        float2 self = Position2D;
        CraftReach reach = BeginReach(in self, in r);
        if (reach != null)
            ObjectSensor.Scan(_map, _objectRegistry, in self, r.ObjectSenseRadius, r.HandleMaxWeight * _casteMods.Carry * Practice.HandleWeight, false, false, 0L, out _, out _, reach);
        mix = MixOf(reach, in r);
        return mix.Count > 0;
    }

    private float WarmthHere => CreatureCore.ReadWarmth(_warmth, _map, _foodIndex, Position2D, in SimulationRules.Frame);

    // The offset of the step chooses the surroundings: its upper third the hearth, its lower third the frost. What is not there cannot be chosen.
    private CraftAmbient ChooseAmbient(float offset, in SimulationRules.RulesFrame r)
    {
        float lean = r.DirMaxOffset > 0f ? offset / r.DirMaxOffset : 0f;
        CraftAmbient wanted = lean > 1f / 3f ? CraftAmbient.Hearth : lean < -1f / 3f ? CraftAmbient.Frost : CraftAmbient.None;
        return CraftLaw.AmbientStrength(wanted, WarmthHere, _winterApproach, in r) > 0f ? wanted : CraftAmbient.None;
    }

    // The start of the work. Nothing is spent before its end.
    public bool TryBeginCraft(float offset, out CraftMix mix, out CraftAmbient ambient)
    {
        ref readonly var r = ref SimulationRules.Frame;
        ambient = CraftAmbient.None;
        if (!TryGather(in r, out mix)) return false;
        ambient = ChooseAmbient(offset, in r);
        return CraftLaw.Prepare(mix.TotalUnits, ambient, WarmthHere, _winterApproach, Stats.En, in r, out _, out _, Practice.CraftCost) == CraftRefusal.None;
    }

    // The attempt itself. False, with nothing changed, when the mix is no longer the one the work began with or the body can no longer pay.
    public bool TryFinishCraft(in CraftMix begun, CraftAmbient ambient, Func<float> roll, out float worth)
    {
        ref readonly var r = ref SimulationRules.Frame;
        worth = 0f;
        if (!WorldAuthority.IsAuthority || !TryGather(in r, out CraftMix mix) || !mix.Same(in begun)) return false;
        if (CraftLaw.Prepare(mix.TotalUnits, ambient, WarmthHere, _winterApproach, Stats.En, in r, out MaterialVector shift, out float cost, Practice.CraftCost) != CraftRefusal.None) return false;
        CraftOutcome outcome = CraftLaw.Evaluate(in mix, in shift, CraftCatalog.For(_objectRegistry), in r, Practice.CraftMatch);
        if (outcome.Refused) return false;
        if (!outcome.Made) Train(SkillEvent.Salvage);

        Stats.En -= cost;
        if (_ledger != null) _ledger.Flows.Craft += cost;

        float2 self = Position2D;
        float food = SpendParts(in self, outcome.Made, roll, in r);
        if (outcome.Made) food -= HoldMade(in self, in outcome, food, roll, in r);
        ReturnFood(in self, food);

        _craftOutcome = outcome;
        _craftTime    = SimulationClock.TimeD;
        worth = Colony != null ? Colony.NoteCraft(in outcome, in r) : 0f;
        Colony?.Stats.RecordCraft(in outcome);
        WorldContactAudio.SubmitAct(outcome.Made ? SoundCue.PlaceBlock : SoundCue.Break, Motor.Position(), 1f,
            outcome.Made ? WorldContactAudio.MaterialOf(_objectRegistry.Get(outcome.ResultId)) : SoundSurface.Unknown);
        return true;
    }

    public bool TryFinishCraft(in CraftMix begun, CraftAmbient ambient, out float worth) => TryFinishCraft(in begun, ambient, CraftRoll, out worth);

    // Takes out of the world what does not come back; the rest stays where it is. Returns the energy of the food that is gone.
    private float SpendParts(in float2 self, bool made, Func<float> roll, in SimulationRules.RulesFrame r)
    {
        float food = 0f;
        if (HasHeldObject)
        {
            int back = CraftLaw.Returned(HeldAmount, made, roll, in r, Practice.SalvageChance);
            if (back == 0) food += HeldEnergy;
            SpendHeld(HeldAmount - back);
        }

        for (int i = 0; i < Around.Count; i++)
        {
            if (!Around.Takes(i)) continue;
            CraftReach.Source source = Around.At(i);
            int back = CraftLaw.Returned(source.Amount, made, roll, in r, Practice.SalvageChance);
            if (back == source.Amount) continue;

            ObjectInfo info = _objectRegistry.Get(source.PrefabId);
            FoodThing thing = FoodThing.Empty;
            long foodCell = ChunkFoodIndex.CellOf(Position2Int.GetX(source.Cell), Position2Int.GetY(source.Cell));
            if (info.IsFood && !_foodIndex.TryLiftThing(foodCell, out thing)) continue;
            if (WorldEdits.TryPickUp(_map, _objectRegistry, self, r.EatRange, source.Cell, 0, true, false, out _, out _) != WorldEditResult.Ok)
            {
                if (info.IsFood) _foodIndex.SettleThing(foodCell, ref thing);
                continue;
            }
            if (info.IsFood)
            {
                food += thing.Energy;
                ChunkFoodIndex.DiscardThing(_foodIndex, ref thing);
                _foodIndex.RefreshCell(foodCell);
                InvalidateCachedFood();
            }
            if (back > 0) WorldEdits.TryPlace(_map, _objectRegistry, self, r.EatRange, source.Cell, 0, source.PrefabId, back, back, false, out _);
            _handleLog?.NoteTaken(Footprint.Anchor(info, source.Cell), EntityId);
        }
        return food;
    }

    // One unit goes into the empty hands with its quality, the others beside the body. Returns the energy of the food in them, at most food.
    private float HoldMade(in float2 self, in CraftOutcome outcome, float food, Func<float> roll, in SimulationRules.RulesFrame r)
    {
        ObjectInfo info = _objectRegistry.Get(outcome.ResultId);
        FoodThing thing = FoodThing.Empty;
        if (info.IsFood)
        {
            float nutrition = ObjectTraitsTable.Of(_objectRegistry, outcome.ResultId).Nutrition;
            thing.Maturity = (byte)math.floor(CraftLaw.RipenessOf(food, outcome.Units, nutrition, in r) * byte.MaxValue);
            thing.Energy = math.min(nutrition * math.lerp(r.FoodMinNutritionFraction, 1f, thing.Maturity * (1f / 255f)), food / outcome.Units);
        }

        HeldObject  = outcome.ResultId;
        HeldAmount  = 1;
        HeldQuality = outcome.Quality;
        _heldFood   = thing;
        _heldOrigin = Position2Int.Pack((int)math.floor(self.x), (int)math.floor(self.y));
        float held = thing.Energy;
        for (int n = 1; n < outcome.Units; n++)
            if (CraftLaw.Settle(outcome.Quality, roll()) && TryLayNear(in self, info, thing, in r)) held += thing.Energy;
        return held;
    }

    // The nearest free ground within reach, ring by ring, never on the body itself.
    private bool TryLayNear(in float2 self, ObjectInfo info, FoodThing thing, in SimulationRules.RulesFrame r)
    {
        float clearance = info.CollisionKind != CollisionKind.None ? r.AgentBodyRadius : 0f;
        int cx = (int)math.floor(self.x), cy = (int)math.floor(self.y);
        int rings = (int)math.min(r.EatRange, r.ObjectSenseRadius * MapGenerator.TerrainScale);
        for (int ring = 0; ring <= rings; ring++)
        for (int dy = -ring; dy <= ring; dy++)
        for (int dx = -ring; dx <= ring; dx += math.abs(dy) == ring ? 1 : math.max(2 * ring, 1))
        {
            long cell = Footprint.Anchor(info, Position2Int.Pack(cx + dx, cy + dy));
            if (Covers(info, cell, in self, clearance)) continue;
            if (WorldEdits.TryPlace(_map, _objectRegistry, self, r.EatRange, cell, 0, info.Id, 1, 1, false, out _) != WorldEditResult.Ok) continue;
            if (info.IsFood) _foodIndex?.SettleThing(ChunkFoodIndex.CellOf(Position2Int.GetX(cell), Position2Int.GetY(cell)), ref thing);
            return true;
        }
        return false;
    }

    // What the brain is told: the last attempt while it is remembered, the surroundings, and what a known recipe promises of the present mix.
    private CraftSense SenseCraft(in SimulationRules.RulesFrame r)
    {
        var sense = new CraftSense();
        if (!r.CraftEnabled) return sense;

        float fresh = 1f - (float)math.min((SimulationClock.TimeD - _craftTime) / r.CraftMemorySeconds, 1d);
        if (fresh > 0f)
        {
            sense.Match = _craftOutcome.Match * 0.01f * fresh;
            sense.Error = _craftOutcome.Error.Scaled(fresh);
        }
        float warmth = WarmthHere;
        sense.Hearth = CraftLaw.AmbientStrength(CraftAmbient.Hearth, warmth, _winterApproach, in r);
        sense.Frost  = CraftLaw.AmbientStrength(CraftAmbient.Frost, warmth, _winterApproach, in r);
        MaterialVector plain = default;
        if (CanCraft && Colony != null && Colony.Recipes.Bits != 0UL
            && CraftLaw.Foresee(in _craftMix, in plain, CraftCatalog.For(_objectRegistry), Colony.Recipes, in r, out CraftOutcome expected))
            sense.Expected = expected.Match * 0.01f;
        return sense;
    }
}
