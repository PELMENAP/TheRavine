using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using Touch = UnityEngine.InputSystem.EnhancedTouch.Touch;
using TouchPhase = UnityEngine.InputSystem.TouchPhase;
using TMPro;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.InventoryElements;
using TheRavine.Lore;

namespace TheRavine.Inventory
{
    public class UIDragger : MonoBehaviour
    {
        [SerializeField] private InputActionReference point, leftclick, rightClick;
        [SerializeField] private UIInventory _uiInventory;
        [SerializeField] private UIItemContextMenu contextMenu;
        [SerializeField] private TextMeshProUGUI text, title;
        [SerializeField] private Image image;
        [SerializeField] private ItemDescriptionRules _rules = new();
        private EventSystem eventSystem;
        private Mouse mouse;
        private bool isDragging = false;
        private bool pressStartedOnMenu;
        private readonly List<RaycastResult> results = new(10);
        private PointerEventData eventData;
        private UIInventorySlot lastSlot;
        private ControlType registeredControlType;
        private EventDrivenInventoryProxy inventoryModel;
        private ItemDescriptionRegistry descriptionRegistry;
        private MainComponent playerMainComponent;

        public void SetUp(
            EventDrivenInventoryProxy inventoryModel,
            MainComponent playerMainComponent,
            AEntity entity = null)
        {
            var describer = new ItemDescriber(new ExpertiseKnowledgeSource(_rules), _rules, new FolkloreMemory(), RavineRandom.RangeInt);
            descriptionRegistry = new ItemDescriptionRegistry()
                .WithDescriber(describer, new ItemLoreRepository(new ResourcesLoreSource(), _rules.cacheSize));

            this.inventoryModel = inventoryModel;
            this.playerMainComponent = playerMainComponent;
            if (contextMenu != null) contextMenu.SetUp(inventoryModel, entity);

            registeredControlType = ServiceLocator.GetService<GlobalSettingsController>().GetCurrent().controlType;
            eventSystem = EventSystem.current;
            eventData = new PointerEventData(eventSystem);
            mouse = Mouse.current;

            switch (registeredControlType)
            {
                case ControlType.Personal:
                    leftclick.action.performed += OnDragPC;
                    if (rightClick != null) rightClick.action.performed += OnRightClickPC;
                    break;
                case ControlType.Mobile:
                    point.action.performed += OnDragMobile;
                    break;
            }
        }

        private void ShowItemInfo(UIInventorySlot slot)
        {
            var item = slot.slot.item;

            title.text = item.info.title;
            image.sprite = item.info.infoSprite;
            text.text = descriptionRegistry.Get(item, playerMainComponent.GetClientID(), playerMainComponent.GetPlayerContext());
        }


        private void OnDragPC(InputAction.CallbackContext context)
        {
            if(_uiInventory == null) return;
            if (contextMenu != null)
            {
                if (mouse.leftButton.wasPressedThisFrame && contextMenu.ContainsScreenPoint(mouse.position.ReadValue()))
                {
                    pressStartedOnMenu = true;
                    isDragging = false;
                    lastSlot = null;
                    return;
                }
                if (pressStartedOnMenu)
                {
                    if (mouse.leftButton.wasReleasedThisFrame) pressStartedOnMenu = false;
                    return;
                }
            }
            if (mouse.leftButton.wasReleasedThisFrame && lastSlot != null)
            {
                isDragging = false;
                results.Clear();
                eventData.position = mouse.position.ReadValue();
                eventSystem.RaycastAll(eventData, results);
                for (int i = 0; i < results.Count; i++)
                {
                    var otherSlotUI = (UIInventorySlot)results[i].gameObject.GetComponent("UIInventorySlot");
                    if (otherSlotUI == null) continue;
                    if(_uiInventory == null) return;
                    inventoryModel.TransitFromSlotToSlot(this, lastSlot.slot, otherSlotUI.slot);
                    lastSlot.Refresh();
                    otherSlotUI.Refresh();
                    break;
                }
                lastSlot._uiInventoryItem.transform.localPosition = Vector3.zero;
                lastSlot._uiInventoryItem._canvasGroup.blocksRaycasts = true;
            }
            else
            {
                isDragging = true;
                eventData.position = mouse.position.ReadValue();
                eventSystem.RaycastAll(eventData, results);
                for (int i = 0; i < results.Count; i++)
                {
                    // Debug.Log("Hit UI element: " + result.gameObject);
                    lastSlot = (UIInventorySlot)results[i].gameObject.GetComponent("UIInventorySlot");
                    if (lastSlot == null || lastSlot.slot.isEmpty) continue;
                    if(_uiInventory == null) return;
                    var slotTransform = lastSlot._uiInventoryItem._rectTransform.parent;
                    slotTransform.SetAsLastSibling();
                    lastSlot._uiInventoryItem._canvasGroup.blocksRaycasts = false;
                    Dragging().Forget();
                    ShowItemInfo(lastSlot);
                    image.sprite = lastSlot.slot.item.info.infoSprite;
                    break;
                }
            }
        }

