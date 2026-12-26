using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using Unity.Mathematics;

// Fixed pool of shared neural brains distributed round-robin across colonies of a world.
// Colonies reference a slot index and never own or dispose a pooled brain.
public sealed class SharedBrainPool : IDisposable
{
    private readonly SharedHierarchicalBrain[] _brains;
    private readonly bool[] _configured;
    private readonly int _inputSize;
    private readonly int _lstmHidden;
    private readonly bool _wideSocial;
    private int _nextSlot;

    public int Count => _brains.Length;
    public int NextSlot => _nextSlot;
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
        int slot = _nextSlot % _brains.Length;
        _nextSlot = (_nextSlot + 1) % _brains.Length;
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

    public void MarkConfigured(int slot)
    {
        _configured[NormalizeSlot(slot)] = true;
    }

    public bool IsConfigured(int slot) => _configured[NormalizeSlot(slot)];

    public void BeginDecisionBatches()
    {
        for (int i = 0; i < _brains.Length; i++) _brains[i].BeginDecisionBatch();
    }

    public void RunDecisions()
    {
        for (int i = 0; i < _brains.Length; i++) _brains[i].RunDecisions();
    }

    public void ApplyPendingGradients()
    {
        for (int i = 0; i < _brains.Length; i++) _brains[i].ApplyPendingGradients();
    }

    public void CompletePending()
    {
        for (int i = 0; i < _brains.Length; i++) _brains[i].CompletePending();
    }

    public SharedHierarchicalBrain ReplaceSlot(int slot, SharedHierarchicalBrain brain)
    {
        int idx = NormalizeSlot(slot);
        var old = _brains[idx];
        if (ReferenceEquals(old, brain)) return null;
        _brains[idx] = brain;
        _configured[idx] = true;
        return old;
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

    public async UniTask<int> LoadAsync(string baseName, CancellationToken token)
    {
        int loaded = 0;
        for (int i = 0; i < _brains.Length; i++)
        {
            string file = NeuralModelStorage.SlotFileName(baseName, i);
            if (!NeuralModelStorage.Exists<SharedBrainSnapshot>(file)) continue;
            var snapshot = await NeuralModelStorage.LoadAsync<SharedBrainSnapshot>(file, token);
            token.ThrowIfCancellationRequested();
            var brain = snapshot != null
                ? SharedHierarchicalBrain.FromSnapshot(snapshot, _inputSize, _lstmHidden, _wideSocial)
                : null;
            if (brain == null)
            {
                RavineLog.Warning($"[SharedBrainPool] Слот мозга {i} ({file}) не загружен, остаётся новый мозг");
                continue;
            }
            var old = ReplaceSlot(i, brain);
            old?.Dispose();
            loaded++;
        }
        return loaded;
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
