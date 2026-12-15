using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.InputSystem;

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
        if (WorldAuthority.TryGetLocalClientId(out ulong localId))
            playerData = ServiceLocator.Players.GetPlayerById(localId) as PlayerEntity;

        enterAction = EnterRef.action;
        quitAction = QuitRef.action;
        enterAction.performed += TogglePause;
        quitAction.performed += TogglePause;

        isActive = false;
        window.SetActive(false);
        mobileInput.SetActive(IsMobileControl());

        return UniTask.CompletedTask;
    }

    private static bool IsMobileControl() =>
        ServiceLocator.GetService<GlobalSettingsController>().GetCurrent().controlType == ControlType.Mobile;

    private void TogglePause(InputAction.CallbackContext context)
    {
        if (playerData == null || playerData.IsDisposed) return;
        if (!isActive && (!actionMapController.IsGamePlayActive() || playerData.ControlMode != PlayerControlMode.Active)) return;
        isActive = !isActive;
        if (isActive)
        {
            playerData.SetControlMode(PlayerControlMode.Suspended);
            actionMapController.SwitchToPause();
        }
        else
        {
            actionMapController.SwitchToGameplay();
            playerData.SetControlMode(PlayerControlMode.Active);
        }
        if (IsMobileControl()) mobileInput.SetActive(!isActive);
        window.SetActive(isActive);
    }

    private void UnbindInput()
    {
        if (enterAction != null) enterAction.performed -= TogglePause;
        if (quitAction != null) quitAction.performed -= TogglePause;
        enterAction = null;
        quitAction = null;
    }

    private void OnDestroy() => UnbindInput();

    public void BreakUp()
    {
        UnbindInput();
    }
}
