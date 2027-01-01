public class BrainComponent : IComponent
{
    private SharedHierarchicalBrain _brain;
    private int _batchSlot = -1;

    public EntityBrainContext Context { get; }
    public BrainDecision ActiveDecision { get; private set; }
    public void CompleteTerminal(float penalty, float deathTime) => _brain.CompleteTerminal(Context, penalty, deathTime);

    public BrainComponent(SharedHierarchicalBrain brain, EntityBrainContext ctx)
    {
        _brain = brain;
        Context = ctx;
    }

    public bool NullPolicy => _brain.NullPolicy;

    public bool Uses(SharedHierarchicalBrain brain) => ReferenceEquals(_brain, brain);

    public void ReplaceBrain(SharedHierarchicalBrain brain)
    {
        _brain = brain;
        _batchSlot = -1;
    }

    public bool EnqueueDecision(float[] input, float simTime, float dt, bool allowDecision = true)
    {
        _batchSlot = _brain.EnqueueDecision(Context, input, simTime, dt, allowDecision);
        return _batchSlot >= 0;
    }

    public bool TryTakeDecision(out BrainDecision decision)
    {
        int slot = _batchSlot;
        _batchSlot = -1;

        if (slot < 0 || !_brain.TryGetDecision(slot, out decision))
        {
            decision = default;
            return false;
        }

        ActiveDecision = decision;
        return true;
    }

    public void DiscardDecision() => _batchSlot = -1;

    public bool IsBusy(float simTime) => Context.ExecWindow.IsRunning(simTime);

    public void GiveReward(float reward, in BrainDecision decision) =>
        _brain.GiveReward(reward, in decision, Context);

    public bool TryAddReward(float reward, in BrainDecision decision) =>
        _brain.TryAddReward(reward, in decision, Context);

    public void CompleteDecision(in BrainDecision decision, float reward, float simTime, EntityCommandStatus status) =>
        _brain.CompleteDecision(in decision, reward, Context, simTime, status);

    public int YieldToReflex(in BrainDecision decision) => _brain.YieldToReflex(in decision, Context);

    public void CompleteYield(int coordDecisionId, float reward, float simTime) =>
        _brain.CompleteYield(coordDecisionId, reward, Context, simTime);

    public SharedHierarchicalBrain.Goal CurrentGoal => Context.CurrentGoal;

    public void Dispose() => Context.Dispose();
}