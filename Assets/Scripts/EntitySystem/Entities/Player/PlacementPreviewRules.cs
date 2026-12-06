using Unity.Mathematics;

using TheRavine.Generator;

namespace TheRavine.EntityControl
{
    public enum PlacementPreviewState : byte
    {
        Hidden = 0,
        Free = 1,
        Blocked = 2
    }

    public static class PlacementPreviewRules
    {
        public static bool InReach(float2 from, float2 cell, float crosshairDistance, float tolerance)
        {
            float limit = math.max(crosshairDistance, 0f) + math.max(tolerance, 0f);
            return math.lengthsq(cell - from) <= limit * limit;
        }

        public static PlacementPreviewState Resolve(bool placeable, WorldEditResult edit, bool inReach)
        {
            if (!placeable) return PlacementPreviewState.Hidden;
            return edit == WorldEditResult.Ok && inReach ? PlacementPreviewState.Free : PlacementPreviewState.Blocked;
        }
    }
}
