using UnityEngine;

public partial class EntityModel : IBreeder
{
    public bool IsAvailable => !IsDisposed && !IsDeathPending;
    public bool Accounted => true;
    public Vector3 Position => Motor.Position();
    public GeneticParameters Genes => Brain.Context.CoordMLP.Params;
    public bool IsCourting => _plan != null && _plan.Kind == PlanKind.Court;
    public float ReproduceEnergyCost => Tuning.ReproduceEnergyCost;
    public float ReproduceHealthCost => Tuning.ReproduceHealthCost;
    public float DetectionRadius => Tuning.DetectionRadius;
}
