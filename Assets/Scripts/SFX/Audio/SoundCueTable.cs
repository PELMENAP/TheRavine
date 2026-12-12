namespace TheRavine.SFX.Audio
{
    public sealed class SoundCueTable
    {
        private readonly int[] flat = new int[SoundCues.CueCount * SoundCues.SurfaceCount];
        private readonly SoundCueProfile[] profiles = new SoundCueProfile[SoundCues.CueCount];
        private readonly SoundCueEntry[] entries;

        public SoundCueTable(SoundCueEntry[] entries, SoundCueProfile[] overrides)
        {
            this.entries = entries ?? System.Array.Empty<SoundCueEntry>();

            for (int i = 0; i < flat.Length; i++) flat[i] = -1;
            for (int i = 0; i < this.entries.Length; i++)
            {
                SoundCueEntry e = this.entries[i];
                if (e == null || !SoundCues.IsValid(e.Cue) || (int)e.Surface >= SoundCues.SurfaceCount || !e.HasClips) continue;
                flat[SoundCues.Slot(e.Cue, e.Surface)] = i;
            }

            for (int c = 1; c < SoundCues.CueCount; c++) profiles[c] = SoundCueProfile.Default((SoundCue)c);
            if (overrides == null) return;
            for (int i = 0; i < overrides.Length; i++)
            {
                SoundCueProfile p = overrides[i];
                if (p != null && SoundCues.IsValid(p.Cue)) profiles[(int)p.Cue] = p;
            }
        }

        public int EntryCount => entries.Length;

        public SoundCueEntry EntryAt(int index) => entries[index];

        public SoundCueProfile ProfileOf(SoundCue cue)
            => SoundCues.IsValid(cue) ? profiles[(int)cue] : profiles[(int)SoundCue.Footstep];

        public int Find(SoundCue cue, SoundSurface surface)
        {
            if (!SoundCues.IsValid(cue) || (int)surface >= SoundCues.SurfaceCount) return -1;
            int index = flat[SoundCues.Slot(cue, surface)];
            if (index >= 0 || surface == SoundSurface.Unknown) return index;
            return flat[SoundCues.Slot(cue, SoundSurface.Unknown)];
        }
    }
}
