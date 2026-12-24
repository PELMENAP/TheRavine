using System.Collections.Generic;

using TheRavine.Base;
using TheRavine.EntityControl;
using TheRavine.Inventory;
using TheRavine.ObjectControl;

// What the bag of the local player offers to the lessons, by the same item rules the server applies.
public static class GuideItems
{
    public static void Read(ref GuideFacts facts)
    {
        if (!ServiceLocator.Services.TryGet(out ObjectSystem objects) || !ServiceLocator.Services.TryGet(out EventDrivenInventoryProxy inventory)) return;

        IReadOnlyList<InventorySlot> slots = inventory.Slots;
        for (int i = 0; i < slots.Count; i++)
        {
            InventorySlot slot = slots[i];
            if (slot == null || slot.isEmpty || !slot.kind.IsStorage()) continue;
            if (!objects.TryGetIdByPrefab(slot.item.info.prefab, out int id)) continue;

            ObjectInfo info = objects.GetInfo(id);
            if (!facts.HasFood && PlayerEating.IsEdible(info))
            {
                facts.HasFood = true;
                facts.FoodName = slot.item.info.title;
            }
            if (facts.HasTask && !facts.HasTaskItem && Suits(info, facts.TaskKind))
            {
                facts.HasTaskItem = true;
                facts.TaskItemName = slot.item.info.title;
            }
        }

        if (facts.HasTaskItem && ServiceLocator.Services.TryGet(out IPlacementSource hand))
            facts.TaskItemActive = Suits(objects.GetInfo(hand.ActivePlaceableObjectId), facts.TaskKind);
        if (facts.HasTask && !facts.HasTaskItem && facts.TaskKind == TaskKind.BringFuel) facts.FuelSourceName = FuelSource(objects.infoRegistry);
        if (facts.HasSite && !facts.MaterialHeld)
            facts.MaterialName = objects.GetInfo(SimulationRules.Active.BuildingMaterial(0))?.InventoryItemInfo?.title;
    }

    private static string FuelSource(ObjectInfoRegistry registry)
    {
        for (int i = 0; i < registry.Count; i++)
        {
            ObjectInfo[] fallen = registry.GetDense(i).OnDeathPattern?.other;
            for (int k = 0; fallen != null && k < fallen.Length; k++)
                if (ObjectSensor.IsFuel(fallen[k])) return fallen[k].InventoryItemInfo.title;
        }
        return null;
    }

    private static bool Suits(ObjectInfo info, TaskKind kind) => kind switch
    {
        TaskKind.BringFuel => ObjectSensor.IsFuel(info),
        TaskKind.BringFood => PlayerFuelDeposit.IsStorable(info, in SimulationRules.Frame),
        _ => false,
    };
}
