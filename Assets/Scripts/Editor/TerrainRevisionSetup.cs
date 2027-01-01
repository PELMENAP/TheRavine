using UnityEditor;
using UnityEngine;

using TheRavine.Generator;

// Writes the current terrain revision into the MapGenerator prefab, so that the inspector shows what the game uses.
public static class TerrainRevisionSetup
{
    private const string PrefabPath = "Assets/Prefabs/MainPrefabs/World/MapGenerator.prefab";

    [InitializeOnLoadMethod]
    private static void Register()
    {
        EditorApplication.playModeStateChanged -= OnPlayMode;
        EditorApplication.playModeStateChanged += OnPlayMode;
    }

    private static void OnPlayMode(PlayModeStateChange change)
    {
        if (change == PlayModeStateChange.ExitingEditMode && !Application.isBatchMode) Install();
    }

    [MenuItem("Tools/TheRavine/Setup/Update terrain settings")]
    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath);
        var map = prefab != null ? prefab.GetComponentInChildren<MapGenerator>(true) : null;
        if (map == null || !map.EditorUpgradeTerrain()) return;

        EditorUtility.SetDirty(map);
        PrefabUtility.SavePrefabAsset(prefab);
        Debug.Log($"[TerrainRevisionSetup] {PrefabPath}: terrain settings are at revision {TerrainRevision.Current}", prefab);
    }
}
