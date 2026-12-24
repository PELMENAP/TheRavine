namespace TheRavine.SFX.Audio
{
    public enum SoundCue : byte
    {
        None, Footstep, Land, BodyImpact, Gather, PlaceBlock, WaterRipple,
        Attack, Damage, Burn, WindHit, LightningHit
    }

    public enum SoundSurface : byte { Unknown, Grass, Soil, Trampled, Sand, Rock, Wood, Built, Water }

    public static class SoundCues
    {
        public const int CueCount = 12;
        public const int SurfaceCount = 9;

        public static bool IsValid(SoundCue cue) => cue != SoundCue.None && (int)cue < CueCount;

        public static int Slot(SoundCue cue, SoundSurface surface) => (int)cue * SurfaceCount + (int)surface;
    }
}
