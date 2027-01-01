using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.U2D;
using UnityEngine;
using UnityEngine.U2D;

// Configures the generated hint category PNGs as Sprites, assigns them to HintList.asset,
// and packs them into HintIcons.spriteatlasv2. Runs automatically once assets are present
// and can be re-run from the menu after replacing an icon.
public static class HintIconsSetup
{
    private const string Tag = "[HintIconsSetup]";
    private const string MenuPath = "Tools/TheRavine/UI/Install hint icons";
    private const string HintsFolder = "Assets/Sprites/UI/Hints";
    private const string HintListPath = "Assets/Scripts/Core/HintList.asset";
    private const string AtlasPath = "Assets/Sprites/UI/HintIcons.spriteatlasv2";
    private const int IconMaxSize = 256;

    private static readonly (HintList.HintCategory Category, string FileName)[] Entries =
    {
        (HintList.HintCategory.Irony, "IronyIcon.png"),
        (HintList.HintCategory.Philosophy, "PhilosophyIcon.png"),
        (HintList.HintCategory.Mechanics, "MechanicsIcon.png"),
        (HintList.HintCategory.Meta, "MetaIcon.png"),
    };

    private static bool UsesAtlasV2 =>
        EditorSettings.spritePackerMode is SpritePackerMode.SpriteAtlasV2 or SpritePackerMode.SpriteAtlasV2Build;

    [InitializeOnLoadMethod]
    private static void ScheduleInstall()
    {
        if (Application.isBatchMode || AssetDatabase.IsAssetImportWorkerProcess()) return;
        EditorApplication.delayCall -= AutoInstall;
        EditorApplication.delayCall += AutoInstall;
    }

    private static void AutoInstall()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        Install();
    }

    [MenuItem(MenuPath)]
    public static void Install()
    {
        if (EditorApplication.isPlaying) return;

        var spritesByCategory = new Dictionary<HintList.HintCategory, Sprite>(Entries.Length);
        var packables = new List<Object>(Entries.Length);

        for (int i = 0; i < Entries.Length; i++)
        {
            string path = $"{HintsFolder}/{Entries[i].FileName}";
            if (!File.Exists(path))
            {
                Debug.LogWarning($"{Tag} Missing icon at {path}");
                return;
            }
            ConfigureSpriteImporter(path);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(path);
            if (sprite == null)
            {
                Debug.LogError($"{Tag} Could not load Sprite from {path}");
                return;
            }
            spritesByCategory[Entries[i].Category] = sprite;
            packables.Add(sprite);
        }

        AssignToHintList(spritesByCategory);
        UpdateAtlas(packables);
    }

    private static void ConfigureSpriteImporter(string path)
    {
        var importer = AssetImporter.GetAtPath(path) as TextureImporter;
        if (importer == null) return;

        bool changed = false;
        if (importer.textureType != TextureImporterType.Sprite)
        {
            importer.textureType = TextureImporterType.Sprite;
            changed = true;
        }
        if (importer.spriteImportMode != SpriteImportMode.Single)
        {
            importer.spriteImportMode = SpriteImportMode.Single;
            changed = true;
        }
        if (!importer.alphaIsTransparency)
        {
            importer.alphaIsTransparency = true;
            changed = true;
        }
        if (importer.mipmapEnabled)
        {
            importer.mipmapEnabled = false;
            changed = true;
        }
        if (importer.filterMode != FilterMode.Bilinear)
        {
            importer.filterMode = FilterMode.Bilinear;
            changed = true;
        }
        if (importer.textureCompression != TextureImporterCompression.Uncompressed)
        {
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            changed = true;
        }
        if (importer.maxTextureSize != IconMaxSize)
        {
            importer.maxTextureSize = IconMaxSize;
            changed = true;
        }
        if (importer.wrapMode != TextureWrapMode.Clamp)
        {
            importer.wrapMode = TextureWrapMode.Clamp;
            changed = true;
        }

        if (changed) importer.SaveAndReimport();
    }

    private static void AssignToHintList(Dictionary<HintList.HintCategory, Sprite> sprites)
    {
        var hintList = AssetDatabase.LoadAssetAtPath<HintList>(HintListPath);
        if (hintList == null)
        {
            Debug.LogError($"{Tag} Missing {HintListPath}");
            return;
        }

        using var so = new SerializedObject(hintList);
        SerializedProperty groups = so.FindProperty("groups");
        if (groups == null || !groups.isArray)
        {
            Debug.LogError($"{Tag} HintList.groups property missing");
            return;
        }

        bool dirty = false;
        for (int i = 0; i < groups.arraySize; i++)
        {
            SerializedProperty group = groups.GetArrayElementAtIndex(i);
            var category = (HintList.HintCategory)group.FindPropertyRelative("category").intValue;
            if (!sprites.TryGetValue(category, out Sprite sprite)) continue;
            SerializedProperty iconProp = group.FindPropertyRelative("icon");
            if (iconProp.objectReferenceValue == sprite) continue;
            iconProp.objectReferenceValue = sprite;
            dirty = true;
        }

        if (!dirty) return;
        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(hintList);
        AssetDatabase.SaveAssetIfDirty(hintList);
        Debug.Log($"{Tag} Assigned hint category icons in {HintListPath}", hintList);
    }

    private static void UpdateAtlas(List<Object> icons)
    {
        if (!UsesAtlasV2)
        {
            Debug.LogWarning($"{Tag} SpriteAtlasV2 mode is not active; skipping {AtlasPath}");
            return;
        }

        var expected = new HashSet<Object>(icons);
        var current = AssetDatabase.LoadAssetAtPath<SpriteAtlas>(AtlasPath);
        Object[] previous = current != null ? current.GetPackables() : System.Array.Empty<Object>();

        if (current == null || previous.Length != expected.Count || !expected.SetEquals(previous))
        {
            var atlas = current == null ? new SpriteAtlasAsset() : SpriteAtlasAsset.Load(AtlasPath);
            if (previous.Length > 0) atlas.Remove(previous);
            var sorted = icons.ToArray();
            System.Array.Sort(sorted, (a, b) =>
                string.CompareOrdinal(AssetDatabase.GetAssetPath(a), AssetDatabase.GetAssetPath(b)));
            atlas.Add(sorted);
            SpriteAtlasAsset.Save(atlas, AtlasPath);
            AssetDatabase.ImportAsset(AtlasPath, ImportAssetOptions.ForceSynchronousImport);
            Debug.Log($"{Tag} Updated {AtlasPath} with {sorted.Length} hint icons");
        }

        ConfigureAtlasImporter();
    }

    private static void ConfigureAtlasImporter()
    {
        var importer = AssetImporter.GetAtPath(AtlasPath) as SpriteAtlasImporter;
        if (importer == null) return;

        var packing = importer.packingSettings;
        var texture = importer.textureSettings;
        var platform = importer.GetPlatformSettings("DefaultTexturePlatform");

        if (importer.includeInBuild && !packing.enableRotation && !packing.enableTightPacking &&
            packing.padding == 4 && !texture.generateMipMaps && !texture.readable &&
            texture.filterMode == FilterMode.Bilinear &&
            platform.textureCompression == TextureImporterCompression.Uncompressed)
            return;

        importer.includeInBuild = true;
        packing.enableRotation = false;
        packing.enableTightPacking = false;
        packing.padding = 4;
        importer.packingSettings = packing;
        texture.generateMipMaps = false;
        texture.readable = false;
        texture.filterMode = FilterMode.Bilinear;
        importer.textureSettings = texture;
        platform.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SetPlatformSettings(platform);
        importer.SaveAndReimport();
    }
}
