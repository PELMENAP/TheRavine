using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Base;

public class PauseUI : MonoBehaviour, ISetAble
{
    [SerializeField] private InputActionReference EnterRef;
    [SerializeField] private InputActionReference QuitRef;
    private ActionMapController actionMapController;
    private PlayerEntity playerData;
    private InputAction enterAction, quitAction;
    private bool isActive;

    public UniTask SetUpAsync(CancellationToken token)
    {
        UnbindInput();
        if (!GraphicsDeviceAvailability.HasDevice) return UniTask.CompletedTask;
        actionMapController = ServiceLocator.GetService<ActionMapController>();
        playerData = PlayerUiInput.Local();

        UiFocus.DismissRequested += Dismiss;
        FightButtonsLauncher.PauseRequested += ToggleFromTouch;
        enterAction = EnterRef.action;
        quitAction = QuitRef.action;
        enterAction.performed += TogglePause;
        quitAction.performed += TogglePause;

        isActive = false;
        Build();

        return UniTask.CompletedTask;
    }

    private void ToggleFromTouch() => TogglePause(default);

    private void TogglePause(InputAction.CallbackContext context)
    {
        if (playerData == null || playerData.IsDisposed) playerData = PlayerUiInput.Local();
        if (playerData == null && WorldAuthority.Role != WorldRole.Offline) return;
        if (!isActive && (!actionMapController.IsGameplayActive || playerData != null && playerData.ControlMode != PlayerControlMode.Active)) return;
        if (isActive ? !UiFocus.Owns(this) : !UiFocus.Free) return;
        if (isActive && settings.Q<HudEditor>() is HudEditor editor)
        {
            editor.Cancel();
            return;
        }
        if (isActive && settings.style.display.value == DisplayStyle.Flex) ShowOptions(false);
        else SetPaused(!isActive);
    }

    private UiLayer layer;
    private VisualElement backdrop, main, settings;
    private Label status;
    private SettingsUI options;

    private void Build()
    {
        if (layer != null) { UiKit.Show(backdrop, false); return; }
        layer = new UiLayer("Menu", 110);
        backdrop = UiKit.Box(layer.Root, "window-backdrop");
        main = UiKit.Window(backdrop, "menu");
        main.AddToClassList("menu--compact");
        UiKit.TextKey(main, "pause.paused", "menu-title");
        UiKit.PressKey(main, "menu.continue", () => SetPaused(false));
        if (WorldAuthority.IsAuthority) UiKit.PressKey(main, "pause.save", Save);
        UiKit.PressKey(main, "menu.settings", () => ShowOptions(true));
        UiKit.PressKey(main, "pause.main_menu", () => FindAnyObjectByType<Bootstrap>()?.SwitchToMainMenu());
        status = UiKit.Text(main, "", "ui-note");
        settings = UiKit.Window(backdrop, "menu");
        options = gameObject.AddComponent<SettingsUI>();
        options.Build(settings);
        UiKit.PressKey(settings, "menu.back", () => ShowOptions(false));
        UiKit.Show(backdrop, false);
    }

    private bool saving;
    public void ReportSaveFailure()
    {
        if (status != null) UiKit.Set(status, Loc.Get("pause.could_not_save_world"));
    }

    private async void Save()
    {
        var registry = ServiceLocator.GetService<WorldRegistry>();
        if (saving) return;
        saving = true;
        bool ok;
        try { ok = registry.HasLoadedWorld && await registry.SaveCurrentWorldAsync(); }
        finally { saving = false; }
        if (this != null) UiKit.Set(status, ok ? Loc.Get("pause.world_saved") : Loc.Get("pause.could_not_save_world"));
    }

    private void ShowOptions(bool visible)
    {
        UiKit.Show(main, !visible);
        UiKit.Show(settings, visible);
    }

    private void SetPaused(bool paused)
    {
        if (playerData != null && playerData.IsDisposed) playerData = PlayerUiInput.Local();
        isActive = paused;
        UiFocus.Set(this, paused);
        ShowOptions(false);
        UiKit.Set(status, "");
        if (isActive)
        {
            playerData?.SetControlMode(PlayerControlMode.Suspended);
            actionMapController.SwitchToPause();
        }
        else
        {
            actionMapController.SwitchToGameplay();
            playerData?.SetControlMode(PlayerControlMode.Active);
        }
        UiKit.Show(backdrop, isActive);
    }

    private void Dismiss()
    {
        if (isActive) SetPaused(false);
    }

    private void UnbindInput()
    {
        UiFocus.Set(this, false);
        UiFocus.DismissRequested -= Dismiss;
        FightButtonsLauncher.PauseRequested -= ToggleFromTouch;
        if (enterAction != null) enterAction.performed -= TogglePause;
        if (quitAction != null) quitAction.performed -= TogglePause;
        enterAction = null;
        quitAction = null;
    }

    private void OnDestroy()
    {
        UnbindInput();
        layer?.Dispose();
    }

    public void BreakUp()
    {
        if (backdrop != null) UiKit.Show(backdrop, false);
        UnbindInput();
    }
}
