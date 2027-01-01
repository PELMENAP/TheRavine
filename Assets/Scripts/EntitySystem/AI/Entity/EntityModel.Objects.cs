using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.Extensions;
using TheRavine.EntityControl;
using TheRavine.EntityControl.Virology;
using TheRavine.SFX.Audio;
using Random = Unity.Mathematics.Random;

public partial class EntityModel
{
    public int  HeldObject { get; private set; } = ObjectInstInfo.PlaceholderId;
    public int  HeldAmount { get; private set; }
    public bool HasHeldObject => HeldObject != ObjectInstInfo.PlaceholderId;

    // The things of the world are sound; only what the body made itself can be flawed, and then it is a single unit.
    public ItemQuality HeldQuality { get; private set; }
    public HeldThing Held => HasHeldObject && _objectRegistry != null ? new HeldThing(_objectRegistry.Get(HeldObject), HeldQuality) : default;

    public void WearHeld(bool broke)
    {
        if (broke) SpendHeld(1);
    }

    private MapGenerator       _map;
    private ObjectInfoRegistry _objectRegistry;
    private bool   _objectValid;
    private int    _objectPrefab;
    private long   _objectCell;
    private long   _heldOrigin;
    public long HeldOrigin => _heldOrigin;
    private float2 _objectPos;
    private float  _objectDistance = -1f;

    public bool   CachedObjectValid    => _objectValid;
    public float2 CachedObjectPosition => _objectPos;
    public float  CachedObjectDistance => _objectDistance;

    // What the nest has a use for, seen in the same scan. Harvest walks to it and takes it; every other plan means the nearest thing of any kind.
    private ObjectSighting _harvest = ObjectSighting.None;
    private ObjectTraits   _seenTraits;
    private ObjectTraits   _heldTraits;
    private FoodThing      _heldFood = FoodThing.Empty;
    private long   _putCell;
    private double _putUntil = double.NegativeInfinity;
    private float2 _carryOrigin;
    private float  _movedDistance = -1f;
    private HandleLog _handleLog;

    public bool HoldsFood => HasHeldObject && _objectRegistry != null && _objectRegistry.Get(HeldObject) is { IsFood: true };
    // The store of the nest takes sound food only.
    public bool HoldsStorableFood => HoldsFood && HeldQuality.IsSound;
    // Energy of the food item in the hands: a stock of the body for the ledger, not of its flesh.
    public float HeldEnergy => HasHeldObject ? _heldFood.Energy : 0f;
    public ref readonly FoodThing HeldFood => ref _heldFood;
    public ObjectTraits HeldTraits => HasHeldObject ? ObjectTraitsTable.Of(_objectRegistry, HeldObject) : default;

    public bool TryGetObjectTarget(PlanKind plan, out float2 position)
    {
        bool harvest = plan == PlanKind.Harvest && SimulationRules.Frame.HandleEnabled;
        position = harvest ? _harvest.Position : _objectPos;
        return harvest ? _harvest.Valid : _objectValid;
    }

    public float HeldSpeedMul(in SimulationRules.RulesFrame r)
    {
        if (!HasHeldObject) return 1f;
        return r.HandleEnabled ? math.pow(r.HeldObjectSpeedMul, HeldTraits.Weight / math.max(r.ObjectWeightNorm, 1e-3f)) : r.HeldObjectSpeedMul;
    }

#if UNITY_EDITOR
    internal void BindObjectWorldForTests(ObjectInfoRegistry registry, MapGenerator map = null, IEntityMotor motor = null)
        => (_objectRegistry, _map, Motor) = (registry, map, motor);

    internal void SetObjectTargetForTests(int prefab, float2 position)
        => (_objectValid, _objectPrefab, _objectPos) = (true, prefab, position);
#endif

