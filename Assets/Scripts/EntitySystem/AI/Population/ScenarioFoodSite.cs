using System;
using UnityEngine;

namespace TheRavine.EntitySystem.AI.Population
{
    [Serializable]
    public sealed class ScenarioFoodSite
    {
        public Vector2 offset;
        [Min(0f)] public float multiplier = 1f;
        [Min(0f)] public float radius = 120f;
        [Min(0f)] public float startSeconds;
    }
}
