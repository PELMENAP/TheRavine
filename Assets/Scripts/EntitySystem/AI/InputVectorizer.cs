using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;

public struct VectorizerFrame
{
    public float  Health;
    public float  Energy;
    public float  DayPhase;
    public float  InDanger;
    public float  TimeToBreed;
    public float  NearestEntityDist;
    public float  NearestFoodDist;
    public float  ObjectDist;
    public float  TaskProximity;
    public float  TaskReward;
    public float  TaskKind;
    public float  ViralLoad;
    public float  ViralSegments;
    public float  ViralNet;
    public float2 FoodDir;
    public float2 EntityDir;
    public float2 NestDir;
    public float2 PoiDir;
    public float2 NestFoodDir;
    public float2 ObjectDir;
    public float2 DangerDir;
    public float2 TaskDir;
    public float  Stomach;
    public float  WellFed;
    public float  FoodToxicity;
    public float  FoodSize;
    public float  FoodMeat;
    public float  FoodInfected;
    public float  Carrying;
    public float  HeldObject;
    public float  BuildNeed;
    public float  HeldMaterial;
    public float  NestStorage;
    public float  LocalDanger;
    public float  Alarm;
    public float  AtNest;
    public float  NeighborViralLoad;
    public float  Stress;
    public float  ColonyHunger;
    public float2 FlockHeading;
    public float2 FlockCentroidDir;
    public float2 MigrationDir;
    public float  ForeignHp;
    public float  ForeignEnergy;
    public float  ForeignViral;
    public float  IsLeader;
    public int    Caste;
    public float[] SpeechBag;
    public float[] Predisposition;
    public float[] Skills;
    public float2 SpeechDir;
    public float  SpeechDist;
    public float  SpeechKin;
    public float  SpeechAge;
    public int    MimickedAction;
    public double Now;
    public float[] PlanRewardEma;
    public float  Season;
    public float  WinterApproach;
    public ObjectTraits SeenThing;
    public ObjectTraits HeldThing;
    public float3 Belief;
    public CraftSense Craft;
}

public class InputVectorizer : IDisposable
{
    public const int ActionCount = ActionCatalog.Count;

    public const int TraceOffset     = 8;
    public const int DirectionOffset = TraceOffset + ActionCount;
    public const int DirectionSlots  = 16;
    public const int StateOffset     = DirectionOffset + DirectionSlots;
    public const int StateSlots      = 16;
    public const int TailOffset      = StateOffset + StateSlots;
    public const int SpeechSlots     = SimulationRules.SpeechVocab + 5;
    public const int TailSlots       = 45 + SpeechSlots;
    public const int PlanEmaOffset   = TailOffset + TailSlots;
    public const int SeasonOffset    = PlanEmaOffset + PlanCatalog.Count;
    public const int PredispositionOffset = SeasonOffset + 2;
    public const int SkillOffset     = PredispositionOffset + SimulationRules.PredispositionSize;
    public const int SkillSlots      = (int)SkillChannel.Count - 1;
    public const int TraitOffset     = SkillOffset + SkillSlots;
    public const int TraitSlots      = 5;
    // Force of the reflexes that press on the body, by InstinctBits.GroupOf. Written after the instinct job, by EntityModel.ApplyInstinct.
    public const int DemandOffset    = TraitOffset + 2 * TraitSlots;
    public const int DemandSlots     = InstinctBits.GroupCount;
    // What the creature's own formula says (KnowledgeSystem.Belief): now, the gain of being at the nest, whether there is one.
    public const int BeliefOffset    = DemandOffset + DemandSlots;
    public const int BeliefSlots     = 3;
    // The last attempt at making a thing (match, six errors), hearth, frost, what the present mix promises.
    public const int CraftOffset     = BeliefOffset + BeliefSlots;
    public const int CraftSlots      = MaterialVector.Axes + 4;
    public const int VectorSize      = CraftOffset + CraftSlots;

    private float _maxHealth;
    private float _maxEnergy;
    private const float MaxDetectionRadius = 20f;

    private float _prevHealth;
    private float _prevEnergy;
    private bool  _initialized;

    private readonly float[] _vector = new float[VectorSize];

    public InputVectorizer(float maxHealth, float maxEnergy) => SetMaxima(maxHealth, maxEnergy);