    private void ScanObject(in float2 self, in SimulationRules.RulesFrame r)
    {
        bool useful = !HasHeldObject && Nest != null && ((_warmth != null && r.ObjectFuelHeatPerUnit > 0f) || r.BuildingsEnabled);
        var wanted = Memory != null && Memory.SupplyTrip ? Memory.Objective : null;
        var sites = r.BuildingsEnabled ? Colony?.Sites : null;
        _craftMix = default;
        if (r.HandleEnabled)
        {
            CraftReach craft = BeginReach(in self, in r);
            ObjectSensor.Scan(_map, _objectRegistry, in self, r.ObjectSenseRadius, r.HandleMaxWeight * Practice.HandleWeight * _casteMods.Carry, useful,
                SimulationClock.TimeD < _putUntil, _putCell, out ObjectSighting thing, out _harvest, craft, wanted, sites);
            _craftMix       = MixOf(craft, in r);
            _objectValid    = thing.Valid;
            _objectPos      = thing.Position;
            _objectDistance = thing.Distance;
            _objectPrefab   = thing.PrefabId;
            _objectCell     = thing.Cell;
            _seenTraits = _objectValid ? ObjectTraitsTable.Of(_objectRegistry, _objectPrefab).Normalized(in r) : default;
            _heldTraits = HasHeldObject ? HeldTraits.Normalized(in r) : default;
            return;
        }

        _harvest    = ObjectSighting.None;
        _seenTraits = default;
        _heldTraits = default;
        _objectValid = useful
            && ObjectSensor.TryFindNearest(_map, _objectRegistry, in self, r.ObjectSenseRadius,
                out _objectPos, out _objectDistance, out _objectPrefab, wanted, sites);
        if (!_objectValid) _objectDistance = -1f;
    }

    public bool TryTakeObject(PlanKind plan = PlanKind.Count)
    {
        ref readonly var r = ref SimulationRules.Frame;
        bool forNest = plan == PlanKind.Harvest && r.HandleEnabled;
        if (!WorldAuthority.IsAuthority || HasHeldObject || !(forNest ? _harvest.Valid : _objectValid) || _map == null || _objectRegistry == null) return false;
        float2 at = forNest ? _harvest.Position : _objectPos;
        int expected = forNest ? _harvest.PrefabId : _objectPrefab;
        long cell = Position2Int.Pack((int)math.floor(at.x), (int)math.floor(at.y));
        _objectValid = false;
        _objectDistance = -1f;
        _harvest = ObjectSighting.None;
        if (math.distance(Position2D, at) > r.EatRange || ObjectSensor.Standing(Colony?.Sites, cell)) return false;
        if (!_map.TryGetObject(cell, out var item) || item.PrefabID != expected) return false;
        ObjectInfo info = _objectRegistry.Get(item.PrefabID);
        bool gathers = info != null && info.CanGather;
        ObjectInfo targetInfo = gathers ? info.GatherYield : info;
        bool allowed = r.HandleEnabled && !forNest
            ? ObjectTraits.CanLift(targetInfo) && item.BaseLevel == 0 && item.Amount > 0
              && ObjectTraitsTable.Of(_objectRegistry, targetInfo.Id).Weight <= r.HandleMaxWeight * Practice.HandleWeight * _casteMods.Carry
            : gathers
                ? ObjectSensor.IsPortable(targetInfo, targetInfo.Id, info.GatherAmount)
                : ObjectSensor.IsPortable(info, in item);
        if (!allowed) return false;

        // A food item leaves the ground with its state: the ground forgets it as soon as the item is gone.
        FoodThing food = FoodThing.Empty;
        long foodCell = ChunkFoodIndex.CellOf(at.x, at.y);
        if (!gathers && info.IsFood && (_foodIndex == null || !_foodIndex.TryLiftThing(foodCell, out food))) return false;
        if (WorldEdits.TryPickUp(_map, _objectRegistry, Position2D, r.EatRange, cell, 0, !HasHeldObject, false, out int prefab, out int amount) != WorldEditResult.Ok)
        {
            if (!gathers && info.IsFood) _foodIndex.SettleThing(foodCell, ref food);
            return false;
        }
        if (!gathers && info.IsFood)
        {
            _foodIndex.RefreshCell(foodCell);
            InvalidateCachedFood();
        }

        if (gathers)
        {
            amount = SkillPractice.Gather(amount, Practice.GatherYield, RavineRandom.RangeFloat());
            Train(SkillEvent.Gather);
        }
        Memory?.Collected(at, amount);
        _pickup = SimulationClock.TimeD;
        _carryCost = 0f;
        HeldObject = prefab;
        HeldAmount = amount;
        _heldOrigin = cell;
        _heldFood = food;
        if (!gathers)
        {
            _handleLog?.NoteTaken(Footprint.Anchor(info, cell), EntityId);
            if (SimulationRules.Frame.BuildingsEnabled && SimulationRules.Active.IsBuildingMaterial(prefab))
                BuildingWorks.NoteTaken(Colony?.Registry, cell, 0, ColonyState.PhenotypeId(Colony), in SimulationRules.Frame);
        }
        Colony?.Stats.RecordInteraction(ColonyStats.Interaction.ObjectsTaken);
        SoundSurface material = WorldContactAudio.MaterialOf(_objectRegistry.Get(prefab));
        WorldContactAudio.SubmitAct(material != SoundSurface.Unknown ? SoundCue.Break : SoundCue.Gather, Motor.Position(), 1f, material);
        return true;
    }

