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
        public static PlacementPreviewState Resolve(bool placeable, WorldEditResult edit)
        {
            if (!placeable) return PlacementPreviewState.Hidden;
            return edit == WorldEditResult.Ok ? PlacementPreviewState.Free : PlacementPreviewState.Blocked;
        }
    }
}
