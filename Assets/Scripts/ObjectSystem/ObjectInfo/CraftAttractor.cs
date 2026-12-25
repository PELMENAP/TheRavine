using UnityEngine;

// A point in the space of material properties that pulls a mix towards one thing. The assets lie in Resources/CraftInfo; a new one needs no code.
[CreateAssetMenu(fileName = "CraftAttractor", menuName = "Gameplay/Create New CraftAttractor")]
public sealed class CraftAttractor : ScriptableObject
{
    public const int MaxNumber = 63;
    public const string ResourcesFolder = "CraftInfo";

    [Tooltip("The lasting name of the recipe: given once, never reused, never reordered.")]
    [Range(-1, MaxNumber)]
    [SerializeField] private int number = -1;
    [SerializeField] private ObjectInfo result;
    [SerializeField] private MaterialVector target;
    [Tooltip("How much each axis counts; only the proportion matters. Conductivity stays 0 until a law reads it.")]
    [SerializeField] private MaterialVector axisWeights;
    [Tooltip("Distance from the target at which a mix is on the border of scrap.")]
    [Min(0f)]
    [SerializeField] private float radius = 0.11f;
    [Tooltip("Weight of the mix that one unit of the thing takes.")]
    [Min(0f)]
    [SerializeField] private float unitWeight = 1.5f;
    [Min(1)]
    [SerializeField] private int maxUnits = 1;
    [Tooltip("What taking one unit apart can give back. It weighs at most the salvage share of the rules of the unit weight.")]
    [SerializeField] private SalvagePart[] salvage = System.Array.Empty<SalvagePart>();

    public int Number => number;
    public ObjectInfo Result => result;
    public MaterialVector Target => target;
    public MaterialVector AxisWeights => axisWeights;
    public float Radius => radius;
    public float UnitWeight => unitWeight;
    public int MaxUnits => maxUnits;
    public SalvagePart[] Salvage => salvage;

    public float WeightSum
    {
        get
        {
            float sum = 0f;
            for (int i = 0; i < MaterialVector.Axes; i++) sum += axisWeights[i];
            return sum;
        }
    }

    public static CraftAttractor[] LoadAll() => Resources.LoadAll<CraftAttractor>(ResourcesFolder);
}

[System.Serializable]
public struct SalvagePart
{
    public ObjectInfo thing;
    [Min(1)]
    public int units;
}
