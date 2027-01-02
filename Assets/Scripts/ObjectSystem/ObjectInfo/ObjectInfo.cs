using UnityEngine;
using Unity.Mathematics;
using TheRavine.Generator;

[CreateAssetMenu(fileName = "ObjectInfo", menuName = "Gameplay/Create New ObjectInfo")]
public class ObjectInfo : ScriptableObject
{
    public const int MaxVisibleRings = 4;
    public const int LevelShift = 6;
    public const int MaxLevels = 1 << LevelShift;

    [SerializeField] private ushort id;
    [SerializeField] private GameObject objectPrefab;
    [SerializeField] private ushort defaultAmount;
    [Min(1)]
    [SerializeField] private ushort initialPoolSize = 10;
    [SerializeField] private InstanceType instanceType;
    [SerializeField] private BehaviourType behaviourType;

    [ConditionalField(nameof(behaviourType), BehaviourType.NAL)]
    [SerializeField] private NAlInfo nalInfo;

    [ConditionalField(nameof(instanceType), InstanceType.Static, inverse: true)]
    [SerializeField] private InventoryItemInfo inventoryItemInfo;

    [Min(0f)]
    [SerializeField] private float decaySeconds;

    [SerializeField] private bool isFood;
    [SerializeField] private FoodKind foodKind;

    [ConditionalField(nameof(behaviourType), BehaviourType.GROW)]
    [SerializeField] private ObjectInfo evolutionStep;

    [SerializeField] private Vector2Int[] additionalOccupiedCells;
    [SerializeField] private bool buildGrid;
    [SerializeField] private PlacementKind placementKind;
    [SerializeField] private ushort defaultAppearanceId;
    [ConditionalField(nameof(behaviourType), BehaviourType.NAL)]
    [SerializeField] private SpreadPattern onDeathPattern;

    [ConditionalField(nameof(instanceType), InstanceType.Interactable)]
    [SerializeField] private SpreadPattern onPickUpPattern;

    [Range(1, MaxLevels)]
    [SerializeField] private int levels = 1;
    [Range(0, MaxVisibleRings)]
    [SerializeField] private int visibleRings;
    [SerializeField] private FarMode farMode;
    [SerializeField] private bool castShadowsFar;
    [SerializeField] private ObjectLodSet lodSet;

    [Header("Collision")]
    [SerializeField] private CollisionKind collisionKind;
    [ConditionalField(nameof(collisionKind), CollisionKind.Cylinder)]
    [SerializeField] private float collisionRadius = 0.5f;
    [ConditionalField(nameof(collisionKind), CollisionKind.Cylinder)]
    [SerializeField] private float collisionHeight = 2f;
    [ConditionalField(nameof(collisionKind), CollisionKind.Box)]
    [SerializeField] private Vector3Int collisionSteps = Vector3Int.one;
    [SerializeField] private Vector3 collisionOffsetSteps;

    [Header("Fire")]
    [SerializeField] private bool objectCanBurn;

    [Header("Wood")]
    [Tooltip("What a wood eater can gnaw: a living tree, or dead wood that wears faster. None for anything else, burnable or not.")]
    [SerializeField] private WoodKind woodKind;

    [Header("Held")]
    [SerializeField] private bool emitsWhenHeld;
    [Tooltip("How long a sound flame lasts in the hands on average; 0 for one that never burns out.")]
    [Min(0f)]
    [SerializeField] private float flameSeconds;
    [Tooltip("The blow of a body that holds it against its bare one.")]
    [Min(0f)]
    [SerializeField] private float strikeMul = 1f;
    [Tooltip("Blows and mined blocks a sound one lasts on average; 0 for a thing that does not wear.")]
    [Min(0f)]
    [SerializeField] private float expectedUses;
    [Tooltip("How heavy one body finds it. 0 derives it from the occupied cells, the levels and the stone size by the rules.")]
    [Min(0f)]
    [SerializeField] private float weight;

