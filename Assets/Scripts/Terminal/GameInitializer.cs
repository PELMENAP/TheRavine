using UnityEngine;
using UnityEngine.InputSystem;
using Cysharp.Threading.Tasks;
using System;
using TheRavine.Base;

public class GameInitializer : MonoBehaviour
{
    [SerializeField] private bool clearAllPlayerPrefs;
    [SerializeField] private bool createTestWorld;
    [SerializeField] private Terminal terminal;
    [SerializeField] private InputActionAsset inputAsset;


    public static GameInitializer Instance { get; private set; }

    private void Awake()
    {
        if (Instance != null && Instance != this)
        {
            gameObject.SetActive(false);
            Destroy(gameObject);
            return;
        }
        Instance = this;
        DontDestroyOnLoad(this);

        if (clearAllPlayerPrefs && !DedicatedLaunchArgs.Requested)
            PlayerPrefs.DeleteAll();
        InitializeServices();
        if (!Application.isBatchMode) Application.wantsToQuit += CanQuit;
    }

    private void InitializeServices()
    {
        bool graphics = !Application.isBatchMode && !DedicatedLaunchArgs.Requested && GraphicsDeviceAvailability.HasDevice;

        RavineLogger logger = new RavineLogger(graphics ? terminal.Display : null);
        ServiceLocator.Register(logger, application: true);
        RavineLog.Initialize(logger);

        var actions = new ActionMapController(inputAsset, logger);
        ServiceLocator.Register(actions, application: true);

        IAsyncPersistentStorage persistenceStorage = new EncryptedPlayerPrefsStorage();

        ServiceLocator.Register(persistenceStorage, application: true);
        GlobalSettingsController globalSettings = new(persistenceStorage, logger, graphics ? new ClientGraphics() : null, applyDisplay: graphics);
        ServiceLocator.Register(globalSettings, application: true);

        WorldRegistry worldRegistry = new(persistenceStorage, logger, EntityManager.ValidatePopulationGenes);
        ServiceLocator.Register(worldRegistry, application: true);

        AutosaveCoordinator autosave = new(worldRegistry, logger);
        ServiceLocator.Register(autosave, application: true);

        WorldSettingsController worldSettings = new(worldRegistry, autosave, logger);
        ServiceLocator.Register(worldSettings, application: true);

        if (graphics)
        {
            terminal.gameObject.SetActive(true);
            terminal.Setup(logger, actions);
        }

        if (createTestWorld && !DedicatedLaunchArgs.Requested)
        {
            worldRegistry.CreateWorldAsync("test").Forget();
        }
    }

    private bool HasGraphics => ServiceLocator.Services.TryGet(out GlobalSettingsController settings) && settings.Graphics != null;

    public void ReleaseWorld()
    {
        if (HasGraphics) terminal.ReleaseWorld();
        var actions = ServiceLocator.GetService<ActionMapController>();
        actions.DisableAll();
        if (HasGraphics)
        {
            actions.EnableUI();
            actions.SwitchToGameplay();
        }
        if (ServiceLocator.GetService<GlobalSettingsController>().Graphics is ClientGraphics graphics)
            graphics.ReleaseWorld();
    }

    private bool flushing, flushed;

    private bool CanQuit()
    {
        if (flushed) return true;
        if (!flushing)
        {
            flushing = true;
            FlushAndQuitAsync().Forget();
        }
        return false;
    }

    private async UniTask FlushAndQuitAsync()
    {
        // Leave the wantsToQuit callback before requesting shutdown again.
        await UniTask.Yield();
        try
        {
            if (ServiceLocator.Services.TryGet(out AutosaveCoordinator autosave)) await autosave.StopAsync();
            if (ServiceLocator.Services.TryGet(out GlobalSettingsController settings) && !await settings.FlushAsync())
                RavineLog.Error("Could not flush global settings on exit");
        }
        finally
        {
            flushed = true;
            Application.Quit();
        }
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Application.wantsToQuit -= CanQuit;
        Instance = null;
        ServiceLocator.ClearAll();
        RavineLog.Shutdown();
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus && WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet<WorldRegistry>(out var worldRegistry))
        {
            worldRegistry.SaveCurrentWorldAsync().Forget();
        }
    }
}