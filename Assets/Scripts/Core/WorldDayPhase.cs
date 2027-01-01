using UnityEngine;

namespace TheRavine.Base
{
    public static class WorldDayPhase
    {
        public static float Value;
        public static float Rate;
        public static Light Sun;

        public static void Clear()
        {
            Value = 0f;
            Rate = 0f;
            Sun = null;
        }
    }
}