    // What is held is fuel when it gives heat, unless the rules name it building material or it is a rock.
    public bool HeldIsFuel => HasHeldObject && HeldTraits.Burn > 0f && !HasBuildingMaterial && !HeldIsStone;

    public bool HeldIsStone
    {
        get
        {
            if (!HasHeldObject || !HeldQuality.IsSound || _objectRegistry == null) return false;
            ObjectInfo info = _objectRegistry.Get(HeldObject);
            return info != null && info.StoneSize > 0f;
        }
    }

    // Hands the held rock to the nest's stone stock; the blocks come out of it later (StoneWorks).
    public float DepositStone()
    {
        if (!WorldAuthority.IsAuthority || !HeldIsStone || !IsAtNest || Nest == null) return 0f;
        float blocks = SimulationRules.Active.StoneBlocks(_objectRegistry.Get(HeldObject).StoneSize) * HeldAmount;
        blocks *= Practice.MineSpeed;
        Nest.Stone += blocks;
        Train(SkillEvent.Mine);
        NoteMoved(HeldFrom, Position2D);
        ClearHeldObject();
        return blocks;
    }

    private double _pickup = double.NaN;
    private float _carryCost;

    public float DepositObject()
    {
        if (!WorldAuthority.IsAuthority || !HasHeldObject || !IsAtNest || _warmth == null || !HeldIsFuel) return 0f;
        float heat = CreatureCore.DepositFuel(_warmth, Ledger, Colony?.Stats, Position2D, HeldAmount, in SimulationRules.Frame,
            _objectRegistry.Get(HeldObject).YieldMul * CraftLaw.YieldOf(HeldQuality, CraftChannel.Yield) * Practice.FlameEfficiency);
        if (heat > 0f)
        {
            if (Ledger.Trips != null && !double.IsNaN(_pickup))
            {
                if (Ledger.TripCount == Ledger.Trips.Length) Ledger.TripOverflow++;
                else Ledger.Trips[Ledger.TripCount++] = new EnergyLedger.Trip
                {
                    seconds = (float)(SimulationClock.TimeD - _pickup), x = Position2D.x, z = Position2D.y,
                    units = HeldAmount, energy = heat, cost = _carryCost
                };
            }
            NoteMoved(HeldFrom, Position2D);
            ClearHeldObject();
        }
        return heat;
    }

    private float2 HeldFrom => new float2(Position2Int.GetX(_heldOrigin), Position2Int.GetY(_heldOrigin));

    // How far the last thing came, for the skills it teaches: read and forgotten when the command that put it is finished.
    private float NoteMoved(in float2 from, in float2 to) => _movedDistance = math.distance(from, to);

    public void NoteLoadMoved() => NoteMoved(in _carryOrigin, Position2D);

    // The food in the hands joins the load: the nest stores energy, so the virus and the seed are lost as when food is gathered for it.
    public void PackHeldFood()
    {
        if (!HoldsStorableFood) return;
        float2 from = HeldFrom;
        float energy = _heldFood.Energy;
        bool first = Carrying <= 0f;
        ClearHeldObject();
        Carry(energy);
        if (first) _carryOrigin = from;
    }

    // Hands the held food to the mouth with all its state; the caller owns the virus and the seed.
    public bool TakeHeldFood(out FoodThing food, out FoodKind kind)
    {
        food = FoodThing.Empty;
        kind = FoodKind.Plant;
        if (!HoldsFood) return false;
        kind = _objectRegistry.Get(HeldObject).FoodKind;
        food = _heldFood;
        _heldFood = FoodThing.Empty;
        ClearHeldObject();
        return true;
    }

    public bool CanTakeThing => SimulationRules.Frame.HandleEnabled && !HasHeldObject && _objectValid && _objectDistance <= SimulationRules.Frame.EatRange;

    public bool CanPutThing => CanPlaceThing || CanSpin;

    private bool CanPlaceThing
    {
        get
        {
            ref readonly var r = ref SimulationRules.Frame;
            return r.HandleEnabled && (HasHeldObject || (!IsAtNest && Carrying > r.CorpseMinEnergy && _foodIndex != null));
        }
    }

