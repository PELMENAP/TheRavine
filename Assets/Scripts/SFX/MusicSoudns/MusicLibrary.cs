using System;
using UnityEngine;

[CreateAssetMenu(fileName = "MusicLibrary", menuName = "Audio/Music Library")]
public class MusicLibrary : ScriptableObject
{
    [SerializeField] private MusicTrack[] tracks;
    [SerializeField, HideInInspector] private int boundRevision;

    public int BoundRevision => boundRevision;

    // One of the tracks of that type at random, another one than the last while there is a choice.
    public bool TryPick(MusicTrackType type, MusicTrack last, out MusicTrack track)
    {
        track = null;
        if (tracks == null) return false;

        int others = 0;
        bool lastFits = false;
        for (int i = 0; i < tracks.Length; i++)
        {
            if (tracks[i] == null || tracks[i].Type != type || tracks[i].Clip == null) continue;
            if (tracks[i] == last) lastFits = true;
            else others++;
        }
        if (others == 0)
        {
            track = lastFits ? last : null;
            return lastFits;
        }

        int chosen = RavineRandom.RangeInt(others);
        for (int i = 0; i < tracks.Length; i++)
        {
            if (tracks[i] == null || tracks[i].Type != type || tracks[i].Clip == null || tracks[i] == last) continue;
            if (chosen-- > 0) continue;
            track = tracks[i];
            return true;
        }
        return false;
    }
}

[Serializable]
public class MusicTrack
{
    [field: SerializeField] public MusicTrackType Type { get; private set; }
    [field: SerializeField] public AudioClip Clip { get; private set; }
    [field: SerializeField] public float Volume { get; private set; } = 1f;
    [field: SerializeField] public bool Loop { get; private set; } = true;
    [field: SerializeField] public float FadeInDuration { get; private set; } = 2f;
    [field: SerializeField] public float FadeOutDuration { get; private set; } = 2f;
}

// Saved in the library by number: new types go to the end.
public enum MusicTrackType
{
    MainMenu,
    Victory,
    Defeat,
    Credits,
    Cinematic_Intro,
    Cinematic_Ending,
    Shop,
    Tutorial,
    Wellbeing,
    Deed,
    GreatDeed
}
