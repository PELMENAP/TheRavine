using System;
using Unity.Mathematics;

// What the ground around an anchor allows: the height and whether something already stands on the tile. Offsets are in build cells.
public interface IBuildProbe
{
    float HeightAt(int dx, int dy);
    bool OccupiedAt(int dx, int dy);
}

public readonly struct FlatProbe : IBuildProbe
{
    public float HeightAt(int dx, int dy) => 0f;
    public bool OccupiedAt(int dx, int dy) => false;
}

public readonly struct BuildingLimits
{
    public readonly int MaxCells;
    public readonly int MaxRadius;
    public readonly int MaxLevels;
    public readonly int SupportSpan;
    public readonly float MaxStep;
    public readonly float WindAngle;

    public BuildingLimits(int maxCells, int maxRadius, int maxLevels, int supportSpan, float maxStep, float windAngle)
    {
        MaxCells = math.clamp(maxCells, 1, BlueprintInfo.CellCap);
        MaxRadius = math.clamp(maxRadius, 1, BlueprintInfo.RadiusCap);
        MaxLevels = math.clamp(maxLevels, 1, ObjectInfo.MaxLevels - 1);
        SupportSpan = math.clamp(supportSpan, 0, BlueprintInfo.RadiusCap);
        MaxStep = math.max(maxStep, 0f);
        WindAngle = windAngle;
    }

    public static BuildingLimits From(in SimulationRules.RulesFrame r)
        => new BuildingLimits(r.BuildingMaxCells, r.BuildingMaxRadius, r.BuildingMaxLevels, r.BuildingSupportSpan,
            r.BuildingMaxStep, r.BuildingWindAngle);
}

// Genes to plan: a pure function, run once when a build starts. The footprint follows from the radius and elongation genes alone;
// chance only decides which perimeter tiles are walls and which of the supported tiles are roofed.
public static class BuildingDevelopment
{
    private const byte None = 0;
    private const byte Wall = 1;
    private const byte Gap = 2;
    private const byte Opening = 3;
    private const byte Floor = 4;
    private const int MaxSide = 2 * BlueprintInfo.RadiusCap + 1;

    public static bool Develop<TProbe>(in GeneticParameters genes, in TProbe probe, in BuildingLimits limits,
        ReadOnlySpan<int> materials, ref XorShift32 rng, BuildPlan plan) where TProbe : struct, IBuildProbe
    {
        plan.Clear();
        plan.MaxCells = limits.MaxCells;
        plan.MaxRadius = limits.MaxRadius;
        plan.SupportSpan = limits.SupportSpan;
        if (materials.Length == 0) return false;

        float elongation = math.saturate(genes.BuildElongation);
        float radius = math.clamp(genes.BuildRadius, 1f, limits.MaxRadius);
        int rx = math.clamp((int)math.round(radius * (1f + elongation)), 1, limits.MaxRadius);
        int ry = math.clamp((int)math.round(radius * (1f - 0.5f * elongation)), 1, limits.MaxRadius);
        int width = 2 * rx + 1;
        int material = materials[math.clamp((int)math.round(math.saturate(genes.BuildMaterial) * (materials.Length - 1)), 0, materials.Length - 1)];

        Span<byte> tile = stackalloc byte[MaxSide * MaxSide];
        tile = tile[..(width * (2 * ry + 1))];
        tile.Clear();

        float ground = probe.HeightAt(0, 0);
        int footprint = 0, interior = 0, ring = 0;
        for (int dy = -ry; dy <= ry; dy++)
            for (int dx = -rx; dx <= rx; dx++)
            {
                if (probe.OccupiedAt(dx, dy) || !(math.abs(probe.HeightAt(dx, dy) - ground) <= limits.MaxStep)) continue;
                footprint++;
                if (IsRing(dx, dy, rx, ry))
                {
                    ring++;
                    tile[Index(dx, dy, rx, ry, width)] = Gap;
                }
                else
                {
                    interior++;
                    tile[Index(dx, dy, rx, ry, width)] = Floor;
                }
            }

        plan.HalfX = rx;
        plan.HalfY = ry;
        plan.FootprintTiles = footprint;
        plan.Interior = interior;
        plan.Ring = ring;
        plan.StorageShare = math.saturate(genes.BuildStorageShare);
        if (ring == 0) return false;

        PlaceOpenings(tile, rx, ry, width, genes, in limits);

        float density = math.saturate(genes.BuildWallDensity);
        float symmetry = math.saturate(genes.BuildSymmetry);
        int walls = 0;
        for (int dy = -ry; dy <= ry; dy++)
            for (int dx = -rx; dx <= rx; dx++)
            {
                int at = Index(dx, dy, rx, ry, width);
                if (tile[at] != Gap) continue;

                byte mirror = dx > 0 ? tile[Index(-dx, dy, rx, ry, width)] : None;
                bool wall = (mirror == Wall || mirror == Gap) && rng.NextFloat() < symmetry
                    ? mirror == Wall
                    : rng.NextFloat() < density;
                if (!wall) continue;
                tile[at] = Wall;
                walls++;
            }
        if (walls == 0) return false;

        int span = limits.SupportSpan;
        int candidates = CountRoofable(tile, rx, ry, width, span);
        float roofShare = math.saturate(genes.BuildRoofShare) * (1f - plan.StorageShare);
        int roofs = (int)math.round(roofShare * candidates);

        int height = math.clamp((int)math.round(genes.BuildHeight), 1, limits.MaxLevels);
        if (roofs == 0) height = 1;
        while (height > 1 && walls * height + roofs > limits.MaxCells) height--;
        roofs = math.clamp(roofs, 0, math.max(0, limits.MaxCells - walls * height));

        plan.Height = height;
        plan.Walls = AddWalls(plan, tile, rx, ry, width, height, material);
        if (roofs > 0 && plan.Walls == walls) AddRoofs(plan, tile, rx, ry, width, span, height, roofs, material, ref rng);
        return plan.CellCount > 0;
    }

