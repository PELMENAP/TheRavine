using UnityEngine;
using System.Threading;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TheRavine.SFX.Audio;
using TheRavine.SFX.AmbientSounds;
using TheRavine.Base;

public class AmbientSystem : MonoBehaviour
{
    public static AmbientSystem Instance { get; private set; }

    [SerializeField] private AmbientLibrary library;
    [SerializeField, Min(0.05f)] private float parameterInterval = 0.25f;
    [SerializeField, Min(0f)] private float earHeight = 0.65f;
    [SerializeField, Min(0f)] private float muffleStartDepth = 0.05f;
    [SerializeField, Min(0.01f)] private float fullMuffleDepth = 0.45f;
    
    private AudioService audioService;
    private AmbientType? currentAmbient;
    private List<AmbientLayerController> activeControllers = new();
    private CancellationTokenSource lifetimeCts;
    private readonly ParametricAmbience parametric = new();
    private readonly ThunderPlayback thunder = new();
    private IAmbientEnvironment environment;
    private float parameterTimer;
    private readonly System.Random birdRandom = new();
    private AudioHandle birdVoice;
    private AudioHandle nestRelocationVoice;
    private readonly AudioHandle[] birdAlarmVoices = new AudioHandle[4];
    private double nextBirdCall;
    private double nextBirdAlarm;
    private readonly AudioHandle[] wingVoices = new AudioHandle[2];
    private AudioHandle rockfallVoice;
    private double nextTakeOff;
    private double nextRockfall;
    private double nextNestRelocation;
    private int lastBirdClip = -1;
    private int listenerEpoch;
    private float submersion;

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }
        Instance = this;
        lifetimeCts = new CancellationTokenSource();
    }

    private void Start()
    {
        audioService = AudioService.Instance;
    }

    public void SetEnvironment(IAmbientEnvironment value)
    {
        if (ReferenceEquals(environment, value)) return;
        environment = value;
        ResetEnvironmentAudio();
    }

    private void Update()
    {
        if (library == null || audioService == null) return;

        var director = WorldSoundDirector.Instance;
        SynchronizeListener(director);

        float dt = Time.unscaledDeltaTime;
        parameterTimer += dt;
        bool hasListener = director != null && director.HasListener;
        Vector3 position = hasListener ? director.ListenerPosition : default;
        float headOffset = hasListener && director.HasListenerHeadOffset ? director.ListenerHeadOffset : earHeight;
        float depth = hasListener && environment != null
            ? environment.WaterDepth(position + Vector3.up * headOffset)
            : 0f;
        submersion = Mathf.MoveTowards(submersion, ComputeSubmersion(depth, muffleStartDepth, fullMuffleDepth), dt * 5f);
        audioService.SetSubmersion(submersion);
        if (parameterTimer >= parameterInterval)
        {
            parametric.Evaluate(library, environment, hasListener, position, parameterTimer);
            parameterTimer = 0f;
        }
        parametric.Advance(dt, library, audioService);
        if (hasListener)
        {
            thunder.Update(audioService, library.Thunder, position);
            UpdateRockfall(position);
        }
    }

    public static float ComputeSubmersion(float depth, float startDepth, float fullDepth)
    {
        if (depth <= startDepth) return 0f;
        float span = Mathf.Max(fullDepth - startDepth, 0.01f);
        return Mathf.SmoothStep(0f, 1f, Mathf.Clamp01((depth - startDepth) / span));
    }

    // Stones let go of a steep slope now and then, sooner in the rain. Only a sound: nothing moves on the map.
    private void UpdateRockfall(Vector3 listener)
    {
        RockfallSettings rocks = library.Rockfall;
        if (environment == null || AudioListener.pause || rocks.Clips == null || rocks.Clips.Length == 0) return;

        double now = Time.unscaledTimeAsDouble;
        if (now < nextRockfall) return;
        bool first = nextRockfall <= 0d;
        float interval = RavineRandom.RangeFloat(rocks.MinInterval, Mathf.Max(rocks.MinInterval, rocks.MaxInterval));
        nextRockfall = now + interval * Mathf.Lerp(1f, rocks.RainInterval, Mathf.Clamp01(environment.ReadRain(listener)));
        if (first || !environment.TryPickCliff(listener, rocks.Radius, out Vector3 point)) return;

        AudioClip clip = rocks.Clips[RavineRandom.RangeInt(rocks.Clips.Length)];
        if (clip == null) return;
        var config = AudioPlayConfig.Default(clip);
        config.Is3D = true;
        config.Position = point;
        config.MinDistance = rocks.Radius * 0.2f;
        config.MaxDistance = rocks.Radius;
        config.LinearRolloff = true;
        config.Volume = rocks.Volume;
        config.Pitch = RavineRandom.RangeFloat(0.88f, 1.08f);
        config.Category = VoiceCategory.Ambience;
        config.Score = AmbienceScore.Rockfall;
        rockfallVoice = audioService.Play(AudioChannel.SFX, config);
    }

    public void QueueThunder(Vector3 position, float strength, bool grounded, int chunkSize)
    {
        var director = WorldSoundDirector.Instance;
        if (library != null && director != null && director.HasListener)
        {
            SynchronizeListener(director);
            thunder.Enqueue(library.Thunder, position, director.ListenerPosition, strength, grounded, chunkSize);
        }
    }

    public void PlayNestRelocation(Vector3 position)
    {
        var director = WorldSoundDirector.Instance;
        if (audioService == null || AudioListener.pause || library == null || library.NestRelocationSting == null ||
            director == null || !director.HasListener) return;

        SynchronizeListener(director);
        float radius = library.NestRelocationRadius;
        double now = Time.unscaledTimeAsDouble;
        if (now < nextNestRelocation || nestRelocationVoice.IsValid ||
            (position - director.ListenerPosition).sqrMagnitude >= radius * radius) return;

        var config = AudioPlayConfig.Default(library.NestRelocationSting);
        config.Is3D = true;
        config.Position = position;
        config.Volume = library.NestRelocationVolume;
        config.MinDistance = radius * 0.25f;
        config.MaxDistance = radius;
        config.LinearRolloff = true;
        config.Category = VoiceCategory.Ambience;
        config.Protection = VoiceProtection.Protected;
        config.Score = 0.48f;
        nestRelocationVoice = audioService.Play(AudioChannel.SFX, config);
        if (nestRelocationVoice.IsValid) nextNestRelocation = now + library.NestRelocationCooldown;
    }

    private void SynchronizeListener(WorldSoundDirector director)
    {
        int epoch = director != null ? director.RelocationEpoch : 0;
        if (epoch == listenerEpoch) return;
        listenerEpoch = epoch;
        ResetEnvironmentAudio();
    }

    public bool TryBeginBirdSample(out Vector3 listener, out float radius)
    {
        listener = default;
        radius = 0f;
        var director = WorldSoundDirector.Instance;
        BirdCallSettings birds = library != null ? library.Birds : null;
        if (audioService == null || AudioListener.pause || director == null || !director.HasListener ||
            birds?.Clips == null || birds.Clips.Length == 0 || birds.Volume <= 0f)
            return false;

        SynchronizeListener(director);
        if (birdVoice.IsValid) return false;
        double now = Time.unscaledTimeAsDouble;
        if (now < nextBirdCall) return false;

        float daylight = WorldDayPhase.Sun == null || DayConstants.IsDay(WorldDayPhase.Value)
            ? 1f : birds.NightActivity;
        float activity = daylight * (1f - birds.WindActivityLoss * parametric.WindLevel);
        float interval = Mathf.Lerp(birds.MinInterval, Mathf.Max(birds.MinInterval, birds.MaxInterval), (float)birdRandom.NextDouble());
        nextBirdCall = now + interval;
        if (birdRandom.NextDouble() >= activity) return false;

        listener = director.ListenerPosition;
        radius = birds.Radius;
        return true;
    }

    public void PlayBirdCall(Vector3 position)
    {
        BirdCallSettings birds = library.Birds;
        AudioClip[] clips = birds.Clips;
        int index = birdRandom.Next(clips.Length);
        if (clips.Length > 1 && index == lastBirdClip) index = (index + 1) % clips.Length;
        AudioClip clip = clips[index];
        if (clip == null) return;

        var config = AudioPlayConfig.Default(clip);
        config.Is3D = true;
        config.Position = position;
        config.MinDistance = Mathf.Min(birds.NearDistance, birds.Radius - 1f);
        config.MaxDistance = birds.Radius;
        config.LinearRolloff = true;
        config.Volume = birds.Volume;
        config.Pitch = Mathf.Lerp(0.95f, 1.05f, (float)birdRandom.NextDouble());
        config.Category = VoiceCategory.Ambience;
        config.Protection = VoiceProtection.Protected;
        config.Score = 0.2f;
        birdVoice = audioService.Play(AudioChannel.SFX, config);
        if (birdVoice.IsValid)
        {
            lastBirdClip = index;
            nextBirdCall += clip.length / config.Pitch;
        }
    }

    // Wings of birds that leave together; a second burst follows when it is a flock.
    public void PlayTakeOff(Vector3 position, int birdCount)
    {
        var director = WorldSoundDirector.Instance;
        BirdCallSettings birds = library != null ? library.Birds : null;
        if (audioService == null || AudioListener.pause || director == null || !director.HasListener ||
            birds?.WingClips == null || birds.WingClips.Length == 0 || birds.WingVolume <= 0f || birdCount <= 0)
            return;

        SynchronizeListener(director);
        double now = Time.unscaledTimeAsDouble;
        if (now < nextTakeOff) return;
        if ((position - director.ListenerPosition).sqrMagnitude >= birds.WingRadius * birds.WingRadius) return;

        nextTakeOff = now + birds.WingCooldown;
        float flock = Mathf.Clamp01((float)birdCount / birds.WingFlock);
        int voices = flock >= 1f ? wingVoices.Length : 1;
        int start = birdRandom.Next(birds.WingClips.Length);
        for (int v = 0; v < voices; v++)
        {
            AudioClip clip = birds.WingClips[(start + v) % birds.WingClips.Length];
            if (clip == null) continue;
            var config = AudioPlayConfig.Default(clip);
            config.Is3D = true;
            config.Position = position;
            config.MinDistance = birds.WingRadius * 0.12f;
            config.MaxDistance = birds.WingRadius;
            config.LinearRolloff = true;
            config.Volume = birds.WingVolume * Mathf.Lerp(0.4f, 1f, flock);
            config.Pitch = Mathf.Lerp(0.92f, 1.12f, (float)birdRandom.NextDouble());
            config.ScheduledDsp = AudioSettings.dspTime + v * 0.16d;
            config.Category = VoiceCategory.Ambience;
            config.Protection = v == 0 ? VoiceProtection.Protected : VoiceProtection.None;
            config.Score = v == 0 ? 0.4f : AmbienceScore.Extra;
            audioService.Stop(wingVoices[v]);
            wingVoices[v] = audioService.Play(AudioChannel.SFX, config);
        }
    }

    // Multiple staggered alarm cries when birds flee so the direction and urgency read clearly.
    public void PlayBirdAlarm(Vector3 position, int fleeingCount)
    {
        var director = WorldSoundDirector.Instance;
        BirdCallSettings birds = library != null ? library.Birds : null;
        if (audioService == null || AudioListener.pause || director == null || !director.HasListener ||
            birds == null || birds.Volume <= 0f || fleeingCount <= 0)
            return;

        bool cries = birds.AlarmClips != null && birds.AlarmClips.Length > 0;
        AudioClip[] clips = cries ? birds.AlarmClips : birds.Clips;
        if (clips == null || clips.Length == 0) return;

        SynchronizeListener(director);
        double now = Time.unscaledTimeAsDouble;
        if (now < nextBirdAlarm) return;
        float radiusSq = birds.Radius * birds.Radius;
        if ((position - director.ListenerPosition).sqrMagnitude >= radiusSq) return;

        int voices = Mathf.Clamp(fleeingCount, 1, Mathf.Min(birds.AlarmVoices, birdAlarmVoices.Length));
        double dsp = AudioSettings.dspTime;
        int played = 0;
        for (int v = 0; v < voices; v++)
        {
            int index = (lastBirdClip + 1 + v + birdRandom.Next(clips.Length)) % clips.Length;
            AudioClip clip = clips[index];
            if (clip == null) continue;

            float angle = (float)birdRandom.NextDouble() * Mathf.PI * 2f;
            float spread = (float)birdRandom.NextDouble() * 6f;
            Vector3 offset = new Vector3(Mathf.Cos(angle) * spread, (float)birdRandom.NextDouble() * 4f, Mathf.Sin(angle) * spread);

            var config = AudioPlayConfig.Default(clip);
            config.Is3D = true;
            config.Position = position + offset;
            config.MinDistance = Mathf.Min(birds.NearDistance, birds.Radius - 1f);
            config.MaxDistance = birds.Radius;
            config.LinearRolloff = true;
            config.Volume = Mathf.Clamp01(birds.Volume * 1.1f);
            config.Pitch = Mathf.Lerp(cries ? 0.94f : 1.06f, cries ? 1.1f : 1.24f, (float)birdRandom.NextDouble());
            config.ScheduledDsp = dsp + v * birds.AlarmStagger * Mathf.Lerp(0.75f, 1.25f, (float)birdRandom.NextDouble());
            config.Category = VoiceCategory.Ambience;
            config.Protection = v == 0 ? VoiceProtection.Protected : VoiceProtection.None;
            config.Score = v == 0 ? 0.44f : AmbienceScore.Extra;

            audioService.Stop(birdAlarmVoices[v]);
            birdAlarmVoices[v] = audioService.Play(AudioChannel.SFX, config);
            if (birdAlarmVoices[v].IsValid)
            {
                if (!cries) lastBirdClip = index;
                played++;
            }
        }
        if (played > 0) nextBirdAlarm = now + birds.AlarmCooldown;
    }

    private void ResetEnvironmentAudio()
    {
        audioService?.Stop(birdVoice);
        audioService?.Stop(nestRelocationVoice);
        for (int i = 0; i < birdAlarmVoices.Length; i++)
        {
            audioService?.Stop(birdAlarmVoices[i]);
            birdAlarmVoices[i] = default;
        }
        for (int i = 0; i < wingVoices.Length; i++)
        {
            audioService?.Stop(wingVoices[i]);
            wingVoices[i] = default;
        }
        audioService?.Stop(rockfallVoice);
        rockfallVoice = default;
        birdVoice = default;
        nestRelocationVoice = default;
        nextBirdCall = 0d;
        nextBirdAlarm = 0d;
        nextTakeOff = 0d;
        nextRockfall = 0d;
        nextNestRelocation = 0d;
        parameterTimer = parameterInterval;
        submersion = 0f;
        audioService?.SetSubmersion(0f);
        parametric.Stop(audioService);
        thunder.Stop(audioService);
    }

    private void OnDestroy()
    {
        StopAll();
        lifetimeCts?.Cancel();
        lifetimeCts?.Dispose();
    }

    public async UniTask PlayAmbient(AmbientType type, float transitionTime = 2f)
    {
        if (library == null || audioService == null) return;

        var config = library.GetConfig(type);
        if (config == null) return;

        if (currentAmbient == type) return;

        if (currentAmbient.HasValue)
        {
            await StopAmbient(transitionTime);
        }

        currentAmbient = type;

        foreach (var layer in config.Layers)
        {
            var controller = new AmbientLayerController(layer, audioService, lifetimeCts.Token);
            activeControllers.Add(controller);
            controller.Start().Forget();
        }
    }

    public async UniTask StopAmbient(float fadeTime = 2f)
    {
        var tasks = new List<UniTask>();
        
        foreach (var controller in activeControllers)
        {
            tasks.Add(controller.Stop(fadeTime));
        }

        await UniTask.WhenAll(tasks);
        activeControllers.Clear();
        currentAmbient = null;
    }

    public void StopAll()
    {
        ResetEnvironmentAudio();
        foreach (var controller in activeControllers)
            controller.Stop(0f).Forget();
        
        activeControllers.Clear();
        currentAmbient = null;
    }

    public void SetVolume(float volume)
    {
        foreach (var controller in activeControllers)
            controller.SetVolume(volume);
    }
}
