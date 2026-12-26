using UnityEngine;

namespace TheRavine.Generator
{
    [CreateAssetMenu(fileName = "WorldTickRules", menuName = "World/World Tick Rules")]
    public sealed class WorldTickRules : ScriptableObject
    {
        [Min(0.01f)] public float tickSeconds = 1f;
        [Min(0f)] public float cellsPerChunkPerTick = 16f;
        [Min(1f)] public float farCellDivisor = 8f;
        [Min(1)] public int maxTicksPerFrame = 4;
        [Min(1)] public int maxEventsPerTick = 1024;
        [Min(1)] public int regionRebuildIntervalFrames = 30;
        [Min(0)] public int nalRings = 4;
        [Min(0f)] public float warmupSeconds = 10f;
        [Min(0f)] public float catchUpMaxSeconds = 600f;
        [Min(0)] public int catchUpBurstRounds = 4;
        [Min(1f)] public float nalDelayReference = 10f;
        [Range(0f, 1f)] public float growAcceptChance = 1f;
        [Range(0f, 1f)] public float compactionGrowthLoss = 0.8f;
        [Tooltip("Chance of a random tick on a living tree to drop one of the light materials of its death pattern, such as a branch.")]
        [Range(0f, 1f)] public float litterChance = 0.5f;
        [Tooltip("Pieces of one kind a chunk may hold before its trees stop dropping it.")]
        [Min(0)] public int litterPerChunk = 16;
        [Tooltip("Chance for each extra item in an object's death pattern (such as branches or mushrooms) to drop when it dies.")]
        [Range(0f, 1f)] public float deathDropChance = 0.6f;
        public AltitudeSoil altitudeSoil = AltitudeSoil.Default;
        [Min(1)] public int erosionEpochTicks = 300;
        [Min(0)] public int erosionMaxEpochsPerEntry = 3;
        [Min(0f)] public float erosionEpochBudgetMs = 2f;
    }
}
