using UnityEngine;

using TheRavine.SFX.Audio;

// One track with its fades. A track that ended or lost its voice is simply over.
public struct MusicVoice
{
    private AudioHandle handle;
    private MusicTrack track;
    private float level;

    public readonly bool IsActive => handle.IsValid;
    public readonly MusicTrack Track => track;

    public bool Start(AudioService service, MusicTrack next)
    {
        Stop(service);
        var config = AudioPlayConfig.Default(next.Clip);
        config.Volume = 0f;
        config.Loop = next.Loop;
        config.Protection = VoiceProtection.Protected;
        handle = service.Play(AudioChannel.Music, config);
        track = next;
        level = 0f;
        return handle.IsValid;
    }

    public void Advance(float dt, bool on, float gain, AudioService service)
    {
        if (!handle.IsValid) return;
        float seconds = on ? track.FadeInDuration : track.FadeOutDuration;
        level = Mathf.MoveTowards(level, on ? 1f : 0f, dt / Mathf.Max(seconds, 0.01f));
        if (!on && level <= 0f) Stop(service);
        else handle.Source.volume = level * track.Volume * gain;
    }

    public void Stop(AudioService service)
    {
        if (service != null) service.Stop(handle);
        handle = default;
    }
}
