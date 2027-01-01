using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the rocks of the world: the rock mass block, the liftable rock chunk and the outcrop presets that stack them into stone, listed in the MapGenerator prefab.
// Widths in world units run 4, 8, 16, 32 and 60; the count per chunk falls by exp(-Falloff) from one width to the next.
// A rock is a structure of small blocks, so its collision is the blocks' own boxes. The rock mass mesh is a placeholder cube.
// A run also retires the loose pebbles and stones an earlier run wrote: their spawn profiles, objects, items and prefabs.
public static class RocksMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Rocks";
    public const float Falloff = 1.1f;
    public const float FirstPerChunk = 4f;
    public const float ChunkSize = 1f;
    private const string Tag = "[Rocks]";
    private const string PrefabFolder = "Assets/Prefabs/Rocks";
    private const string ObjectFolder = ItemPipelineValidator.DefaultInfoFolder + "/Environment/Rocks";
    private const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles";
    private static readonly string[] Retired = { "Pebble", "Stone" };

    [MenuItem(MenuPath)]
    public static void Create()
    {
        SolidBlockTool.Create(new[]
        {
            new SolidBlockTool.BlockSize("RockMass", new Vector3Int(2, 2, 2)),
            new SolidBlockTool.BlockSize("RockChunk", new Vector3Int(1, 1, 1)),
        });
        if (!MakeLiftable("RockChunk", ChunkSize)) return;
        int retired = Retire();

        List<GenerationSettingsSO> outcrops = StructurePresetsMenu.WriteOutcrops(FirstPerChunk, Falloff);
        if (outcrops == null) return;
        Debug.Log($"{Tag} rock mass block and {outcrops.Count} outcrop presets written, {retired} loose rock assets retired");
    }

    // The chunk is an ordinary one-cell block that a body may lift: the nest dresses it into blocks (StoneWorks).
    private static bool MakeLiftable(string id, float size)
    {
        var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(SolidBlockTool.ObjectFolder + "/" + id + ".asset");
        if (info == null)
        {
            Debug.LogError($"{Tag} object {id} was not written, no liftable rock");
            return false;
        }

        var so = new SerializedObject(info);
        so.FindProperty("stoneSize").floatValue = size;
        if (SolidBlockTool.Commit(so, info)) AssetDatabase.SaveAssets();
        return true;
    }

    private static int Retire()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        MapGenerator[] generators = ItemPipelineValidator.LoadGenerators();
        int removed = 0;

        foreach (string name in Retired)
        {
            string profilePath = ProfileFolder + "/" + name + "SpawnProfile.asset";
            var profile = AssetDatabase.LoadAssetAtPath<ObjectSpawnProfileSO>(profilePath);
            if (profile != null)
            {
                foreach (MapGenerator generator in generators)
                    if (RemoveReference(generator, "chunkGenerationSettings.spawnProfiles", profile)) PrefabUtility.SavePrefabAsset(generator.transform.root.gameObject);
                removed += Delete(profilePath);
            }

            string objectPath = ObjectFolder + "/" + name + ".asset";
            var info = AssetDatabase.LoadAssetAtPath<ObjectInfo>(objectPath);
            if (info != null)
            {
                foreach (ObjectInfoRegistry registry in db.Registries)
                {
                    if (!registry.objectInfos.Remove(info)) continue;
                    EditorUtility.SetDirty(registry);
                    registry.Rebuild();
                }
                removed += Delete(objectPath);
            }

            string itemPath = SolidBlockTool.ItemFolder + "/" + name + ".asset";
            var item = AssetDatabase.LoadAssetAtPath<InventoryItemInfo>(itemPath);
            if (item != null)
            {
                foreach (DataItems items in db.ItemDatabases) RemoveReference(items, "_data", item);
                removed += Delete(itemPath);
            }

            removed += Delete(PrefabFolder + "/" + name + ".prefab");
        }

        removed += Delete(PrefabFolder + "/Rock.mat") + Delete(PrefabFolder + "/RockIcon.png");
        DeleteIfEmpty(PrefabFolder);
        DeleteIfEmpty(ObjectFolder);
        if (removed > 0) AssetDatabase.SaveAssets();
        return removed;
    }

    private static bool RemoveReference(Object owner, string listPath, Object target)
    {
        var so = new SerializedObject(owner);
        SerializedProperty list = so.FindProperty(listPath);
        if (list == null) return false;

        bool found = false;
        for (int i = list.arraySize - 1; i >= 0; i--)
        {
            if (list.GetArrayElementAtIndex(i).objectReferenceValue != target) continue;
            int before = list.arraySize;
            list.DeleteArrayElementAtIndex(i);
            if (list.arraySize == before) list.DeleteArrayElementAtIndex(i);
            found = true;
        }
        if (!found) return false;

        so.ApplyModifiedProperties();
        EditorUtility.SetDirty(owner);
        return true;
    }

    private static int Delete(string path) => AssetDatabase.LoadMainAssetAtPath(path) != null && AssetDatabase.DeleteAsset(path) ? 1 : 0;

    private static void DeleteIfEmpty(string folder)
    {
        if (!AssetDatabase.IsValidFolder(folder)) return;
        foreach (string entry in Directory.GetFileSystemEntries(folder))
            if (!entry.EndsWith(".meta")) return;
        AssetDatabase.DeleteAsset(folder);
    }
}
