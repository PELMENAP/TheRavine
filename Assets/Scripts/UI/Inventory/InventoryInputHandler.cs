using UnityEngine;
using UnityEngine.InputSystem;
using System;

using TheRavine.Base;
using TheRavine.EntityControl;

namespace TheRavine.Inventory
{
    public class InventoryInputHandler : MonoBehaviour
    {
        public event Action<bool> ShownChanged;
        public Func<bool> DismissChild { private get; set; }
        [SerializeField] private InputActionReference enterToggleAction, quitToggleAction, selectSlot;
        private PlayerEntity playerData;
        public int ActiveCellIndex {get; private set;}
        private bool isInventoryActive;
        private int hotbarSize;

        public event Action<int> OnActiveCellChanged;

        private ActionMapController actionMapController;
        public void RegisterInput(PlayerEntity playerData, int hotbarSize)
        {
            if (this.playerData != null) UnregisterInput();
            FightButtonsLauncher.InventoryRequested += Toggle;
            enterToggleAction.action.performed += ToggleInventory;
            quitToggleAction.action.performed += ToggleInventory;
            selectSlot.action.performed += HandleDigitInput;

            actionMapController = ServiceLocator.GetService<ActionMapController>();

            this.playerData = playerData;

            this.hotbarSize = hotbarSize;
            ActiveCellIndex = hotbarSize == 0 ? 0 : 1;

            ShownChanged?.Invoke(false);
        }

        public void UnregisterInput()
        {
            UiFocus.Set(this, false);
            if (isInventoryActive)
            {
                isInventoryActive = false;
                if (playerData != null && !playerData.IsDisposed && actionMapController.IsActive("Inventory"))
                {
                    actionMapController.SwitchToGameplay();
                    playerData.SetControlMode(PlayerControlMode.Active);
                }
                ShownChanged?.Invoke(false);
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
            if (isInventoryActive && UiFocus.Owns(this) && DismissChild?.Invoke() == true) return;
            Toggle();
        }

        public void Toggle()
        {
            if (playerData == null || playerData.IsDisposed) return;
            if (!isInventoryActive && (!actionMapController.IsGameplayActive || playerData.ControlMode != PlayerControlMode.Active)) return;
            if (isInventoryActive ? !UiFocus.Owns(this) : !UiFocus.Free) return;
            isInventoryActive = !isInventoryActive;
            UiFocus.Set(this, isInventoryActive);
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

            ShownChanged?.Invoke(isInventoryActive);
        }

        private void HandleDigitInput(InputAction.CallbackContext context)
        {
            Select((int)context.ReadValue<float>());
        }

        public void Select(int newIndex)
        {
            if (newIndex == ActiveCellIndex || newIndex < 1 || newIndex > hotbarSize)
                return;

            ActiveCellIndex = newIndex;
            OnActiveCellChanged?.Invoke(ActiveCellIndex);
        }

    }
}