    public void SetMaxima(float maxHealth, float maxEnergy)
    {
        _maxHealth = maxHealth;
        _maxEnergy = maxEnergy;
    }

    public int GetVectorSize() => VectorSize;

    private static readonly Unity.Profiling.ProfilerMarker VectorizeMarker = new("Perception.Vectorize");

    public float[] Vectorize(in VectorizerFrame f, double[] actionTimes, in TerrainSample terrain)
    {
        using var scope = VectorizeMarker.Auto();
        PerceptionCounters.Vectorize++;
        var v = _vector;
        float health = f.Health, energy = f.Energy;

        v[0] = math.saturate(health / _maxHealth);
        v[1] = f.ViralLoad;
        v[2] = math.saturate(energy / _maxEnergy);
        v[3] = f.ViralSegments;
        v[4] = _initialized ? math.clamp((health - _prevHealth) / _maxHealth, -1f, 1f) : 0f;
        v[5] = _initialized ? math.clamp((energy - _prevEnergy) / _maxEnergy, -1f, 1f) : 0f;

        _prevHealth  = health;
        _prevEnergy  = energy;
        _initialized = true;

        math.sincos(f.DayPhase * (2f * math.PI), out float daySin, out float dayCos);
        v[6] = daySin;
        v[7] = dayCos;

        ref readonly var rules = ref SimulationRules.Frame;
        float invNorm = rules.ActionTraceInvLogNorm;
        for (int i = 0; i < ActionCount; i++)
        {
            double since = f.Now - actionTimes[i];
            v[TraceOffset + i] = since < rules.ActionTraceHorizon
                ? math.min(math.log(1f + (float)math.max(since, 0d)) * invNorm, 1f)
                : 1f;
        }

        int d = DirectionOffset;
        v[d]     = f.FoodDir.x;     v[d + 1] = f.FoodDir.y;
        v[d + 2] = f.EntityDir.x;   v[d + 3] = f.EntityDir.y;
        v[d + 4] = f.NestDir.x;     v[d + 5] = f.NestDir.y;
        v[d + 6] = f.PoiDir.x;      v[d + 7] = f.PoiDir.y;
        v[d + 8] = f.NestFoodDir.x; v[d + 9] = f.NestFoodDir.y;
        v[d + 10] = f.ObjectDir.x;  v[d + 11] = f.ObjectDir.y;
        v[d + 12] = f.DangerDir.x;  v[d + 13] = f.DangerDir.y;
        v[d + 14] = f.TaskDir.x;    v[d + 15] = f.TaskDir.y;

        int s = StateOffset;
        v[s]      = f.Stomach;
        v[s + 1]  = f.WellFed;
        v[s + 2]  = f.FoodToxicity;
        v[s + 3]  = f.FoodSize;
        v[s + 4]  = f.FoodMeat;
        v[s + 5]  = f.FoodInfected;
        v[s + 6]  = f.Carrying;
        v[s + 7]  = f.NestStorage;
        v[s + 8]  = f.LocalDanger;
        v[s + 9]  = f.Alarm;
        v[s + 10] = f.AtNest;
        v[s + 11] = f.NeighborViralLoad;
        v[s + 12] = rules.MaskStressInput ? 0f : f.Stress;
        v[s + 13] = f.BuildNeed;
        v[s + 14] = f.HeldMaterial;
        v[s + 15] = f.HeldObject;

        int idx = TailOffset;
        v[idx++] = math.saturate(f.InDanger);
        v[idx++] = math.saturate(f.TimeToBreed);

        var bag = f.SpeechBag;
        for (int t = 0; t < SimulationRules.SpeechVocab; t++) v[idx++] = bag != null ? bag[t] : 0f;
        v[idx++] = f.SpeechDir.x;
        v[idx++] = f.SpeechDir.y;
        v[idx++] = f.SpeechDist;
        v[idx++] = f.SpeechKin;
        v[idx++] = f.SpeechAge;

        v[idx++] = f.NearestEntityDist >= 0f ? 1f - math.saturate(f.NearestEntityDist / MaxDetectionRadius) : 0f;
        v[idx++] = f.NearestFoodDist   >= 0f ? 1f - math.saturate(f.NearestFoodDist   / MaxDetectionRadius) : 0f;

        bool terrainValid = terrain.IsValid;
        if (terrainValid) WriteTerrain(in terrain, ref idx);
        else WriteTerrain(in TerrainSample.Invalid, ref idx);

        v[idx++] = terrainValid ? 1f : 0f;

        bool hasMimic = (uint)f.MimickedAction < (uint)ActionCount;
        v[idx++] = hasMimic ? 1f : 0f;
        v[idx++] = hasMimic ? (f.MimickedAction + 0.5f) / ActionCount : 0f;

        v[idx++] = f.ViralNet;
        v[idx++] = f.ColonyHunger;

        v[idx++] = f.FlockHeading.x;
        v[idx++] = f.FlockHeading.y;
        v[idx++] = f.FlockCentroidDir.x;
        v[idx++] = f.FlockCentroidDir.y;
        v[idx++] = f.MigrationDir.x;
        v[idx++] = f.MigrationDir.y;
        v[idx++] = f.ForeignHp;
        v[idx++] = f.ForeignEnergy;
        v[idx++] = f.ForeignViral;
        v[idx++] = f.IsLeader;
        for (int c = 0; c < (int)global::Caste.Count; c++) v[idx++] = f.Caste == c ? 1f : 0f;

        v[idx++] = f.ObjectDist >= 0f ? 1f - math.saturate(f.ObjectDist / MaxDetectionRadius) : 0f;
        v[idx++] = f.TaskProximity;
        v[idx++] = f.TaskReward;
        v[idx++] = f.TaskKind;

        var ema = f.PlanRewardEma;
        for (int p = 0; p < PlanCatalog.Count; p++)
            v[PlanEmaOffset + p] = ema != null ? math.tanh(ema[p]) : 0f;

        v[SeasonOffset]     = f.Season;
        v[SeasonOffset + 1] = f.WinterApproach;

        var pre = f.Predisposition;
        for (int i = 0; i < SimulationRules.PredispositionSize; i++)
            v[PredispositionOffset + i] = pre != null && i < pre.Length ? pre[i] : 0f;

        var skills = f.Skills;
        for (int i = 0; i < SkillSlots; i++)
            v[SkillOffset + i] = skills != null && i < skills.Length ? skills[i] : 0f;

        WriteThing(in f.SeenThing, TraitOffset);
        WriteThing(in f.HeldThing, TraitOffset + TraitSlots);
        for (int i = 0; i < DemandSlots; i++) v[DemandOffset + i] = 0f;
        for (int i = 0; i < BeliefSlots; i++) v[BeliefOffset + i] = f.Belief[i];

        int craft = CraftOffset;
        v[craft++] = f.Craft.Match;
        for (int i = 0; i < MaterialVector.Axes; i++) v[craft++] = f.Craft.Error[i];
        v[craft++] = f.Craft.Hearth;
        v[craft++] = f.Craft.Frost;
        v[craft]   = f.Craft.Expected;
        return v;
    }

