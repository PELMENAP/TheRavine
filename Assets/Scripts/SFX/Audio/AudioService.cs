using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Audio;
using Cysharp.Threading.Tasks;
using System.Threading;
using TheRavine.SFX.Audio;

public enum AudioChannel { Master, Music, SFX, UI, OST }

public struct AudioPlayConfig
{
    public AudioClip Clip;
    public Vector3 Position;
    public float Volume;
    public float Pitch;
    public int Priority;
    public bool Loop;
    public bool Is3D;
    public VoiceCategory Category;
    public VoiceProtection Protection;
    public float Score;
    public float MinDistance;
    public float MaxDistance;
    public bool LinearRolloff;
    public float StereoPan;
    public float Spread;
    public double ScheduledDsp;
    public float RawSalience;
    public float HearRadius;

    public static AudioPlayConfig Default(AudioClip clip) => new()
    {
        Clip = clip,
        Position = Vector3.zero,
        Volume = 1f,
        Pitch = 1f,
        Priority = 0,
        Loop = false,
        Is3D = false,
        Category = VoiceCategory.Auto,
        Protection = VoiceProtection.None,
        Score = -1f,
        MinDistance = 0f,
        MaxDistance = 0f,
        ScheduledDsp = 0d,
        RawSalience = 0f,
        HearRadius = 0f
    };
}

public sealed class PooledAudio
{
    public AudioSource Source;
    internal AudioLowPassFilter LowPass;
    internal AudioChorusFilter Chorus;
    public AudioChannel Channel;
    public VoiceCategory Category;
    public VoiceProtection Protection;
    public VoiceTicket Ticket;
    public int LeaseId;
    public bool Leased;
    public bool Loop;
    public bool Paused;
    public double ScheduledStart;
    public double ExpectedEnd;
    public double PausedAt;
    public Vector3 Position;
    public float RawSalience;
    public float HearRadius;
    public float BaseVolume;
}

public class AudioService : MonoBehaviour
{
    public const string MasterVolumeParam = "MasterVolume";
    public const string MusicVolumeParam = "MusicVolume";
    public const string SfxVolumeParam = "SFXVolume";

    private const float LegacyPriorityStep = 0.05f;
    private const double OverrunSeconds = 2d;
    private const int ChannelCount = 5;

    public static AudioService Instance { get; private set; }

    [Header("Mixer")]
    [SerializeField] private AudioMixer mixer;

    [Header("Pooling")]

    [SerializeField] private ChannelConfig[] channelConfigs;

    [Header("Voice budget")]
    [SerializeField] private VoiceBudgetSettings budgetSettings = new();

    [Header("Underwater SFX")]
    [SerializeField, Range(100f, 5000f)] private float submergedCutoff = 750f;
    [SerializeField, Range(0f, 1f)] private float submergedChorus = 0.18f;

    private readonly Stack<PooledAudio> pool = new(VoiceBudget.MaxSlots);
    private readonly PooledAudio[] bySlot = new PooledAudio[VoiceBudget.MaxSlots];
    private readonly Action<int>[] clientBySlot = new Action<int>[VoiceBudget.MaxSlots];
    private readonly VoiceTicket[] tickets = new VoiceTicket[VoiceBudget.MaxSlots];
    private readonly AudioMixerGroup[] groups = new AudioMixerGroup[ChannelCount];
    private readonly ChannelConfig[] channels = new ChannelConfig[ChannelCount];

    private readonly HashSet<string> missingMixerParams = new();
    private CancellationTokenSource lifetimeCts;
    private TheRavine.Base.GlobalSettingsController _settingsSource;
    private VoiceBudget budget;
    private int nextGroup;
    private int rejected;
    private int displaced;
    private float submersion;

    public event System.Action<(AudioChannel channel, AudioClip clip)> OnSoundPlayed;
    public VoiceBudget Budget => budget;
    public int RejectedCount => rejected;
    public int DisplacedCount => displaced;

