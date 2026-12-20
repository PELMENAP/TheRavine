using UnityEditor;
using UnityEngine;

// Writes the founder building templates and lists them, weight 1, in the buildings rules variant. A second run changes nothing.
public static class FounderBuildingTemplatesMenu
{
    public const string MenuPath = "Tools/Ravine/Buildings/Create Founder Templates";
    public const string Folder = "Assets/Scripts/EntitySystem/AI/Buildings/Founders";
    private const string BuildingsRulesPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.Buildings.asset";
    private const string ListField = "founderBuildingTemplates";
    private const string Tag = "[FounderTemplates]";

    private readonly struct Def
    {
        public readonly string Name;
        public readonly float Radius, Elongation, WallDensity, RoofShare, Height, Openings, OpeningAngle, StorageShare, Symmetry, Spread;

        public Def(string name, float radius, float elongation, float wallDensity, float roofShare, float height, float openings,
            float openingAngle, float storageShare, float symmetry, float spread = 0.08f)
        {
            Name = name;
            Radius = radius;
            Elongation = elongation;
            WallDensity = wallDensity;
            RoofShare = roofShare;
            Height = height;
            Openings = openings;
            OpeningAngle = openingAngle;
            StorageShare = storageShare;
            Symmetry = symmetry;
            Spread = spread;
        }
    }

    // Means are inside GeneticParameters.ParameterRanges: height tops out at 3 levels, radius at 3.5 and openings at 4.
    // The opening angle is the offset from buildingWindAngle in half turns: 1 puts a single opening on the side away from the wind.
    private static readonly Def[] Defs =
    {
        new("LeanTo", 1f, 0f, 0.7f, 0.8f, 1f, 1f, 1f, 0.05f, 0.2f),
        new("RoundHut", 2f, 0f, 0.9f, 1f, 1f, 1f, 0.25f, 0f, 0.9f),
        new("LongHouse", 2f, 0.85f, 0.85f, 1f, 1f, 2f, 0.25f, 0.4f, 0.7f),
        new("WatchPost", 1f, 0f, 0.9f, 0.2f, 3f, 1f, 0.25f, 0f, 0.5f),
        new("Corral", 3.2f, 0f, 0.7f, 0f, 1f, 4f, 0.25f, 0f, 0.5f)
    };

    [MenuItem(MenuPath)]
    public static void CreateOrUpdate()
    {
        if (!EnsureFolder(Folder))
        {
            Debug.LogError($"{Tag} cannot create folder {Folder}");
            return;
        }

        foreach (Def def in Defs)
        {
            string path = Folder + "/" + def.Name + ".asset";
            var template = AssetDatabase.LoadAssetAtPath<FounderBuildingTemplate>(path);
            if (template == null)
            {
                template = ScriptableObject.CreateInstance<FounderBuildingTemplate>();
                AssetDatabase.CreateAsset(template, path);
            }

            var so = new SerializedObject(template);
            so.FindProperty("radius").floatValue = def.Radius;
            so.FindProperty("elongation").floatValue = def.Elongation;
            so.FindProperty("wallDensity").floatValue = def.WallDensity;
            so.FindProperty("roofShare").floatValue = def.RoofShare;
            so.FindProperty("height").floatValue = def.Height;
            so.FindProperty("openings").floatValue = def.Openings;
            so.FindProperty("openingAngle").floatValue = def.OpeningAngle;
            so.FindProperty("storageShare").floatValue = def.StorageShare;
            so.FindProperty("symmetry").floatValue = def.Symmetry;
            so.FindProperty("material").floatValue = 0.5f;
            so.FindProperty("spread").floatValue = def.Spread;
            so.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(template);
        }
        AssetDatabase.SaveAssets();

        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(BuildingsRulesPath);
        if (rules == null)
        {
            Debug.LogWarning($"{Tag} {Defs.Length} templates written under {Folder}; {BuildingsRulesPath} does not exist yet, run Tools/Ravine/Rules/Create Building Variants to list them");
            return;
        }

        var rulesObject = new SerializedObject(rules);
        int added = ListIn(rulesObject);
        rulesObject.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rules);
        AssetDatabase.SaveAssets();
        Debug.Log($"{Tag} {Defs.Length} templates written under {Folder}, {added} listed in {BuildingsRulesPath}");
    }

    // Adds each template under Folder that the rules do not list yet, with weight 1; the weights already set stay.
    public static int ListIn(SerializedObject rules)
    {
        SerializedProperty list = rules.FindProperty(ListField);
        if (list == null)
        {
            Debug.LogError($"{Tag} unknown field {ListField}");
            return 0;
        }

        int added = 0;
        foreach (string guid in AssetDatabase.FindAssets("t:FounderBuildingTemplate", new[] { Folder }))
        {
            var template = AssetDatabase.LoadAssetAtPath<FounderBuildingTemplate>(AssetDatabase.GUIDToAssetPath(guid));
            if (template == null || Contains(list, template)) continue;

            int index = list.arraySize;
            list.InsertArrayElementAtIndex(index);
            SerializedProperty entry = list.GetArrayElementAtIndex(index);
            entry.FindPropertyRelative("template").objectReferenceValue = template;
            entry.FindPropertyRelative("weight").floatValue = 1f;
            added++;
        }
        return added;
    }

    private static bool Contains(SerializedProperty list, Object template)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("template").objectReferenceValue == template) return true;
        return false;
    }

    private static bool EnsureFolder(string folder)
    {
        if (AssetDatabase.IsValidFolder(folder)) return true;
        int cut = folder.LastIndexOf('/');
        if (cut <= 0 || !EnsureFolder(folder.Substring(0, cut))) return false;
        return !string.IsNullOrEmpty(AssetDatabase.CreateFolder(folder.Substring(0, cut), folder.Substring(cut + 1)));
    }
}
