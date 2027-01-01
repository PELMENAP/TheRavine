using UnityEngine;
using System;

namespace TheRavine.Generator
{
    public enum Direction
    {
        Up,
        Right,
        Down,
        Left
    }

    [CreateAssetMenu(fileName = "TileRule", menuName = "WFC/Tile Rule")]
    public class TileRuleSO : ScriptableObject
    {
        [Tooltip("Object the tile places; empty leaves the cell free.")]
        public ObjectInfo objectInfo;

        [Tooltip("Allowed neighbours per direction. A direction without a rule allows any tile; a pair is allowed only when both sides allow it.")]
        public TileRule[] rules;

        [Range(0, 100), Tooltip("Higher weight, higher chance of the tile; 0 leaves the tile to the initial tile and the initial pattern.")]
        public int weight = 10;

        [Range(1, ObjectInfo.MaxLevels), Tooltip("Fewest stacked copies of a build-grid object.")]
        public int minStack = 1;

        [Range(1, ObjectInfo.MaxLevels), Tooltip("Most stacked copies of a build-grid object.")]
        public int maxStack = 1;

        [Tooltip("A build-grid object fills every build cell of its terrain cell.")]
        public bool fillCell = true;
    }

    [Serializable]
    public class TileRule
    {
        public Direction direction;
        public TileRuleSO[] allowedNeighbors;
    }
}