    // Bare hands put a coin into the slot machine they are at: the nearest thing the body sees, a wallet that holds the smallest stake and a
    // house that covers it.
    public bool CanSpin
    {
        get
        {
            ref readonly var r = ref SimulationRules.Frame;
            return r.HandleEnabled && r.CasinoEnabled && _economy != null && !HasHeldObject && Carrying <= 0f && _objectValid && _objectDistance <= r.EatRange
                && ObjectTraitsTable.Of(_objectRegistry, _objectPrefab).SlotMachine && CanStake(_objectCell);
        }
    }

    private bool CanStake(long cell)
    {
        var rules = SimulationRules.Active;
        long cost = SlotLaw.Cost(SlotLaw.MinLines, SlotLaw.MinCoins);
        return rules.EconomyEnabled && Colony?.Registry != null && _economy.Accounts.BalanceOf(EntityId) >= cost
            && SlotMachine.MaxCost(_economy.Accounts.BalanceOf(HouseOf(cell, rules)), rules) >= cost;
    }

    private int HouseOf(long cell, SimulationRules rules)
        => SiteServices.HouseAt(Colony.Registry, new float2(Position2Int.GetX(cell), Position2Int.GetY(cell)), rules);

    private bool IsMachineInReach(long cell, in float2 at)
        => _map != null && _map.TryGetObject(cell, out ObjectInstInfo inst) && inst.Amount > 0 && ObjectTraitsTable.Of(_objectRegistry, inst.PrefabID).SlotMachine
        && math.distance(at, Position2D) <= SimulationRules.Frame.EatRange;

    // The start of a spin. The coin is still in the wallet until its end.
    public bool TryBeginSpin(out long cell, out float2 at)
    {
        cell = _objectCell;
        at   = _objectPos;
        return CanSpin && IsMachineInReach(cell, in at);
    }

    // The spin itself, by the law a player spins by. False, with nothing moved, when the machine is gone or out of reach or money is short by now.
    public bool TryFinishSpin(long cell, in float2 at, ref Random rng, out float worth)
    {
        worth = 0f;
        var rules = SimulationRules.Active;
        if (!WorldAuthority.IsAuthority || !rules.CasinoEnabled || _economy == null || !IsMachineInReach(cell, in at) || !CanStake(cell)) return false;
        System.Span<byte> grids = stackalloc byte[SlotLaw.MaxGrids * SlotLaw.Cells];
        if (SlotMachine.TrySpin(_economy.Accounts, EntityId, HouseOf(cell, rules), SlotLaw.MinLines, SlotLaw.MinCoins, rules, ref rng, grids,
                out long win, out _) != CasinoResult.Ok) return false;

        long net = win - SlotLaw.Cost(SlotLaw.MinLines, SlotLaw.MinCoins);
        Colony.Stats.RecordSpin(net);
        worth = math.clamp(net * rules.BountyRewardPerCoin, -rules.BountyRewardCap, rules.BountyRewardCap);
        return true;
    }

    public bool TryFinishSpin(long cell, in float2 at, out float worth)
    {
        var rng = new Random((uint)RavineRandom.RangeInt(1, int.MaxValue));
        return TryFinishSpin(cell, in at, ref rng, out worth);
    }

    // Puts what the hands hold, or with empty hands the load, on the ground next to the body on that side.
    public bool TryPutThing(byte direction, float offset)
    {
        if (!CanPlaceThing || !TryResolveDirection(direction, offset, out float2 dir, out _) || math.lengthsq(dir) < 1e-6f) return false;
        return HasHeldObject ? TryPlaceBeside(math.normalize(dir)) : TryLeaveLoad(math.normalize(dir));
    }

