namespace TheRavine.Base
{
    public static class SkyCover
    {
        public static float Value;
        public static float Rain;
        // The thickest fog of the simulated air around; HasFog is off where weather is not simulated.
        public static float FogPeak;
        public static bool HasFog;

        public static void Clear()
        {
            Value = 0f;
            Rain = 0f;
            FogPeak = 0f;
            HasFog = false;
        }
    }
}
