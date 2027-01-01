using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Editor;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using UnityEditor;
using UnityEngine;

// Creates the flora expansion (2 multi-stage tree species, 4 herbs/shrubs, harvested drops, 8 crafted items),
// biome-weighted SpawnProfiles wired into MapGenerator, and CraftAttractor recipes 8-15.
// Supports optional CC0 FBX/GLB models under Assets/Meshes/Flora/<Species>/; otherwise builds compact procedural meshes.
// Rerunning leaves existing GUIDs and hand-tuned vectors/profiles/recipes intact.
public static class FloraExpansionMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Flora Expansion";
    public const string MeshFolder = "Assets/Meshes/Flora";
    public const string MaterialFolder = "Assets/Material/Flora";
    public const string MaterialPath = MaterialFolder + "/FloraVertexColor.mat";
    public const string PrefabFolder = "Assets/Prefabs/Flora";
    public const string ItemFolder = "Assets/Scripts/ScriptableData/Item/ItemInfo";
    public const string ObjectFolder = ItemPipelineValidator.DefaultInfoFolder + "/Flora";
    public const string ProfileFolder = "Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles/Flora";

    private const string Tag = "[Flora]";
    private const int MaterialStack = 20;
    private const int GearStack = 1;
    private const float MaxFootprint = MapGenerator.TerrainScale;
    private const SlotMask DefaultMask = SlotMask.Bag | SlotMask.Hotbar | SlotMask.Craft;
    private static readonly string[] ModelExtensions = { ".fbx", ".glb", ".gltf" };

    // Colors in sRGB; alpha 0 = vertex color only.
    private static readonly Color WillowBark = new(0.36f, 0.30f, 0.22f, 0f);
    private static readonly Color WillowLeaf = new(0.40f, 0.56f, 0.26f, 0f);
    private static readonly Color WillowFiberCol = new(0.62f, 0.58f, 0.38f, 0f);
    private static readonly Color JuniperBark = new(0.38f, 0.25f, 0.18f, 0f);
    private static readonly Color JuniperLeaf = new(0.18f, 0.36f, 0.24f, 0f);
    private static readonly Color JuniperWoodCol = new(0.46f, 0.28f, 0.18f, 0f);
    private static readonly Color NettleCol = new(0.24f, 0.44f, 0.19f, 0f);
    private static readonly Color PlantFiberCol = new(0.56f, 0.62f, 0.36f, 0f);
    private static readonly Color WormwoodCol = new(0.48f, 0.56f, 0.44f, 0f);
    private static readonly Color CattailStem = new(0.34f, 0.46f, 0.22f, 0f);
    private static readonly Color CattailHead = new(0.36f, 0.20f, 0.12f, 0f);
    private static readonly Color FrostSedgeCol = new(0.56f, 0.72f, 0.78f, 0f);
    private static readonly Color DeadWood = new(0.30f, 0.24f, 0.20f, 0f);
    private static readonly Color StoneCol = new(0.52f, 0.52f, 0.54f, 0f);
    private static readonly Color CloakCol = new(0.44f, 0.48f, 0.32f, 0f);
    private static readonly Color PoulticeCol = new(0.52f, 0.64f, 0.34f, 0f);
    private static readonly Color HoodCol = new(0.36f, 0.44f, 0.28f, 0f);
    private static readonly Color BootsCol = new(0.38f, 0.26f, 0.18f, 0f);
    private static readonly Color RodCol = new(0.58f, 0.70f, 0.76f, 0f);
    private static readonly Color BeaconCol = new(0.76f, 0.56f, 0.30f, 0f);
    private static readonly Color BinocularCol = new(0.40f, 0.46f, 0.52f, 0f);
    private static readonly Color BarometerCol = new(0.76f, 0.72f, 0.62f, 0f);

    // Verified zero-overlap material vectors (hardness, binding, energy, conductivity, bioactivity, mass).
    private static readonly MaterialVector WillowFiberVec = new(0.10f, 0.94f, 0.18f, 0.06f, 0.14f, 0.38f);
    private static readonly MaterialVector JuniperWoodVec = new(0.84f, 0.22f, 0.32f, 0.08f, 0.16f, 0.88f);
    private static readonly MaterialVector JuniperNeedleVec = new(0.06f, 0.18f, 0.34f, 0.10f, 0.92f, 0.12f);
    private static readonly MaterialVector PlantFiberVec = new(0.12f, 0.92f, 0.14f, 0.08f, 0.18f, 0.12f);
    private static readonly MaterialVector WormwoodVec = new(0.08f, 0.14f, 0.42f, 0.12f, 0.96f, 0.16f);
    private static readonly MaterialVector CattailVec = new(0.14f, 0.62f, 0.74f, 0.10f, 0.30f, 0.28f);
    private static readonly MaterialVector FrostSedgeVec = new(0.14f, 0.16f, 0.12f, 0.96f, 0.18f, 0.14f);

    private struct ItemSpec
    {
        public string Id, Title, Description;
        public int Stack;
        public float Weight, YieldMul, FlameSeconds;
        public bool IsFood, IsCrafted, CanBurn, EmitsWhenHeld, Placeable;
        public FoodKind FoodKind;
        public WoodKind WoodKind;
        public SlotMask Mask;
        public CollisionKind Collision;
        public float CollisionRadius, CollisionHeight;
        public MaterialVector Material;
        public bool IsMaterial;
        public float ColdDrainMul, DamageMitigation, ToxinMul, CompactionSpeedMul, WearPerHit, WearPerColdTick;
        public int UiUnlockElement;
        public float CameraDistanceDelta, CameraFovDelta;
    }

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.ItemDatabases.Length != 1 || db.Registries.Length != 1 || db.Generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one DataItems, one ObjectInfoRegistry and one MapGenerator, found {db.ItemDatabases.Length}, {db.Registries.Length} and {db.Generators.Length}");
            return;
        }

        EnsureFolders();
        Material floraMat = LoadFloraMaterial();
        Material itemMat = ItemModelAssets.SharedMaterial();
        MapGenerator generator = db.Generators[0];

        // Harvested material drops
        ObjectInfo willowFiber = WriteEntry(db, new ItemSpec
        {
            Id = "WillowFiber", Title = "Willow fiber", Description = "Flexible stripped bark fibers from a damp-bank tree. High binding strength.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.5f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = WillowFiberVec
        }, BuildBundleMesh("WillowFiber", WillowFiberCol, 0.45f, 0.16f), floraMat);

        ObjectInfo juniperWood = WriteEntry(db, new ItemSpec
        {
            Id = "JuniperWood", Title = "Juniper wood", Description = "Dense upland wood that resists splintering and carries real weight.",
            Stack = MaterialStack, Weight = 1.0f, YieldMul = 1.1f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = JuniperWoodVec
        }, BuildBundleMesh("JuniperWood", JuniperWoodCol, 0.55f, 0.20f), floraMat);

        ObjectInfo juniperNeedle = WriteEntry(db, new ItemSpec
        {
            Id = "JuniperNeedle", Title = "Juniper needles", Description = "Aromatic evergreen needles rich in bioactivity.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.4f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = JuniperNeedleVec
        }, BuildHerbMesh("JuniperNeedle", JuniperLeaf, JuniperBark, 0.35f, 0.25f, 3), floraMat);

        ObjectInfo plantFiber = WriteEntry(db, new ItemSpec
        {
            Id = "PlantFiber", Title = "Plant fiber", Description = "Tough retted fibers pulled from nettle stalks. A plant alternative to beetle thread.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.4f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = PlantFiberVec
        }, BuildBundleMesh("PlantFiber", PlantFiberCol, 0.42f, 0.14f), floraMat);

        // 2 multi-stage tree species (Sapling / Adult / Dead / Stump)
        BuildTreeSpecies(db, generator, "Willow", floraMat, willowFiber, null,
            new DensityMaskAuthoring { heightMin = 0.0f, heightMax = 0.28f, tempMin = 0.25f, tempMax = 0.85f, moistMin = 0.62f, moistMax = 1.0f, noiseScale = 0.02f, noiseThreshold = 0.48f, noiseWeight = 0.55f },
            density: 18f, minDistance: 6, willow: true);

        BuildTreeSpecies(db, generator, "Juniper", floraMat, juniperWood, juniperNeedle,
            new DensityMaskAuthoring { heightMin = 0.48f, heightMax = 0.98f, tempMin = 0.0f, tempMax = 0.65f, moistMin = 0.0f, moistMax = 0.45f, noiseScale = 0.02f, noiseThreshold = 0.48f, noiseWeight = 0.55f },
            density: 16f, minDistance: 6, willow: false);

        // 4 herbs / shrubs (< 120 tris each)
        ObjectInfo nettle = WriteEntry(db, new ItemSpec
        {
            Id = "Nettle", Title = "Nettle", Description = "Stinging herb of moist edges. Yields tough plant fiber.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.4f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = PlantFiberVec
        }, TryImportFlora("Nettle") ?? BuildHerbMesh("Nettle", NettleCol, WillowBark, 0.65f, 0.72f, 4), floraMat);
        BranchMenu.EnsureGather(Tag, AssetDatabase.GetAssetPath(nettle), plantFiber);
        AddSpawnProfile(generator, "Nettle", nettle, SpawnLayer.Vegetation, 28f, 3f,
            new DensityMaskAuthoring { heightMin = 0.04f, heightMax = 0.55f, tempMin = 0.20f, tempMax = 0.80f, moistMin = 0.52f, moistMax = 0.95f, noiseScale = 0.03f, noiseThreshold = 0.42f, noiseWeight = 0.5f });

        ObjectInfo wormwood = WriteEntry(db, new ItemSpec
        {
            Id = "Wormwood", Title = "Wormwood", Description = "Bitter silver-green herb of dry stony slopes with strong bioactivity.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.4f, CanBurn = true, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = WormwoodVec
        }, TryImportFlora("Wormwood") ?? BuildHerbMesh("Wormwood", WormwoodCol, JuniperBark, 0.55f, 0.62f, 4), floraMat);
        AddSpawnProfile(generator, "Wormwood", wormwood, SpawnLayer.Vegetation, 24f, 3f,
            new DensityMaskAuthoring { heightMin = 0.25f, heightMax = 0.85f, tempMin = 0.25f, tempMax = 0.85f, moistMin = 0.0f, moistMax = 0.42f, noiseScale = 0.03f, noiseThreshold = 0.44f, noiseWeight = 0.5f });

        ObjectInfo cattail = WriteEntry(db, new ItemSpec
        {
            Id = "Cattail", Title = "Cattail", Description = "Shore reed with a fibrous stalk that burns dry and an edible root in lean times.",
            Stack = MaterialStack, Weight = 0.8f, YieldMul = 0.6f, CanBurn = true, IsFood = true, FoodKind = FoodKind.Plant, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = CattailVec
        }, TryImportFlora("Cattail") ?? BuildCattailMesh("Cattail"), floraMat);
        AddSpawnProfile(generator, "Cattail", cattail, SpawnLayer.Vegetation, 30f, 3f,
            new DensityMaskAuthoring { heightMin = -0.02f, heightMax = 0.20f, tempMin = 0.20f, tempMax = 0.85f, moistMin = 0.68f, moistMax = 1.0f, noiseScale = 0.03f, noiseThreshold = 0.40f, noiseWeight = 0.5f });

        ObjectInfo frostSedge = WriteEntry(db, new ItemSpec
        {
            Id = "FrostSedge", Title = "Frost sedge", Description = "Cold-season sedge with pale conductive blades. Wilts rapidly in winter.",
            Stack = MaterialStack, Weight = 0.5f, YieldMul = 0.2f, CanBurn = true, IsFood = true, FoodKind = FoodKind.Plant, Placeable = true, Mask = DefaultMask,
            IsMaterial = true, Material = FrostSedgeVec
        }, TryImportFlora("FrostSedge") ?? BuildHerbMesh("FrostSedge", FrostSedgeCol, StoneCol, 0.50f, 0.58f, 3), floraMat);
        AddSpawnProfile(generator, "FrostSedge", frostSedge, SpawnLayer.Vegetation, 22f, 3f,
            new DensityMaskAuthoring { heightMin = 0.30f, heightMax = 0.92f, tempMin = 0.0f, tempMax = 0.45f, moistMin = 0.15f, moistMax = 0.75f, noiseScale = 0.03f, noiseThreshold = 0.42f, noiseWeight = 0.5f });

        // 8 crafted items (recipes 8-15)
        ObjectInfo cloak = WriteEntry(db, new ItemSpec
        {
            Id = "ThreadCloak", Title = "Thread cloak", Description = "Heavy woven fiber cloak weighted to hold against cold wind.",
            Stack = GearStack, Weight = 2.0f, YieldMul = 1f, CanBurn = true, IsCrafted = true, Placeable = true, Mask = DefaultMask | SlotMask.Chest,
            ColdDrainMul = 0.72f, DamageMitigation = 0.85f, WearPerHit = 0.03f, WearPerColdTick = 0.002f, UiUnlockElement = -1
        }, BuildGarmentMesh("ThreadCloak", CloakCol, 0.70f, 0.95f, 0.22f), itemMat);

        ObjectInfo poultice = WriteEntry(db, new ItemSpec
        {
            Id = "HerbalPoultice", Title = "Herbal poultice", Description = "Warm bitter mash that eases sickness when prepared well; flawed mixes may poison.",
            Stack = 8, Weight = 1.0f, YieldMul = 0.8f, IsFood = true, FoodKind = FoodKind.Plant, IsCrafted = true, Placeable = true, Mask = DefaultMask,
            UiUnlockElement = -1
        }, BuildBundleMesh("HerbalPoultice", PoulticeCol, 0.36f, 0.18f), itemMat);

        ObjectInfo hood = WriteEntry(db, new ItemSpec
        {
            Id = "FiberHood", Title = "Fiber hood", Description = "Soft woven hood lined with aromatic needles.",
            Stack = GearStack, Weight = 1.2f, YieldMul = 1f, CanBurn = true, IsCrafted = true, Placeable = true, Mask = DefaultMask | SlotMask.Head,
            ColdDrainMul = 0.85f, ToxinMul = 0.80f, WearPerColdTick = 0.002f, UiUnlockElement = -1
        }, BuildGarmentMesh("FiberHood", HoodCol, 0.46f, 0.44f, 0.40f), itemMat);

        ObjectInfo boots = WriteEntry(db, new ItemSpec
        {
            Id = "WovenBoots", Title = "Woven boots", Description = "Hardened wooden soles lashed with flexible fiber.",
            Stack = GearStack, Weight = 1.8f, YieldMul = 1f, CanBurn = true, IsCrafted = true, Placeable = true, Mask = DefaultMask | SlotMask.Boots,
            ColdDrainMul = 0.90f, DamageMitigation = 0.92f, CompactionSpeedMul = 0.70f, WearPerHit = 0.02f, UiUnlockElement = -1
        }, BuildGarmentMesh("WovenBoots", BootsCol, 0.56f, 0.36f, 0.34f), itemMat);

        ObjectInfo lightningRod = WriteEntry(db, new ItemSpec
        {
            Id = "LightningRod", Title = "Lightning rod", Description = "Tall conductive mast that draws storm strikes away from flammable roofs.",
            Stack = 4, Weight = 2.0f, YieldMul = 1f, CanBurn = false, IsCrafted = true, Placeable = true, Mask = DefaultMask,
            Collision = CollisionKind.Cylinder, CollisionRadius = 0.18f, CollisionHeight = 2.4f,
            Material = new MaterialVector(0.46f, 0.10f, 0.07f, 0.60f, 0.11f, 0.44f), UiUnlockElement = -1
        }, BuildRodMesh("LightningRod", RodCol, StoneCol, 2.2f), itemMat);

        ObjectInfo smokeBeacon = WriteEntry(db, new ItemSpec
        {
            Id = "SmokeBeacon", Title = "Smoke beacon", Description = "Slow-burning conductive brazier that marks a camp for creatures nearby.",
            Stack = 4, Weight = 2.0f, YieldMul = 1f, CanBurn = true, EmitsWhenHeld = true, FlameSeconds = 240f, IsCrafted = true, Placeable = true, Mask = DefaultMask,
            Collision = CollisionKind.Cylinder, CollisionRadius = 0.32f, CollisionHeight = 0.9f, UiUnlockElement = -1
        }, BuildRodMesh("SmokeBeacon", BeaconCol, StoneCol, 0.9f), itemMat);
        ThingTool.WriteHeld(smokeBeacon, 1f, 0f, 240f);

        ObjectInfo binoculars = WriteEntry(db, new ItemSpec
        {
            Id = "FieldBinoculars", Title = "Field binoculars", Description = "Heavy paired tubes of dark wood, stone, and conductive sedge fibers.",
            Stack = GearStack, Weight = 2.5f, YieldMul = 1f, CanBurn = false, IsCrafted = true, Placeable = true, Mask = DefaultMask | SlotMask.Artifact,
            CameraDistanceDelta = 10f, CameraFovDelta = -10f, UiUnlockElement = -1
        }, TryImportArtifact("FieldBinoculars") ?? BuildGarmentMesh("FieldBinoculars", BinocularCol, 0.48f, 0.22f, 0.34f), itemMat);

        ObjectInfo barometer = WriteEntry(db, new ItemSpec
        {
            Id = "BoneBarometer", Title = "Bone barometer", Description = "Delicate instrument reacting to dampness, chill, and storm charge.",
            Stack = GearStack, Weight = 1.5f, YieldMul = 1f, CanBurn = false, IsCrafted = true, Placeable = true, Mask = DefaultMask | SlotMask.Artifact,
            UiUnlockElement = (int)TheRavine.Base.UiElement.WeatherIndicator
        }, TryImportArtifact("BoneBarometer") ?? BuildGarmentMesh("BoneBarometer", BarometerCol, 0.34f, 0.42f, 0.22f), itemMat);

        // CraftAttractor recipes 8-15 (verified zero overlap against recipes 0-7 and each other)
        ThingTool.WriteAttractor(8, cloak, new MaterialVector(0.38f, 0.63f, 0.12f, 0.06f, 0.09f, 0.55f), new MaterialVector(1f, 3f, 1f, 0f, 1f, 3f), 0.11f, 2.0f, 1);
        ThingTool.WriteSalvage(cloak, willowFiber, 1);

        ThingTool.WriteAttractor(9, poultice, new MaterialVector(0.18f, 0.26f, 0.75f, 0.09f, 0.77f, 0.20f), new MaterialVector(1f, 1f, 3f, 0f, 3f, 1f), 0.11f, 1.0f, 4);
        ThingTool.WriteSalvage(poultice, wormwood, 1);

        ThingTool.WriteAttractor(10, hood, new MaterialVector(0.10f, 0.62f, 0.22f, 0.09f, 0.48f, 0.12f), new MaterialVector(1f, 3f, 1f, 0f, 3f, 1f), 0.10f, 1.2f, 1);
        ThingTool.WriteSalvage(hood, plantFiber, 1);

        ThingTool.WriteAttractor(11, boots, new MaterialVector(0.59f, 0.46f, 0.27f, 0.07f, 0.15f, 0.71f), new MaterialVector(3f, 3f, 1f, 0f, 1f, 1f), 0.10f, 1.8f, 1);
        ThingTool.WriteSalvage(boots, willowFiber, 1);

        ThingTool.WriteAttractor(12, lightningRod, new MaterialVector(0.46f, 0.10f, 0.07f, 0.60f, 0.11f, 0.44f), new MaterialVector(3f, 1f, 1f, 3f, 0f, 2f), 0.10f, 2.5f, 1);
        ObjectInfo chunk = CraftMenu.Find(db, CraftMenu.ChunkId);
        if (chunk != null) ThingTool.WriteSalvage(lightningRod, chunk, 1);

        ThingTool.WriteAttractor(13, smokeBeacon, new MaterialVector(0.24f, 0.29f, 0.50f, 0.71f, 0.21f, 0.18f), new MaterialVector(1f, 1f, 3f, 3f, 1f, 1f), 0.11f, 2.0f, 1);
        ThingTool.WriteSalvage(smokeBeacon, cattail, 1);

        ThingTool.WriteAttractor(14, binoculars, new MaterialVector(0.57f, 0.13f, 0.14f, 0.45f, 0.12f, 0.57f), new MaterialVector(3f, 1f, 1f, 3f, 1f, 3f), 0.10f, 2.5f, 1);
        ThingTool.WriteSalvage(binoculars, juniperWood, 1);

        ThingTool.WriteAttractor(15, barometer, new MaterialVector(0.12f, 0.15f, 0.24f, 0.62f, 0.49f, 0.15f), new MaterialVector(1f, 1f, 1f, 3f, 3f, 1f), 0.11f, 1.5f, 1);
        ThingTool.WriteSalvage(barometer, frostSedge, 1);

        AssetDatabase.SaveAssets();
        db.Registries[0].Rebuild();
        ItemPipelineValidator.Run(false);
        Debug.Log($"{Tag} flora expansion and recipes 8-15 are ready");
    }

    private static void BuildTreeSpecies(ItemPipelineValidator.Database db, MapGenerator generator, string species, Material mat,
        ObjectInfo primaryDrop, ObjectInfo secondaryDrop, DensityMaskAuthoring mask, float density, int minDistance, bool willow)
    {
        Color bark = willow ? WillowBark : JuniperBark;
        Color leaf = willow ? WillowLeaf : JuniperLeaf;
        MaterialVector woodVec = willow ? WillowFiberVec : JuniperWoodVec;

        ObjectInfo stump = WriteWorldOnly(db, species + "Stump", BehaviourType.NAL, WoodKind.Dead, true, woodVec,
            BuildStumpMesh(species + "Stump", bark, 0.85f, 0.48f), mat, 0.45f, 0.9f, 120f);
        ObjectInfo dead = WriteWorldOnly(db, "Dead" + species, BehaviourType.NAL, WoodKind.Dead, true, woodVec,
            BuildDeadTreeMesh("Dead" + species, DeadWood, 3.8f, 0.34f), mat, 0.35f, 3.8f, 60f);
        ObjectInfo adult = WriteWorldOnly(db, species, BehaviourType.GROW, WoodKind.Living, true, woodVec,
            TryImportFlora(species) ?? BuildTreeMesh(species, bark, leaf, willow), mat, 0.55f, willow ? 4.4f : 4.8f);
        ObjectInfo sapling = WriteWorldOnly(db, species + "Sapling", BehaviourType.GROW, WoodKind.Living, true, woodVec,
            BuildTreeMesh(species + "Sapling", bark, leaf, willow, 0.42f), mat, 0.25f, 1.8f);

        SetEvolution(sapling, adult);
        SetEvolution(adult, dead);
        BranchMenu.EnsureGather(Tag, AssetDatabase.GetAssetPath(adult), primaryDrop);
        BranchMenu.EnsureGather(Tag, AssetDatabase.GetAssetPath(dead), primaryDrop);

        string patternPath = $"{ObjectFolder}/{species}DeadPattern.asset";
        bool createdPattern = false;
        SpreadPattern pattern = SolidBlockTool.LoadOrCreateAsset<SpreadPattern>(patternPath, ref createdPattern);
        if (createdPattern)
        {
            pattern.main = stump;
            pattern.factor = 1;
            EditorUtility.SetDirty(pattern);
        }
        BranchMenu.EnsureCopies(Tag, patternPath, primaryDrop, 3);
        if (secondaryDrop != null) BranchMenu.EnsureCopies(Tag, patternPath, secondaryDrop, 2);

        var deadSo = new SerializedObject(dead);
        deadSo.FindProperty("onDeathPattern").objectReferenceValue = pattern;
        SolidBlockTool.Commit(deadSo, dead);

        AddSpawnProfile(generator, species, adult, SpawnLayer.Vegetation, density, minDistance, mask);
        var saplingMask = mask;
        saplingMask.noiseThreshold = Mathf.Min(0.9f, mask.noiseThreshold + 0.08f);
        AddSpawnProfile(generator, species + "Sapling", sapling, SpawnLayer.Vegetation, density * 0.45f, Mathf.Max(3, minDistance - 2), saplingMask);
    }

    private static void SetEvolution(ObjectInfo from, ObjectInfo to)
    {
        if (from.EvolutionStep == to) return;
        from.EditorAssignEvolution(to);
        EditorUtility.SetDirty(from);
    }

    private static void AddSpawnProfile(MapGenerator generator, string name, ObjectInfo info, SpawnLayer layer, float density, float minDistance, DensityMaskAuthoring mask)
    {
        string path = $"{ProfileFolder}/{name}SpawnProfile.asset";
        bool created = false;
        ObjectSpawnProfileSO profile = SolidBlockTool.LoadOrCreateAsset<ObjectSpawnProfileSO>(path, ref created);
        if (created)
        {
            profile.layer = layer;
            profile.density = density;
            profile.minDistance = minDistance;
            profile.mask = mask;
            profile.clusters = new ClusterSettingsAuthoring { useClusters = true, clusterCount = 4, clusterSize = 6, clusterRadius = 0.25f };
            profile.objectInfo = info;
            EditorUtility.SetDirty(profile);
        }

        ObjectSpawnProfileSO[] existing = generator.Settings?.spawnProfiles;
        if (existing == null || Array.IndexOf(existing, profile) < 0)
            ItemPipelineValidator.AddToGenerator(generator, profile);
    }

    private static ObjectInfo WriteWorldOnly(ItemPipelineValidator.Database db, string name, BehaviourType behaviour, WoodKind wood,
        bool burn, MaterialVector material, Mesh mesh, Material mat, float radius, float height, float decaySeconds = 0f)
    {
        GameObject prefab = EnsurePrefab(name, mesh, mat);
        bool changed = false;
        ObjectInfo info = AssetDatabase.LoadAssetAtPath<ObjectInfo>($"{ObjectFolder}/{name}.asset")
            ?? SolidBlockTool.LoadOrCreateAsset<ObjectInfo>($"{ObjectFolder}/{name}.asset", ref changed);
        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Static;
        so.FindProperty("behaviourType").enumValueIndex = (int)behaviour;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        so.FindProperty("levels").intValue = 1;
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("decaySeconds").floatValue = decaySeconds;
        so.FindProperty("objectCanBurn").boolValue = burn;
        so.FindProperty("woodKind").enumValueIndex = (int)wood;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Cylinder;
        so.FindProperty("collisionRadius").floatValue = radius;
        so.FindProperty("collisionHeight").floatValue = height;
        SolidBlockTool.Commit(so, info);
        ThingTool.WriteMaterial(info, in material);

        ObjectInfoRegistry registry = db.Registries[0];
        if (!registry.objectInfos.Contains(info)) ItemPipelineValidator.AddToRegistry(registry, info);
        if (info.Id == ObjectInfoRegistry.NoneId) registry.EditorAssignMissingIds();
        return info;
    }

    private static ObjectInfo WriteEntry(ItemPipelineValidator.Database db, ItemSpec spec, Mesh mesh, Material mat)
    {
        GameObject prefab = EnsurePrefab(spec.Id, mesh, mat);
        bool changed = false;
        InventoryItemInfo item = SolidBlockTool.FindItem(db, spec.Id)
            ?? SolidBlockTool.LoadOrCreateAsset<InventoryItemInfo>($"{ItemFolder}/{spec.Id}.asset", ref changed);

        bool missingIcon = item.spriteIcon == null || ItemPipelineStubs.IsStub(item.spriteIcon);
        bool missingInfo = item.infoSprite == null || ItemPipelineStubs.IsStub(item.infoSprite);
        Sprite icon = missingIcon || missingInfo ? ItemIconBaker.Bake(spec.Id, prefab) : null;

        var itemSo = new SerializedObject(item);
        itemSo.FindProperty("_id").stringValue = spec.Id;
        itemSo.FindProperty("_isPlaceable").boolValue = spec.Placeable;
        itemSo.FindProperty("_maxItemsInInventorySlot").intValue = spec.Stack;
        itemSo.FindProperty("_prefab").objectReferenceValue = prefab;
        itemSo.FindProperty("_slotMask").intValue = (int)spec.Mask;
        SolidBlockTool.SetIfEmpty(itemSo.FindProperty("_title"), spec.Title);
        SolidBlockTool.SetIfEmpty(itemSo.FindProperty("_description"), spec.Description);
        if (missingIcon && icon != null) itemSo.FindProperty("_spriteIcon").objectReferenceValue = icon;
        if (missingInfo && icon != null) itemSo.FindProperty("_infoSprite").objectReferenceValue = icon;
        SolidBlockTool.Commit(itemSo, item);

        ObjectInfo info = SolidBlockTool.FindInfo(db, item)
            ?? SolidBlockTool.LoadOrCreateAsset<ObjectInfo>($"{ObjectFolder}/{spec.Id}.asset", ref changed);
        var infoSo = new SerializedObject(info);
        infoSo.FindProperty("objectPrefab").objectReferenceValue = prefab;
        infoSo.FindProperty("inventoryItemInfo").objectReferenceValue = item;
        infoSo.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Interactable;
        infoSo.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        infoSo.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Surface2D;
        infoSo.FindProperty("levels").intValue = 1;
        infoSo.FindProperty("defaultAmount").intValue = 1;
        infoSo.FindProperty("objectCanBurn").boolValue = spec.CanBurn;
        infoSo.FindProperty("isFood").boolValue = spec.IsFood;
        infoSo.FindProperty("foodKind").enumValueIndex = (int)spec.FoodKind;
        infoSo.FindProperty("isCrafted").boolValue = spec.IsCrafted;
        infoSo.FindProperty("weight").floatValue = spec.Weight;
        infoSo.FindProperty("yieldMul").floatValue = spec.YieldMul > 0f ? spec.YieldMul : 1f;
        infoSo.FindProperty("emitsWhenHeld").boolValue = spec.EmitsWhenHeld;
        infoSo.FindProperty("flameSeconds").floatValue = spec.FlameSeconds;
        infoSo.FindProperty("collisionKind").enumValueIndex = (int)spec.Collision;
        if (spec.Collision == CollisionKind.Cylinder)
        {
            infoSo.FindProperty("collisionRadius").floatValue = spec.CollisionRadius;
            infoSo.FindProperty("collisionHeight").floatValue = spec.CollisionHeight;
        }
        infoSo.FindProperty("coldDrainMul").floatValue = spec.ColdDrainMul > 0f ? spec.ColdDrainMul : 1f;
        infoSo.FindProperty("damageMitigation").floatValue = spec.DamageMitigation > 0f ? spec.DamageMitigation : 1f;
        infoSo.FindProperty("toxinMul").floatValue = spec.ToxinMul > 0f ? spec.ToxinMul : 1f;
        infoSo.FindProperty("compactionSpeedMul").floatValue = spec.CompactionSpeedMul > 0f ? spec.CompactionSpeedMul : 1f;
        infoSo.FindProperty("wearPerHit").floatValue = spec.WearPerHit;
        infoSo.FindProperty("wearPerColdTick").floatValue = spec.WearPerColdTick;
        infoSo.FindProperty("uiUnlockElement").intValue = spec.UiUnlockElement >= 0 ? spec.UiUnlockElement : -1;
        infoSo.FindProperty("cameraDistanceDelta").floatValue = spec.CameraDistanceDelta;
        infoSo.FindProperty("cameraFovDelta").floatValue = spec.CameraFovDelta;
        SolidBlockTool.Commit(infoSo, info);
        if (spec.IsMaterial || spec.Material.conductivity > 0f) ThingTool.WriteMaterial(info, in spec.Material);

        DataItems items = db.ItemDatabases[0];
        ObjectInfoRegistry registry = db.Registries[0];
        if (!items.data.Contains(item)) ItemPipelineValidator.AddToItemDatabase(items, item);
        if (!registry.objectInfos.Contains(info)) ItemPipelineValidator.AddToRegistry(registry, info);
        if (info.Id == ObjectInfoRegistry.NoneId) registry.EditorAssignMissingIds();
        return info;
    }

    private static GameObject EnsurePrefab(string id, Mesh mesh, Material material)
    {
        string path = $"{PrefabFolder}/{id}.prefab";
        var existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        if (existing != null)
        {
            GameObject contents = PrefabUtility.LoadPrefabContents(path);
            try
            {
                Transform view = contents.transform.Find("View") ?? contents.transform;
                var filter = view.GetComponent<MeshFilter>() ?? view.gameObject.AddComponent<MeshFilter>();
                var renderer = view.GetComponent<MeshRenderer>() ?? view.gameObject.AddComponent<MeshRenderer>();
                if (filter.sharedMesh != mesh || renderer.sharedMaterial != material)
                {
                    filter.sharedMesh = mesh;
                    renderer.sharedMaterial = material;
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
            }
            finally { PrefabUtility.UnloadPrefabContents(contents); }
            return AssetDatabase.LoadAssetAtPath<GameObject>(path);
        }

        var root = new GameObject(id);
        var child = new GameObject("View");
        child.transform.SetParent(root.transform, false);
        child.AddComponent<MeshFilter>().sharedMesh = mesh;
        child.AddComponent<MeshRenderer>().sharedMaterial = material;
        GameObject saved = PrefabUtility.SaveAsPrefabAsset(root, path);
        UnityEngine.Object.DestroyImmediate(root);
        return saved;
    }

    private static Material LoadFloraMaterial()
    {
        var existing = AssetDatabase.LoadAssetAtPath<Material>(MaterialPath);
        if (existing != null) return existing;
        Shader shader = Shader.Find(RemainsMenu.ShaderName);
        if (shader == null) throw new InvalidOperationException(RemainsMenu.ShaderName);
        var mat = new Material(shader);
        mat.SetFloat("_Gloss", 0f);
        mat.SetFloat("_Cull", (float)UnityEngine.Rendering.CullMode.Off);
        AssetDatabase.CreateAsset(mat, MaterialPath);
        return mat;
    }

    private static Mesh SaveMesh(string name, Mesh built)
    {
        built.name = name;
        string path = $"{MeshFolder}/{name}.mesh";
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing == null)
        {
            AssetDatabase.CreateAsset(built, path);
            return built;
        }
        EditorUtility.CopySerialized(built, existing);
        EditorUtility.SetDirty(existing);
        UnityEngine.Object.DestroyImmediate(built);
        return existing;
    }

    private static Mesh TryImportArtifact(string name)
        => TryImportFromFolder($"{ItemModelAssets.MeshFolder}/Artifacts/{name}", name);

    private static Mesh TryImportFlora(string species)
        => TryImportFromFolder($"{MeshFolder}/{species}", species);

    private static Mesh TryImportFromFolder(string folder, string outputName)
    {
        if (!AssetDatabase.IsValidFolder(folder)) return null;
        string[] files = Directory.GetFiles(folder);
        Array.Sort(files, StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < files.Length; i++)
        {
            if (Array.IndexOf(ModelExtensions, Path.GetExtension(files[i]).ToLowerInvariant()) < 0) continue;
            string assetPath = files[i].Replace('\\', '/');
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(assetPath);
            for (int a = 0; a < assets.Length; a++)
            {
                if (assets[a] is not Mesh src || src.vertexCount == 0) continue;
                var copy = UnityEngine.Object.Instantiate(src);
                Vector3[] verts = copy.vertices;
                Bounds b = new(verts[0], Vector3.zero);
                for (int v = 1; v < verts.Length; v++) b.Encapsulate(verts[v]);
                float span = Mathf.Max(b.size.x, b.size.z);
                float scale = span > 1e-4f ? Mathf.Min(1f, MaxFootprint / span) : 1f;
                Vector3 shift = new(-b.center.x, -b.min.y, -b.center.z);
                for (int v = 0; v < verts.Length; v++) verts[v] = (verts[v] + shift) * scale;
                copy.vertices = verts;
                if (copy.colors == null || copy.colors.Length != copy.vertexCount)
                {
                    var colors = new Color[copy.vertexCount];
                    Array.Fill(colors, ToSpace(WillowLeaf));
                    copy.colors = colors;
                }
                copy.RecalculateNormals();
                copy.RecalculateBounds();
                return SaveMesh(outputName, copy);
            }
        }
        return null;
    }

    private static Mesh BuildTreeMesh(string name, Color bark, Color leaf, bool willow, float scale = 1f)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddCylinder(verts, cols, tris, Vector3.zero, (willow ? 0.36f : 0.30f) * scale, (willow ? 0.18f : 0.12f) * scale, (willow ? 2.6f : 3.2f) * scale, 6, bark);
        if (willow)
        {
            // Drooping low-poly canopy curtains
            AddCone(verts, cols, tris, new Vector3(0f, 1.55f * scale, 0f), 1.45f * scale, 2.5f * scale, 7, leaf);
            AddCone(verts, cols, tris, new Vector3(0.45f * scale, 1.35f * scale, 0.35f * scale), 0.95f * scale, 1.9f * scale, 6, leaf);
            AddCone(verts, cols, tris, new Vector3(-0.45f * scale, 1.30f * scale, -0.35f * scale), 0.95f * scale, 1.8f * scale, 6, leaf);
        }
        else
        {
            // Layered narrow evergreen juniper tiers
            for (int t = 0; t < 3; t++)
                AddCone(verts, cols, tris, new Vector3(0f, (1.1f + t * 0.95f) * scale, 0f), (1.05f - t * 0.24f) * scale, 1.65f * scale, 6, leaf);
        }
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildDeadTreeMesh(string name, Color wood, float length, float radius)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddCylinder(verts, cols, tris, Vector3.zero, radius, radius * 0.55f, length, 6, wood);
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildStumpMesh(string name, Color bark, float radius, float height)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddCylinder(verts, cols, tris, Vector3.zero, radius, radius * 0.8f, height, 6, bark);
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildHerbMesh(string name, Color leaf, Color stem, float width, float height, int blades)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        for (int i = 0; i < blades; i++)
        {
            float a = i * Mathf.PI / blades;
            Vector3 side = new(Mathf.Cos(a) * width * 0.5f, 0f, Mathf.Sin(a) * width * 0.5f);
            AddCard(verts, cols, tris, -side, side, Vector3.up * height, stem, leaf);
        }
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildCattailMesh(string name)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        for (int i = 0; i < 3; i++)
        {
            float a = i * 2.094f;
            Vector3 basePos = new(Mathf.Cos(a) * 0.14f, 0f, Mathf.Sin(a) * 0.14f);
            AddCylinder(verts, cols, tris, basePos, 0.03f, 0.02f, 1.0f, 4, CattailStem);
            AddCylinder(verts, cols, tris, basePos + Vector3.up * 0.68f, 0.06f, 0.055f, 0.28f, 5, CattailHead);
        }
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildBundleMesh(string name, Color color, float length, float thickness)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddBox(verts, cols, tris, new Vector3(0f, thickness * 0.5f, 0f), new Vector3(length, thickness, thickness), color);
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildGarmentMesh(string name, Color color, float sx, float sy, float sz)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddBox(verts, cols, tris, new Vector3(0f, sy * 0.5f, 0f), new Vector3(sx, sy, sz), color);
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh BuildRodMesh(string name, Color shaft, Color baseColor, float height)
    {
        var verts = new List<Vector3>();
        var cols = new List<Color>();
        var tris = new List<int>();
        AddCylinder(verts, cols, tris, Vector3.zero, 0.28f, 0.22f, 0.22f, 6, baseColor);
        AddCylinder(verts, cols, tris, Vector3.up * 0.22f, 0.07f, 0.03f, height - 0.22f, 6, shaft);
        return MakeMesh(name, verts, cols, tris);
    }

    private static Mesh MakeMesh(string name, List<Vector3> verts, List<Color> cols, List<int> tris)
    {
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetColors(cols);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return SaveMesh(name, mesh);
    }

    private static void AddCard(List<Vector3> v, List<Color> c, List<int> t, Vector3 left, Vector3 right, Vector3 up, Color bottom, Color top)
    {
        int i = v.Count;
        v.Add(left); c.Add(ToSpace(bottom));
        v.Add(right); c.Add(ToSpace(bottom));
        v.Add(right + up); c.Add(ToSpace(top));
        v.Add(left + up); c.Add(ToSpace(top));
        t.Add(i); t.Add(i + 2); t.Add(i + 1);
        t.Add(i); t.Add(i + 3); t.Add(i + 2);
    }

    private static void AddCylinder(List<Vector3> v, List<Color> c, List<int> t, Vector3 origin, float r0, float r1, float h, int sides, Color col)
    {
        Color cc = ToSpace(col);
        int bStart = v.Count;
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            v.Add(origin + new Vector3(Mathf.Cos(a) * r0, 0f, Mathf.Sin(a) * r0)); c.Add(cc);
            v.Add(origin + new Vector3(Mathf.Cos(a) * r1, h, Mathf.Sin(a) * r1)); c.Add(cc);
        }
        int topCenter = v.Count;
        v.Add(origin + Vector3.up * h); c.Add(cc);
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            int a = bStart + i * 2, b = a + 1, d = bStart + next * 2, e = d + 1;
            t.Add(a); t.Add(b); t.Add(d);
            t.Add(b); t.Add(e); t.Add(d);
            t.Add(topCenter); t.Add(e); t.Add(b);
        }
    }

    private static void AddCone(List<Vector3> v, List<Color> c, List<int> t, Vector3 origin, float radius, float h, int sides, Color col)
    {
        Color cc = ToSpace(col);
        int baseStart = v.Count;
        for (int i = 0; i < sides; i++)
        {
            float a = i * Mathf.PI * 2f / sides;
            v.Add(origin + new Vector3(Mathf.Cos(a) * radius, 0f, Mathf.Sin(a) * radius)); c.Add(cc);
        }
        int tip = v.Count; v.Add(origin + Vector3.up * h); c.Add(cc);
        int center = v.Count; v.Add(origin); c.Add(cc);
        for (int i = 0; i < sides; i++)
        {
            int next = (i + 1) % sides;
            t.Add(baseStart + i); t.Add(tip); t.Add(baseStart + next);
            t.Add(center); t.Add(baseStart + i); t.Add(baseStart + next);
        }
    }

    private static void AddBox(List<Vector3> v, List<Color> c, List<int> t, Vector3 center, Vector3 size, Color col)
    {
        Color cc = ToSpace(col);
        Vector3 h = size * 0.5f;
        int i = v.Count;
        v.Add(center + new Vector3(-h.x, -h.y, -h.z)); c.Add(cc);
        v.Add(center + new Vector3( h.x, -h.y, -h.z)); c.Add(cc);
        v.Add(center + new Vector3( h.x,  h.y, -h.z)); c.Add(cc);
        v.Add(center + new Vector3(-h.x,  h.y, -h.z)); c.Add(cc);
        v.Add(center + new Vector3(-h.x, -h.y,  h.z)); c.Add(cc);
        v.Add(center + new Vector3( h.x, -h.y,  h.z)); c.Add(cc);
        v.Add(center + new Vector3( h.x,  h.y,  h.z)); c.Add(cc);
        v.Add(center + new Vector3(-h.x,  h.y,  h.z)); c.Add(cc);
        int[] idx = {
            0,2,1, 0,3,2, 4,5,6, 4,6,7,
            0,1,5, 0,5,4, 2,3,7, 2,7,6,
            0,4,7, 0,7,3, 1,2,6, 1,6,5
        };
        for (int k = 0; k < idx.Length; k++) t.Add(i + idx[k]);
    }

    private static Color ToSpace(Color srgb)
    {
        Color c = PlayerSettings.colorSpace == ColorSpace.Linear ? srgb.linear : srgb;
        c.a = 0f;
        return c;
    }

    private static void EnsureFolders()
    {
        RemainsMenu.EnsureFolder("Assets/Meshes", "Flora");
        RemainsMenu.EnsureFolder("Assets/Material", "Flora");
        RemainsMenu.EnsureFolder("Assets/Prefabs", "Flora");
        RemainsMenu.EnsureFolder(ItemPipelineValidator.DefaultInfoFolder, "Flora");
        RemainsMenu.EnsureFolder("Assets/Scripts/ObjectSystem/Map/WorldGeneration/ObjectGenerator/SpawnProfiles", "Flora");
    }
}
