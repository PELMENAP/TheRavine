using System;

// Lifecycle of the per-agent experiment logs that write their own CSV: behaviour descriptors and behaviour motifs.
// Each log keeps its own feature flag and is allocated only when its flag is on; this class only makes spawn reset and
// swap-back removal reach every enabled log in one call. The logs stay independent (separate files, schemas, sampling).
// Learning, knowledge and social tables (NoveltyProgressSystem, KnowledgeSystem, HelpLog) are not experiment logs and
// register in the agent table registry on their own.
public sealed class AgentExperimentLogs : IAgentSoaTable, IDisposable
{
    public BehaviourDescriptorLog Descriptors { get; }
    public BehaviourMotifLog Motifs { get; }

    public bool Any => Descriptors != null || Motifs != null;

    public AgentExperimentLogs(BehaviourDescriptorLog descriptors, BehaviourMotifLog motifs)
    {
        Descriptors = descriptors;
        Motifs = motifs;
    }

    // Allocates only the logs whose flag is on. Returns null when none is enabled, so a disabled run holds nothing.
    public static AgentExperimentLogs Create(int capacity, bool descriptorsEnabled, int motifTopK)
    {
        var descriptors = descriptorsEnabled ? new BehaviourDescriptorLog(capacity) : null;
        var motifs = motifTopK > 0 ? new BehaviourMotifLog(capacity, motifTopK) : null;
        return descriptors == null && motifs == null ? null : new AgentExperimentLogs(descriptors, motifs);
    }

    public void Reset(int index)
    {
        Descriptors?.Reset(index);
        Motifs?.Reset(index);
    }

    public void RemoveSwapBack(int index, int last)
    {
        Descriptors?.RemoveSwapBack(index, last);
        Motifs?.RemoveSwapBack(index, last);
    }

    // Owns both logs: EntityManager disposes this object once, never the logs separately.
    public void Dispose()
    {
        Descriptors?.Dispose();
        Motifs?.Dispose();
    }
}