    // Level by level, bottom first; returns the level-0 walls that fit under the cell cap.
    private static int AddWalls(BuildPlan plan, ReadOnlySpan<byte> tile, int rx, int ry, int width, int height, int material)
    {
        int ground = 0;
        for (int level = 0; level < height; level++)
            for (int dy = -ry; dy <= ry; dy++)
                for (int dx = -rx; dx <= rx; dx++)
                {
                    if (tile[Index(dx, dy, rx, ry, width)] != Wall) continue;
                    if (plan.CellCount >= plan.MaxCells || !plan.TryAdd(dx, dy, level, material)) return ground;
                    if (level == 0) ground++;
                }
        return ground;
    }

    public static int MaterialIndex(in GeneticParameters genes, int materialCount)
        => materialCount <= 0 ? -1 : math.clamp((int)math.round(math.saturate(genes.BuildMaterial) * (materialCount - 1)), 0, materialCount - 1);

    private static int Index(int dx, int dy, int rx, int ry, int width) => (dy + ry) * width + dx + rx;

    private static bool IsRing(int dx, int dy, int rx, int ry) => math.abs(dx) == rx || math.abs(dy) == ry;

    private static void PlaceOpenings(Span<byte> tile, int rx, int ry, int width, in GeneticParameters genes, in BuildingLimits limits)
    {
        int count = math.clamp((int)math.round(genes.BuildOpenings), 1, 4);
        float first = limits.WindAngle + math.PI * math.saturate(genes.BuildOpeningAngle);
        for (int k = 0; k < count; k++)
        {
            float target = first + 2f * math.PI * k / count;
            int best = -1;
            float bestDelta = float.MaxValue;
            for (int dy = -ry; dy <= ry; dy++)
                for (int dx = -rx; dx <= rx; dx++)
                {
                    int at = Index(dx, dy, rx, ry, width);
                    if (tile[at] != Gap) continue;
                    float d = math.atan2(dy, dx) - target;
                    float delta = math.abs(math.atan2(math.sin(d), math.cos(d)));
                    if (delta >= bestDelta) continue;
                    bestDelta = delta;
                    best = at;
                }
            if (best >= 0) tile[best] = Opening;
        }
    }

    // Chebyshev distance from a tile to the nearest wall, or -1 beyond the span.
    private static int WallDistance(ReadOnlySpan<byte> tile, int dx, int dy, int rx, int ry, int width, int span)
    {
        for (int d = 0; d <= span; d++)
            for (int y = math.max(dy - d, -ry); y <= math.min(dy + d, ry); y++)
                for (int x = math.max(dx - d, -rx); x <= math.min(dx + d, rx); x++)
                {
                    if (math.max(math.abs(x - dx), math.abs(y - dy)) != d) continue;
                    if (tile[Index(x, y, rx, ry, width)] == Wall) return d;
                }
        return -1;
    }

    private static int CountRoofable(ReadOnlySpan<byte> tile, int rx, int ry, int width, int span)
    {
        int count = 0;
        for (int dy = -ry; dy <= ry; dy++)
            for (int dx = -rx; dx <= rx; dx++)
                if (Roofable(tile, dx, dy, rx, ry, width) && WallDistance(tile, dx, dy, rx, ry, width, span) >= 0) count++;
        return count;
    }

    // A tile of the footprint: the probe let it be built on.
    private static bool Roofable(ReadOnlySpan<byte> tile, int dx, int dy, int rx, int ry, int width)
        => tile[Index(dx, dy, rx, ry, width)] != None;

    private static void AddRoofs(BuildPlan plan, Span<byte> tile, int rx, int ry, int width, int span, int level, int roofs, int material, ref XorShift32 rng)
    {
        int left = roofs;
        for (int d = 0; d <= span && left > 0; d++)
        {
            int inClass = 0;
            for (int dy = -ry; dy <= ry; dy++)
                for (int dx = -rx; dx <= rx; dx++)
                    if (Roofable(tile, dx, dy, rx, ry, width) && WallDistance(tile, dx, dy, rx, ry, width, span) == d) inClass++;

            int take = math.min(left, inClass);
            int remaining = inClass;
            for (int dy = -ry; dy <= ry && take > 0; dy++)
                for (int dx = -rx; dx <= rx && take > 0; dx++)
                {
                    if (!Roofable(tile, dx, dy, rx, ry, width) || WallDistance(tile, dx, dy, rx, ry, width, span) != d) continue;
                    if (rng.NextFloat() * remaining < take)
                    {
                        if (plan.CellCount >= plan.MaxCells || !plan.TryAdd(dx, dy, level, material)) return;
                        take--;
                        left--;
                    }
                    remaining--;
                }
        }
    }
}
