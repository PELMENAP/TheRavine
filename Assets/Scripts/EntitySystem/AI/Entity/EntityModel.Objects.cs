using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.Extensions;
using TheRavine.EntityControl;
using TheRavine.SFX.Audio;

public partial class EntityModel
{
    public int  HeldObject { get; private set; } = ObjectInstInfo.PlaceholderId;
    public int  HeldAmount { get; private set; }
    public bool HasHeldObject => HeldObject != ObjectInstInfo.PlaceholderId;

    private MapGenerator       _map;
    private ObjectInfoRegistry _objectRegistry;
    private bool   _objectValid;
    private int    _objectPrefab;
    private long   _heldOrigin;
    public long HeldOrigin => _heldOrigin;
    private float2 _objectPos;
    private float  _objectDistance = -1f;

    public bool   CachedObjectValid    => _objectValid;
    public float2 CachedObjectPosition => _objectPos;
    public float  CachedObjectDistance => _objectDistance;

    private void ScanObject(in float2 self, in SimulationRules.RulesFrame r)
    {
        _objectValid = !HasHeldObject && Nest != null && ((_warmth != null && r.ObjectFuelHeatPerUnit > 0f) || r.BuildingsEnabled)
            && ObjectSensor.TryFindNearest(_map, _objectRegistry, in self, r.ObjectSenseRadius,
                out _objectPos, out _objectDistance, out _objectPrefab);
        if (!_objectValid) _objectDistance = -1f;
    }

    public bool TryTakeObject()
    {
        if (!WorldAuthority.IsAuthority || HasHeldObject || !_objectValid || _map == null || _objectRegistry == null) return false;
        float reach = SimulationRules.Frame.EatRange;
        long cell = Position2Int.Pack((int)math.floor(_objectPos.x), (int)math.floor(_objectPos.y));
        _objectValid = false;
        _objectDistance = -1f;
        if (!_map.TryGetObject(cell, out var item) || item.PrefabID != _objectPrefab ||
            !ObjectSensor.IsPortable(_objectRegistry.Get(item.PrefabID), in item)) return false;
        if (WorldEdits.TryPickUp(_map, _objectRegistry, Position2D, reach, cell, 0, !HasHeldObject, false, out int prefab, out int amount) != WorldEditResult.Ok)
            return false;

        HeldObject = prefab;
        HeldAmount = amount;
        _heldOrigin = cell;
        if (SimulationRules.Frame.BuildingsEnabled && SimulationRules.Active.IsBuildingMaterial(prefab))
            BuildingWorks.NoteTaken(Colony?.Registry, cell, 0, ColonyState.PhenotypeId(Colony), in SimulationRules.Frame);
        Colony?.Stats.RecordInteraction(ColonyStats.Interaction.ObjectsTaken);
        SoundSurface material = WorldContactAudio.MaterialOf(_objectRegistry.Get(prefab));
        WorldContactAudio.SubmitAct(material != SoundSurface.Unknown ? SoundCue.Break : SoundCue.Gather, Motor.Position(), 1f, material);
        return true;
    }

    // What is held is fuel unless the rules name it building material or it is a rock.
    public bool HeldIsFuel => HasHeldObject && !HasBuildingMaterial && !HeldIsStone;

    public bool HeldIsStone
    {
        get
        {
            if (!HasHeldObject || _objectRegistry == null) return false;
            ObjectInfo info = _objectRegistry.Get(HeldObject);
            return info != null && info.StoneSize > 0f;
        }
    }

    // Hands the held rock to the nest's stone stock; the blocks come out of it later (StoneWorks).
    public float DepositStone()
    {
        if (!WorldAuthority.IsAuthority || !HeldIsStone || !IsAtNest || Nest == null) return 0f;
        float blocks = SimulationRules.Active.StoneBlocks(_objectRegistry.Get(HeldObject).StoneSize) * HeldAmount;
        Nest.Stone += blocks;
        ClearHeldObject();
        return blocks;
    }

    public float DepositObject()
    {
        if (!WorldAuthority.IsAuthority || !HasHeldObject || !IsAtNest || _warmth == null || !HeldIsFuel) return 0f;
        float heat = CreatureCore.DepositFuel(_warmth, Ledger, Colony?.Stats, Position2D, HeldAmount, in SimulationRules.Frame);
        if (heat > 0f) ClearHeldObject();
        return heat;
    }

    public bool SettleFuel()
    {
        if (!HasHeldObject) return true;
        if (!WorldAuthority.IsAuthority || _map == null) return false;
        if (_objectRegistry == null) return false;
        float2 self = Position2D;
        long cell = Position2Int.Pack((int)math.floor(self.x), (int)math.floor(self.y));
        _map.GetMapData(MapGenerator.WorldToChunk(cell));
        if (!TryPlaceHeld(self, cell) && (cell == _heldOrigin || !TryPlaceHeld(self, _heldOrigin))) return false;
        ClearHeldObject();
        return true;
    }

    public void DropHeldObject(float2 position)
    {
        if (!WorldAuthority.IsAuthority || !HasHeldObject || _map == null) return;
        long cell = Position2Int.Pack((int)math.floor(position.x), (int)math.floor(position.y));
        if (_objectRegistry != null && (TryPlaceHeld(position, cell) ||
            (cell != _heldOrigin && TryPlaceHeld(position, _heldOrigin))))
        {
            ClearHeldObject();
            return;
        }
        if (!HeldIsFuel) ClearHeldObject();
        else if (_warmth != null) ReleaseFuelHeat(position);
    }

    private bool TryPlaceHeld(float2 self, long cell) =>
        WorldEdits.TryPlace(_map, _objectRegistry, self, SimulationRules.Frame.EatRange, cell, 0,
            HeldObject, HeldAmount, HeldAmount, false, out _) == WorldEditResult.Ok;

    private float ReleaseFuelHeat(float2 position)
    {
        float heat = CreatureCore.ReleaseFuel(_warmth, Ledger, position, HeldAmount, in SimulationRules.Frame);
        if (heat > 0f) ClearHeldObject();
        return heat;
    }

    private void ClearHeldObject()
    {
        HeldObject = ObjectInstInfo.PlaceholderId;
        HeldAmount = 0;
        _heldOrigin = 0;
    }

    private void RestoreHeldObject(in PopulationSnapshot.Agent saved)
    {
        if (saved.HeldPrefabId == 0) return;
        var item = new ObjectInstInfo(default, saved.HeldPrefabId, saved.HeldAmount);
        if (_objectRegistry == null || !ObjectSensor.IsPortable(_objectRegistry.Get(saved.HeldPrefabId), in item))
            throw new System.IO.InvalidDataException("Invalid held object in population checkpoint");
        HeldObject = saved.HeldPrefabId;
        HeldAmount = saved.HeldAmount;
        _heldOrigin = saved.HeldOrigin;
    }
}