    private void WriteThing(in ObjectTraits t, int idx)
    {
        var v = _vector;
        v[idx]     = t.Weight;
        v[idx + 1] = t.Burn;
        v[idx + 2] = t.Nutrition;
        v[idx + 3] = t.Toxicity;
        v[idx + 4] = t.Solid ? 1f : 0f;
    }

    private void WriteTerrain(in TerrainSample t, ref int idx)
    {
        var v = _vector;
        v[idx++] = t.HeightNorm;
        v[idx++] = t.Slope;
        v[idx++] = t.GradX;
        v[idx++] = t.GradZ;
        v[idx++] = t.WaterProximity;
        v[idx++] = t.MoveCost;
        v[idx++] = t.MoveCostPX;
        v[idx++] = t.MoveCostNX;
        v[idx++] = t.MoveCostPZ;
        v[idx++] = t.MoveCostNZ;
        v[idx++] = t.Biome0;
        v[idx++] = t.Biome1;
        v[idx++] = t.Biome2;
        v[idx++] = t.Biome3;
        v[idx++] = t.Density2;
        v[idx++] = t.Density4;
        v[idx++] = t.Density8;
        v[idx++] = t.RelativeHeight;
    }

    public string HashFloatArray(float[] array)
    {
        if (array == null || array.Length == 0) return "00000000";

        var bits = MemoryMarshal.Cast<float, uint>(array.AsSpan());

        uint hash = 2166136261u;
        for (int i = 0; i < bits.Length; i++)
            hash = (hash ^ bits[i]) * 16777619u;
        return hash.ToString("X8");
    }

    public void Dispose() { }
}