    [Header("Stone")]
    [Tooltip("Width of a rock in world units; 0 for anything that is not stone. A body lifts stone no wider than the rules' gather limit and the nest turns it into blocks by volume.")]
    [Min(0f)]
    [SerializeField] private float stoneSize;

    [Header("Mining")]
    [Tooltip("Nobody lifts it by hand: it comes off the ground only when it is mined with a tool.")]
    [SerializeField] private bool needsTool;
    [Tooltip("How fast this tool mines, 1 for the time of the rules; 0 for anything that is no mining tool.")]
    [Min(0f)]
    [SerializeField] private float mineSpeed;

    [Header("Craft")]
    [Tooltip("Can go into a craft mix. The weight in the mix is the weight a body finds it to have.")]
    [SerializeField] private bool isMaterial;
    [SerializeField] private MaterialVector material;
    [Tooltip("Heat or nutrition of a unit against the plain fuel or food of the rules.")]
    [Min(0f)]
    [SerializeField] private float yieldMul = 1f;
    [Tooltip("Made by hands only: the ground never sprouts it.")]
    [SerializeField] private bool isCrafted;

    [Header("Sound")]
    [Tooltip("Plays the station to whoever is near while it stands.")]
    [SerializeField] private bool isRadio;

    [Header("Slot machine")]
    [Tooltip("Takes coins from whoever reaches it while it stands, against the house of its cell.")]
    [SerializeField] private bool isSlotMachine;

    [Header("Trade")]
    [Tooltip("Whoever stands beside it may trade on the exchange, without a colony near.")]
    [SerializeField] private bool isMarketTerminal;

    [Header("Equipment")]
    [Tooltip("Multiplier on cold/environment energy drain while equipped (1 = neutral, <1 = insulation).")]
    [Min(0f)]
    [SerializeField] private float coldDrainMul = 1f;
    [Tooltip("Multiplier on incoming bite/strike damage while equipped (1 = neutral, <1 = armor).")]
    [Range(0f, 1f)]
    [SerializeField] private float damageMitigation = 1f;
    [Tooltip("Multiplier on toxin damage/cost while equipped (1 = neutral, <1 = attenuation).")]
    [Range(0f, 1f)]
    [SerializeField] private float toxinMul = 1f;
    [Tooltip("Multiplier on compaction movement speed penalty while equipped (1 = neutral, <1 = mitigation).")]
    [Range(0f, 1f)]
    [SerializeField] private float compactionSpeedMul = 1f;
    [Tooltip("Probabilistic wear chance per landed hit while equipped.")]
    [Range(0f, 1f)]
    [SerializeField] private float wearPerHit;
    [Tooltip("Probabilistic wear chance per second of cold exposure while equipped.")]
    [Range(0f, 1f)]
    [SerializeField] private float wearPerColdTick;
    [Tooltip("Optional UiElement enum index unlocked while equipped in an artifact slot (-1 = none).")]
    [SerializeField] private int uiUnlockElement = -1;
    [Tooltip("Viewer-only max camera distance delta while equipped in an artifact slot.")]
    [SerializeField] private float cameraDistanceDelta;
    [Tooltip("Viewer-only camera FOV delta while equipped in an artifact slot.")]
    [SerializeField] private float cameraFovDelta;

    [Header("Harvest")]
    [Tooltip("Item object a creature can gather from this object without removing it (e.g. branches from a fallen tree).")]
    [SerializeField] private ObjectInfo gatherYield;
    [Tooltip("Units gathered per interaction.")]
    [Min(1)]
    [SerializeField] private int gatherAmount = 1;

