using System;

public interface IPlacementSource
{
    bool HasPlaceableInActiveCell();
    int ActivePlaceableLevels => 1;
    int ActivePlaceableObjectId => -1;
    int ActiveHeldObjectId => -1;
    object ActivePlaceable => null;
    bool TryReserveObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts) => true;
    void ReleaseObjects(ReadOnlySpan<int> objectIds, ReadOnlySpan<int> counts) { }
}
