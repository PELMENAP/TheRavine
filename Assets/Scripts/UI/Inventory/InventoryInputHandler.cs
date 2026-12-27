using UnityEngine;
using UnityEngine.InputSystem;
using System;

using TheRavine.Base;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public class InventoryInputHandler : MonoBehaviour
    {
        [SerializeField] private GameObject mobileInput;
        public event Action<bool> ShownChanged;
        [SerializeField] private InputActionReference enterToggleAction, quitToggleAction, selectSlot;
        private PlayerEntity playerData;
        public int ActiveCellIndex {get; private set;}
        private bool isInventoryActive;

        public event Action<int> OnActiveCellChanged;

        private ActionMapController actionMapController;
        public void RegisterInput(PlayerEntity playerData)
        {
            if (this.playerData != null) UnregisterInput();
            FightButtonsLauncher.InventoryRequested += Toggle;
            enterToggleAction.action.performed += ToggleInventory;
            quitToggleAction.action.performed += ToggleInventory;
            selectSlot.action.performed += HandleDigitInput;

            actionMapController = ServiceLocator.GetService<ActionMapController>();

            this.playerData = playerData;

            ActiveCellIndex = 1;

            ShownChanged?.Invoke(false);
        }

        public void UnregisterInput()
        {
            if (isInventoryActive)
            {
                isInventoryActive = false;
                if (playerData != null && !playerData.IsDisposed && actionMapController.IsActive("Inventory"))
                {
                    actionMapController.SwitchToGameplay();
                    playerData.SetControlMode(PlayerControlMode.Active);
                }
                ShownChanged?.Invoke(false);
                if (mobileInput != null) mobileInput.SetActive(true);
            }
            playerData = null;
            FightButtonsLauncher.InventoryRequested -= Toggle;
            enterToggleAction.action.performed -= ToggleInventory;
            quitToggleAction.action.performed -= ToggleInventory;
            selectSlot.action.performed -= HandleDigitInput;
        }

        private void OnDestroy() => UnregisterInput();

        private void ToggleInventory(InputAction.CallbackContext context)
        {
            Toggle();
        }

        public void Toggle()
        {
            if (playerData == null || playerData.IsDisposed) return;
            if (!isInventoryActive && (!actionMapController.IsGameplayActive || playerData.ControlMode != PlayerControlMode.Active)) return;
            isInventoryActive = !isInventoryActive;
            if (isInventoryActive)
            {
                playerData.SetControlMode(PlayerControlMode.Suspended);
                actionMapController.SwitchToInventory();
            }
            else
            {
                actionMapController.SwitchToGameplay();
                playerData.SetControlMode(PlayerControlMode.Active);
            }

            if (mobileInput != null && ServiceLocator.GetService<GlobalSettingsController>().GetCurrent().controlType == ControlType.Mobile)
                mobileInput.SetActive(!isInventoryActive);

            ShownChanged?.Invoke(isInventoryActive);
        }

        private void HandleDigitInput(InputAction.CallbackContext context)
        {
            Select((int)context.ReadValue<float>());
        }

        public void Select(int newIndex)
        {
            if (newIndex == ActiveCellIndex || newIndex < 1 || newIndex > 9)
                return;

            ActiveCellIndex = newIndex;
            OnActiveCellChanged?.Invoke(ActiveCellIndex);
        }

    }
}
