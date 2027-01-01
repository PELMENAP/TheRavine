using UnityEngine;
using System;
using System.Collections.Generic;
using TheRavine.SFX.Audio;

[CreateAssetMenu(fileName = "SFXLibrary", menuName = "Audio/SFX Library")]
public class SFXLibrary : ScriptableObject
{
    [SerializeField] private SFXCollection[] collections;
    [SerializeField] private SoundCueEntry[] cueEntries;
    [SerializeField] private SoundCueProfile[] cueProfiles;
    [SerializeField] private AudioClip clusterLoop;
    [SerializeField, Range(0f, 1f)] private float clusterVolume = 0.8f;
    [SerializeField, HideInInspector] private int boundRevision;
    
    private Dictionary<SFXType, SFXCollection> collectionMap;
    private SoundCueTable cueTable;

    private void OnEnable()
    {
        BuildLookup();
    }

    private void OnValidate() => cueTable = null;

    private void BuildLookup()
    {
        cueTable = null;
        collectionMap = new Dictionary<SFXType, SFXCollection>(collections.Length);
        foreach (var collection in collections)
            collectionMap[collection.Type] = collection;
    }

    public AudioClip GetRandom(SFXType type)
    {
        if (collectionMap == null) BuildLookup();
        
        if (!collectionMap.TryGetValue(type, out var collection) || collection.Clips.Length == 0)
            return null;
        
        return collection.Clips[UnityEngine.Random.Range(0, collection.Clips.Length)];
    }

    public SFXCollection GetCollection(SFXType type)
    {
        if (collectionMap == null) BuildLookup();
        return collectionMap.GetValueOrDefault(type);
    }

    // The set of imported clips that SoundBindingSetup has already offered to this library.
    public int BoundRevision => boundRevision;

    public AudioClip ClusterLoop => clusterLoop;

    public float ClusterVolume => clusterVolume;

    public SoundCueTable CueTable => cueTable ??= new SoundCueTable(cueEntries, cueProfiles);

    public SoundCueProfile ProfileOf(SoundCue cue) => CueTable.ProfileOf(cue);

    public static bool TryLegacyType(SoundCue cue, out SFXType type)
    {
        switch (cue)
        {
            case SoundCue.Footstep: type = SFXType.Footstep; return true;
            case SoundCue.Land: type = SFXType.Land; return true;
            case SoundCue.BodyImpact: type = SFXType.Impact; return true;
            case SoundCue.Break:
            case SoundCue.Gather: type = SFXType.PickupItem; return true;
            case SoundCue.Build:
            case SoundCue.PlaceBlock: type = SFXType.DropItem; return true;
            case SoundCue.Attack:
            case SoundCue.Damage:
            case SoundCue.Burn:
            case SoundCue.WindHit:
            case SoundCue.LightningHit: type = SFXType.Impact; return true;
            default: type = default; return false;
        }
    }

    public bool TryChoose(in SoundRequest request, out SoundCueChoice choice)
    {
        choice = default;
        choice.Entry = -1;

        SoundCueTable table = CueTable;
        int index = table.Find(request.Cue, request.Surface);
        if (index >= 0)
        {
            choice.Entry = index;
            choice.Gain = table.EntryAt(index).Gain;
            return true;
        }

        if (!TryLegacyType(request.Cue, out SFXType type)) return false;
        SFXCollection collection = GetCollection(type);
        if (collection == null || collection.Clips == null || collection.Clips.Length == 0) return false;
        choice.Legacy = type;
        choice.Gain = collection.VolumeMax;
        return true;
    }

    public bool TryRealize(in SoundRequest request, in SoundCueChoice choice, out SoundCuePlay play)
    {
        play = default;
        SoundCueTable table = CueTable;
        SoundCueProfile profile = table.ProfileOf(request.Cue);
        play.Cue = request.Cue;
        play.Radius = profile.Radius;
        play.NearDistance = Mathf.Min(profile.NearDistance, profile.Radius * 0.9f);
        play.Raw = SoundSalience.Raw(profile.Priority, request.Intensity, choice.Gain);

        if (!choice.IsLegacy)
        {
            SoundCueEntry entry = table.EntryAt(choice.Entry);
            AudioClip clip = entry.Pick(RavineRandom.RangeInt(entry.Clips.Length));
            if (clip == null) return false;

            float size = request.SizeOrNeutral;
            float speed = request.SpeedOrNeutral;
            play.Clip = clip;
            play.Pitch = SoundModulation.Pitch(RavineRandom.RangeFloat(Mathf.Min(entry.PitchMin, entry.PitchMax), Mathf.Max(entry.PitchMin, entry.PitchMax)), entry, size, speed);
            play.Volume = request.VolumeScale * SoundModulation.Volume(entry.Gain, entry, profile, request.Intensity, size, speed);
            return true;
        }

        SFXCollection collection = GetCollection(choice.Legacy);
        if (collection == null || collection.Clips == null || collection.Clips.Length == 0) return false;
        AudioClip legacy = collection.Clips[RavineRandom.RangeInt(collection.Clips.Length)];
        if (legacy == null) return false;

        float shaped = profile.IntensityFloor + (1f - profile.IntensityFloor) * VoiceBudget.ClampScore(request.Intensity);
        play.Clip = legacy;
        play.Pitch = collection.GetRandomPitch();
        play.Volume = request.VolumeScale * Mathf.Clamp01(collection.GetRandomVolume() * shaped);
        return true;
    }
}

[Serializable]
public class SFXCollection
{
    [field: SerializeField] public SFXType Type { get; private set; }
    [field: SerializeField] public AudioClip[] Clips { get; private set; }
    [field: SerializeField] public float VolumeMin { get; private set; } = 1f;
    [field: SerializeField] public float VolumeMax { get; private set; } = 1f;
    [field: SerializeField] public float PitchMin { get; private set; } = 0.95f;
    [field: SerializeField] public float PitchMax { get; private set; } = 1.05f;
    [field: SerializeField] public bool Is3D { get; private set; } = true;
    [field: SerializeField] public int Priority { get; private set; } = 0;
    [field: SerializeField] public bool Critical { get; private set; } = false;

    public float GetRandomVolume() => UnityEngine.Random.Range(VolumeMin, VolumeMax);
    public float GetRandomPitch() => UnityEngine.Random.Range(PitchMin, PitchMax);
}

public enum SFXType
{
    Footstep,
    Jump,
    Land,
    Impact,
    Explosion,
    Gunshot,
    Reload,
    PickupItem,
    DropItem,
    Ambient_Wind,
    Ambient_Rain
}