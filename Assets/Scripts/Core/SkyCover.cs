namespace TheRavine.Base
{
    public static class SkyCover
    {
#if UNITY_EDITOR
        // Hold only the presentation. Network time and weather simulation keep advancing.
        public static UnityEngine.Camera CaptureCamera { get; set; }
#endif
        public static float Value;
        public static float Rain;
        // The thickest fog of the simulated air around; HasFog is off where weather is not simulated.
        public static float FogPeak;
        public static bool HasFog;
        // The fog FogCycle draws now: its greatest density and the world height of its top.
        public static float FogDensity;
        public static float FogTop;

        public static void Clear()
        {
            Value = 0f;
            Rain = 0f;
            FogPeak = 0f;
            HasFog = false;
        }
    }
}
