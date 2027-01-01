using Unity.Mathematics;
using TheRavine.EntityControl;
using TheRavine.Generator;
using TheRavine.SFX.Audio;

// Puts the next missing cell of the nearest site of the colony in place, paying one carried unit and energy; with nothing missing it mends the stalest cell.
// A body at the nest with material and no site starts one from its own genes. The brain chooses it like any other action.
public class BuildCommand : PlannedMoveCommand
{
    private readonly struct HeldStock : IBlueprintStock
    {
        private readonly EntityModel _model;
        public HeldStock(EntityModel model) => _model = model;
        public int StockOf(int objectId) => _model.HeldStockOf(objectId);
    }

    private BuildSite _site;

    public BuildCommand(EntityModel model) : base(model) { }

    protected override float InteractionRange => SimulationRules.Frame.BuildingReach;
    protected override bool PauseAfterArrival => false;

    private bool Eligible(in SimulationRules.RulesFrame r)
        => r.BuildingsEnabled && !model.IsWild && !model.IsJuvenile && model.Colony?.Sites != null && model.BuildingMap != null && model.BuildingRegistry != null;

    public override bool CanExecute()
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!Eligible(in r)) return false;
        var board = model.Colony.Sites;
        double now = SimulationClock.TimeD;
        if (board.TryNearestNeeding(model.Position2D, now, BuildingWorks.StaleAfter(in r), out var site))
            return !site.TryNextMissing(out int next) || model.HeldStockOf(site.Plan.CellAt(next).ObjectId) > 0;
        return model.HasBuildingMaterial && BuildingWorks.CanStart(model.Colony, model.Position2D, in r, out _);
    }

    protected override EntityCommandStatus OnBegin()
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (!Eligible(in r)) return Fail();
        double now = SimulationClock.TimeD;
        float2 self = model.Position2D;

        var genes = model.Brain.Context.CoordMLP.Params;
        if (!BuildingWorks.TrySelect(model.Colony, in genes, self, new HeldStock(model), model.BuildingMap, model.BuildingRegistry, in r, now, out _site))
            return Fail();
        if (!_site.TryTarget(now, BuildingWorks.StaleAfter(in r), out int index)) return Fail();

        long pos = _site.CellPos(index);
        float2 target = new float2(TheRavine.Extensions.Position2Int.GetX(pos) + 0.5f, TheRavine.Extensions.Position2Int.GetY(pos) + 0.5f);
        float dist = math.distance(self, target);
        if (dist <= r.BuildingReach) return Place(in r, now);

        return BeginPlanned(MoveIntent.ApproachFood, target - self, target, true, dist * 1.5f + r.BuildingReach,
            model.Tuning.MoveSpeed, model.Tuning.EnergyCostMoving);
    }

    protected override EntityCommandStatus OnArrived(in MoveResult move)
    {
        ref readonly var r = ref SimulationRules.Frame;
        if (_site == null || !_site.TryTarget(SimulationClock.TimeD, BuildingWorks.StaleAfter(in r), out int index)) return Fail();
        long pos = _site.CellPos(index);
        var target = new float2(TheRavine.Extensions.Position2Int.GetX(pos) + 0.5f, TheRavine.Extensions.Position2Int.GetY(pos) + 0.5f);
        return math.distance(model.Position2D, target) <= r.BuildingReach ? Place(in r, SimulationClock.TimeD) : Fail();
    }

    private EntityCommandStatus Place(in SimulationRules.RulesFrame r, double now)
    {
        var outcome = BuildingWorks.Work(_site, model.Stats, model.Ledger, model.Colony.Stats, new HeldStock(model), model.BuildingMap, model.BuildingRegistry,
            model.Position2D, r.BuildingReach, in r, now, out int objectId, model.Practice.BuildEfficiency);
        if (outcome == BuildingWorks.Outcome.Placed)
        {
            model.SpendHeld(1);
            if (model.Planner != null)
            {
                model.Planner.Navigation.Materials++;
                model.Planner.Navigation.Built++;
            }
        }
        if (outcome != BuildingWorks.Outcome.Placed && outcome != BuildingWorks.Outcome.Repaired) return Fail();
        WorldContactAudio.SubmitAct(SoundCue.Build, model.Motor.Position(), 1f, WorldContactAudio.MaterialOf(model.BuildingRegistry.Get(objectId)));
        return Complete(r.BuildingCellReward);
    }
}
