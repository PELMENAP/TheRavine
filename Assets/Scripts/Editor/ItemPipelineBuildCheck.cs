// [UNITY-SKILL:SPRITEATLAS]
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;
using TheRavine.Editor;

public sealed class ItemPipelineBuildCheck : IPreprocessBuildWithReport
{
    private const string AtlasPath = "Assets/Sprites/UI/InventoryIcons.spriteatlasv2";
    private const string LitAtlasPath = "Assets/Sprites/UI/InventoryIconsLit.spriteatlasv2";

    public int callbackOrder => 0;

    private static bool UsesAtlasV2 => EditorSettings.spritePackerMode is SpritePackerMode.SpriteAtlasV2 or SpritePackerMode.SpriteAtlasV2Build;

    [InitializeOnLoadMethod]
    internal static void ScheduleUpdate()
    {
        if (Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess()) return;
        EditorApplication.delayCall -= EnsureAtlas;
        EditorApplication.delayCall += EnsureAtlas;
    }

    private static void EnsureAtlas()
    {
        if (!EditorApplication.isPlayingOrWillChangePlaymode) UpdateInventoryAtlas();
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        ItemPipelineValidator.Report result = ItemPipelineValidator.Run(false);
        if (result.Errors > 0)
            throw new BuildFailedException($"[ItemValidator] {result.Errors} errors in item/object data, see console");

        if (!report.summary.namedBuildTarget.Equals(NamedBuildTarget.Server)) UpdateInventoryAtlas();
    }

    private static HashSet<Object> InventoryIcons()
    {
        var icons = new HashSet<Object>();
        foreach (DataItems database in ItemPipelineValidator.LoadAll<DataItems>())
        {
            if (database.data == null) continue;
            foreach (InventoryItemInfo item in database.data)
            {
                if (item == null) continue;
                ItemIconBaker.Update(item);
                AddIcon(item.spriteIcon);
                AddIcon(item.infoSprite);
            }
        }
        return icons;

        void AddIcon(Sprite sprite)
        {
            if (sprite == null) return;
            string path = AssetDatabase.GetAssetPath(sprite);
            if (path.StartsWith("Assets/") && !path.StartsWith("Assets/Packages/") && !path.StartsWith("Assets/Plugins/"))
                icons.Add(sprite);
        }
    }

    private static bool HasSecondaryTextures(Object obj)
    {
        string path = AssetDatabase.GetAssetPath(obj);
        if (AssetImporter.GetAtPath(path) is not TextureImporter importer) return false;
        SecondarySpriteTexture[] secondary = importer.secondarySpriteTextures;
        return secondary != null && secondary.Length > 0;
    }

    private static void UpdateInventoryAtlas()
    {
        HashSet<Object> icons = InventoryIcons();
        if (icons.Count == 0 && !File.Exists(AtlasPath) && !File.Exists(LitAtlasPath)) return;
        if (!UsesAtlasV2)
        {
            // Switching modes would also convert unrelated V1 atlases.
            foreach (string guid in AssetDatabase.FindAssets("t:SpriteAtlas", new[] { "Assets" }))
                if (AssetDatabase.GUIDToAssetPath(guid).EndsWith(".spriteatlas"))
                {
                    Debug.LogWarning("[Inventory] Legacy sprite atlases need migration before packing inventory icons.");
                    return;
                }
            EditorSettings.spritePackerMode = SpritePackerMode.SpriteAtlasV2;
            if (!UsesAtlasV2)
                throw new BuildFailedException("[Inventory] Could not enable Sprite Atlas V2");
        }

        // Sprites with secondary textures (normal/mask maps) belong in their own atlas so SpriteAtlasV2 does not duplicate pages or warn.
        var plainIcons = new HashSet<Object>();
        var litIcons = new HashSet<Object>();
        foreach (Object icon in icons)
        {
            if (HasSecondaryTextures(icon)) litIcons.Add(icon);
            else plainIcons.Add(icon);
        }

        UpdateAtlas(AtlasPath, plainIcons);
        UpdateAtlas(LitAtlasPath, litIcons);
    }

    private static void UpdateAtlas(string atlasPath, HashSet<Object> icons)
    {
        if (icons.Count == 0 && !File.Exists(atlasPath)) return;
        var current = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(atlasPath);
        if (current == null && File.Exists(atlasPath))
            throw new BuildFailedException($"[Inventory] Cannot import {atlasPath}");
        Object[] previous = current != null ? current.GetPackables() : System.Array.Empty<Object>();
        if (current == null || previous.Length != icons.Count || !icons.SetEquals(previous))
        {
            var atlas = current == null ? new SpriteAtlasAsset() : SpriteAtlasAsset.Load(atlasPath);
            if (previous.Length > 0) atlas.Remove(previous);
            var sprites = new Object[icons.Count];
            icons.CopyTo(sprites);
            System.Array.Sort(sprites, (a, b) =>
            {
                int cmp = string.CompareOrdinal(AssetDatabase.GetAssetPath(a), AssetDatabase.GetAssetPath(b));
                return cmp != 0 ? cmp : string.CompareOrdinal(a.name, b.name);
            });
            if (sprites.Length > 0) atlas.Add(sprites);
            SpriteAtlasAsset.Save(atlas, atlasPath);
            AssetDatabase.ImportAsset(atlasPath, ImportAssetOptions.ForceSynchronousImport);
        }

        ConfigureImporter(atlasPath);
    }

    private static void ConfigureImporter(string atlasPath)
    {
        var importer = AssetImporter.GetAtPath(atlasPath) as SpriteAtlasImporter;
        if (importer == null) throw new BuildFailedException($"[Inventory] Missing importer for {atlasPath}");
        var packing = importer.packingSettings;
        var texture = importer.textureSettings;
        if (importer.includeInBuild && !packing.enableRotation && !packing.enableTightPacking &&
            !texture.generateMipMaps && !texture.readable && texture.filterMode == FilterMode.Point) return;

        importer.includeInBuild = true;
        packing.enableRotation = false;
        packing.enableTightPacking = false;
        importer.packingSettings = packing;
        texture.generateMipMaps = false;
        texture.readable = false;
        texture.filterMode = FilterMode.Point;
        importer.textureSettings = texture;
        importer.SaveAndReimport();
    }
}
