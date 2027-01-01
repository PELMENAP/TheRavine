#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

public static class MyceliumMenu
{
    private const string MeshFolder = "Assets/Meshes/Flora/Mycelium";
    private const string MaterialFolder = "Assets/Material/Flora";
    private const string MeshPath = MeshFolder + "/MyceliumWeb.mesh";
    private const string MaterialPath = MaterialFolder + "/MyceliumWeb.mat";
    private const string ShaderName = "The Ravine/Biosphere/MyceliumWeb";
    private const string RulesPath = "Assets/Scripts/EntitySystem/AI/SimulationRules.asset";
    private const string MyceliumNalPath = "Assets/Scripts/ObjectSystem/ObjectInfo/NAL/Mycelium.asset";

    private readonly struct MushroomSpec
    {
        public readonly string SpeciesName;
        public readonly string ObjectPath;
        public readonly int Adhesin;
        public readonly Color Color;
        public readonly float Weight;
        public readonly float FounderEnergy;
        public readonly float PoolThreshold;
        public readonly float MinMoisture;
        public readonly float MinSeason;
        public readonly float MinHumus;
        public readonly float HumusStarveDrain;
        public readonly float CompactionDrain;
        public readonly float FireDrain;
        public readonly float DivideTimer;
        public readonly float SporeThreshold;
        public readonly float SporeRate;

        public MushroomSpec(string speciesName, string objectPath, int adhesin, Color color,
            float weight, float founderEnergy, float poolThreshold, float minMoisture, float minSeason,
            float minHumus, float humusStarveDrain, float compactionDrain, float fireDrain,
            float divideTimer, float sporeThreshold, float sporeRate)
        {
            SpeciesName = speciesName;
            ObjectPath = objectPath;
            Adhesin = adhesin;
            Color = color;
            Weight = weight;
            FounderEnergy = founderEnergy;
            PoolThreshold = poolThreshold;
            MinMoisture = minMoisture;
            MinSeason = minSeason;
            MinHumus = minHumus;
            HumusStarveDrain = humusStarveDrain;
            CompactionDrain = compactionDrain;
            FireDrain = fireDrain;
            DivideTimer = divideTimer;
            SporeThreshold = sporeThreshold;
            SporeRate = sporeRate;
        }
    }

    private static readonly MushroomSpec[] Specs =
    {
        new("AspenBoleteMycelium", "Assets/Scripts/ObjectSystem/ObjectInfo/Aspen Bolete.asset", 10,
            new Color(0.86f, 0.80f, 0.66f, 1f), 0.40f, 4.0f, 10f, 0.25f, -0.35f, 0.08f, 0.25f, 0.20f, 2.0f, 28f, 12f, 0.20f),
        new("BirchBoleteMycelium", "Assets/Scripts/ObjectSystem/ObjectInfo/Birch Bolete.asset", 11,
            new Color(0.82f, 0.79f, 0.71f, 1f), 0.40f, 4.0f, 10f, 0.25f, -0.35f, 0.08f, 0.25f, 0.20f, 2.0f, 28f, 12f, 0.20f),
        new("PorchiniMycelium", "Assets/Scripts/ObjectSystem/ObjectInfo/PorchiniInfo.asset", 12,
            new Color(0.88f, 0.82f, 0.62f, 1f), 0.35f, 4.5f, 12f, 0.28f, -0.30f, 0.10f, 0.28f, 0.22f, 2.0f, 32f, 13f, 0.18f),
        new("SaffronMycelium", "Assets/Scripts/ObjectSystem/ObjectInfo/Saffron.asset", 13,
            new Color(0.90f, 0.78f, 0.56f, 1f), 0.35f, 4.0f, 10f, 0.30f, -0.25f, 0.08f, 0.25f, 0.20f, 2.0f, 28f, 12f, 0.20f),
        new("ToadstoolMycelium", "Assets/Scripts/ObjectSystem/ObjectInfo/ToadStoolInfo.asset", 14,
            new Color(0.88f, 0.77f, 0.74f, 1f), 0.35f, 4.0f, 9f, 0.20f, -0.50f, 0.06f, 0.22f, 0.20f, 2.0f, 26f, 11f, 0.22f),
    };

