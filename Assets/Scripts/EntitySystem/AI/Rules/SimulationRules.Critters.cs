using System;
using UnityEngine;
using Unity.Mathematics;
using TheRavine.EntityControl.Virology;
using TheRavine.EntitySystem.Critters;

public sealed partial class SimulationRules
{
    [Serializable]
    public struct CritterSpeciesRule
    {
        public string name;
        public float  weight;
        public float  founderEnergy;
        public Color  color;
        public float  scale;
        public float  dietPlant;
        public float  dietFruit;
        public float  dietMeat;
        public float  dietCarrion;
        public float  dietCell;
        public float  dietWood;
        public float  dietStone;
        public float  immune;
        [Tooltip("Speed gene of the founders; 0 reads as 1 so an asset written before the gene keeps today's speed.")]
        public float  speed;
        public float  size;
        public float  maxAge;
        public float  litterEnergy;
        public float  mutationScale;
        public float[] controller;
    }

    [SerializeField, FrameField] private bool crittersEnabled = true;
    [SerializeField] private int   critterCapacity = 4096;
    [SerializeField] private int   critterMaxPopulation = 200000;
    [SerializeField] private float critterTickInterval = 0.25f;
    [SerializeField] private float critterMaxStep = 1f;
    [SerializeField] private int   critterFoundersPerChunk = 12;
    [SerializeField] private float critterReseedRate = 0.02f;
    [SerializeField] private float critterReseedRareBias = 0.05f;
    [SerializeField] private int   critterReseedMaxPerChunk = 12;
    [SerializeField] private float critterFounderNoise = 0.3f;
    [SerializeField] private float critterSenseRadius = 12f;
    [Tooltip("An attack reaches the hunter's own cell and the cells this many steps around it (Chebyshev distance).")]
    [SerializeField, Range(0, 4)] private int critterReachCells = 1;
    [SerializeField] private float critterDensityNorm = 4f;
    [SerializeField] private float critterMaxSpeed = 3f;
    [Tooltip("Top speed is critterMaxSpeed x speed gene x size^-this: a larger body is slower.")]
    [SerializeField] private float critterSizeSpeedExponent = 0.25f;
    [Tooltip("Move drain scales with (speed / critterMaxSpeed)^(this - 1) on top of the linear cost: 1 is linear, 2 is quadratic.")]
    [SerializeField] private float critterSpeedCostExponent = 2f;
    [Tooltip("Basal drain is multiplied by 1 + this x max(speed gene - 1, 0): a fast body costs energy at rest.")]
    [SerializeField] private float critterSpeedUpkeep = 0.3f;
    [Tooltip("Most cells a critter steps in one tick when its step accumulator allows; a refused step ends its steps.")]
    [SerializeField, Range(1, 8)] private int critterMaxStepsPerTick = 2;
    [Tooltip("A committed leg is Commit output x this many cells long, along the heading.")]
    [SerializeField] private int critterLegMaxCells = 8;
    [Tooltip("A leg that has not arrived after this many simulation seconds ends.")]
    [SerializeField] private float critterLegMaxSeconds = 6f;
    [Tooltip("Turn weight on the lateral bearing of the nearest smaller critter that a meat-eating template gets when it has none.")]
    [SerializeField] private float critterPredatorTurn = 2f;
    [SerializeField] private float critterTurnRate = 3f;
    [SerializeField] private float critterWander = 1f;
    [Tooltip("Most critters one terrain cell holds; a step into a full cell is refused and the critter turns.")]
    [SerializeField, Range(1, 8)] private int critterCellCapacity = 2;
    [SerializeField] private int   critterMaxObservers = 512;
    [Tooltip("Most energy a critter of size 1 holds. A species whose litterEnergy is above this x size never breeds.")]
    [SerializeField] private float critterEnergyPerSize = 80f;
    [Tooltip("A critter with at least this share of its energy capacity does not eat.")]
    [SerializeField, Range(0f, 1f)] private float critterSatedFraction = 0.95f;
    [SerializeField] private float critterBasalDrain = 0.03f;
    [SerializeField] private float critterMoveCost = 0.01f;
    [SerializeField] private float critterDigestEfficiency = 0.8f;
    [SerializeField] private float critterMeatEfficiency = 0.7f;
    [SerializeField] private float critterAttackBase = 0.5f;
    [SerializeField] private float critterAttackSlope = 0.25f;
    [SerializeField] private float critterAttackCost = 0.2f;
    [SerializeField] private float critterStrikeBase = 0.5f;
    [SerializeField] private float critterStrikeSlope = 0.25f;
    [SerializeField, FrameField] private float critterStrikePower = 1f;
    [SerializeField] private float critterBirthCost = 1f;
    [SerializeField] private float critterChildShare = 0.5f;
    [SerializeField] private float critterMutationChance = 0.1f;
    [SerializeField] private float critterMutationSigma = 0.1f;
    [SerializeField] private float critterCorpseMinEnergy = 2f;
    [Tooltip("Harm a body takes per unit of toxin dose: a critter pays it from its energy, an agent as damage.")]
    [SerializeField, FrameField] private float critterToxinCost = 1f;
    [Tooltip("Speed output at or above which a critter with a larger body near it counts as fleeing.")]
    [SerializeField, Range(0f, 1f)] private float critterFleeSpeed = 0.95f;
    [Tooltip("Viral load a critter gains per second while infected.")]
    [SerializeField] private float critterViralGrowth = 0.02f;
    [Tooltip("Extra basal drain per unit of viral load (drain is multiplied by 1 + this x load).")]
    [SerializeField] private float critterViralDrainMul = 30f;
    [Tooltip("Viral load a critter loses per second.")]
    [SerializeField] private float critterViralClearance = 0.01f;
    [Tooltip("Extra clearance per second at full ImmuneInvestment.")]
    [SerializeField] private float critterImmuneClearance = 0.05f;
    [Tooltip("Extra basal drain at full ImmuneInvestment (drain is multiplied by 1 + this x gene).")]
    [SerializeField] private float critterImmuneUpkeep = 0.5f;
    [Tooltip("Chance per critter tick that an infected critter passes its strain to another one within critterViralContactCells.")]
    [SerializeField, Range(0f, 1f)] private float critterViralContactChance = 0.1f;
    [Tooltip("Terrain cells around a carrier in which it passes its strain on: how fast a strain spreads follows how dense the critters live. 0: only its own cell.")]
    [SerializeField, Range(0, 4)] private int critterViralContactCells = 1;
    [Tooltip("Contact chance is multiplied by this when the strain comes from another species; a strain that jumps adapts to the new one.")]
    [SerializeField, Range(0f, 1f)] private float critterViralCrossSpecies = 0.02f;
    [Tooltip("Chance per critter and second that a new strain arises in it, the same for every critter, so that a numerous species meets one first. 0: strains come only from infected food.")]
    [SerializeField] private float critterViralEmergence = 0.000002f;
    [Tooltip("What a strain that arose in critters does to a creature that eats a sick one.")]
    [SerializeField] private ProteinAction[] critterViralRecipe =
    {
        ProteinAction.DrainEnergy, ProteinAction.Junk, ProteinAction.Junk, ProteinAction.Junk,
    };
    [Tooltip("Viral load a critter starts with when infected.")]
    [SerializeField, Range(0f, 1f)] private float critterViralLoadStart = 0.2f;
    [Tooltip("Smallest share of wood or stone in a diet that makes a critter bite it, so that a stray mutation does not wear the forest.")]
    [SerializeField, Range(0f, 1f)] private float critterGnawMinDiet = 0.15f;
    [Tooltip("Object id of the thread a struck wood eater leaves beside its body; 0: none. Written by Tools/TheRavine/Setup/World Objects/Create Stone Tools.")]
    [SerializeField] private int critterThreadId;
    [Tooltip("Threads one struck wood eater leaves.")]
    [SerializeField] private int critterThreadUnits = 1;
    [Tooltip("Chance that a struck wood eater leaves thread beside its body.")]
    [SerializeField, Range(0f, 1f)] private float critterThreadChance = 0.25f;
    [Tooltip("Energy one bite of wood offers, before digestion and the diet share.")]
    [SerializeField] private float critterWoodBiteEnergy = 0.2f;
    [Tooltip("Share of a living tree one bite wears away; a worn-out object is removed.")]
    [SerializeField, Range(0f, 1f)] private float critterWoodBitePortion = 0.002f;
    [Tooltip("Share of a bite a living tree denies when it is worn through: a wounded tree yields less wood and energy per bite.")]
    [SerializeField, Range(0f, 0.99f)] private float critterWoodDefence = 0.9f;
    [Tooltip("Wear a living tree closes per second.")]
    [SerializeField] private float critterWoodHeal = 0.0005f;
    [Tooltip("Dead trees and stumps wear this many times faster than living trees.")]
    [SerializeField] private float critterDeadWoodWearMul = 3f;
    [Tooltip("Share of a rock one bite wears away.")]
    [SerializeField, Range(0f, 1f)] private float critterStoneBitePortion = 0.02f;
    [Tooltip("Energy a bite of stone costs the biter.")]
    [SerializeField] private float critterStoneBiteCost = 0.1f;
    [Tooltip("Fertility one bite adds to the chunk per unit of the rock's StoneSize.")]
    [SerializeField] private float critterStoneFertility = 0.002f;
    [Tooltip("Stone raises the fertility of a chunk no higher than this.")]
    [SerializeField] private float critterStoneFertilityCeiling = 1.5f;
    [Tooltip("A critter looks for food once in this many ticks; a bite of wood, stone or a nest then counts for all of them. 1: every tick. Needs lifeLeversEnabled.")]
    [SerializeField, Range(1, 8)] private int critterFoodSearchTicks = 2;
    [Tooltip("A critter senses and decides once in this many ticks and repeats the decision in between; one that flees or attacks decides every tick. 1: every tick. Needs lifeLeversEnabled.")]
    [SerializeField, Range(1, 8)] private int critterThinkTicks = 2;
    [Tooltip("One in this many walkers treads the soil, with this weight. 1: all of them. Needs lifeLeversEnabled.")]
    [SerializeField, Range(1, 8)] private int critterTreadSample = 4;
    [Tooltip("A critter in a far chunk (lifeFarDistance) lives one tick in this many, over the whole time that passed. 1: every tick. Needs lifeLeversEnabled.")]
    [SerializeField, Range(1, 8)] private int critterFarTicks = 4;
    [Tooltip("Most radians a critter turns in one step that covers several ticks, so that it does not spin past what it turns to.")]
    [SerializeField] private float critterFarMaxTurn = 1.6f;
    [SerializeField] private bool  critterViewEnabled = true;
    [SerializeField] private float critterViewRadius = 80f;
    [SerializeField] private int   critterViewMaxInstances = 20000;
    [SerializeField] private float critterViewBaseSize = 0.5f;
    [SerializeField] private Material critterViewMaterial;