    public ushort Id => id;
    public float StoneSize => stoneSize;
    public float Weight => weight;
    public bool NeedsTool => needsTool;
    public float MineSpeed => mineSpeed;
    public bool IsMaterial => isMaterial;
    public MaterialVector Material => material;
    public float YieldMul => yieldMul;
    public bool IsCrafted => isCrafted;
    public bool IsRadio => isRadio;
    public bool IsSlotMachine => isSlotMachine;
    public bool IsMarketTerminal => isMarketTerminal;
    // Legacy assets saved before equipment fields existed deserialize as 0f, so non-positive values stay neutral (1f).
    public float ColdDrainMul => coldDrainMul > 0f ? coldDrainMul : 1f;
    public float DamageMitigation => damageMitigation > 0f ? damageMitigation : 1f;
    public float ToxinMul => toxinMul > 0f ? toxinMul : 1f;
    public float CompactionSpeedMul => compactionSpeedMul > 0f ? compactionSpeedMul : 1f;
    public float WearPerHit => wearPerHit;
    public float WearPerColdTick => wearPerColdTick;
    public int UiUnlockElement => uiUnlockElement;
    public float CameraDistanceDelta => cameraDistanceDelta;
    public float CameraFovDelta => cameraFovDelta;
    public bool HasEquipmentTraits =>
        coldDrainMul != 1f || damageMitigation != 1f || toxinMul != 1f || compactionSpeedMul != 1f
        || wearPerHit > 0f || wearPerColdTick > 0f || uiUnlockElement >= 0
        || cameraDistanceDelta != 0f || cameraFovDelta != 0f;
    public ObjectInfo GatherYield => gatherYield;
    public int GatherAmount => gatherAmount;

    public InventoryItemInfo PickupStack(int units, float yieldMultiplier, bool mined, out int maximum)
    {
        if (!mined && CanGather)
        {
            maximum = Mathf.CeilToInt(gatherAmount * yieldMultiplier);
            return gatherYield.InventoryItemInfo;
        }
        if (!mined && isFood && foodKind == FoodKind.Meat)
        {
            maximum = 1;
            return inventoryItemInfo;
        }
        maximum = units;
        return inventoryItemInfo;
    }
    public bool CanGather => gatherYield != null && gatherAmount > 0 && gatherYield.InventoryItemInfo != null;
    public WoodKind WoodKind => woodKind;
    public ushort DefaultAmount => defaultAmount;
    public ushort InitialPoolSize => initialPoolSize;
    public InstanceType InstanceType => instanceType;
    public BehaviourType BehaviourType => behaviourType;
    public bool IsFood => isFood;
    public FoodKind FoodKind => foodKind;
    public NAlInfo NalInfo => nalInfo;
    public InventoryItemInfo InventoryItemInfo => inventoryItemInfo;
    public GameObject ObjectPrefab => objectPrefab;
    public ObjectInfo EvolutionStep => evolutionStep;
    public Vector2Int[] AdditionalOccupiedCells => additionalOccupiedCells;
    public bool BuildGrid => buildGrid;
    public PlacementKind PlacementKind => placementKind;
    public ushort DefaultAppearanceId => ConstructionForm == ConstructionAppearanceCatalog.Forms.None ? (ushort)0
        : defaultAppearanceId != 0 ? defaultAppearanceId : ConstructionAppearanceCatalog.Stone;
    public ConstructionAppearanceCatalog.Forms ConstructionForm
    {
        get
        {
            if (!buildGrid || placementKind != PlacementKind.Construction3D || collisionKind != CollisionKind.Box) return 0;
            if (defaultAppearanceId == 0 && inventoryItemInfo?.id is not ("SolidBlock" or "SolidBlock2x1x1" or "SolidBlock2x2x2"))
                return 0;
            if (levels != collisionSteps.y) return 0;
            if (collisionSteps == Vector3Int.one) return ConstructionAppearanceCatalog.Forms.Unit;
            if (collisionSteps == new Vector3Int(2, 1, 1)) return ConstructionAppearanceCatalog.Forms.Long;
            if (collisionSteps == new Vector3Int(2, 2, 2)) return ConstructionAppearanceCatalog.Forms.Large;
            return 0;
        }
    }

