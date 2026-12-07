using UnityEngine;
using Cysharp.Threading.Tasks;
using System.Threading;
using LitMotion;

public static class AudioServiceExtensions
{
    public static AudioHandle PlayOneShot(this AudioService service, AudioChannel channel, AudioClip clip,
        Vector3? position = null, float volume = 1f, float pitch = 1f)
    {
        var config = AudioPlayConfig.Default(clip);
        config.Position = position ?? Vector3.zero;
        config.Volume = volume;
        config.Pitch = pitch;
        config.Is3D = position.HasValue;
        
        return service.Play(channel, config);
    }

    public static AudioHandle PlayAtPosition(this AudioService service, AudioClip clip, Vector3 position,
        float volume = 1f, float minDistance = 1f, float maxDistance = 50f)
    {
        var config = AudioPlayConfig.Default(clip);
        config.Position = position;
        config.Volume = volume;
        config.Is3D = true;
        config.MinDistance = minDistance;
        config.MaxDistance = maxDistance;
        
        return service.Play(AudioChannel.SFX, config);
    }

    public static AudioHandle PlayLoop(this AudioService service, AudioChannel channel, AudioClip clip,
        float volume = 1f, float pitch = 1f)
    {
        var config = AudioPlayConfig.Default(clip);
        config.Volume = volume;
        config.Pitch = pitch;
        config.Loop = true;
        
        return service.Play(channel, config);
    }

    public static async UniTask FadeVolume(this AudioHandle handle, float targetVolume, float duration,
        CancellationToken ct = default)
    {
        if (!handle.IsValid) return;

        await LMotion.Create(handle.Source.volume, targetVolume, duration)
            .WithEase(Ease.Linear)
            .Bind(v =>
            {
                if (handle.IsValid) handle.Source.volume = v;
            })
            .AddTo(handle.Source.gameObject)
            .ToAwaitable(ct);
    }

    public static async UniTask FadeOut(this AudioHandle handle, float duration, CancellationToken ct = default)
    {
        if (!handle.IsValid) return;
        
        await handle.FadeVolume(0f, duration, ct);
        AudioService.Instance?.Stop(handle);
    }

    public static AudioHandle FadeIn(this AudioService service, AudioChannel channel, AudioClip clip,
        float targetVolume, float duration, CancellationToken ct = default)
    {
        var config = AudioPlayConfig.Default(clip);
        config.Volume = 0f;
        config.Loop = true;
        
        var handle = service.Play(channel, config);
        if (handle.IsValid)
            handle.FadeVolume(targetVolume, duration, ct).Forget();
        
        return handle;
    }
}
