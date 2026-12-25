public interface IInventoryItemState
{
    int amount { get; set; }
    bool isEquipped { get; set; }
    ItemQuality quality { get => ItemQuality.Sound; set { } }
}