        private void OnRightClickPC(InputAction.CallbackContext context)
        {
            if (_uiInventory == null || contextMenu == null || !mouse.rightButton.wasPressedThisFrame) return;
            if (contextMenu.ContainsScreenPoint(mouse.position.ReadValue())) return;
            results.Clear();
            eventData.position = mouse.position.ReadValue();
            eventSystem.RaycastAll(eventData, results);
            for (int i = 0; i < results.Count; i++)
            {
                var slotUI = (UIInventorySlot)results[i].gameObject.GetComponent("UIInventorySlot");
                if (slotUI == null || slotUI.slot == null || slotUI.slot.isEmpty) continue;
                contextMenu.Open(slotUI, eventData.position);
                return;
            }
            contextMenu.Close();
        }

        private void OnDragMobile(InputAction.CallbackContext context)
        {
            foreach (Touch touch in Touch.activeTouches)
            {
                switch (touch.phase)
                {
                    case TouchPhase.Began:
                        results.Clear();
                        eventData.position = touch.screenPosition;
                        eventSystem.RaycastAll(eventData, results);
                        for (int i = 0; i < results.Count; i++)
                        {
                            // Debug.Log("Hit UI element: " + result.gameObject);
                            lastSlot = (UIInventorySlot)results[i].gameObject.GetComponent("UIInventorySlot");
                            if (lastSlot == null || lastSlot.slot.isEmpty) continue;
                            if(_uiInventory == null) return;
                            var slotTransform = lastSlot._uiInventoryItem._rectTransform.parent;
                            slotTransform.SetAsLastSibling();
                            lastSlot._uiInventoryItem._canvasGroup.blocksRaycasts = false;
                            ShowItemInfo(lastSlot);
                            image.sprite = lastSlot.slot.item.info.infoSprite;
                            break;
                        }
                        break;
                    case TouchPhase.Moved:
                        if (lastSlot == null) return;
                        if(_uiInventory == null) return;
                        lastSlot._uiInventoryItem._rectTransform.position = touch.screenPosition;
                        break;
                    case TouchPhase.Ended:
                        if (lastSlot == null) return;
                        if(_uiInventory == null) return;
                        eventData.position = touch.screenPosition;
                        eventSystem.RaycastAll(eventData, results);
                        for (int i = 0; i < results.Count; i++)
                        {
                            var otherSlotUI = (UIInventorySlot)results[i].gameObject.GetComponent("UIInventorySlot");
                            if (otherSlotUI == null)
                                continue;
                            inventoryModel.TransitFromSlotToSlot(this, lastSlot.slot, otherSlotUI.slot);
                            lastSlot.Refresh();
                            otherSlotUI.Refresh();
                            break;
                        }
                        lastSlot._uiInventoryItem.transform.localPosition = Vector3.zero;
                        lastSlot._uiInventoryItem._canvasGroup.blocksRaycasts = true;
                        break;
                }
            }
        }

        private async UniTaskVoid Dragging()
        {
            while (isDragging && lastSlot != null)
            {
                lastSlot._uiInventoryItem._rectTransform.position = mouse.position.ReadValue();
                await UniTask.WaitForFixedUpdate();
            }
            await UniTask.WaitForFixedUpdate();
        }

        public void BreakUp()
        {
            pressStartedOnMenu = false;
            if (contextMenu != null) contextMenu.TearDown();

            switch (registeredControlType)
            {
                case ControlType.Personal:
                    leftclick.action.performed -= OnDragPC;
                    if (rightClick != null) rightClick.action.performed -= OnRightClickPC;
                    break;
                case ControlType.Mobile:
                    point.action.performed -= OnDragMobile;
                    break;
            }
        }
    }
}