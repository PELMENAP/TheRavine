using UnityEditor;
using UnityEngine;

// Puts the maps written by tools/normalmaps.py on the materials of the ground, blocks, branches, dead wood and tree bark.
// A material that already has a normal map keeps it, so later tuning by hand stays.
public static class NormalMapSetup
{
    public const string Folder = "Assets/Sprites/Textures/Normals/";
    public const int SurfaceLayers = 12;

    private const string TerrainPath = "Assets/Material/Default/Terrain.mat";
    private const string RemainsFolder = "Assets/Material/Remains/";
    private const string BirchBarkPath = "Assets/Material/Tree/Birch/BirchBarkShader.mat";
    private const string SpruceBarkPath = "Assets/Material/Tree/Spruce/SpruceBarkShader.mat";
    // The water ripples that stood in for the relief of birch bark.
    private const string StandInPath = "Assets/Sprites/wnormal.jpg";
    private const string Tag = "[NormalMaps]";

    private static readonly int SurfaceNormalsId = Shader.PropertyToID("_SurfaceNormals");
    private static readonly int NormalStrengthId = Shader.PropertyToID("_NormalStrength");
    private static readonly int UseNormalMapId = Shader.PropertyToID("_UseNormalMap");
    private static readonly int BumpMapId = Shader.PropertyToID("_BumpMap");

    [MenuItem("Tools/TheRavine/Rendering/Install normal maps")]
    public static void Install()
    {
        if (EditorApplication.isPlaying) return;
        InstallTerrain();
        Material items = TheRavine.Editor.ItemModelAssets.SharedMaterial();
        if (items.GetTexture("_BumpMap") == null || items.GetTexture("_StoneNormal") == null)
        {
            TheRavine.Editor.ItemModelAssets.SetMissingNormals(items);
            Save(items);
        }
        InstallObject(RemainsFolder + "BirchDeadwood.mat", "BirchBarkNormal");
        InstallObject(RemainsFolder + "SpruceDeadwood.mat", "SpruceBarkNormal");
        InstallObject(BirchBarkPath, "BirchBarkNormal");
        InstallObject(SpruceBarkPath, "SpruceBarkNormal");
    }

    private static void InstallTerrain()
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(TerrainPath);
        if (material == null || !material.HasProperty(SurfaceNormalsId) || material.GetTexture(SurfaceNormalsId) != null) return;

        string path = Folder + "SurfaceNormals.png";
        var normals = AssetDatabase.LoadAssetAtPath<Texture2DArray>(path);
        if (normals == null || normals.depth != SurfaceLayers)
        {
            Debug.LogError($"{Tag} {path} must import as an array of {SurfaceLayers} layers, the ground stays flat");
            return;
        }

        material.SetTexture(SurfaceNormalsId, normals);
        material.SetFloat(NormalStrengthId, 1f);
        Save(material);
    }

    private static void InstallObject(string materialPath, string map)
    {
        var material = AssetDatabase.LoadAssetAtPath<Material>(materialPath);
        if (material == null || !material.HasProperty(BumpMapId)) return;
        Texture current = material.GetTexture(BumpMapId);
        if (current != null && AssetDatabase.GetAssetPath(current) != StandInPath) return;

        var normals = AssetDatabase.LoadAssetAtPath<Texture2D>(Folder + map + ".png");
        if (normals == null)
        {
            Debug.LogError($"{Tag} {Folder}{map}.png not found, {material.name} stays flat");
            return;
        }

        material.SetTexture(BumpMapId, normals);
        if (material.HasProperty(UseNormalMapId)) material.SetFloat(UseNormalMapId, 1f);
        material.EnableKeyword("_NORMALMAP");
        Save(material);
    }

    private static void Save(Material material)
    {
        EditorUtility.SetDirty(material);
        AssetDatabase.SaveAssetIfDirty(material);
        Debug.Log($"{Tag} {material.name} has a normal map now", material);
    }
}
