using Unity.Mathematics;

namespace TheRavine.Generator
{
    public static class LevelSpace
    {
        public static float SnapY(float groundTop, int baseLevel, float levelHeight)
        {
            if (levelHeight <= 0f) return groundTop;
            return (math.ceil(groundTop / levelHeight) + baseLevel) * levelHeight;
        }

        public static int LevelOf(float groundTop, float worldY, float levelHeight, int maxLevel)
        {
            if (levelHeight <= 0f) return 0;
            int groundSlot = (int)math.ceil(groundTop / levelHeight);
            int slot = (int)math.round(worldY / levelHeight);
            return math.clamp(slot - groundSlot, 0, math.max(maxLevel, 0));
        }

        public static bool NeedsFill(float objectY, float ground, float levelHeight) =>
            objectY > ground && objectY - ground < levelHeight;
    }
}
