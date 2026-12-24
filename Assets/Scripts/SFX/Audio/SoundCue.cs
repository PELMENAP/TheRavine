namespace TheRavine.SFX.Audio
{
    public enum SoundCue : byte
    {
        None, Footstep, Land, BodyImpact, Gather, PlaceBlock, WaterRipple,
        Attack, Damage, Burn, WindHit, LightningHit,
        Eat, Breath, Break, Build
    }

    public enum SoundSurface : byte { Unknown, Grass, Soil, Trampled, Sand, Rock, Wood, Built, Water, Mud, Snow }

    public static class SoundCues
    {
        public const int CueCount = 16;
        public const int SurfaceCount = 11;

        public static bool IsValid(SoundCue cue) => cue != SoundCue.None && (int)cue < CueCount;

        public static int Slot(SoundCue cue, SoundSurface surface) => (int)cue * SurfaceCount + (int)surface;
    }
}