    [MenuItem("Tools/TheRavine/Setup/World Objects/Configure Mycelium Network")]
    public static void Create()
    {
        EnsureFolder("Assets/Meshes");
        EnsureFolder("Assets/Meshes/Flora");
        EnsureFolder(MeshFolder);
        EnsureFolder("Assets/Material");
        EnsureFolder(MaterialFolder);

        Mesh mesh = EnsureWebMesh();
        Material mat = EnsureWebMaterial();

        var rules = AssetDatabase.LoadAssetAtPath<SimulationRules>(RulesPath);
        if (rules == null)
        {
            Debug.LogError($"[Mycelium] SimulationRules not found at {RulesPath}");
            return;
        }

        var nal = AssetDatabase.LoadAssetAtPath<NAlInfo>(MyceliumNalPath);
        if (nal == null) Debug.LogWarning($"[Mycelium] Mycelium NALInfo not found at {MyceliumNalPath}");

        var so = new SerializedObject(rules);
        var list = so.FindProperty("cellSpecies");
        int updated = 0;

        for (int s = 0; s < Specs.Length; s++)
        {
            MushroomSpec spec = Specs[s];
            ObjectInfo mushroom = AssetDatabase.LoadAssetAtPath<ObjectInfo>(spec.ObjectPath);
            if (mushroom == null)
            {
                Debug.LogWarning($"[Mycelium] mushroom ObjectInfo missing: {spec.ObjectPath}");
                continue;
            }
            if (nal != null && mushroom.NalInfo != nal)
                Debug.LogWarning($"[Mycelium] {mushroom.name} nalInfo is not {MyceliumNalPath}");

            int idx = FindSpecies(list, spec.SpeciesName);
            if (idx < 0)
            {
                idx = list.arraySize;
                list.InsertArrayElementAtIndex(idx);
            }
            WriteSpecies(list.GetArrayElementAtIndex(idx), in spec, mushroom);
            updated++;
        }

        so.ApplyModifiedPropertiesWithoutUndo();
        EditorUtility.SetDirty(rules);
        AssetDatabase.SaveAssets();
        Debug.Log($"[Mycelium] configured {updated} mycelium species, mesh={AssetDatabase.GetAssetPath(mesh)}, mat={AssetDatabase.GetAssetPath(mat)}");
    }

    private static int FindSpecies(SerializedProperty list, string name)
    {
        for (int i = 0; i < list.arraySize; i++)
            if (list.GetArrayElementAtIndex(i).FindPropertyRelative("name").stringValue == name)
                return i;
        return -1;
    }

