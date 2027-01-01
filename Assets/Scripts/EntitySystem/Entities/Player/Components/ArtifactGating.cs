using TheRavine.Base;

namespace TheRavine.EntityControl
{
    // Applies viewer-only artifact unlocks and camera optics from the equipped EquipmentLoadout.
    // Removing or breaking an artifact immediately revokes availability and resets camera bounds.
    public static class ArtifactGating
    {
        public static void Sync(in EquipmentLoadout loadout, UiElementState uiState, in SimulationRules.CameraInputs cameraRules,
            out float effectiveFov, out float effectiveDistanceMax)
        {
            uiState?.SetAvailable(UiElement.WeatherIndicator, loadout.Unlocks((int)UiElement.WeatherIndicator));
            effectiveFov = cameraRules.EffectiveFov(loadout.CameraFovDelta);
            effectiveDistanceMax = cameraRules.EffectiveDistanceMax(loadout.CameraDistanceDelta);
        }

        public static void Reset(UiElementState uiState, in SimulationRules.CameraInputs cameraRules,
            out float effectiveFov, out float effectiveDistanceMax)
        {
            EquipmentLoadout none = EquipmentLoadout.Neutral;
            Sync(in none, uiState, in cameraRules, out effectiveFov, out effectiveDistanceMax);
        }
    }
}
