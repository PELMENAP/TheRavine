using UnityEngine;
using System.Collections.Generic;
using TheRavine.Extensions;
using TheRavine.SFX.AmbientSounds;

public enum AmbientType
{
    Braaams = 0,
    Radio = 2,
    Wind,
    Rain,
    Cave,
    City
}

[System.Serializable]
public class AmbientLayer
{
    [field: SerializeField] public string Name { get; private set; }
    [field: SerializeField] public AudioChannel AudioChannel { get; private set; }
    [field: SerializeField] public AudioClip[] Clips { get; private set; }
    [field: SerializeField] public float Volume { get; private set; } = 0.5f;
    [field: SerializeField] public float MinDelay { get; private set; } = 5f;
    [field: SerializeField] public float MaxDelay { get; private set; } = 15f;
    [field: SerializeField] public float FadeSpeed { get; private set; } = 2f;
    [field: SerializeField] public bool Crossfade { get; private set; } = true;
    [field: SerializeField] public bool DelayIsFirst { get; private set; } = true;
    [field: SerializeField] public int Priority { get; private set; } = 0;

    private int lastClipIndex = -1;
    
    public AudioClip GetRandomClip()
    {
        if (Clips == null || Clips.Length == 0) return null;
        if (Clips.Length == 1) return Clips[0];
        
        int index;
        do {
            index = Random.Range(0, Clips.Length);
        } while (index == lastClipIndex && Clips.Length > 1);
        
        lastClipIndex = index;
        return Clips[index];
    }
    
    public float GetRandomDelay() => RavineRandom.RangeFloat(MinDelay, MaxDelay);
}

[System.Serializable]
public class AmbientConfig
{
    [field: SerializeField] public AmbientType Type { get; private set; }
    [field: SerializeField] public AmbientLayer[] Layers { get; private set; }
    [field: SerializeField] public bool AutoTransition { get; private set; } = false;
}

[System.Serializable]
public class WindLoop
{
    public AudioClip Clip;
    [Range(0f, 1f)] public float Volume = 0.6f;
    [Min(0.1f)] public float GustMemory = 6f;
    [Min(0.1f)] public float FullSpeed = 10f;
    [Range(0f, 1f)] public float OnThreshold = 0.12f;
    [Range(0f, 1f)] public float OffThreshold = 0.06f;
    [Min(0.05f)] public float Attack = 1.5f;
    [Min(0.05f)] public float Release = 3f;
}

[System.Serializable]
public class FireLoop
{
    public AudioClip Clip;
    [Range(0f, 1f)] public float Volume = 0.7f;
    [Min(2f)] public float Radius = 85f;
    [Range(0f, 1f)] public float OnThreshold = 0.08f;
    [Range(0f, 1f)] public float OffThreshold = 0.03f;
    [Min(0.05f)] public float Attack = 0.6f;
    [Min(0.05f)] public float Release = 1.5f;
}

[System.Serializable]
public class VortexLoop
{
    public AudioClip Clip;
    public bool UseWindFallback = true;
    [Range(0.25f, 2f)] public float FallbackPitch = 0.55f;
    [Range(0f, 1f)] public float Volume = 0.85f;
    [Min(2f)] public float Radius = 180f;
    [Range(0f, 1f)] public float OnThreshold = 0.04f;
    [Range(0f, 1f)] public float OffThreshold = 0.015f;
    [Min(0.05f)] public float Attack = 0.5f;
    [Min(0.05f)] public float Release = 1.8f;
}

[CreateAssetMenu(fileName = "AmbientLibrary", menuName = "Audio/Ambient Library")]
public class AmbientLibrary : ScriptableObject
{
    [SerializeField] private AmbientConfig[] configs;
    [SerializeField] private WindLoop windLoop = new();
    [SerializeField] private FireLoop fireLoop = new();
    [SerializeField] private VortexLoop tornadoLoop = new();
    [SerializeField] private VortexLoop wildWindLoop = new() { FallbackPitch = 0.78f, Volume = 0.7f, Radius = 130f };
    [SerializeField] private AmbienceLoop streamLoop = new() { Volume = 0.5f, Radius = 45f, Spread = 90f };
    [SerializeField, Range(0f, 1f)] private float stillWater = 0.35f;
    [SerializeField] private AmbienceLoop rainLoop = new() { Volume = 0.6f, Attack = 2f };
    [SerializeField] private AmbienceLoop blazeLoop = new() { Volume = 0.8f, Radius = 160f, Spread = 100f, Attack = 1.2f };
    [Tooltip("Burning cells around at which a fire starts to roar and at which it roars in full; a campfire stays below")]
    [SerializeField] private Vector2 blazeCells = new(5f, 60f);
    [SerializeField] private AmbienceLoop foliageLoop = new() { Volume = 0.4f };
    [SerializeField] private AmbienceLoop cricketLoop = new() { Volume = 0.3f, Attack = 8f, Release = 6f };
    [SerializeField, Range(0f, 1f)] private float cricketWindLoss = 0.7f;
    [SerializeField] private RockfallSettings rockfall = new();
    [SerializeField] private BirdCallSettings birdCalls = new();
    [SerializeField] private ThunderSettings thunder = new();
    [SerializeField] private AudioClip nestRelocationSting;
    [SerializeField, Range(0f, 1f)] private float nestRelocationVolume = 0.18f;
    [SerializeField, Min(2f)] private float nestRelocationRadius = 85f;
    [SerializeField, Min(0f)] private float nestRelocationCooldown = 35f;
    [SerializeField, HideInInspector] private int boundRevision;

    // The set of imported clips that SoundBindingSetup has already offered to this library.
    public int BoundRevision => boundRevision;
    public WindLoop Wind => windLoop ??= new WindLoop();
    public FireLoop Fire => fireLoop ??= new FireLoop();
    public VortexLoop Tornado => tornadoLoop ??= new VortexLoop();
    public VortexLoop WildWind => wildWindLoop ??= new VortexLoop { FallbackPitch = 0.78f, Volume = 0.7f, Radius = 130f };
    public AmbienceLoop Stream => streamLoop;
    public float StillWater => stillWater;
    public AmbienceLoop Rain => rainLoop;
    public AmbienceLoop Blaze => blazeLoop;
    public Vector2 BlazeCells => blazeCells;
    public AmbienceLoop Foliage => foliageLoop;
    public AmbienceLoop Crickets => cricketLoop;
    public float CricketWindLoss => cricketWindLoss;
    public RockfallSettings Rockfall => rockfall;
    public BirdCallSettings Birds => birdCalls;
    public ThunderSettings Thunder => thunder;
    public AudioClip NestRelocationSting => nestRelocationSting;
    public float NestRelocationVolume => nestRelocationVolume;
    public float NestRelocationRadius => nestRelocationRadius;
    public float NestRelocationCooldown => nestRelocationCooldown;
    private Dictionary<AmbientType, AmbientConfig> configMap;

    private void OnEnable() => BuildLookup();

    private void BuildLookup()
    {
        configMap = new Dictionary<AmbientType, AmbientConfig>();
        if (configs == null) return;
        foreach (var config in configs)
            configMap[config.Type] = config;
    }

    public AmbientConfig GetConfig(AmbientType type)
    {
        if (configMap == null) BuildLookup();
        return configMap.GetValueOrDefault(type);
    }
}
