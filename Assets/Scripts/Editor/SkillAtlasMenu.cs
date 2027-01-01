using UnityEditor;
using UnityEngine;

public static class SkillAtlasMenu
{
    private const string AssetPath = "Assets/Scripts/EntitySystem/AI/SkillAtlas.asset";

    [MenuItem("Tools/TheRavine/Setup/Skills/Build Atlas")]
    public static void Build() => Rebuild(true);

    [InitializeOnLoadMethod]
    private static void ScheduleUpgrade() => EditorApplication.delayCall += Upgrade;

    private static void Upgrade()
    {
        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>("Assets/Scripts/EntitySystem/AI/SimulationRules.asset");
        if (rules != null && rules.UpgradeSkillDefaults())
        {
            EditorUtility.SetDirty(rules);
            AssetDatabase.SaveAssetIfDirty(rules);
        }
        var atlas = AssetDatabase.LoadAssetAtPath<SkillAtlas>(AssetPath);
        if (atlas != null && atlas.IsLegacyDefault) Rebuild(false);
    }

    private static void Rebuild(bool select)
    {
        var built = SkillAtlasBuilder.BuildDefault();
        if (!built.Validate(out string error))
        {
            Debug.LogError("SkillAtlas build failed: " + error);
            Object.DestroyImmediate(built);
            return;
        }

        var existing = AssetDatabase.LoadAssetAtPath<SkillAtlas>(AssetPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(built, AssetPath);
            existing = built;
        }
        else
        {
            EditorUtility.CopySerialized(built, existing);
            Object.DestroyImmediate(built);
            EditorUtility.SetDirty(existing);
        }
        AssetDatabase.SaveAssetIfDirty(existing);
        if (select) Selection.activeObject = existing;
        Debug.Log("SkillAtlas written to " + AssetPath);
    }
}
