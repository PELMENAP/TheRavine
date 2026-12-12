using UnityEngine;
using System.Threading;
using Cysharp.Threading.Tasks;
using TheRavine.SFX.Audio;

public class AmbientLayerController
{
    private readonly AmbientLayer layer;
    private readonly AudioService audioService;
    private readonly CancellationToken globalToken;
    
    private AudioHandle currentAudio;
    private AudioHandle nextAudio;
    private CancellationTokenSource loopCts;
    private bool isRunning;

    public AmbientLayerController(AmbientLayer layer, AudioService audioService, CancellationToken globalToken)
    {
        this.layer = layer;
        this.audioService = audioService;
        this.globalToken = globalToken;
    }

    public async UniTaskVoid Start()
    {
        isRunning = true;
        loopCts = new CancellationTokenSource();
        var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(loopCts.Token, globalToken);

        try
        {
            await PlayLoop(linkedCts.Token);
        }
        catch (System.OperationCanceledException) { }
    }

    private async UniTask PlayLoop(CancellationToken ct)
    {
        if(layer.DelayIsFirst) 
        {
            float delay = layer.GetRandomDelay();
            await UniTask.Delay((int)(delay * 1000), cancellationToken: ct);
        }
        while (isRunning && !ct.IsCancellationRequested)
        {
            var clip = layer.GetRandomClip();
            if (clip == null)
            {
                await UniTask.Delay(1000, cancellationToken: ct);
                continue;
            }

            if (layer.Crossfade && currentAudio.IsValid)
            {
                nextAudio = PlayClip(clip, 0f);
                
                if (nextAudio.IsValid)
                {
                    var fadeOut = currentAudio.FadeOut(layer.FadeSpeed, ct);
                    var fadeIn = nextAudio.FadeVolume(layer.Volume, layer.FadeSpeed, ct);
                    await UniTask.WhenAll(fadeOut, fadeIn);
                }
                
                currentAudio = nextAudio;
            }
            else
            {
                currentAudio = PlayClip(clip, layer.Volume);
            }

            float delay = layer.GetRandomDelay();
            await UniTask.Delay((int)(delay * 1000), cancellationToken: ct);
        }
    }

    private AudioHandle PlayClip(AudioClip clip, float volume)
    {
        var config = AudioPlayConfig.Default(clip);
        config.Volume = volume;
        config.Priority = layer.Priority;
        config.Is3D = false;
        config.Category = VoiceCategory.Ambience;
        
        return audioService.Play(layer.AudioChannel, config);
    }

    public async UniTask Stop(float fadeTime)
    {
        isRunning = false;
        loopCts?.Cancel();

        if (currentAudio.IsValid)
            await currentAudio.FadeOut(fadeTime);
        
        if (nextAudio.IsValid)
            await nextAudio.FadeOut(fadeTime);

        loopCts?.Dispose();
    }

    public void SetVolume(float volume)
    {
        if (currentAudio.IsValid)
            currentAudio.Source.volume = volume;
    }
}