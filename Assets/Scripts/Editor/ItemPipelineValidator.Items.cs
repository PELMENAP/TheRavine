using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

public static partial class ItemPipelineValidator
{
    private static void ValidateItemDatabases(Database db, Report report, bool fix)
    {
        for (int d = 0; d < db.ItemDatabases.Length; d++)
        {
            DataItems database = db.ItemDatabases[d];
            var so = new SerializedObject(database);
            SerializedProperty list = so.FindProperty("_data");
            var seen = new HashSet<InventoryItemInfo>();

            for (int i = list.arraySize - 1; i >= 0; i--)
            {
                var item = list.GetArrayElementAtIndex(i).objectReferenceValue as InventoryItemInfo;
                if (item != null && seen.Add(item)) continue;

                string message = $"{database.name}: entry {i} is {(item == null ? "missing" : $"duplicate of {item.name}")}";
                if (!fix)
                {
                    report.Error(message, database);
                    continue;
                }
                list.GetArrayElementAtIndex(i).objectReferenceValue = null;
                list.DeleteArrayElementAtIndex(i);
                so.ApplyModifiedPropertiesWithoutUndo();
                report.Fixed($"{message}, removed", database);
            }
        }
    }

    public static string ToId(string source)
    {
        var chars = new System.Text.StringBuilder(source.Length);
        bool upper = true;
        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            if (!char.IsLetterOrDigit(c))
            {
                upper = true;
                continue;
            }
            chars.Append(upper ? char.ToUpperInvariant(c) : c);
            upper = false;
        }
        return chars.ToString();
    }

    private static ObjectInfo FindOwner(Database db, InventoryItemInfo item)
    {
        for (int i = 0; i < db.Infos.Length; i++)
            if (db.Infos[i].InventoryItemInfo == item && db.Infos[i].ObjectPrefab != null) return db.Infos[i];
        return null;
    }

    private static void SetItemField(InventoryItemInfo item, string field, Action<SerializedProperty> apply)
    {
        var so = new SerializedObject(item);
        apply(so.FindProperty(field));
        so.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void ValidateItems(Database db, Report report, bool fix)
    {
        var usedIds = new HashSet<string>(StringComparer.Ordinal);
        for (int i = 0; i < db.Items.Length; i++)
            if (!string.IsNullOrEmpty(db.Items[i].id)) usedIds.Add(db.Items[i].id);

        var byId = new Dictionary<string, InventoryItemInfo>(StringComparer.Ordinal);
        var itemsWithAsset = new HashSet<string>(StringComparer.Ordinal);

        for (int i = 0; i < db.Items.Length; i++)
        {
            InventoryItemInfo item = db.Items[i];
            ValidateItemId(item, usedIds, report, fix);

            if (!string.IsNullOrEmpty(item.id))
            {
                itemsWithAsset.Add(item.id);
                if (!byId.TryAdd(item.id, item))
                    report.Error($"{item.name}: id {item.id} already used by {byId[item.id].name}, rename one of them by hand", item);
            }

            if (string.IsNullOrWhiteSpace(item.title))
            {
                if (fix)
                {
                    SetItemField(item, "_title", p => p.stringValue = item.name);
                    report.Fixed($"{item.name}: empty title set to asset name", item);
                }
                else report.Warn($"{item.name}: empty title", item);
            }

            if (string.IsNullOrWhiteSpace(item.description)) report.Warn($"{item.name}: empty description", item);

            if (item.maxItemsInInventorySlot <= 0)
            {
                if (fix)
                {
                    SetItemField(item, "_maxItemsInInventorySlot", p => p.intValue = DefaultStackSize);
                    report.Fixed($"{item.name}: maxItemsInInventorySlot set to {DefaultStackSize}", item);
                }
                else report.Error($"{item.name}: maxItemsInInventorySlot = {item.maxItemsInInventorySlot}", item);
            }

            if (item.spriteIcon == null)
            {
                if (fix)
                {
                    Sprite icon = ItemPipelineStubs.GetIcon();
                    SetItemField(item, "_spriteIcon", p => p.objectReferenceValue = icon);
                    report.Fixed($"{item.name}: no icon, placeholder icon assigned", item);
                }
                else report.Warn($"{item.name}: no icon", item);
            }
            else if (ItemPipelineStubs.IsStub(item.spriteIcon))
            {
                report.Warn($"{item.name}: placeholder icon", item);
            }

            if (item.isPlaceable) ValidatePlacement(db, item, report, fix);

            if (InAnyItemDatabase(db, item)) continue;

            if (fix && db.ItemDatabases.Length == 1)
            {
                AddToItemDatabase(db.ItemDatabases[0], item);
                report.Fixed($"{item.name}: added to {db.ItemDatabases[0].name}", item);
            }
            else report.Error($"{item.name}: not in DataItems, InfoManager will not find it", item);
        }

        foreach (KeyValuePair<string, Type> pair in db.ItemTypes)
            if (pair.Value != typeof(TheRavine.Inventory.DefaultItem) && !itemsWithAsset.Contains(pair.Key))
                report.Warn($"class {pair.Value.FullName} has no InventoryItemInfo with id {pair.Key}", null);
    }

    private static void ValidateItemId(InventoryItemInfo item, HashSet<string> usedIds, Report report, bool fix)
    {
        string id = item.id;
        bool empty = string.IsNullOrEmpty(id);
        bool spaced = !empty && (id.Trim() != id || id.IndexOf(' ') >= 0);
        if (!empty && !spaced) return;

        string problem = empty ? "empty id" : $"id '{id}' contains spaces";
        string candidate = ToId(empty ? item.name : id);

        if (fix && candidate.Length > 0 && !usedIds.Contains(candidate))
        {
            SetItemField(item, "_id", p => p.stringValue = candidate);
            if (!empty) usedIds.Remove(id);
            usedIds.Add(candidate);
            report.Fixed($"{item.name}: {problem}, id set to {candidate}", item);
            return;
        }

        report.Error($"{item.name}: {problem}", item);
    }

    private static void ValidatePlacement(Database db, InventoryItemInfo item, Report report, bool fix)
    {
        if (item.prefab == null)
        {
            if (!fix)
            {
                report.Error($"{item.name}: placeable without prefab", item);
                return;
            }

            ObjectInfo owner = FindOwner(db, item);
            GameObject prefab = owner != null ? owner.ObjectPrefab : ItemPipelineStubs.GetPrefab(ReferenceSpriteMaterial(db));
            SetItemField(item, "_prefab", p => p.objectReferenceValue = prefab);
            report.Fixed($"{item.name}: placeable without prefab, {(owner != null ? $"prefab of {owner.name}" : "placeholder prefab")} assigned", item);
        }

        if (IsPlacedByRegistered(db, item.prefab)) return;

        if (!fix)
        {
            report.Error($"{item.name}: prefab {item.prefab.name} is not used by any registered ObjectInfo, placement will fail", item);
            return;
        }

        if (db.Registries.Length != 1)
        {
            report.Error($"{item.name}: prefab {item.prefab.name} is not used by any registered ObjectInfo, {db.Registries.Length} registries found", item);
            return;
        }

        ObjectInfo created = CreateObjectInfo(item);
        AddToRegistry(db.Registries[0], created);
        db.Registries[0].EditorAssignMissingIds();
        Array.Resize(ref db.Infos, db.Infos.Length + 1);
        db.Infos[db.Infos.Length - 1] = created;
        report.Fixed($"{item.name}: created and registered ObjectInfo {created.name} (id {created.Id}) for prefab {item.prefab.name}", created);
    }

    private static bool IsPlacedByRegistered(Database db, GameObject prefab)
    {
        for (int i = 0; i < db.Infos.Length; i++)
            if (db.Infos[i].ObjectPrefab == prefab && InAnyRegistry(db, db.Infos[i])) return true;
        return false;
    }

    private static ObjectInfo CreateObjectInfo(InventoryItemInfo item)
    {
        var info = ScriptableObject.CreateInstance<ObjectInfo>();
        AssetDatabase.CreateAsset(info, AssetDatabase.GenerateUniqueAssetPath($"{DefaultInfoFolder}/{item.name}.asset"));
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = item.prefab;
        so.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        so.FindProperty("instanceType").intValue = (int)InstanceType.Interactable;
        so.FindProperty("defaultAmount").intValue = 1;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(info);
        return info;
    }

    private static void ValidateAttractors(Database db, Report report)
    {
        var byNumber = new Dictionary<int, CraftAttractor>();
        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(SimulationRulesMenu.RulesPath);
        foreach (CraftAttractor attractor in db.Attractors)
        {
            string name = attractor.name;
            if (attractor.Number < 0) report.Error($"{name}: no recipe number", attractor);
            else if (attractor.Number > CraftAttractor.MaxNumber) report.Error($"{name}: recipe number {attractor.Number} is above {CraftAttractor.MaxNumber}", attractor);
            else if (!byNumber.TryAdd(attractor.Number, attractor)) report.Error($"{name}: recipe number {attractor.Number} already used by {byNumber[attractor.Number].name}", attractor);

            if (!attractor.Target.IsFinite || !attractor.AxisWeights.IsFinite) report.Error($"{name}: a target or a weight is not a number", attractor);
            for (int i = 0; i < MaterialVector.Axes; i++)
                if (attractor.AxisWeights[i] < 0f) report.Error($"{name}: weight of {(MaterialAxis)i} is negative", attractor);
            if (!(attractor.WeightSum > 0f)) report.Error($"{name}: all axis weights are zero", attractor);
            if (attractor.AxisWeights.conductivity != 0f) report.Error($"{name}: Conductivity has a weight, but no law reads it", attractor);
            if (!(attractor.Radius > 0f)) report.Error($"{name}: radius = {attractor.Radius}", attractor);
            if (!(attractor.UnitWeight > 0f)) report.Error($"{name}: unit weight = {attractor.UnitWeight}", attractor);

            ObjectInfo result = attractor.Result;
            if (result == null || result.InventoryItemInfo == null) report.Error($"{name}: no result, or a result without an item", attractor);
            else if (!InAnyRegistry(db, result)) report.Error($"{name}: result {result.name} is in no ObjectInfoRegistry", attractor);
            else if (attractor.MaxUnits < 1 || attractor.MaxUnits > result.InventoryItemInfo.maxItemsInInventorySlot)
                report.Error($"{name}: max units = {attractor.MaxUnits}, a slot holds {result.InventoryItemInfo.maxItemsInInventorySlot}", attractor);

            if (rules != null) ValidateSalvage(db, attractor, new SimulationRules.RulesFrame(rules), report);

            foreach (CraftAttractor other in db.Attractors)
                if (other != attractor && LiesInside(other, attractor)) report.Error($"{name}: the target of {other.name} lies inside its radius", attractor);
        }
    }

    // The heat and the food of the list need no bound: the mix has to hold them (CraftCatalog.Attractor).
    private static void ValidateSalvage(Database db, CraftAttractor attractor, in SimulationRules.RulesFrame r, Report report)
    {
        SalvagePart[] parts = attractor.Salvage;
        if (parts == null || parts.Length == 0) return;
        if (parts.Length > CraftMix.MaxParts) report.Error($"{attractor.name}: {parts.Length} kinds of salvage, at most {CraftMix.MaxParts}", attractor);

        float weight = 0f;
        foreach (SalvagePart part in parts)
        {
            if (part.thing == null || part.thing.InventoryItemInfo == null || !InAnyRegistry(db, part.thing))
            {
                report.Error($"{attractor.name}: salvage without a thing, or a thing without an item or a registry", attractor);
                return;
            }
            if (part.units < 1 || part.units > part.thing.InventoryItemInfo.maxItemsInInventorySlot)
                report.Error($"{attractor.name}: salvage of {part.units} {part.thing.name}, a slot holds {part.thing.InventoryItemInfo.maxItemsInInventorySlot}", attractor);
            weight += ObjectTraits.Derive(part.thing, in r).Weight * part.units;
        }
        if (!CraftLaw.SalvageFits(weight, attractor.UnitWeight, r.CraftSalvageShare))
            report.Error($"{attractor.name}: salvage weighs {weight}, at most {r.CraftSalvageShare * attractor.UnitWeight}", attractor);
    }

    private static bool LiesInside(CraftAttractor inner, CraftAttractor outer)
    {
        if (!(outer.WeightSum > 0f)) return false;
        float d2 = 0f;
        for (int i = 0; i < MaterialVector.Axes; i++)
        {
            float d = inner.Target[i] - outer.Target[i];
            d2 += outer.AxisWeights[i] / outer.WeightSum * d * d;
        }
        return d2 < outer.Radius * outer.Radius;
    }
}