    [SerializeField] private CritterSpeciesRule[] critterSpecies =
    {
        new CritterSpeciesRule
        {
            name = "Grazer", weight = 1f, founderEnergy = 20f,
            color = new Color(0.85f, 0.8f, 0.45f, 1f), scale = 1f,
            dietPlant = 1f, dietFruit = 0f, dietMeat = 0f, speed = 1f,
            size = 1f, maxAge = 600f, litterEnergy = 60f, mutationScale = 0.5f,
            controller = DefaultController(0),
        },
        new CritterSpeciesRule
        {
            name = "Fruiter", weight = 0.5f, founderEnergy = 20f,
            color = new Color(0.9f, 0.45f, 0.5f, 1f), scale = 0.8f,
            dietPlant = 0.1f, dietFruit = 1f, dietMeat = 0f, speed = 1.1f,
            size = 0.7f, maxAge = 500f, litterEnergy = 40f, mutationScale = 0.5f,
            controller = DefaultController(1),
        },
        new CritterSpeciesRule
        {
            name = "Hunter", weight = 0.15f, founderEnergy = 30f,
            color = new Color(0.55f, 0.35f, 0.75f, 1f), scale = 1.3f,
            dietPlant = 0f, dietFruit = 0f, dietMeat = 1f, speed = 1.3f,
            size = 1.6f, maxAge = 800f, litterEnergy = 90f, mutationScale = 0.5f,
            controller = DefaultController(2),
        },
        new CritterSpeciesRule
        {
            name = "Worm", weight = 0.6f, founderEnergy = 8f,
            color = new Color(0.8f, 0.5f, 0.45f, 1f), scale = 0.6f,
            dietPlant = 0.5f, dietFruit = 0.2f, dietMeat = 0f, dietCarrion = 0.3f, speed = 0.5f,
            size = 0.4f, maxAge = 400f, litterEnergy = 16f, mutationScale = 0.5f,
            controller = DefaultController(3),
        },
        new CritterSpeciesRule
        {
            name = "Beetle", weight = 0.3f, founderEnergy = 8f,
            color = new Color(0.25f, 0.45f, 0.3f, 1f), scale = 0.6f,
            dietPlant = 0f, dietFruit = 0f, dietMeat = 0f, dietCarrion = 0.15f, dietWood = 0.85f, speed = 0.6f,
            size = 0.5f, maxAge = 700f, litterEnergy = 20f, mutationScale = 0.5f,
            controller = DefaultController(4),
        },
        new CritterSpeciesRule
        {
            name = "Stoneworm", weight = 0.2f, founderEnergy = 16f,
            color = new Color(0.55f, 0.55f, 0.6f, 1f), scale = 0.8f,
            dietPlant = 0.75f, dietFruit = 0f, dietMeat = 0f, dietStone = 0.25f, speed = 0.5f,
            size = 0.8f, maxAge = 1500f, litterEnergy = 36f, mutationScale = 0.5f,
            controller = DefaultController(5),
        },
    };

