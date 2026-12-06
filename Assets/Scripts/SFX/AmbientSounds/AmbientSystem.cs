using UnityEngine;
using System.Threading;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using TheRavine.SFX.Audio;
using TheRavine.SFX.AmbientSounds;

public class AmbientSystem : MonoBehaviour
{
    public static AmbientSystem Instance { get; private set; }

    [SerializeField] private AmbientLibrary library;
    [SerializeField, Min(0.05f)] private float parameterInterval = 0.25f;
    
    private AudioService audioService;
    private AmbientType? currentAmbient;
    private List<AmbientLayerController> activeControllers = new();
    private CancellationTokenSource lifetimeCts;
    private readonly ParametricAmbience parametric = new();
    private IAmbientEnvironment environment;
    private float parameterTimer;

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

    public void SetEnvironment(IAmbientEnvironment value) => environment = value;

    private void Update()
    {
        if (library == null || audioService == null) return;

        float dt = Time.unscaledDeltaTime;
        parameterTimer += dt;
        if (parameterTimer >= parameterInterval)
        {
            parameterTimer = 0f;
            var director = WorldSoundDirector.Instance;
            bool hasListener = director != null && director.HasListener;
            parametric.Evaluate(library, environment, hasListener, hasListener ? director.ListenerPosition : default);
        }
        parametric.Advance(dt, library, audioService);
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
        parametric.Stop(audioService);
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