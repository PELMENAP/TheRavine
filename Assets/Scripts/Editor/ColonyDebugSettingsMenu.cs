using UnityEditor;
using UnityEngine;

public static class ColonyDebugSettingsMenu
{
    private const string AssetPath = "Assets/Scripts/EntitySystem/AI/ColonyDebugSettings.asset";

    [MenuItem("Tools/TheRavine/Development/Colony/Create Debug Settings")]
    public static void Create()
    {
        var existing = AssetDatabase.LoadAssetAtPath<ColonyDebugSettings>(AssetPath);
        if (existing != null)
        {
            Selection.activeObject = existing;
            EditorGUIUtility.PingObject(existing);
            Debug.Log($"[ColonyDebugSettingsMenu] Already exists: {AssetPath}");
            return;
        }

        var asset = ScriptableObject.CreateInstance<ColonyDebugSettings>();
        AssetDatabase.CreateAsset(asset, AssetPath);
        AssetDatabase.SaveAssets();
        Selection.activeObject = asset;
        EditorGUIUtility.PingObject(asset);
        Debug.Log($"[ColonyDebugSettingsMenu] Created {AssetPath} (all debug logs and canvas disabled by default).");
    }
}