    [Serializable]
    private struct ChannelConfig
    {
        public AudioChannel Channel;
        public AudioMixerGroup Group;
        public int MaxConcurrent;
        public bool Is3D;
        public float MinDistance;
        public float MaxDistance;
    }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            Destroy(gameObject);
            return;
        }

        Instance = this;
        lifetimeCts = new CancellationTokenSource();

        InitializeChannelConfigs();
        InitializeBudget();
        Prewarm();
        if (GetComponent<WorldSoundDirector>() == null) gameObject.AddComponent<WorldSoundDirector>();
    }

    private void Start()
    {
        if (lifetimeCts == null) return;
        BindSettingsAsync(lifetimeCts.Token).Forget();
    }

    private async UniTaskVoid BindSettingsAsync(CancellationToken ct)
    {
        TheRavine.Base.GlobalSettingsController controller;
        while (!ServiceLocator.Services.TryGet(out controller))
        {
            await UniTask.Yield(ct);
        }

        if (ct.IsCancellationRequested) return;
        if (_settingsSource != null) _settingsSource.Settings.Changed -= ApplyVolumes;
        _settingsSource = controller;
        controller.Settings.Changed += ApplyVolumes;
        ApplyVolumes(controller.Settings.CurrentValue);
    }

    private void ApplyVolumes(TheRavine.Base.GlobalSettings settings)
    {
        SetMixerVolume(MasterVolumeParam, settings.masterVolume);
        SetMixerVolume(MusicVolumeParam, settings.musicVolume);
        SetMixerVolume(SfxVolumeParam, settings.sfxVolume);
    }

    private void SetMixerVolume(string param, float volume)
    {
        if (mixer == null) return;

        float dB = Mathf.Log10(Mathf.Max(volume, 0.0001f)) * 20f;
        if (!mixer.SetFloat(param, dB) && missingMixerParams.Add(param))
            RavineLog.Warning($"[AudioService] Параметр AudioMixer '{param}' не экспонирован");
    }

    private void OnDestroy()
    {
        if (_settingsSource != null) _settingsSource.Settings.Changed -= ApplyVolumes;
        _settingsSource = null;
        lifetimeCts?.Cancel();
        lifetimeCts?.Dispose();

        if (budget != null) StopAll();
        OnSoundPlayed = null;
        if (Instance == this) Instance = null;
    }

    private void InitializeChannelConfigs()
    {
        if (channelConfigs != null)
        {
            foreach (var config in channelConfigs)
            {
                int i = (int)config.Channel;
                if ((uint)i >= ChannelCount) continue;
                groups[i] = config.Group;
                channels[i] = config;
            }
        }
    }

    private void InitializeBudget()
    {
        var settings = budgetSettings ?? new VoiceBudgetSettings();
        int real = AudioSettings.GetConfiguration().numRealVoices;
        budget = new VoiceBudget(VoiceBudget.CapacityFor(real, settings.headroom), settings.rules, settings.replaceMargin);
    }

    private void Prewarm()
    {
        int count = Mathf.Min(budgetSettings != null ? budgetSettings.prewarm : 0, budget.Capacity);
        for (int i = 0; i < count; i++)
            pool.Push(CreateAudioSource());
    }

    private PooledAudio CreateAudioSource()
    {
        var go = new GameObject("Audio_Voice");
        go.transform.SetParent(transform);

        var src = go.AddComponent<AudioSource>();
        src.playOnAwake = false;
        var lowPass = go.AddComponent<AudioLowPassFilter>();
        lowPass.enabled = false;
        var chorus = go.AddComponent<AudioChorusFilter>();
        chorus.enabled = false;
        chorus.delay = 18f;
        chorus.rate = 0.68f;
        chorus.depth = 0.35f;
        chorus.wetMix2 = 0f;
        chorus.wetMix3 = 0f;
        return new PooledAudio { Source = src, LowPass = lowPass, Chorus = chorus };
    }

    public AudioMixerGroup GetMixerGroup(AudioChannel channel)
    {
        int i = (int)channel;
        return (uint)i < ChannelCount ? groups[i] : null;
    }

    public static VoiceCategory CategoryOf(AudioChannel channel) => channel switch
    {
        AudioChannel.UI => VoiceCategory.Ui,
        AudioChannel.Music => VoiceCategory.Music,
        AudioChannel.OST => VoiceCategory.Music,
        _ => VoiceCategory.World
    };

    public AudioHandle Play(AudioChannel channel, AudioPlayConfig config)
    {
        if (config.Clip == null || budget == null) return default;

        VoiceCategory category = config.Category != VoiceCategory.Auto ? config.Category : CategoryOf(channel);
        float score = config.Score >= 0f
            ? VoiceBudget.ClampScore(config.Score)
            : VoiceBudget.ClampScore(budget.BaseScoreOf(category) + LegacyPriorityStep * config.Priority);

        if (!budget.TryAcquire(category, config.Protection, score, 0, 1, tickets))
        {
            rejected++;
            return default;
        }

        ReleaseVictims();

        VoiceTicket ticket = tickets[0];
        PooledAudio pooled = pool.Count > 0 ? pool.Pop() : CreateAudioSource();
        pooled.Ticket = ticket;
        pooled.Channel = channel;
        pooled.Category = category;
        pooled.Protection = config.Protection;
        pooled.Loop = config.Loop;
        pooled.Paused = false;
        pooled.Position = config.Position;
        pooled.RawSalience = config.RawSalience;
        pooled.HearRadius = config.HearRadius;
        pooled.BaseVolume = config.Volume;
        pooled.LeaseId++;
        pooled.Leased = true;
        bySlot[ticket.Slot] = pooled;
        clientBySlot[ticket.Slot] = null;

        ConfigureAndPlay(pooled, config, channel, score);
        OnSoundPlayed?.Invoke((channel, config.Clip));

        return new AudioHandle(pooled, pooled.LeaseId);
    }

    public bool TryAcquireExternal(VoiceCategory category, VoiceProtection protection, float score, int group, int count,
        VoiceTicket[] result, Action<int> onDisplaced)
    {
        if (budget == null) return false;
        if (!budget.TryAcquire(category, protection, score, group, count, result))
        {
            rejected++;
            return false;
        }

        ReleaseVictims();
        for (int i = 0; i < count; i++)
        {
            int slot = result[i].Slot;
            bySlot[slot] = null;
            clientBySlot[slot] = onDisplaced;
        }
        return true;
    }

    public bool ReleaseExternal(VoiceTicket ticket)
    {
        if (budget == null || !budget.Release(ticket)) return false;
        clientBySlot[ticket.Slot] = null;
        return true;
    }

    public int ReleaseExternalGroup(int group) => budget == null ? 0 : budget.ReleaseGroup(group);

    public int NextGroupId()
    {
        nextGroup++;
        if (nextGroup <= 0) nextGroup = 1;
        return nextGroup;
    }

    private void ReleaseVictims()
    {
        int n = budget.VictimCount;
        for (int i = 0; i < n; i++)
        {
            int slot = budget.VictimAt(i);
            displaced++;

            PooledAudio voice = bySlot[slot];
            if (voice != null)
            {
                bySlot[slot] = null;
                RetireVoice(voice);
            }

            int victimGroup = budget.VictimGroupAt(i);
            Action<int> client = clientBySlot[slot];
            clientBySlot[slot] = null;
            if (victimGroup == 0 || IsGroupHandled(i, victimGroup)) continue;
            client?.Invoke(victimGroup);
            budget.ReleaseGroup(victimGroup);
        }
    }

    private bool IsGroupHandled(int index, int victimGroup)
    {
        for (int j = 0; j < index; j++)
            if (budget.VictimGroupAt(j) == victimGroup) return true;
        return false;
    }

    private void ConfigureAndPlay(PooledAudio pooled, in AudioPlayConfig config, AudioChannel channel, float score)
    {
        var src = pooled.Source;
        if (src.isPlaying) src.Stop();

        int ci = (int)channel;
        ChannelConfig channelConfig = (uint)ci < ChannelCount ? channels[ci] : default;

        src.outputAudioMixerGroup = GetMixerGroup(channel);
        src.clip = config.Clip;
        src.volume = config.Volume;
        src.pitch = config.Pitch;
        src.loop = config.Loop;
        src.mute = false;
        src.panStereo = config.StereoPan;
        src.priority = VoiceBudget.ToUnityPriority(score);
        src.transform.position = config.Position;
        src.spatialBlend = config.Is3D ? 1f : 0f;
        ApplySubmersion(pooled, channel);
        if (config.Is3D)
        {
            float min = config.MinDistance > 0f ? config.MinDistance : channelConfig.MinDistance;
            float maxDistance = config.MaxDistance > 0f ? config.MaxDistance : channelConfig.MaxDistance;
            src.rolloffMode = config.LinearRolloff ? AudioRolloffMode.Linear : AudioRolloffMode.Logarithmic;
            src.minDistance = min > 0f ? min : 1f;
            src.maxDistance = maxDistance > 0f ? maxDistance : 50f;
            src.spread = config.Spread;
        }

        double now = AudioSettings.dspTime;
        double start = config.ScheduledDsp > now ? config.ScheduledDsp : now;
        float speed = Mathf.Max(0.01f, Mathf.Abs(config.Pitch));
        pooled.ScheduledStart = config.ScheduledDsp > now ? config.ScheduledDsp : 0d;
        pooled.ExpectedEnd = start + config.Clip.length / speed;

        if (config.ScheduledDsp > now) src.PlayScheduled(config.ScheduledDsp);
        else src.Play();
    }

    internal void SetSubmersion(float value)
    {
        if (submersion == value) return;
        submersion = value;
        for (int i = 0; i < bySlot.Length; i++)
        {
            PooledAudio voice = bySlot[i];
            if (voice != null && voice.Channel == AudioChannel.SFX)
                ApplySubmersion(voice, voice.Channel);
        }
    }

    private void ApplySubmersion(PooledAudio voice, AudioChannel channel)
    {
        bool wet = channel == AudioChannel.SFX && submersion > 0f;
        if (wet)
        {
            voice.LowPass.cutoffFrequency = 22000f * Mathf.Pow(submergedCutoff / 22000f, submersion);
            float mix = submergedChorus * submersion;
            voice.Chorus.wetMix1 = mix;
            voice.Chorus.dryMix = 1f - mix;
        }
        voice.LowPass.enabled = wet;
        voice.Chorus.enabled = wet && submergedChorus > 0f;
    }

    private void Update()
    {
        if (budget == null || AudioListener.pause) return;

        double now = AudioSettings.dspTime;
        for (int s = 0; s < VoiceBudget.MaxSlots; s++)
        {
            PooledAudio voice = bySlot[s];
            if (voice == null || !voice.Leased || voice.Loop || voice.Paused) continue;
            if (now < voice.ScheduledStart) continue;
            if (voice.Source != null && voice.Source.isPlaying && now < voice.ExpectedEnd + OverrunSeconds) continue;
            StopInternal(voice);
        }
    }

    public void Stop(AudioHandle handle)
    {
        if (!handle.IsValid) return;
        StopInternal(handle.Voice);
    }

    public void Pause(AudioHandle handle)
    {
        if (!handle.IsValid || handle.Voice.Paused) return;
        handle.Voice.Paused = true;
        handle.Voice.PausedAt = AudioSettings.dspTime;
        handle.Voice.Source.Pause();
    }

    public void Resume(AudioHandle handle)
    {
        if (!handle.IsValid || !handle.Voice.Paused) return;
        PooledAudio voice = handle.Voice;
        voice.Paused = false;
        voice.ExpectedEnd += Math.Max(0d, AudioSettings.dspTime - voice.PausedAt);
        voice.Source.UnPause();
    }

    private void StopInternal(PooledAudio voice)
    {
        if (voice == null || !voice.Leased) return;

        int slot = voice.Ticket.Slot;
        budget.Release(voice.Ticket);
        if (bySlot[slot] == voice) bySlot[slot] = null;
        RetireVoice(voice);
    }

    private void RetireVoice(PooledAudio voice)
    {
        if (!voice.Leased) return;
        voice.Leased = false;
        voice.Paused = false;

        var src = voice.Source;
        if (src != null)
        {
            if (src.isPlaying) src.Stop();
            src.clip = null;
            src.transform.localPosition = Vector3.zero;
        }
        pool.Push(voice);
    }

    public void StopAll(AudioChannel? channel = null)
    {
        for (int s = 0; s < VoiceBudget.MaxSlots; s++)
        {
            PooledAudio voice = bySlot[s];
            if (voice == null || !voice.Leased) continue;
            if (channel.HasValue && voice.Channel != channel.Value) continue;
            StopInternal(voice);
        }
    }

    public void StopCategory(VoiceCategory category)
    {
        for (int s = 0; s < VoiceBudget.MaxSlots; s++)
        {
            PooledAudio voice = bySlot[s];
            if (voice == null || !voice.Leased || voice.Category != category) continue;
            StopInternal(voice);
        }
    }

    public void RefreshWorldScores(Vector3 listener)
    {
        if (budget == null) return;
        for (int s = 0; s < VoiceBudget.MaxSlots; s++)
        {
            PooledAudio voice = bySlot[s];
            if (voice == null || !voice.Leased || voice.Category != VoiceCategory.World || voice.HearRadius <= 0f) continue;
            float distance = Vector3.Distance(listener, voice.Position);
            float gain = voice.BaseVolume > 0.0001f && voice.Source != null ? Mathf.Clamp01(voice.Source.volume / voice.BaseVolume) : 1f;
            budget.Rescore(voice.Ticket, SoundSalience.Score(voice.RawSalience * gain, distance, voice.HearRadius));
        }
    }

    public void SetChannelVolume(AudioChannel channel, float linear0to1)
    {
        string param = $"{channel}Volume";
        float db = LinearToDb(linear0to1);

        if (!mixer.SetFloat(param, db))
            Debug.LogWarning($"AudioMixer parameter '{param}' not found");
    }

    public float GetChannelVolume(AudioChannel channel)
    {
        string param = $"{channel}Volume";
        return mixer.GetFloat(param, out float db) ? DbToLinear(db) : 1f;
    }

    public void TransitionToSnapshot(AudioMixerSnapshot snapshot, float time)
    {
        snapshot?.TransitionTo(time);
    }

    public int GetActiveCount(AudioChannel channel)
    {
        int count = 0;
        for (int s = 0; s < VoiceBudget.MaxSlots; s++)
        {
            PooledAudio voice = bySlot[s];
            if (voice != null && voice.Leased && voice.Channel == channel) count++;
        }
        return count;
    }

    private static float LinearToDb(float linear) =>
        linear <= 0.0001f ? -80f : 20f * Mathf.Log10(Mathf.Clamp01(linear));

    private static float DbToLinear(float db) =>
        db <= -80f ? 0f : Mathf.Pow(10f, db / 20f);
}