    private static float[] DefaultController(int kind)
    {
        var w = new float[CritterGenome.ControllerCount];
        CritterGenome.WireBias(w, CritterOutput.Eat, 1f);
        CritterGenome.WireBias(w, CritterOutput.Reproduce, 1f);
        CritterGenome.WireBias(w, CritterOutput.Speed, 0.3f);
        CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.BiggerNear, 1.5f);
        CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.BiggerLat, -2f);
        if (kind == 0)
        {
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.PlantGradLat, 3f);
            CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.PlantDensity, -0.5f);
        }
        else if (kind == 1)
        {
            CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.FruitDensity, -0.5f);
        }
        else if (kind == 3)
        {
            // Long straight crawls while the ground is bare, short turns toward plants where they grow.
            CritterGenome.WireBias(w, CritterOutput.Commit, 1f);
            CritterGenome.Wire(w, CritterOutput.Commit, CritterSense.PlantDensity, -3f);
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.PlantGradLat, 3f);
        }
        else if (kind == 4)
        {
            CritterGenome.WireBias(w, CritterOutput.Commit, 1f);
            CritterGenome.Wire(w, CritterOutput.Commit, CritterSense.WoodDensity, -3f);
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.WoodGradLat, 3f);
            CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.WoodDensity, -0.5f);
        }
        else if (kind == 5)
        {
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.PlantGradLat, 3f);
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.StoneGradLat, 1f);
            CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.PlantDensity, -0.5f);
        }
        else
        {
            CritterGenome.WireBias(w, CritterOutput.Attack, -0.5f);
            CritterGenome.Wire(w, CritterOutput.Attack, CritterSense.SmallerNear, 3f);
            CritterGenome.Wire(w, CritterOutput.Turn, CritterSense.SmallerLat, 2f);
            CritterGenome.Wire(w, CritterOutput.Speed, CritterSense.SmallerNear, 0.5f);
        }
        return w;
    }

    public CritterSpeciesRule[] CritterSpecies => critterSpecies;
    public ProteinAction[] CritterViralRecipe => critterViralRecipe;

    public enum CritterRuleVariant : byte
    {
        Baseline = 0,
        HighCognitionCost = 1,
        SymbioticCoEvolution = 2,
    }

    public static bool TryParseCritterVariant(string name, out CritterRuleVariant variant)
    {
        variant = CritterRuleVariant.Baseline;
        if (string.IsNullOrWhiteSpace(name)) return false;
        return Enum.TryParse(name.Trim(), true, out variant) && Enum.IsDefined(typeof(CritterRuleVariant), variant);
    }

    // Applies a data-only critter comparison profile to this in-memory rules instance without touching the asset file.
    public void ApplyCritterVariant(CritterRuleVariant variant)
    {
        switch (variant)
        {
            case CritterRuleVariant.Baseline:
                break;

            case CritterRuleVariant.HighCognitionCost:
                critterSpeedUpkeep *= 2f;
                critterImmuneUpkeep *= 1.8f;
                critterSpeedCostExponent += 0.5f;
                critterLegMaxCells += 4;
                critterLegMaxSeconds *= 1.5f;
                break;

            case CritterRuleVariant.SymbioticCoEvolution:
                critterViralCrossSpecies = math.max(critterViralCrossSpecies, 0.12f);
                critterViralContactChance = math.max(critterViralContactChance, 0.25f);
                critterViralEmergence *= 2f;
                cellSeedShare = math.max(cellSeedShare, 0.45f);
                cellGrazeFraction = math.max(cellGrazeFraction, 0.65f);
                break;
        }
        ValidateCritters();
        ValidateBiosphere();
    }

    // The list of an asset with every default species it lacks appended by name; existing entries and their order stay.
    // Fails on a list that is not made of default species, each once: nothing is to be written then.
    public static bool TryAppendSpecies(CritterSpeciesRule[] have, CritterSpeciesRule[] defaults, out CritterSpeciesRule[] merged,
        out string error)
    {
        merged = have;
        error = null;
        if (have == null || have.Length == 0) { error = "the list is empty"; return false; }
        for (int i = 0; i < have.Length; i++)
        {
            string name = have[i].name;
            if (IndexOfSpecies(defaults, name) < 0) { error = $"species {i} \"{name}\" is not a default species"; return false; }
            if (IndexOfSpecies(have, name) != i) { error = $"species \"{name}\" is listed twice"; return false; }
        }

        var result = new System.Collections.Generic.List<CritterSpeciesRule>(have);
        for (int i = 0; i < defaults.Length; i++)
            if (IndexOfSpecies(have, defaults[i].name) < 0) result.Add(defaults[i]);
        if (result.Count > CritterGenome.MaxSpecies) { error = $"more than {CritterGenome.MaxSpecies} species"; return false; }
        if (result.Count > have.Length) merged = result.ToArray();
        return true;
    }

    private static int IndexOfSpecies(CritterSpeciesRule[] species, string name)
    {
        for (int i = 0; i < species.Length; i++)
            if (species[i].name == name) return i;
        return -1;
    }
    public bool  CritterViewEnabled => critterViewEnabled;
    public float CritterViewRadius => critterViewRadius;
    public int   CritterViewMaxInstances => critterViewMaxInstances;
    public float CritterViewBaseSize => critterViewBaseSize;
    public Material CritterViewMaterial => critterViewMaterial;
    public int   CritterMaxObservers => critterMaxObservers;
    public float CritterPredatorTurn => critterPredatorTurn;

    public CritterParams BuildCritterParams()
    {
        return new CritterParams
        {
            Enabled           = crittersEnabled,
            Capacity          = math.max(critterCapacity, 16),
            MaxPopulation     = math.max(critterMaxPopulation, 16),
            TickInterval      = math.max(critterTickInterval, 0.02f),
            MaxStep           = math.max(critterMaxStep, critterTickInterval),
            FoundersPerChunk  = math.max(critterFoundersPerChunk, 0),
            ReseedRate        = math.max(critterReseedRate, 0f),
            ReseedRareBias    = math.max(critterReseedRareBias, 0f),
            ReseedMaxPerChunk = math.max(critterReseedMaxPerChunk, 0),
            FounderNoise      = math.saturate(critterFounderNoise),
            SenseRadius       = math.max(critterSenseRadius, 1f),
            ReachCells        = math.clamp(critterReachCells, 0, 4),
            DensityNorm       = math.max(critterDensityNorm, 1e-3f),
            MaxSpeed          = math.max(critterMaxSpeed, 0f),
            SizeSpeedExponent = math.max(critterSizeSpeedExponent, 0f),
            SpeedCostExponent = math.max(critterSpeedCostExponent, 1f),
            SpeedUpkeep       = math.max(critterSpeedUpkeep, 0f),
            MaxStepsPerTick   = math.clamp(critterMaxStepsPerTick, 1, 8),
            LegMaxCells       = math.max(critterLegMaxCells, 0),
            LegMaxSeconds     = math.max(critterLegMaxSeconds, 0f),
            TurnRate          = math.max(critterTurnRate, 0f),
            Wander            = math.max(critterWander, 0f),
            EnergyPerSize     = math.max(critterEnergyPerSize, 1e-3f),
            SatedFraction     = math.saturate(critterSatedFraction),
            BasalDrain        = math.max(critterBasalDrain, 0f),
            MoveCost          = math.max(critterMoveCost, 0f),
            DigestEfficiency  = math.saturate(critterDigestEfficiency),
            MeatEfficiency    = math.saturate(critterMeatEfficiency),
            AttackBase        = critterAttackBase,
            AttackSlope       = math.max(critterAttackSlope, 0f),
            AttackCost        = math.max(critterAttackCost, 0f),
            StrikeBase        = critterStrikeBase,
            StrikeSlope       = math.max(critterStrikeSlope, 0f),
            BirthCost         = math.max(critterBirthCost, 0f),
            ChildShare        = math.saturate(critterChildShare),
            MutationChance    = math.saturate(critterMutationChance),
            MutationSigma     = math.max(critterMutationSigma, 0f),
            CorpseMinEnergy   = math.max(critterCorpseMinEnergy, 0f),
            CellCapacity      = math.clamp(critterCellCapacity, 1, 8),
            FleeSpeed         = math.saturate(critterFleeSpeed),
            ViralGrowth       = math.max(critterViralGrowth, 0f),
            ViralDrainMul     = math.max(critterViralDrainMul, 0f),
            ViralClearance    = math.max(critterViralClearance, 0f),
            ImmuneClearance   = math.max(critterImmuneClearance, 0f),
            ImmuneUpkeep      = math.max(critterImmuneUpkeep, 0f),
            ViralContact      = math.saturate(critterViralContactChance),
            ViralStart        = math.saturate(critterViralLoadStart),
            ViralContactCells = math.clamp(critterViralContactCells, 0, 4),
            ViralCross        = math.saturate(critterViralCrossSpecies),
            ViralEmergence    = math.max(critterViralEmergence, 0f),
            GnawMinDiet       = math.saturate(critterGnawMinDiet),
            WoodBiteEnergy    = math.max(critterWoodBiteEnergy, 0f),
            WoodBitePortion   = math.saturate(critterWoodBitePortion),
            WoodDefence       = math.clamp(critterWoodDefence, 0f, 0.99f),
            WoodHeal          = math.max(critterWoodHeal, 0f),
            DeadWoodWearMul   = math.max(critterDeadWoodWearMul, 0f),
            StoneBitePortion  = math.saturate(critterStoneBitePortion),
            StoneBiteCost     = math.max(critterStoneBiteCost, 0f),
            StoneFertility    = math.max(critterStoneFertility, 0f),
            StoneFertilityCeiling = math.max(critterStoneFertilityCeiling, 0f),
            FoodSearchTicks   = LeverTicks(critterFoodSearchTicks),
            ThinkTicks        = LeverTicks(critterThinkTicks),
            TreadSample       = LeverTicks(critterTreadSample),
            FarTicks          = LeverTicks(critterFarTicks),
            FarMaxTurn        = math.max(critterFarMaxTurn, 0f),
            FarDistance       = math.max(lifeFarDistance, 0f),
        };
    }

    public int CritterThreadId => critterThreadId;
    public int CritterThreadUnits => critterThreadUnits;
    public float CritterThreadChance => critterThreadChance;

    private int LeverTicks(int ticks) => lifeLeversEnabled ? math.clamp(ticks, 1, 8) : 1;

    private void ValidateCritters()
    {
        lifeFarDistance = math.max(lifeFarDistance, 0f);
        critterFoodSearchTicks = math.clamp(critterFoodSearchTicks, 1, 8);
        critterThinkTicks = math.clamp(critterThinkTicks, 1, 8);
        critterTreadSample = math.clamp(critterTreadSample, 1, 8);
        critterFarTicks = math.clamp(critterFarTicks, 1, 8);
        critterFarMaxTurn = math.max(critterFarMaxTurn, 0f);
        critterCapacity = math.clamp(critterCapacity, 16, 4000000);
        critterMaxPopulation = math.clamp(critterMaxPopulation, 16, 4000000);
        critterTickInterval = math.max(critterTickInterval, 0.02f);
        critterCellCapacity = math.clamp(critterCellCapacity, 1, 8);
        critterReachCells = math.clamp(critterReachCells, 0, 4);
        critterMaxStepsPerTick = math.clamp(critterMaxStepsPerTick, 1, 8);
        critterLegMaxCells = math.max(critterLegMaxCells, 0);
        critterLegMaxSeconds = math.max(critterLegMaxSeconds, 0f);
        critterPredatorTurn = math.max(critterPredatorTurn, 0f);
        critterMaxStep = math.max(critterMaxStep, critterTickInterval);
        critterMaxObservers = math.clamp(critterMaxObservers, 0, 65536);
        critterViewRadius = math.max(critterViewRadius, 0f);
        critterViewMaxInstances = math.clamp(critterViewMaxInstances, 0, 200000);
        critterViewBaseSize = math.max(critterViewBaseSize, 0.01f);
        critterStrikePower = math.max(critterStrikePower, 0f);
        critterToxinCost = math.max(critterToxinCost, 0f);
        critterViralContactChance = math.saturate(critterViralContactChance);
        critterViralLoadStart = math.saturate(critterViralLoadStart);
        critterViralContactCells = math.clamp(critterViralContactCells, 0, 4);
        critterViralCrossSpecies = math.saturate(critterViralCrossSpecies);
        critterViralEmergence = math.max(critterViralEmergence, 0f);
        critterGnawMinDiet = math.saturate(critterGnawMinDiet);
        critterThreadId = math.max(critterThreadId, 0);
        critterThreadUnits = math.max(critterThreadUnits, 0);
        critterThreadChance = math.saturate(critterThreadChance);
        critterWoodBiteEnergy = math.max(critterWoodBiteEnergy, 0f);
        critterWoodBitePortion = math.saturate(critterWoodBitePortion);
        critterWoodDefence = math.clamp(critterWoodDefence, 0f, 0.99f);
        critterWoodHeal = math.max(critterWoodHeal, 0f);
        critterDeadWoodWearMul = math.max(critterDeadWoodWearMul, 0f);
        critterStoneBitePortion = math.saturate(critterStoneBitePortion);
        critterStoneBiteCost = math.max(critterStoneBiteCost, 0f);
        critterStoneFertility = math.max(critterStoneFertility, 0f);
        critterStoneFertilityCeiling = math.max(critterStoneFertilityCeiling, 0f);
        if (critterSpecies == null || critterSpecies.Length == 0) critterSpecies = new CritterSpeciesRule[1];
        if (critterSpecies.Length > CritterGenome.MaxSpecies) Array.Resize(ref critterSpecies, CritterGenome.MaxSpecies);
        for (int i = 0; i < critterSpecies.Length; i++)
        {
            ref var s = ref critterSpecies[i];
            s.weight = math.max(s.weight, 0f);
            s.founderEnergy = math.max(s.founderEnergy, 0f);
            s.scale = math.max(s.scale, 0.01f);
            s.controller = CritterGenome.Upgrade(s.controller);
            if (s.controller == null) s.controller = new float[CritterGenome.ControllerCount];
            else if (s.controller.Length != CritterGenome.ControllerCount) Array.Resize(ref s.controller, CritterGenome.ControllerCount);
        }
    }
}
