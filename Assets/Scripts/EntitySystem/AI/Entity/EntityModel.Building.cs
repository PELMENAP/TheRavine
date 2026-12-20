using Unity.Mathematics;

using TheRavine.Generator;
using TheRavine.ObjectControl;

public partial class EntityModel
{
    public bool HasBuildingMaterial
        => HasHeldObject && SimulationRules.Frame.BuildingsEnabled && SimulationRules.Active.IsBuildingMaterial(HeldObject);

    public bool CanBuild
    {
        get
        {
            if (!SimulationRules.Frame.BuildingsEnabled || Colony?.Sites == null) return false;
            var d = default(BrainDecision);
            return _commands[(int)EntityAction.Build]?.CanExecute(in d) ?? false;
        }
    }

    public MapGenerator BuildingMap => _map;
    public ObjectInfoRegistry BuildingRegistry => _objectRegistry;

    // Stock of the carried material for a placement: what is held when it is the object asked for, otherwise nothing.
    public int HeldStockOf(int objectId) => HasBuildingMaterial && HeldObject == objectId ? HeldAmount : 0;

    public void SpendHeld(int amount)
    {
        if (!HasHeldObject || amount <= 0) return;
        HeldAmount -= amount;
        if (HeldAmount <= 0) ClearHeldObject();
    }

    // The two slots the brain reads: a site wants a cell (or can be started), and a building material is in hand.
    private float BuildNeedSignal(in SimulationRules.RulesFrame r, double now)
    {
        var board = Colony?.Sites;
        if (!r.BuildingsEnabled || board == null) return 0f;
        if (board.TryNearestNeeding(Position2D, now, BuildingWorks.StaleAfter(in r), out _)) return 1f;
        return board.Active < r.BuildSitesPerColony ? 1f : 0f;
    }

    // The night member-seconds a colony books and how many of them were under a roof; read by the log.
    private void NoteNight(float dt, bool night, bool sheltered)
    {
        if (night) Colony?.Stats.RecordNight(dt, sheltered);
    }
}
