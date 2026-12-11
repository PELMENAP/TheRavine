using System;
using Unity.Mathematics;

public partial class EntityModel
{
    private NestResidence _residence;
    public event Action<EntityModel, ColonyState> OnJoinColony;

    private void StepColonyJoin(float dt, in float2 self, in SimulationRules.RulesFrame r)
    {
        if (_registry == null) ServiceLocator.Services.TryGet(out _registry);
        if (CreatureCore.StepResidence(ref _residence, _registry, self, dt, in r, out var joined))
            OnJoinColony?.Invoke(this, joined);
    }

    public int GuestOfColonyId { get; private set; }
    public bool IsGuest => GuestOfColonyId != 0;

    internal void SetGuestOf(int colonyId) => GuestOfColonyId = colonyId;

    internal void Rebind(ColonyState colony)
    {
        _plan?.Interrupt(InterruptCause.Membership);
        InterruptCommand();
        Motor?.Stop();
        Colony = colony;
        Nest = colony.IsWild ? null : colony.Nest;
        _residence.Reset();
    }
}
