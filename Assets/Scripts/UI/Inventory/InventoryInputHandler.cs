using UnityEngine;
using UnityEngine.InputSystem;
using System;

using TheRavine.Base;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public class InventoryInputHandler : MonoBehaviour
    {
        [SerializeField] private GameObject grid, mobileInput;
        [SerializeField] private RectTransform activeCellIndicator;
        [SerializeField] private InputActionReference enterToggleAction, quitToggleAction, selectSlot;
        private PlayerEntity playerData;
        public int ActiveCellIndex {get; private set;}
        private bool isInventoryActive;

        public event Action<int> OnActiveCellChanged;

        private ActionMapController actionMapController;
        public void RegisterInput(PlayerEntity playerData)
        {
            if (this.playerData != null) UnregisterInput();
            enterToggleAction.action.performed += ToggleInventory;
            quitToggleAction.action.performed += ToggleInventory;
            selectSlot.action.performed += HandleDigitInput;

            actionMapController = ServiceLocator.GetService<ActionMapController>();

            this.playerData = playerData;

            ActiveCellIndex = 1;

            grid.SetActive(false);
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
                if (grid != null) grid.SetActive(false);
                if (mobileInput != null) mobileInput.SetActive(true);
            }
            playerData = null;
            enterToggleAction.action.performed -= ToggleInventory;
            quitToggleAction.action.performed -= ToggleInventory;
            selectSlot.action.performed -= HandleDigitInput;
        }

        private void OnDestroy() => UnregisterInput();

        private void ToggleInventory(InputAction.CallbackContext context)
        {
            if (playerData == null || playerData.IsDisposed) return;
            if (!isInventoryActive && (!actionMapController.IsGamePlayActive() ||
                playerData.ControlMode != PlayerControlMode.Active)) return;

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

            if (ServiceLocator.GetService<GlobalSettingsController>().GetCurrent().controlType == ControlType.Mobile)
                mobileInput.SetActive(!isInventoryActive);
            
            grid.SetActive(isInventoryActive);
        }

        private void HandleDigitInput(InputAction.CallbackContext context)
        {
            byte newIndex = (byte)context.ReadValue<float>();
            if (newIndex == ActiveCellIndex || newIndex < 1 || newIndex > 9) 
                return;

            ActiveCellIndex = newIndex;
            UpdateActiveCellIndicator();
            OnActiveCellChanged?.Invoke(ActiveCellIndex);
        }

        private void UpdateActiveCellIndicator()
        {
            activeCellIndicator.anchoredPosition = new Vector2(55 + 120 * (ActiveCellIndex - 1), -50);
        }
    }
}
