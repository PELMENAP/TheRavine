using System.Collections.Generic;
using UnityEngine;

public enum RadioMood
{
    Sad,
    Normal,
    Funny
}

[System.Serializable]
public class RadioMoodClips
{
    [field: SerializeField] public RadioMood Mood { get; private set; }
    [field: SerializeField] public AudioClip[] Songs { get; private set; }
    [field: SerializeField] public float Volume { get; private set; } = 0.5f;
}

[CreateAssetMenu(fileName = "RadioLibrary", menuName = "Audio/Radio Library")]
public class RadioLibrary : ScriptableObject
{
    [SerializeField] private RadioMoodClips[] moodClips;
    [SerializeField] private AudioClip[] stationStatics;

    [Header("Timing Settings")]
    [SerializeField] private float minStaticDuration = 3f;
    [SerializeField] private float maxStaticDuration = 5f;
    [SerializeField, Range(0f, 1f)] private float staticVolume = 0.25f;
    [SerializeField] private float moodChangeCooldown = 100f;
    [Tooltip("Rain at which the station turns to its sad songs.")]
    [SerializeField, Range(0f, 1f)] private float sadRain = 0.2f;

    [Header("3D Audio Settings")]
    [SerializeField] private float minDistance = 5f;
    [SerializeField] private float maxDistance = 30f;
    [SerializeField, HideInInspector] private int boundRevision;

    private Dictionary<RadioMood, RadioMoodClips> moodMap;

    public int BoundRevision => boundRevision;

    private void OnEnable() => BuildLookup();

    private void BuildLookup()
    {
        moodMap = new Dictionary<RadioMood, RadioMoodClips>();
        if (moodClips == null) return;
        foreach (var clips in moodClips)
            moodMap[clips.Mood] = clips;
    }

    public RadioMoodClips GetMoodClips(RadioMood mood)
    {
        if (moodMap == null) BuildLookup();
        return moodMap.GetValueOrDefault(mood);
    }

    public AudioClip GetRandomStatic() =>
        stationStatics != null && stationStatics.Length > 0 
            ? stationStatics[Random.Range(0, stationStatics.Length)] 
            : null;

    // Rain makes the station sad, a dry day merry.
    public RadioMood MoodOf(float rain, bool day) => rain >= sadRain ? RadioMood.Sad : day ? RadioMood.Funny : RadioMood.Normal;

    public float GetRandomStaticDuration() => Random.Range(minStaticDuration, maxStaticDuration);
    public float StaticVolume => staticVolume;
    public float MoodChangeCooldown => moodChangeCooldown;
    public float MinDistance => minDistance;
    public float MaxDistance => maxDistance;
}
