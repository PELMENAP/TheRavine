using TheRavine.Generator;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TheRavine.Editor
{
    public static class ValleyWithoutFoodMenu
    {
        private const string AssetPath = "Assets/ValleyWithoutFood.asset";

        [MenuItem("Tools/Ravine/Scenarios/Create Valley Without Food")]
        public static void Create()
        {
            Selection.activeObject = FindOrCreate();
        }

        [MenuItem("Tools/Ravine/Scenarios/Apply Valley Without Food to Scene")]
        public static void Apply()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode || PrefabStageUtility.GetCurrentPrefabStage() != null)
                return;
#if UNITY_6000_7_OR_NEWER
            var managers = Object.FindObjectsByType<EntityManager>(FindObjectsInactive.Include);
#else
            var managers = Object.FindObjectsByType<EntityManager>(FindObjectsInactive.Include, FindObjectsSortMode.None);
#endif
            if (managers.Length != 1)
            {
                Debug.LogError("Open a single gameplay scene containing one EntityManager.");
                return;
            }

            var asset = FindOrCreate();
            if (asset == null) return;

            var manager = new SerializedObject(managers[0]);
            manager.FindProperty("scenario").objectReferenceValue = asset;
            manager.ApplyModifiedProperties();
            Selection.activeObject = managers[0].gameObject;
        }

        private static ExperimentScenario FindOrCreate()
        {
            var asset = AssetDatabase.LoadAssetAtPath<ExperimentScenario>(AssetPath);
            if (asset == null)
            {
                if (AssetDatabase.LoadMainAssetAtPath(AssetPath) != null)
                {
                    Debug.LogError($"Cannot create the valley preset: {AssetPath} is occupied by a different asset.");
                    return null;
                }
                asset = ScriptableObject.CreateInstance<ExperimentScenario>();
                var serialized = new SerializedObject(asset);
                float chunk = MapGenerator.chunkSize;
                serialized.FindProperty("foundersPerColony").intValue = 12;

                var colonies = serialized.FindProperty("colonies");
                colonies.arraySize = 1;
                var nest = colonies.GetArrayElementAtIndex(0);
                nest.FindPropertyRelative("nestOffset").vector2Value = new Vector2(-chunk, 0f);
                nest.FindPropertyRelative("foodMultiplier").floatValue = 0f;
                nest.FindPropertyRelative("foodRadius").floatValue = chunk;
                nest.FindPropertyRelative("foodStartSeconds").floatValue = 75f;

                var sites = serialized.FindProperty("foodSites");
                sites.arraySize = 1;
                var reserve = sites.GetArrayElementAtIndex(0);
                reserve.FindPropertyRelative("offset").vector2Value = new Vector2(chunk, 0f);
                reserve.FindPropertyRelative("multiplier").floatValue = 2f;
                reserve.FindPropertyRelative("radius").floatValue = chunk;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                AssetDatabase.CreateAsset(asset, AssetPath);
            }
            return asset;
        }
    }
}
