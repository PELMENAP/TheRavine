using TheRavine.Generator;
using Unity.Collections;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

public static class LeafParticleMigration
{
    private const string Tag = "[LeafParticleMigration]";
    private const string PresetFolder = "Assets/Resources/Particles";
    private const string PresetPath = PresetFolder + "/BirchLeafPreset.asset";
    private const string LeafsPrefabPath = "Assets/Prefabs/VFX/Prikol/Leafs Particles.prefab";
    private const string BirchPrefabPath = "Assets/Prefabs/Structs/birch/BIRCH.prefab";
    private const string BirchLeavesTexturePath = "Assets/Sprites/Textures/BirchLeaves.png";

    [MenuItem("Tools/Ravine/Particles/Migrate Falling Leaves")]
    public static void Migrate()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode)
        {
            Debug.LogWarning($"{Tag} not available in play mode");
            return;
        }

        ParticlePreset preset = EnsurePreset();
        MigrateLeafsPrefab(preset);
        MigrateBirchOverride(preset);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        Debug.Log($"{Tag} falling leaves migrated to ParticleService ({PresetPath})");
    }

    private static ParticlePreset EnsurePreset()
    {
        EnsureFolder("Assets/Resources");
        EnsureFolder(PresetFolder);

        var preset = AssetDatabase.LoadAssetAtPath<ParticlePreset>(PresetPath);
        if (preset == null)
        {
            preset = ScriptableObject.CreateInstance<ParticlePreset>();
            AssetDatabase.CreateAsset(preset, PresetPath);
        }

        var texture = AssetDatabase.LoadAssetAtPath<Texture2D>(BirchLeavesTexturePath);
        preset.material = null;
        preset.texture = texture;
        preset.baseColor = new Color(0.67627156f, 0.6830191f, 0.33442098f, 1f);
        preset.alphaCutoff = 0.247f;
        preset.billboardMode = ParticleBillboardMode.WindTiltedBillboard;
        preset.seasonTintStrength = 0.65f;
        preset.windTiltStrength = 0.18f;
        preset.viewDistance = 180f;
        preset.poolCapacity = 8192;
        preset.defaultRate = 5f;
        preset.defaultMaxPerEmitter = 20;
        preset.defaultBoxSize = new Vector3(10f, 20f, 10f);
        preset.lifetimeRange = new Vector2(10f, 10f);
        preset.sizeRange = new Vector2(0.51f, 1f);
        preset.sizeOverLifetime = new AnimationCurve(
            new Keyframe(0f, 0.6583252f, 0f, 0f),
            new Keyframe(0.4376526f, 1f, 2f, 2f),
            new Keyframe(0.95944214f, 0.6312866f, 0f, 0f));
        preset.colorMin = new Color(0.676f, 0.78f, 0.30f, 1f);
        preset.colorMax = new Color(0.52f, 0.90f, 0.32f, 1f);
        preset.startRotationDeg = new Vector2(0f, 180f);
        preset.angularVelocityDeg = new Vector2(45f, 45f);
        preset.baseForce = new Vector3(0f, -1.8f, 0f);
        preset.drag = 1.5f;
        preset.windInfluence = 1.5f;
        preset.flutterStrength = 0.45f;
        preset.flutterFrequency = 1.6f;

        EditorUtility.SetDirty(preset);
        return preset;
    }

    private static void MigrateLeafsPrefab(ParticlePreset preset)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(LeafsPrefabPath);
        try
        {
            var ps = root.GetComponent<ParticleSystem>();
            var psr = root.GetComponent<ParticleSystemRenderer>();

            Vector3 boxSize = new(5f, 10f, 5f);
            float rate = 5f;
            int maxParticles = 20;

            if (ps != null)
            {
                boxSize = ps.shape.scale;
                rate = ps.emission.rateOverTime.constant;
                maxParticles = ps.main.maxParticles;
                Object.DestroyImmediate(ps);
            }
            if (psr != null) Object.DestroyImmediate(psr);

            var emitter = root.GetComponent<LeafParticleEmitter>();
            if (emitter == null) emitter = root.AddComponent<LeafParticleEmitter>();
            emitter.Configure(preset, Vector3.zero, boxSize, rate, maxParticles);

            PrefabUtility.SaveAsPrefabAsset(root, LeafsPrefabPath);
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void MigrateBirchOverride(ParticlePreset preset)
    {
        GameObject root = PrefabUtility.LoadPrefabContents(BirchPrefabPath);
        try
        {
            var emitter = root.GetComponentInChildren<LeafParticleEmitter>(true);
            if (emitter != null)
            {
                emitter.Configure(preset, Vector3.zero, new Vector3(10f, 20f, 10f), 5f, 20);
                PrefabUtility.SaveAsPrefabAsset(root, BirchPrefabPath);
            }
            else
            {
                Debug.LogWarning($"{Tag} no LeafParticleEmitter found in {BirchPrefabPath}");
            }
        }
        finally
        {
            PrefabUtility.UnloadPrefabContents(root);
        }
    }

    private static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        string name = path.Substring(slash + 1);
        AssetDatabase.CreateFolder(parent, name);
    }

    [MenuItem("Tools/Ravine/Particles/Benchmark Custom Pool (10k)")]
    public static void BenchmarkCustomPool()
    {
        const int emitters = 500;
        const int perEmitter = 20;
        const int total = emitters * perEmitter;
        const int warmup = 20;
        const int frames = 200;

        var sim = ParticleSimParams.DefaultLeaves();
        sim.ViewDistanceSq = 10000f * 10000f;
        sim.MaxSpawnPerEmitterStep = perEmitter;

        using var pool = new ParticlePool(total, in sim, emitters);
        using var windMap = new NativeArray<float2>(1, Allocator.Persistent);
        WindSampler wind = WindField.Constant(new float2(1f, 0.3f), 3f, 0f, windMap);

        for (int i = 0; i < emitters; i++)
            pool.RegisterEmitter(new float3((i % 25) * 10f, 20f, (i / 25) * 10f), new float3(10f, 20f, 10f), 20f, perEmitter);

        // Fill pool to steady state.
        for (int f = 0; f < warmup; f++) pool.Step(0.05f, f * 0.05f, float3.zero, float2.zero, in wind);

        long gcBefore = System.GC.GetAllocatedBytesForCurrentThread();
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (int f = 0; f < frames; f++)
            pool.Step(0.016f, (warmup + f) * 0.016f, float3.zero, float2.zero, in wind);
        sw.Stop();
        long gcBytes = System.GC.GetAllocatedBytesForCurrentThread() - gcBefore;

        double avgMs = sw.Elapsed.TotalMilliseconds / frames;
        Debug.Log($"{Tag} custom pool benchmark: {emitters} emitters, {pool.AliveCount} alive, {avgMs:F3} ms/frame avg over {frames} frames, GC={gcBytes} B");
    }
}
