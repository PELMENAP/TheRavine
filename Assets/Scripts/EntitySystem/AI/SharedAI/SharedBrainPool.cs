using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Jobs;
using Unity.Mathematics;

// Fixed pool of shared neural brains distributed round-robin across colonies of a world.
// Colonies reference a slot index and never own or dispose a pooled brain.
internal sealed class SharedBrainPool : IDisposable
{
    private readonly SharedHierarchicalBrain[] _brains;
    private readonly bool[] _configured;
    private readonly int _inputSize;
    private readonly int _lstmHidden;
    private readonly bool _wideSocial;
    private int _nextSlot;

    public SharedHierarchicalBrain this[int slot] => _brains[NormalizeSlot(slot)];

    public SharedBrainPool(int count, int inputSize, int lstmHidden, bool wideSocial)
    {
        count = math.max(1, count);
        _inputSize = inputSize;
        _lstmHidden = lstmHidden;
        _wideSocial = wideSocial;
        _brains = new SharedHierarchicalBrain[count];
        _configured = new bool[count];
        for (int i = 0; i < count; i++)
            _brains[i] = new SharedHierarchicalBrain(inputSize, lstmHidden, wideSocial);
    }

    public int NormalizeSlot(int slot)
    {
        if (slot < 0) return 0;
        return slot % _brains.Length;
    }

    public int AllocateSlot()
    {
        int slot = _nextSlot;
        if (++_nextSlot == _brains.Length) _nextSlot = 0;
        return slot;
    }

    public void AdvancePast(int slot)
    {
        if (slot < 0) return;
        int next = (slot + 1) % _brains.Length;
        _nextSlot = next;
    }

    // Configures arm and learning genes for a slot only once (first colony bound to it),
    // so later colonies sharing the same slot do not overwrite its mode.
    public void ConfigureSlotOnce(int slot, ColonyArm arm, in ColonyGenome genome)
    {
        int idx = NormalizeSlot(slot);
        if (_configured[idx]) return;
        _configured[idx] = true;
        var brain = _brains[idx];
        brain.SetArm(arm, true);
        brain.SetLearningGenes(in genome);
    }

    public void BeginDecisionBatches()
    {
        for (int i = 0; i < _brains.Length; i++)
            if (_configured[i]) _brains[i].BeginDecisionBatch();
    }

    public void RunDecisions()
    {
        for (int i = 0; i < _brains.Length; i++)
            if (_configured[i]) _brains[i].RunDecisions();
    }

    public void ApplyPendingGradients()
    {
        JobHandle combined = default;
        bool any = false;
        for (int i = 0; i < _brains.Length; i++)
        {
            if (!_configured[i]) continue;
            combined = JobHandle.CombineDependencies(combined, _brains[i].SchedulePendingGradients());
            any = true;
        }
        if (!any) return;
        combined.Complete();
        for (int i = 0; i < _brains.Length; i++)
            if (_configured[i]) _brains[i].FinishPendingGradients();
    }

    public void CompletePending()
    {
        for (int i = 0; i < _brains.Length; i++) _brains[i].CompletePending();
    }

    public async UniTask SaveAsync(string baseName, CancellationToken token)
    {
        for (int i = 0; i < _brains.Length; i++)
        {
            var brain = _brains[i];
            if (brain == null) continue;
            string file = NeuralModelStorage.SlotFileName(baseName, i);
            await NeuralModelStorage.SaveAsync(brain.ToSnapshot(), file, token);
        }
    }

    public async UniTask LoadAsync(string baseName, ColonyRegistry colonies, List<EntityModel> entities, CancellationToken token)
    {
        var staged = new SharedHierarchicalBrain[_brains.Length];
        try
        {
            for (int i = 0; i < staged.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                string file = NeuralModelStorage.SlotFileName(baseName, i);
                if (!NeuralModelStorage.Exists<SharedBrainSnapshot>(file)) continue;
                var snapshot = await NeuralModelStorage.LoadAsync<SharedBrainSnapshot>(file, token);
                staged[i] = SharedHierarchicalBrain.FromSnapshot(snapshot, _inputSize, _lstmHidden, _wideSocial);
                if (staged[i] == null)
                    RavineLog.Warning($"[SharedBrainPool] Cannot load slot {i} ({file}), keeping the current brain");
            }
            Install(staged, colonies, entities, token);
        }
        finally
        {
            // Before commit these are temporary models. After commit they are the retired brains.
            foreach (var brain in staged) brain?.Dispose();
        }
    }

    internal void Install(SharedHierarchicalBrain[] staged, ColonyRegistry colonies, List<EntityModel> entities, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (_brains[0] == null) throw new ObjectDisposedException(nameof(SharedBrainPool));
        CompletePending();
        for (int i = 0; i < _brains.Length; i++)
        {
            var next = staged[i];
            if (next == null) continue;
            var old = _brains[i];
            _brains[i] = next;
            staged[i] = old;
            _configured[i] = true;
            for (int c = 0; c < colonies.Count; c++)
            {
                var colony = colonies[c];
                if (ReferenceEquals(colony.Brain, old)) colony.ReplaceBrain(next, "saved");
            }
            // A migrant can still use the brain of its previous colony.
            for (int e = 0; e < entities.Count; e++)
            {
                var component = entities[e]?.Brain;
                if (component != null && component.Uses(old)) component.ReplaceBrain(next);
            }
        }
    }

    public void Dispose()
    {
        for (int i = 0; i < _brains.Length; i++)
        {
            _brains[i]?.Dispose();
            _brains[i] = null;
        }
    }
}
