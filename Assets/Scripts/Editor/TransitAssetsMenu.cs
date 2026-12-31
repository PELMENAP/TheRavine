using System.IO;
using TheRavine.Base;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Editor utility that generates the gameplay trolleybus carriage and overhead support pole assets.
/// Leaves Assets/Meshes/Trolleybus.fbx and Assets/Prefabs/Menu/MenuTrolleybus.prefab untouched.
/// Preserves existing asset GUIDs when re-run.
/// </summary>
public static class TransitAssetsMenu
{
    public const string MenuPath = "Tools/Ravine/Transit/Create Transit Assets";
    public const string TrolleybusFbxPath = "Assets/Meshes/Trolleybus.fbx";
    public const string PrefabFolder = "Assets/Prefabs/Transit";
    public const string MeshFolder = "Assets/Meshes/Transit";
    public const string MaterialFolder = "Assets/Material/Transit";
    public const string CarriagePrefabPath = PrefabFolder + "/TransitCarriage.prefab";
    public const string PolePrefabPath = PrefabFolder + "/TransitPole.prefab";
    public const string PoleMeshPath = MeshFolder + "/TransitPole.asset";
    public const string PoleMaterialPath = MaterialFolder + "/TransitPole.mat";
    public const string WireMaterialPath = MaterialFolder + "/TransitWire.mat";

    private const string Tag = "[TransitAssets]";
    private const float DefaultPoleHeight = 14f;
    private const float DefaultWireSeparation = 0.5f;
    private const float DefaultHangerHeight = 2.6f;
    private const float HangerRodRadius = 0.045f;

    [MenuItem(MenuPath)]
    public static void Create()
    {
        EnsureFolder(PrefabFolder);
        EnsureFolder(MeshFolder);
        EnsureFolder(MaterialFolder);

        float poleHeight = DefaultPoleHeight;
        float wireSeparation = DefaultWireSeparation;
        float hangOffset = DefaultHangerHeight;

        var rulesGuids = AssetDatabase.FindAssets("t:SimulationRules");
        if (rulesGuids.Length > 0)
        {
            var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(AssetDatabase.GUIDToAssetPath(rulesGuids[0]));
            if (rules != null)
            {
                poleHeight = rules.TransitPoleHeight;
                wireSeparation = rules.TransitWireSeparation;
                hangOffset = rules.TransitCarriageHangOffset;
            }
        }

        Material poleMat = LoadOrCreateMetalMaterial(PoleMaterialPath, new Color(0.24f, 0.25f, 0.27f, 1f), 0.35f, 0.35f);
        Material wireMat = LoadOrCreateMetalMaterial(WireMaterialPath, new Color(0.08f, 0.08f, 0.09f, 1f), 0.7f, 0.45f);

        Mesh poleMesh = SavePoleMesh(poleHeight, wireSeparation);
        BuildPolePrefab(poleMesh, poleMat);
        BuildCarriagePrefab(poleMat, hangOffset);

        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"{Tag} Transit assets updated ({CarriagePrefabPath}, {PolePrefabPath}, {PoleMeshPath}).");
    }

    private static Mesh SavePoleMesh(float poleHeight, float wireSeparation)
    {
        Mesh generated = OverheadLineMeshBuilder.BuildSupportPole(poleHeight, true, wireSeparation).ToMesh("TransitPole");
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(PoleMeshPath);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(generated, PoleMeshPath);
            return generated;
        }
        EditorUtility.CopySerialized(generated, existing);
        existing.name = "TransitPole";
        EditorUtility.SetDirty(existing);
        Object.DestroyImmediate(generated);
        return existing;
    }

    private static void BuildPolePrefab(Mesh poleMesh, Material poleMat)
    {
        var root = new GameObject("TransitPole");
        try
        {
            var meshGo = new GameObject("PoleMesh");
            meshGo.transform.SetParent(root.transform, false);
            // Shift mast left so the twin porcelain insulators sit centered on local X = 0 beneath the wires.
            meshGo.transform.localPosition = new Vector3(-OverheadLineMeshBuilder.DefaultInsulatorCenterX, 0f, 0f);
            meshGo.AddComponent<MeshFilter>().sharedMesh = poleMesh;
            meshGo.AddComponent<MeshRenderer>().sharedMaterial = poleMat;

            PrefabUtility.SaveAsPrefabAsset(root, PolePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static void BuildCarriagePrefab(Material metalMat, float hangOffset)
    {
        var fbx = AssetDatabase.LoadAssetAtPath<GameObject>(TrolleybusFbxPath);
        if (fbx == null)
        {
            Debug.LogWarning($"{Tag} {TrolleybusFbxPath} not found; skipping {CarriagePrefabPath}.");
            return;
        }

        var root = new GameObject("TransitCarriage");
        try
        {
            var body = (GameObject)PrefabUtility.InstantiatePrefab(fbx);
            body.name = "Body";
            body.transform.SetParent(root.transform, false);
            body.transform.localRotation = Quaternion.identity;

            // Strip colliders so the suspended carriage never interferes with PhysX.
            foreach (var col in body.GetComponentsInChildren<Collider>(true))
                Object.DestroyImmediate(col);

            // Align top-center of body bounds cleanly beneath the wire anchor at local y = 0.
            var renderers = body.GetComponentsInChildren<MeshRenderer>(true);
            float roofY = -hangOffset;
            if (renderers.Length > 0)
            {
                Bounds b = renderers[0].bounds;
                for (int i = 1; i < renderers.Length; i++) b.Encapsulate(renderers[i].bounds);
                body.transform.localPosition = new Vector3(-b.center.x, roofY - b.max.y, -b.center.z);
            }
            else
            {
                body.transform.localPosition = new Vector3(0f, roofY, 0f);
            }

            // Simple vertical hanger/pantograph rod reaching up to the overhead wires at local origin.
            float rodLen = Mathf.Max(hangOffset, 0.25f);
            var hanger = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            hanger.name = "HangerRod";
            Object.DestroyImmediate(hanger.GetComponent<Collider>());
            hanger.transform.SetParent(root.transform, false);
            hanger.transform.localPosition = new Vector3(0f, -rodLen * 0.5f, 0f);
            hanger.transform.localScale = new Vector3(HangerRodRadius * 2f, rodLen * 0.5f, HangerRodRadius * 2f);
            if (metalMat != null) hanger.GetComponent<MeshRenderer>().sharedMaterial = metalMat;

            PrefabUtility.SaveAsPrefabAsset(root, CarriagePrefabPath);
        }
        finally
        {
            Object.DestroyImmediate(root);
        }
    }

    private static Material LoadOrCreateMetalMaterial(string path, Color color, float metallic, float smoothness)
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (existing != null) return existing;

        Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
        if (shader == null) return null;
        var mat = new Material(shader) { name = Path.GetFileNameWithoutExtension(path) };
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        else if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
        if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
        AssetDatabase.CreateAsset(mat, path);
        return mat;
    }

    private static void EnsureFolder(string assetPath)
    {
        string normalized = assetPath.Replace('\\', '/').TrimEnd('/');
        if (AssetDatabase.IsValidFolder(normalized)) return;
        string[] parts = normalized.Split('/');
        string current = parts[0];
        for (int i = 1; i < parts.Length; i++)
        {
            string next = current + "/" + parts[i];
            if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, parts[i]);
            current = next;
        }
    }
}