    private static void WriteSpecies(SerializedProperty el, in MushroomSpec spec, ObjectInfo mushroom)
    {
        el.FindPropertyRelative("name").stringValue = spec.SpeciesName;
        el.FindPropertyRelative("weight").floatValue = spec.Weight;
        el.FindPropertyRelative("founderEnergy").floatValue = spec.FounderEnergy;
        el.FindPropertyRelative("color").colorValue = spec.Color;
        el.FindPropertyRelative("shape").enumValueIndex = (int)TheRavine.EntitySystem.Biosphere.CellShape.Sphere;
        el.FindPropertyRelative("fruitingBody").objectReferenceValue = mushroom;
        el.FindPropertyRelative("fruitPoolThreshold").floatValue = spec.PoolThreshold;
        el.FindPropertyRelative("minMoisture").floatValue = spec.MinMoisture;
        el.FindPropertyRelative("minSeason").floatValue = spec.MinSeason;
        el.FindPropertyRelative("minHumus").floatValue = spec.MinHumus;
        el.FindPropertyRelative("humusStarveDrain").floatValue = spec.HumusStarveDrain;
        el.FindPropertyRelative("compactionDrain").floatValue = spec.CompactionDrain;
        el.FindPropertyRelative("fireDrain").floatValue = spec.FireDrain;
        el.FindPropertyRelative("minBondsForFruit").intValue = 1;
        el.FindPropertyRelative("myceliumWeb").boolValue = true;

        var genome = el.FindPropertyRelative("genome");
        genome.arraySize = 7;
        WriteGene(genome.GetArrayElementAtIndex(0), 6, 0, 1, 0, 0f, 0.20f);
        WriteGene(genome.GetArrayElementAtIndex(1), 6, 0, 6, spec.Adhesin, 0f, 0.90f);
        WriteGene(genome.GetArrayElementAtIndex(2), 7, 1, 4, 1, 0.10f, 0f);
        WriteGene(genome.GetArrayElementAtIndex(3), 7, 0, 4, 2, 0.10f, 0f);
        WriteGene(genome.GetArrayElementAtIndex(4), 8, 0, 2, 0, 0.05f, 0f);
        WriteGene(genome.GetArrayElementAtIndex(5), 5, 0, 2, 0, spec.DivideTimer, 0f);
        WriteGene(genome.GetArrayElementAtIndex(6), 0, 0, 5, 0, spec.SporeThreshold, spec.SporeRate);
    }

    private static void WriteGene(SerializedProperty gene, int sensor, int compare, int action, int arg, float threshold, float rate)
    {
        gene.FindPropertyRelative("sensor").enumValueIndex = sensor;
        gene.FindPropertyRelative("compare").enumValueIndex = compare;
        gene.FindPropertyRelative("action").enumValueIndex = action;
        gene.FindPropertyRelative("arg").intValue = arg;
        gene.FindPropertyRelative("threshold").floatValue = threshold;
        gene.FindPropertyRelative("rate").floatValue = rate;
    }

    private static Mesh EnsureWebMesh()
    {
        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(MeshPath);
        if (existing != null) return existing;

        const int spokes = 12;
        var verts = new Vector3[spokes + 1];
        var uvs = new Vector2[spokes + 1];
        var tris = new int[spokes * 3];
        verts[0] = Vector3.zero;
        uvs[0] = new Vector2(0.5f, 0.5f);
        for (int i = 0; i < spokes; i++)
        {
            float a = (Mathf.PI * 2f * i) / spokes;
            float x = Mathf.Cos(a) * 0.5f;
            float z = Mathf.Sin(a) * 0.5f;
            verts[i + 1] = new Vector3(x, 0f, z);
            uvs[i + 1] = new Vector2(0.5f + x, 0.5f + z);
            int next = (i + 1) % spokes + 1;
            tris[i * 3] = 0;
            tris[i * 3 + 1] = next;
            tris[i * 3 + 2] = i + 1;
        }
        var mesh = new Mesh { name = "MyceliumWeb" };
        mesh.vertices = verts;
        mesh.uv = uvs;
        mesh.triangles = tris;
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        AssetDatabase.CreateAsset(mesh, MeshPath);
        return mesh;
    }

    private static Material EnsureWebMaterial()
    {
        Material existing = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (existing != null) return existing;

        Shader shader = Shader.Find(ShaderName);
        var mat = shader != null ? new Material(shader) : new Material(Shader.Find("Universal Render Pipeline/Unlit"));
        mat.name = "MyceliumWeb";
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", new Color(0.86f, 0.82f, 0.72f, 1f));
        if (mat.HasProperty("_WebAlpha")) mat.SetFloat("_WebAlpha", 0.45f);
        AssetDatabase.CreateAsset(mat, MaterialPath);
        return mat;
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        AssetDatabase.CreateFolder(path.Substring(0, slash), path.Substring(slash + 1));
    }
}
#endif