    public SpreadPattern OnDeathPattern => onDeathPattern;
    public SpreadPattern OnPickUpPattern => onPickUpPattern;
    public byte VisibleRings => (byte)Mathf.Clamp(visibleRings, 0, MaxVisibleRings);
    public int Levels => levels;
    public FarMode FarMode => farMode;
    public bool CastShadowsFar => castShadowsFar;
    public ObjectLodSet LodSet => lodSet;
    public float DecaySeconds => decaySeconds;
    public CollisionKind CollisionKind => collisionKind;
    public bool ObjectCanBurn => objectCanBurn;
    public bool EmitsWhenHeld => emitsWhenHeld;
    public float FlameSeconds => flameSeconds;
    public float StrikeMul => strikeMul;
    public float ExpectedUses => expectedUses;

    public CollisionShape BakeCollision(float buildStep, float levelHeight)
    {
        float3 offset = new float3(collisionOffsetSteps.x * buildStep, collisionOffsetSteps.y * levelHeight, collisionOffsetSteps.z * buildStep);

        if (collisionKind == CollisionKind.Cylinder)
            return CollisionShape.Cylinder(collisionRadius, collisionHeight, offset);

        if (collisionKind == CollisionKind.Box)
            return CollisionShape.Box(
                0.5f * buildStep * new float2(collisionSteps.x, collisionSteps.z),
                collisionSteps.y * levelHeight,
                offset);

        return default;
    }

    public bool HasLifecycle => behaviourType == BehaviourType.NAL || behaviourType == BehaviourType.GROW || decaySeconds > 0f;

#if UNITY_EDITOR
    internal void ConfigurePlacementForTests(InventoryItemInfo item, int height = 1, Vector2Int[] extra = null, bool grid = false)
    {
        instanceType = InstanceType.Interactable;
        inventoryItemInfo = item;
        levels = height;
        additionalOccupiedCells = extra;
        buildGrid = grid;
    }

    internal void ConfigureFoodForTests(FoodKind kind, bool edible = true)
    {
        isFood = edible;
        foodKind = kind;
    }

    internal void ConfigureNaturalFoodForTests(InventoryItemInfo item)
    {
        defaultAmount = 1;
        isFood = true;
        inventoryItemInfo = item;
        behaviourType = BehaviourType.NAL;
    }

    public void EditorAssignId(ushort value) => id = value;

    public void EditorAssignCanBurn(bool value) => objectCanBurn = value;

    public void EditorAssignEmitsWhenHeld(bool value) => emitsWhenHeld = value;

    public void EditorAssignBuildGrid(bool value) => buildGrid = value;

    public void EditorAssignWood(WoodKind value) => woodKind = value;

    public void EditorAssignEvolution(ObjectInfo value) => evolutionStep = value;

    public void EditorAssignGather(ObjectInfo yield, int amount = 1)
    {
        gatherYield = yield;
        gatherAmount = Mathf.Max(1, amount);
    }

    public void EditorAssignEquipment(float cold = 1f, float damage = 1f, float toxin = 1f, float compaction = 1f,
        float hitWear = 0f, float coldWear = 0f, int uiUnlock = -1, float camDist = 0f, float camFov = 0f)
    {
        coldDrainMul = cold;
        damageMitigation = damage;
        toxinMul = toxin;
        compactionSpeedMul = compaction;
        wearPerHit = hitWear;
        wearPerColdTick = coldWear;
        uiUnlockElement = uiUnlock;
        cameraDistanceDelta = camDist;
        cameraFovDelta = camFov;
    }
#endif
}

public enum BehaviourType : byte
{
    None = 0,
    NAL = 1,
    GROW = 2
}

public enum PlacementKind : byte
{
    Surface2D = 0,
    Construction3D = 1
}

public enum InstanceType : byte
{
    Static = 0,
    Interactable = 1
}

public enum FarMode : byte
{
    Hidden = 0,
    Mesh = 1,
    MeshThenBillboard = 2
}

public enum FoodKind : byte { Plant = 0, Toxic = 1, Large = 2, Meat = 3 }

public enum WoodKind : byte { None = 0, Living = 1, Dead = 2 }
