using System;

public interface IPlacementSource
{
    bool HasPlaceableInActiveCell();
    int ActivePlaceableLevels => 1;
    int ActivePlaceableObjectId => -1;
    int ActiveHeldObjectId => -1;
    int ActiveFoodObjectId => -1;
    int ActiveSlotIndex => -1;
    ItemQuality ActiveHeldQuality => ItemQuality.Sound;
    int ActiveMinerObjectId => -1;
    object ActivePlaceable => null;
    bool HasRoomFor(int objectId, int amount) => true;
    bool TryReserveObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts, bool sound = false) => true;
    void ReleaseObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts, bool sound = false) { }
}