    // The first cell on that side the thing can stand on without covering its placer; nothing further away is tried when it is taken.
    private bool TryPlaceBeside(float2 dir)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!WorldAuthority.IsAuthority || _map == null || _objectRegistry == null) return false;
        ObjectInfo info = _objectRegistry.Get(HeldObject);
        if (info == null) return false;

        float2 self = Position2D;
        float clearance = info.CollisionKind != CollisionKind.None ? r.AgentBodyRadius : 0f;
        const float Step = MapGenerator.BuildScale * 0.5f;
        long last = 0L;
        for (float t = 0f; t <= r.EatRange; t += Step)
        {
            float2 p = self + dir * t;
            long under = Position2Int.Pack((int)math.floor(p.x), (int)math.floor(p.y));
            long cell = Footprint.Anchor(info, under);
            if (t > 0f && cell == last) continue;
            last = cell;
            if (Covers(info, cell, in self, clearance)) continue;
            // The hand is at p, which is already within reach: the corner of a cell on the far side of it may not be.
            if (!TryPlaceHeld(p, under, out bool stands)) return false;
            if (!stands)
            {
                ClearHeldObject();
                return true;
            }

            float2 to = new float2(Position2Int.GetX(cell), Position2Int.GetY(cell));
            float moved = NoteMoved(HeldFrom, in to);
            _putCell  = cell;
            _putUntil = SimulationClock.TimeD + r.ObjectRevisitSeconds;
            if (info.IsFood) Points?.TryRemember(ChunkFoodIndex.CellCenter(ChunkFoodIndex.CellOf(to.x, to.y)), SimulationRules.Active.RememberPointMinSpacing);
            if (!IsAtNest) _handleLog?.NotePut(cell, EntityId, Colony?.Stats, moved);
            ClearHeldObject();
            WorldContactAudio.SubmitAct(SoundCue.PlaceBlock, Motor.Position(), 1f, WorldContactAudio.MaterialOf(info));
            return true;
        }
        return false;
    }

    // Whether an object standing on that cell would cover the point, or come closer to it than the clearance.
    private static bool Covers(ObjectInfo info, long cell, in float2 self, float clearance)
    {
        System.Span<UnityEngine.Vector2Int> cells = stackalloc UnityEngine.Vector2Int[ObjectInstInfo.MaxSecondary + 1];
        int count = Footprint.Resolve(info, Position2Int.UnpackToVector(cell), cells[1..]);
        if (count > ObjectInstInfo.MaxSecondary) return true;
        cells[0] = Position2Int.UnpackToVector(cell);
        for (int i = 0; i <= count; i++)
        {
            var low = new float2(cells[i].x, cells[i].y);
            float2 near = math.clamp(self, low, low + MapGenerator.BuildScale);
            if (math.distancesq(near, self) <= clearance * clearance) return true;
        }
        return false;
    }

    // A load is energy without a shape: it becomes a pile, as the store of a nest that moves away does.
    private bool TryLeaveLoad(float2 dir)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!WorldAuthority.IsAuthority || _foodIndex == null) return false;

        float2 self = Position2D;
        ViralPayload none = default;
        if (!_foodIndex.TryAddCorpse(self + dir * MapGenerator.TerrainScale, Carrying, ref none, false)) return false;

        TakeCarried();
        float2 to = ChunkFoodIndex.CellCenter(_foodIndex.LastCorpseCell);
        float moved = NoteMoved(in _carryOrigin, in to);
        Points?.TryRemember(in to, SimulationRules.Active.RememberPointMinSpacing);
        _handleLog?.NotePut(ChunkFoodIndex.AnchorOf(_foodIndex.LastCorpseCell), EntityId, Colony?.Stats, moved);
        return true;
    }

    public void NoteFoodTaken(long foodCell) => _handleLog?.NoteTaken(ChunkFoodIndex.AnchorOf(foodCell), EntityId);

    // Called for the dead before a checkpoint. False only for what the nest could have used and no ground would take.
    public bool SettleFuel()
    {
        if (!HasHeldObject) return true;
        if (!WorldAuthority.IsAuthority || _map == null) return false;
        if (_objectRegistry == null) return false;
        float2 self = Position2D;
        long cell = Position2Int.Pack((int)math.floor(self.x), (int)math.floor(self.y));
        _map.GetMapData(MapGenerator.WorldToChunk(cell));
        if (!TryPlaceHeld(self, cell, out _) && (cell == _heldOrigin || !TryPlaceHeld(self, _heldOrigin, out _)))
        {
            if (HeldIsFuel || HeldIsStone || HasBuildingMaterial) return false;
            ReturnHeldFood(in self);
        }
        ClearHeldObject();
        return true;
    }

    // A held food item that found no ground.
    private void ReturnHeldFood(in float2 position)
    {
        ReturnFood(in position, _heldFood.Energy);
        _heldFood.Energy = 0f;
    }

    // The energy of food that is gone: the soil keeps its share, the rest is lost, as with any other remains.
    public void ReturnFood(in float2 position, float energy)
    {
        if (!(energy > 0f)) return;
        float stored = _foodIndex != null ? _foodIndex.ReturnToSoil(position.x, position.y, energy) : 0f;
        if (_ledger != null)
        {
            _ledger.Flows.SoilReturn += stored;
            _ledger.Flows.DeathLoss  += energy - stored;
        }
    }

    public void DropHeldObject(float2 position)
    {
        if (!WorldAuthority.IsAuthority || !HasHeldObject || _map == null) return;
        long cell = Position2Int.Pack((int)math.floor(position.x), (int)math.floor(position.y));
        if (_objectRegistry != null && (TryPlaceHeld(position, cell, out _) ||
            (cell != _heldOrigin && TryPlaceHeld(position, _heldOrigin, out _))))
        {
            ClearHeldObject();
            return;
        }
        if (!HeldIsFuel)
        {
            ReturnHeldFood(in position);
            ClearHeldObject();
        }
        else if (_warmth != null) ReleaseFuelHeat(position);
    }

    // stands is false when the ground would have taken it but a flawed thing fell apart: the hands are to be emptied all the same.
    private bool TryPlaceHeld(float2 self, long cell, out bool stands)
    {
        stands = true;
        if (!HeldQuality.IsSound)
        {
            if (WorldEdits.CanPlace(_map, _objectRegistry, self, SimulationRules.Frame.EatRange, cell, 0,
                HeldObject, HeldAmount, HeldAmount, out _) != WorldEditResult.Ok) return false;
            stands = CraftLaw.Settle(HeldQuality, RavineRandom.RangeFloat());
            if (!stands)
            {
                ReturnHeldFood(in self);
                return true;
            }
        }
        if (WorldEdits.TryPlace(_map, _objectRegistry, self, SimulationRules.Frame.EatRange, cell, 0,
            HeldObject, HeldAmount, HeldAmount, false, out _) != WorldEditResult.Ok) return false;
        if (HoldsFood) _foodIndex?.SettleThing(ChunkFoodIndex.CellOf(Position2Int.GetX(cell), Position2Int.GetY(cell)), ref _heldFood);
        return true;
    }

    private float ReleaseFuelHeat(float2 position)
    {
        float heat = CreatureCore.ReleaseFuel(_warmth, Ledger, position, HeldAmount, in SimulationRules.Frame, (_objectRegistry?.Get(HeldObject)?.YieldMul ?? 1f) * CraftLaw.YieldOf(HeldQuality, CraftChannel.Yield) * Practice.FlameEfficiency);
        if (heat > 0f) ClearHeldObject();
        return heat;
    }

    private void ClearHeldObject()
    {
        HeldObject = ObjectInstInfo.PlaceholderId;
        HeldAmount = 0;
        HeldQuality = ItemQuality.Sound;
        _heldOrigin = 0;
        ChunkFoodIndex.DiscardThing(_foodIndex, ref _heldFood);
    }

    internal void RestoreHeldObject(in PopulationSnapshot.Agent saved)
    {
        if (saved.HeldPrefabId == 0) return;
        var item = new ObjectInstInfo(default, saved.HeldPrefabId, saved.HeldAmount);
        if (_objectRegistry == null || !(ObjectSensor.IsPortable(_objectRegistry.Get(saved.HeldPrefabId), in item) || ObjectTraits.CanLift(_objectRegistry.Get(saved.HeldPrefabId))
            || _objectRegistry.Get(saved.HeldPrefabId) is { NeedsTool: true } || CraftCatalog.For(_objectRegistry).TryByResult(saved.HeldPrefabId, out _)))
            throw new System.IO.InvalidDataException("Invalid held object in population checkpoint");
        _pickup = double.NaN;
        _carryCost = 0f;
        HeldObject = saved.HeldPrefabId;
        HeldAmount = saved.HeldAmount;
        _heldOrigin = saved.HeldOrigin;
        HeldQuality = new ItemQuality(saved.HeldFlaw, saved.HeldDefect);
        if (!_objectRegistry.Get(saved.HeldPrefabId).IsFood) return;

        // The seed of a fruit is not saved, neither in the hands nor on the ground.
        _heldFood = new FoodThing
        {
            Energy = saved.HeldEnergy, Maturity = saved.HeldMaturity, Infected = saved.HeldInfected, Fruit = saved.HeldFruit, Origin = FruitOrigin.None,
        };
        if (saved.HeldCodons == null || saved.HeldCodons.Length == 0) return;
        _heldFood.Payload = new ViralPayload
        {
            Codons = ViralPayloadPool.Rent(), Count = math.min(saved.HeldCodons.Length, InfectionService.PayloadCapacity),
            StrainId = saved.HeldStrainId, LineageId = saved.HeldLineageId,
        };
        System.Array.Copy(saved.HeldCodons, _heldFood.Payload.Codons, _heldFood.Payload.Count);
    }
}
