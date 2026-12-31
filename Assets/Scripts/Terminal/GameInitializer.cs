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
        Application.wantsToQuit += CanQuit;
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
        autosave.SaveFailed += ShowSaveFailure;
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
        CloseFailure();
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
        if (Application.isBatchMode && FindAnyObjectByType<Bootstrap>() == null) return true;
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
            if (ServiceLocator.Services.TryGet(out GlobalSettingsController settings) && !await settings.FlushAsync())
                throw new InvalidOperationException("Could not flush global settings on exit");
            EncryptedPlayerPrefsStorage.FlushNow();
            var scene = FindAnyObjectByType<Bootstrap>();
            if (scene == null && ServiceLocator.Services.TryGet(out WorldRegistry worlds))
            {
                await worlds.WaitForOperationsAsync();
                scene = FindAnyObjectByType<Bootstrap>();
            }
            if (scene != null)
            {
                if (!await scene.PrepareQuitAsync()) throw new InvalidOperationException("World checkpoint failed");
            }
            else if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld &&
                !registry.InScene && WorldAuthority.IsAuthority && !await registry.SaveCurrentWorldAsync())
                throw new InvalidOperationException("World settings checkpoint failed");
            flushed = true;
            Application.Quit();
        }
        catch (Exception ex)
        {
            RavineLog.Error($"Exit cancelled: {ex}");
            flushing = false;
            ShowSaveFailure();
        }
    }

    private UiLayer failure;

    public void ShowSaveFailure()
    {
        if (!HasGraphics || failure != null) return;
        failure = new UiLayer("Menu", 500, transform);
        UiFocus.Set(this, true);
        var window = UiKit.Window(UiKit.Box(failure.Root, "window-backdrop"), "menu");
        UiKit.TextKey(window, "pause.could_not_save_world", "ui-note");
        UiKit.PressKey(window, "menu.continue", CloseFailure);
        if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.CanWriteSession)
            UiKit.PressKey(window, "pause.save", () => { CloseFailure(); SaveOnPauseAsync(registry).Forget(); });
        UiKit.PressKey(window, "menu.quit", () => { CloseFailure(); Application.Quit(); });
    }

    private void CloseFailure()
    {
        UiFocus.Set(this, false);
        failure?.Dispose();
        failure = null;
    }

    private void OnDestroy()
    {
        if (Instance != this) return;
        Application.wantsToQuit -= CanQuit;
        CloseFailure();
        Instance = null;
        ServiceLocator.ClearAll();
        RavineLog.Shutdown();
    }

    private async UniTask SaveOnPauseAsync(WorldRegistry registry)
    {
        if (!await registry.SaveCurrentWorldAsync() && !flushing) ShowSaveFailure();
    }

    private void OnApplicationPause(bool pauseStatus)
    {
        if (pauseStatus && !flushing && FindAnyObjectByType<Bootstrap>()?.Ready == true && WorldAuthority.IsAuthority && ServiceLocator.Services.TryGet<WorldRegistry>(out var worldRegistry))
        {
            SaveOnPauseAsync(worldRegistry).Forget();
        }
    }
}