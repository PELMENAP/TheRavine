// Stored in population.bin. Append new arms before Count to preserve existing IDs.
public enum ColonyArm : byte
{
    Control,
    SpeechMuted,
    SpeechShuffled,
    NullPolicy,
    BoundedLtc,
    ProgressNovelty,
    OrthogonalReservoir,
    NeuronRecycling,
    SkillBlind,
    KnowledgeBlind,
    Count,
}
