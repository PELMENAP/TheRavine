using UnityEditor;
using UnityEngine;
using TheRavine.Generator;
using TheRavine.ObjectControl;

// Writes the trade hub: the market cross, the market terminal and the preset that puts them into the world with a radio and a slot machine.
// The radio and the machine are things of their own menus: a place whose thing is not there stays empty, and a rerun fills it once it is.
// A rerun rebuilds the meshes in place and keeps assets and ids.
public static class TradeHubMenu
{
    public const string MenuPath = "Tools/TheRavine/Setup/World Objects/Create Trade Hub";
    public const string CrossId = "MarketCross";
    public const string TerminalId = "MarketTerminal";

    private const string Tag = "[TradeHub]";
    // Share of chunks that try to hold a hub: about one in every square kilometre and a half.
    private const float ChunkChance = 0.015f;
    private const float Gloss = 0.12f;
    private const int PoolSize = 1;
    private static readonly Vector2 CrossPixels = new(420f, 170f);
    private static readonly Vector2 TerminalPixels = new(150f, 60f);

    [MenuItem(MenuPath)]
    public static void Create()
    {
        ItemPipelineValidator.Database db = ItemPipelineValidator.Load();
        if (db.Registries.Length != 1 || db.Generators.Length != 1)
        {
            Debug.LogError($"{Tag} expected one ObjectInfoRegistry and one MapGenerator, found {db.Registries.Length} and {db.Generators.Length}");
            return;
        }
        Shader shader = Shader.Find(RemainsMenu.ShaderName);
        if (shader == null)
        {
            Debug.LogError($"{Tag} shader {RemainsMenu.ShaderName} not found");
            return;
        }

        SolidBlockTool.EnsureFolder();
        RemainsMenu.EnsureFolder("Assets/Meshes", "Remains");
        RemainsMenu.EnsureFolder("Assets/Material", "Remains");
        Material material = RemainsMenu.LoadMaterial("TradeHub", shader, null, Gloss);
        ObjectInfoRegistry registry = db.Registries[0];
        ObjectInfo cross = WriteFixture(registry, new SolidBlockTool.BlockSize(CrossId, new Vector3Int(4, TradeHubMeshBuilder.PillarLevels * 2, 4)),
            RemainsMenu.SaveMesh(CrossId, TradeHubMeshBuilder.Cross, CrossPixels), material, false);
        ObjectInfo terminal = WriteFixture(registry, new SolidBlockTool.BlockSize(TerminalId, new Vector3Int(2, 4, 2)),
            RemainsMenu.SaveMesh(TerminalId, TradeHubMeshBuilder.Terminal, TerminalPixels), material, true);
        registry.Rebuild();

        ObjectInfo radio = Find(RadioMenu.RadioId), machine = Find(SlotMachineMenu.MachineId);
        GenerationSettingsSO preset = StructurePresetsMenu.WriteTradeHub(cross, radio, terminal, machine, ChunkChance);
        if (preset == null) return;
        if (radio == null) Debug.LogWarning($"{Tag} no radio yet: run {RadioMenu.MenuPath} and then this menu again");
        if (machine == null) Debug.LogWarning($"{Tag} no slot machine yet, its place stays empty: run {SlotMachineMenu.MenuPath} and then this menu again");
        Debug.Log($"{Tag} {preset.name} written; it stands only in chunks that nothing has changed yet", preset);
    }

    private static ObjectInfo Find(string id) => AssetDatabase.LoadAssetAtPath<ObjectInfo>(SolidBlockTool.ObjectFolder + "/" + id + ".asset");

    // A part of the building: no item, so nobody carries it away, as nobody carries a tree.
    private static ObjectInfo WriteFixture(ObjectInfoRegistry registry, SolidBlockTool.BlockSize block, Mesh mesh, Material material, bool terminal)
    {
        bool changed = false;
        GameObject prefab = SolidBlockTool.LoadOrCreate(block.PrefabPath, () => CreatePrefab(block, mesh, material), ref changed);
        ObjectInfo info = SolidBlockTool.LoadOrCreateAsset<ObjectInfo>(block.ObjectPath, ref changed);

        var so = new SerializedObject(info);
        so.FindProperty("objectPrefab").objectReferenceValue = prefab;
        so.FindProperty("instanceType").enumValueIndex = (int)InstanceType.Static;
        so.FindProperty("behaviourType").enumValueIndex = (int)BehaviourType.None;
        so.FindProperty("placementKind").enumValueIndex = (int)PlacementKind.Construction3D;
        so.FindProperty("buildGrid").boolValue = true;
        so.FindProperty("levels").intValue = block.Steps.y;
        SolidBlockTool.SetCells(so.FindProperty("additionalOccupiedCells"), block.ExtraCells());
        so.FindProperty("defaultAmount").intValue = 1;
        so.FindProperty("initialPoolSize").intValue = PoolSize;
        so.FindProperty("collisionKind").enumValueIndex = (int)CollisionKind.Box;
        so.FindProperty("collisionSteps").vector3IntValue = block.Steps;
        so.FindProperty("collisionOffsetSteps").vector3Value = block.OffsetSteps;
        so.FindProperty("isCrafted").boolValue = true;
        so.FindProperty("isMarketTerminal").boolValue = terminal;
        SolidBlockTool.Commit(so, info);

        if (!registry.objectInfos.Contains(info)) ItemPipelineValidator.AddToRegistry(registry, info);
        if (info.Id == ObjectInfoRegistry.NoneId) registry.EditorAssignMissingIds();
        AssetDatabase.SaveAssets();
        return info;
    }

    // The mesh is built around the middle of the footprint, the object stands at its first cell.
    private static GameObject CreatePrefab(SolidBlockTool.BlockSize block, Mesh mesh, Material material)
    {
        var root = new GameObject(block.Id);
        var view = new GameObject("View");
        view.transform.SetParent(root.transform, false);
        view.transform.localPosition = block.OffsetSteps * MapGenerator.BuildScale;
        view.AddComponent<MeshFilter>().sharedMesh = mesh;
        view.AddComponent<MeshRenderer>().sharedMaterial = material;
        return ThingTool.Save(root, block.Id);
    }
}
