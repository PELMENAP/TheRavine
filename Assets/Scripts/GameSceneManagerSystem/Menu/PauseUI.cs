using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

using TheRavine.EntityControl;
using TheRavine.Base;

public class PauseUI : MonoBehaviour, ISetAble
{
    [SerializeField] private GameObject window, mobileInput;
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

        FightButtonsLauncher.PauseRequested += ToggleFromTouch;
        enterAction = EnterRef.action;
        quitAction = QuitRef.action;
        enterAction.performed += TogglePause;
        quitAction.performed += TogglePause;

        isActive = false;
        UiKit.Retire(GetComponentInParent<Canvas>(true));
        if (window != null) window.SetActive(false);
        Build();
        if (mobileInput != null) mobileInput.SetActive(IsMobileControl());

        return UniTask.CompletedTask;
    }

    private static bool IsMobileControl() =>
        ServiceLocator.GetService<GlobalSettingsController>().GetCurrent().controlType == ControlType.Mobile;

    private void ToggleFromTouch() => TogglePause(default);

    private void TogglePause(InputAction.CallbackContext context)
    {
        if (playerData == null || playerData.IsDisposed) playerData = PlayerUiInput.Local();
        if (playerData == null && WorldAuthority.Role != WorldRole.Offline) return;
        if (!isActive && (!actionMapController.IsGameplayActive || playerData != null && playerData.ControlMode != PlayerControlMode.Active)) return;
        SetPaused(!isActive);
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
        UiKit.Text(main, "ПАУЗА", "menu-title");
        UiKit.Press(main, "Продолжить", () => SetPaused(false));
        if (WorldAuthority.IsAuthority) UiKit.Press(main, "Сохранить", Save);
        UiKit.Press(main, "Настройки", () => ShowOptions(true));
        UiKit.Press(main, "В главное меню", () => FindFirstObjectByType<Bootstrap>()?.SwitchToMainMenu());
        status = UiKit.Text(main, "", "ui-note");
        settings = UiKit.Window(backdrop, "menu");
        options = gameObject.AddComponent<SettingsUI>();
        options.Build(settings);
        UiKit.Press(settings, "Назад", () => ShowOptions(false));
        UiKit.Show(backdrop, false);
    }

    private async void Save()
    {
        var registry = ServiceLocator.GetService<WorldRegistry>();
        bool ok = registry.HasLoadedWorld && await registry.SaveCurrentWorldAsync();
        if (this != null) UiKit.Set(status, ok ? "Мир сохранён." : "Не удалось сохранить мир.");
    }

    private void ShowOptions(bool visible)
    {
        UiKit.Show(main, !visible);
        UiKit.Show(settings, visible);
    }

    private void SetPaused(bool paused)
    {
        if (playerData != null && playerData.IsDisposed) return;
        isActive = paused;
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
        if (mobileInput != null) mobileInput.SetActive(!isActive && IsMobileControl());
        UiKit.Show(backdrop, isActive);
    }

    private void UnbindInput()
    {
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
