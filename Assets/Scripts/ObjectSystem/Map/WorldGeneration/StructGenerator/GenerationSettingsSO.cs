using UnityEngine;
using Unity.Mathematics;
using System.Collections.Generic;

namespace TheRavine.Generator
{
    public enum AnomalyKind : byte
    {
        None = 0,
        SporeRift = 1,
        ThermalFissure = 2,
        StormBald = 3,
        MineralOutcrop = 4
    }

    public struct ChunkAnomaly
    {
        public AnomalyKind Kind;
        public float2 WorldPos;
        public float Radius;
        public float Strength;
        public float Secondary;

        public readonly bool Active => Kind != AnomalyKind.None;
    }

    [CreateAssetMenu(fileName = "StructurePreset", menuName = "WFC/Structure Preset")]
    public class GenerationSettingsSO : ScriptableObject
    {
        public enum CollapseOrder : byte
        {
            Random,       // any open cell next: cheap and loose
            LeastOptions  // the most constrained cell next: fewer gaps, slower
        }

        [Header("Grid")]
        [Tooltip("Size in terrain cells, at most StructureTable.MaxSide per side; the grid stays inside one chunk.")]
        public Vector2Int gridSize = new(10, 10);

        [Tooltip("Tiles of the preset, at most StructureTable.MaxTiles.")]
        public List<TileRuleSO> _availableTiles;

        [Tooltip("Tile at the grid centre when no initial pattern is set; none starts at a random cell.")]
        public TileRuleSO initialTile;

        [Tooltip("Tiles fixed before the collapse, offsets from the grid centre.")]
        public TilePatternSO initialPattern;

        [Header("Collapse")]
        public CollapseOrder collapseOrder = CollapseOrder.Random;

        [Tooltip("Cells still open after the step budget take a random tile their placed neighbours allow; otherwise they stay empty.")]
        public bool IsGreedyCollapse = true;

        [Range(0, 1024), Tooltip("Cells re-checked after each collapse beyond its direct neighbours, which are always checked.")]
        public int maxPropagationIterations = 20;

        [Range(1, 1024), Tooltip("Collapse steps before the greedy fill.")]
        public int maxStepIterations = 20;

        [Header("Placement")]
        [Range(0f, 1f), Tooltip("Chance that a chunk tries this preset.")]
        public float chunkChance = 0.1f;

        [Range(1, 8)]
        public int maxPerChunk = 1;

        [Range(1, 32), Tooltip("Random sites tried per chunk.")]
        public int siteAttempts = 4;

        [Tooltip("Height, temperature, moisture and noise filter at the grid centre, as in spawn profiles.")]
        public DensityMaskAuthoring mask = new() { heightMax = 1f, tempMax = 1f, moistMax = 1f, noiseScale = 0.01f };

        [Min(0f), Tooltip("Largest terrain height difference under the grid, world units.")]
        public float maxHeightSpan = 4f;

        [Range(0f, 1f), Tooltip("Chance that each placed tile survives; below 1 the structure is a ruin.")]
        public float integrity = 1f;

        [Tooltip("A building that stands whole: it keeps off ground another structure of the chunk took, and the ground under its grid is brought to one level.")]
        public bool standsWhole;

        [Header("Anomaly")]
        [Tooltip("Optional persistent ecological anomaly stamped with this preset.")]
        public AnomalyKind anomalyKind = AnomalyKind.None;

        [Min(0f), Tooltip("Primary strength: morphogen/toxin bias, warmth/s, lightning charge bias, or fertility bonus.")]
        public float anomalyStrength;

        [Min(0f), Tooltip("Effect radius in world units around the placed structure.")]
        public float anomalyRadius = 24f;

        [Min(0f), Tooltip("Secondary parameter: SporeRift mutation bonus, ThermalFissure drying multiplier, etc.")]
        public float anomalySecondary;
    }
}
