using UnityEngine;
#if UNITY_EDITOR
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("EntitySystem.Tests.EditMode")]
#endif

[CreateAssetMenu(fileName = "InventoryItemInfo", menuName = "Gameplay/Items/Create New ItemInfo")]

[System.Serializable]
public class InventoryItemInfo : ScriptableObject, IInventoryItemInfo
{
#if UNITY_EDITOR
    internal void ConfigureForTests(string id, int stack = 0, bool placeable = false)
    {
        _id = id;
        _maxItemsInInventorySlot = stack;
        _isPlaceable = placeable;
    }
#endif
    [SerializeField] private bool _isPlaceable;
    [SerializeField] private string _id;
    [SerializeField] private string _title;
    [SerializeField] private int _maxItemsInInventorySlot;
    [SerializeField] private Sprite _spriteIcon;
    [SerializeField] private Sprite _infoSprite;
    [SerializeField] private GameObject _prefab;
    [SerializeField] private SlotMask _slotMask = SlotMask.Bag | SlotMask.Hotbar | SlotMask.Craft;
    [SerializeField, TextArea(3, 12)] private string _description;
    public string description => _description;
    public bool isPlaceable => _isPlaceable;
    public string id => _id;
    public string title => _title;
    public int maxItemsInInventorySlot => _maxItemsInInventorySlot;
    public Sprite spriteIcon => _spriteIcon;
    public Sprite infoSprite => _infoSprite;
    public GameObject prefab => _prefab;
    public SlotMask slotMask => _slotMask;
    public bool Accepts(SlotKind kind) => (_slotMask & kind.ToMask()) != 0;
}

