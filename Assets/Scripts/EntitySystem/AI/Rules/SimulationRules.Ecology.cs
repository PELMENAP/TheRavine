using UnityEngine;
using Unity.Mathematics;
using TheRavine.EntityControl.Virology;

public sealed partial class SimulationRules
{
    [SerializeField, FrameField] private float eatEnergyFood = 20f;
    [SerializeField, FrameField] private float starvationDamage = 12f;
    [SerializeField, FrameField] private float starvationEnergyReturn = 5f;
    [SerializeField, FrameField] private float starvationThreshold = 5f;
    [SerializeField, FrameField] private float basalEnergyDrain = 0.5f;
    [SerializeField, FrameField] private float eatRange = 2f;
    [SerializeField, FrameField] private float shareFoodDuration = 0.5f;
    [SerializeField, FrameField] private float breedMarginFraction = 0.5f;
    [SerializeField, FrameField] private float shareFoodTransferFraction = 0.2f;
    [SerializeField, FrameField] private float shareFoodVictimRatio = 0.8f;
    [SerializeField, FrameField] private float starvedHungerRise = 0.2f;
    [SerializeField, FrameField] private float corpseDangerMark = 2f;
    [SerializeField, FrameField] private float carryFullFraction = 0.5f;
    [SerializeField, FrameField] private float satedPauseMul = 1.8f;
    [SerializeField, FrameField] private float mapShareThreshold = 0.3f;
    [SerializeField, FrameField] private float storeFoodReward = 0.5f;
    [SerializeField, FrameField] private float winterThreshold = 0.5f;
    [SerializeField, FrameField] private float preWinterFraction = 0.15f;
    [SerializeField, FrameField] private float springThawFraction = 0.15f;
    [SerializeField, FrameField] private float preWinterHarvestBias = 1.5f;
    [SerializeField, FrameField] private float preWinterWorkerStimulus = 0.4f;
    [SerializeField, FrameField] private float winterDrainMul = 1.3f;
    [SerializeField] private float[] foodToxicity     = { 0f, 1f, 0f, 0f };
    [SerializeField] private float[] foodSize         = { 0f, 0f, 1f, 0f };
    [SerializeField] private float[] foodMeat         = { 0f, 0f, 0f, 1f };
    [SerializeField, FrameField] private float waterSpeedMul = 0.5f;
    [SerializeField, FrameField] private float waterDrainMul = 1.5f;
    [SerializeField, FrameField] private float hibernateEnterEnergy = 0.6f;
    [SerializeField, FrameField] private float hibernateDrainMul = 0.25f;
    [SerializeField, FrameField] private float hibernateWakeHpFraction = 0.4f;
    [SerializeField, FrameField] private float hibernateWakeCooldown = 20f;
    [SerializeField, FrameField] private float restNightMul = 2f;
    [SerializeField, FrameField] private float nightRestBias = 1.5f;
    [SerializeField, FrameField] private float digestRateRest = 4f;
    [SerializeField, FrameField] private float digestRateActive = 2.5f;
    [SerializeField, FrameField] private float digestEffRest = 0.95f;
    [SerializeField, FrameField] private float digestEffActive = 0.85f;
    [SerializeField, FrameField] private float stomachCapacityFraction = 0.6f;
    [SerializeField, FrameField] private float wellFedGainPerSecond = 0.05f;
    [SerializeField, FrameField] private float wellFedDecayPerSecond = 0.02f;
    [SerializeField, FrameField] private float wellFedBasalReduction = 0.3f;
    [SerializeField, FrameField] private float wellFedHealRate = 0.5f;
    [SerializeField, FrameField] private float wellFedHealMin = 0.3f;
    [Tooltip("An active body grows WellFed while its stomach is at least this full; a resting one grows it with any food in the stomach. Above 1: only rest.")]
    [SerializeField, FrameField] private float wellFedActiveFill = 0.5f;
    [SerializeField, FrameField] private float eatOverflowTolerance = 0.25f;
    [SerializeField, FrameField] private float restAfterEatDigestMul = 1.5f;
    [SerializeField, FrameField] private float nightStart = 0.85f;
    [SerializeField, FrameField] private float nightEnd = 0.15f;
    [SerializeField, FrameField] private float nightOutsideDrainMul = 1.5f;
    [SerializeField, FrameField] private float foodMinNutritionFraction = 0.3f;
    [SerializeField, FrameField] private float foodMaturityPerSecond = 0.01f;
    [Tooltip("Plants per second a bare chunk of fertility 1 grows; the rate falls to 0 as the chunk fills to foodChunkCapacity x fertility.")]
    [SerializeField, FrameField] private float foodGrowthRate = 0.18f;
    [Tooltip("Plants and fruit a chunk of fertility 1 holds; a fuller chunk grows none and refuses fruit.")]
    [SerializeField, FrameField] private float foodChunkCapacity = 120f;
    [Tooltip("Weight every plant species adds to its count in a chunk when a sprout picks a species: what brings a lost species back.")]
    [SerializeField, FrameField] private float plantImmigrationWeight = 0.35f;
    [Tooltip("Growth rate multiplier at midwinter; it follows the season smoothly to the summer value. Both 1: no season.")]
    [SerializeField, FrameField] private float foodGrowthWinter = 0.25f;
    [Tooltip("Growth rate multiplier at midsummer. The year's mean multiplier is the mean of the two.")]
    [SerializeField, FrameField] private float foodGrowthSummer = 1.75f;
    [Tooltip("Growth rate multiplier of plants in soil no rain has reached lately. Used only in a world with weather.")]
    [SerializeField, FrameField] private float plantDryGrowth = 0.65f;
    [Tooltip("Growth rate multiplier of plants in fully wet soil; between the two it follows the soil moisture. Rain is rare, so this is what a rain is worth.")]
    [SerializeField, FrameField] private float plantWetGrowth = 4f;
    [Tooltip("Seconds in which the soil under the plants loses half of the moisture of the last rain. 0: it follows the surface wetness.")]
    [SerializeField, FrameField] private float plantMoistureHalfLife = 400f;
    [Tooltip("Grown trees leave seeds in the soil of their chunk; wet soil wakes them. Off: trees return only by the spread of living ones.")]
    [SerializeField, FrameField] private bool treeSeedsEnabled = true;
    [Tooltip("Seeds a grown tree sheds per second.")]
    [SerializeField, FrameField] private float treeSeedRate = 0.002f;
    [Tooltip("Seeds of every tree species wind brings to a chunk per second: what returns a forest nothing is left of.")]
    [SerializeField, FrameField] private float treeSeedImmigration = 0.0005f;
    [Tooltip("Seeds of one species the soil of a chunk keeps.")]
    [SerializeField, FrameField] private float treeSeedCapacity = 20f;
    [Tooltip("Seconds in which half of the seeds rot. 0: never.")]
    [SerializeField, FrameField] private float treeSeedHalfLife = 3600f;
    [Tooltip("Chance per second of a seed to wake in fully wet soil of fertility 1; the season scales it as it scales the plants.")]
    [SerializeField, FrameField] private float treeGermination = 0.06f;
    [Tooltip("Wooden objects a chunk of fertility 1 holds before no seed wakes.")]
    [SerializeField, FrameField] private float treeChunkCapacity = 40f;
    [SerializeField, FrameField] private float pastureDepletionPerEat = 0.012f;
    [SerializeField, FrameField] private float pastureRecoveryPerSecond = 0.005f;
    [SerializeField, FrameField] private float soilReturnFraction = 0f;
    [SerializeField, FrameField] private float soilPerDepletion = 800f;
    [SerializeField, FrameField] private float compactionPerSecond = 0.05f;
    [SerializeField, FrameField] private float compactionHalfLife = 900f;
    [SerializeField, FrameField] private float compactionSpeedMul = 1.2f;
    [Tooltip("Chance that fully compacted soil refuses a new plant.")]
    [SerializeField, FrameField, Range(0f, 1f)] private float compactionFertilityLoss = 0.55f;
    [SerializeField, FrameField] private float compactionBodyEnergy = 100f;
    [SerializeField, FrameField] private float compactionReferenceSpeed = 3f;
    [SerializeField, FrameField] private float warmthDecayPerSecond = 0.1f;
    [Tooltip("Ambient warmth added in a chunk whose biomass (plants and wood) reaches warmthBiomassRef.")]
    [SerializeField, FrameField] private float warmthBiomassBonus = 0.4f;
    [Tooltip("Plants and wooden objects in a chunk at which warmthBiomassBonus is full.")]
    [SerializeField, FrameField] private float warmthBiomassRef = 60f;
    [Tooltip("Ambient warmth lost per world unit above the water level.")]
    [SerializeField, FrameField] private float warmthAltitudeDrop = 0.004f;
    [Tooltip("Greatest ambient warmth loss caused by altitude.")]
    [SerializeField, FrameField] private float warmthAltitudeMaxLoss = 0.8f;
    [Tooltip("How strongly ambient warmth lowers or raises basal drain (1 - ambient * mul).")]
    [SerializeField, FrameField] private float warmthAmbientDrainMul = 0.25f;
    [SerializeField, FrameField] private float warmthAmbientDrainMin = 0.7f;
    [SerializeField, FrameField] private float warmthAmbientDrainMax = 1.5f;
    [SerializeField, FrameField] private float seasonPeriod = 600f;
    [SerializeField, FrameField] private float ecologyTickInterval = 0.5f;
    [SerializeField, FrameField] private float ecologyMaxStep = 2f;
    [Tooltip("Most chunks one frame's ecology slice takes, so that a long frame does not make the next one longer. Raised when a full cycle would not fit ecologyMaxStep. 0: no limit.")]
    [SerializeField, FrameField] private int ecologyMaxChunksPerFrame = 32;
    [SerializeField, FrameField] private bool lifeJobsDeferred = true;
    [Tooltip("Cheaper evaluation of the same laws for critters and cells: critterFoodSearchTicks, critterThinkTicks, critterTreadSample, critterFarTicks, biosphereFarTicks. Off: each of them counts as 1. Headless runs turn it off unless -simSet names it.")]
    [SerializeField] private bool lifeLeversEnabled = true;
    [Tooltip("A chunk with no agent and no player within this distance is far: its critters and cells take longer, rarer steps. Keep it above critterViewRadius.")]
    [SerializeField] private float lifeFarDistance = 100f;
    [SerializeField, FrameField] private float largeFoodEnergy = 60f;
    [SerializeField, FrameField] private float largeFoodWindow = 3f;
    [SerializeField, FrameField] private float largeFoodShare = 0.5f;
    [SerializeField, FrameField] private float toxicNutritionMul = 0.5f;
    [SerializeField, FrameField] private float toxicDamage = 15f;
    [SerializeField, FrameField] private float eatSecondsPerEnergy = 0.05f;
    [SerializeField, FrameField] private float corpseMinEnergy = 2f;
    [SerializeField, FrameField] private int corpseSearchCells = 3;
    [SerializeField, FrameField] private int corpseFallbackCells = 8;
    [SerializeField, FrameField] private float corpseSpoilTau = 120f;
    [SerializeField, FrameField] private float corpseBiteEnergy = 6f;
    [SerializeField, FrameField] private float corpseFallbackEnergy = 12f;
    [SerializeField, FrameField] private float carrySpeedMul = 0.8f;
    [SerializeField, FrameField] private float carryPoiThreshold = 0.2f;
    [SerializeField, FrameField("BiomeFertilityTable")] private float[] biomeFertility = { 1f, 0.6f, 0.3f, 1.2f };
    [SerializeField, FrameField("BiomeToxicityTable")] private float[] biomeToxicity  = { 0.02f, 0.08f, 0.25f, 0.04f };
    [SerializeField, FrameField] private float hungerForageBias = 2f;
    [SerializeField, FrameField] private float hungerRestDrop = 3f;
    [SerializeField, FrameField] private float dietPlantFloor = 0.7f;
    [SerializeField, FrameField] private float dietMeatFloor = 0.7f;
    [SerializeField, FrameField] private float winterWiltTau = 120f;
    [SerializeField, FrameField] private float unreachableFoodSeconds = 120f;

    public float EatEnergyFood => eatEnergyFood;
    public float StarvationDamage => starvationDamage;
    public float StarvationEnergyReturn => starvationEnergyReturn;
    public float StarvationThreshold => starvationThreshold;
    public float BasalEnergyDrain => basalEnergyDrain;
    public float EatRange => eatRange;
    public float ShareFoodDuration => shareFoodDuration;
    public float BreedMarginFraction => breedMarginFraction;
    public float ShareFoodTransferFraction => shareFoodTransferFraction;
    public float ShareFoodVictimRatio => shareFoodVictimRatio;
    public float StarvedHungerRise => starvedHungerRise;
    public float CorpseDangerMark => corpseDangerMark;
    public float CarryFullFraction => carryFullFraction;
    public float SatedPauseMul => satedPauseMul;
    public float MapShareThreshold => mapShareThreshold;
    public float StoreFoodReward => storeFoodReward;
    public float WinterThreshold => winterThreshold;
    public float PreWinterFraction => preWinterFraction;
    public float SpringThawFraction => springThawFraction;
    public float PreWinterHarvestBias => preWinterHarvestBias;
    public float PreWinterWorkerStimulus => preWinterWorkerStimulus;
    public float WinterDrainMul => winterDrainMul;
    public float WaterSpeedMul => waterSpeedMul;
    public float WaterDrainMul => waterDrainMul;
    public float HibernateEnterEnergy => hibernateEnterEnergy;
    public float HibernateDrainMul => hibernateDrainMul;
    public float HibernateWakeHpFraction => hibernateWakeHpFraction;
    public float HibernateWakeCooldown => hibernateWakeCooldown;
    public float RestNightMul => restNightMul;
    public float NightRestBias => nightRestBias;
    public float DigestRateRest => digestRateRest;
    public float DigestRateActive => digestRateActive;
    public float DigestEffRest => digestEffRest;
    public float DigestEffActive => digestEffActive;
    public float StomachCapacityFraction => stomachCapacityFraction;
    public float WellFedGainPerSecond => wellFedGainPerSecond;
    public float WellFedDecayPerSecond => wellFedDecayPerSecond;
    public float WellFedBasalReduction => wellFedBasalReduction;
    public float WellFedHealRate => wellFedHealRate;
    public float WellFedHealMin => wellFedHealMin;
    public float WellFedActiveFill => wellFedActiveFill;
    public float EatOverflowTolerance => eatOverflowTolerance;
    public float RestAfterEatDigestMul => restAfterEatDigestMul;
    public float NightStart => nightStart;
    public float NightEnd => nightEnd;
    public float NightOutsideDrainMul => nightOutsideDrainMul;
    public float FoodMinNutritionFraction => foodMinNutritionFraction;
    public float FoodMaturityPerSecond => foodMaturityPerSecond;
    public float FoodGrowthRate => foodGrowthRate;
    public float FoodChunkCapacity => foodChunkCapacity;
    public float PlantImmigrationWeight => plantImmigrationWeight;
    public float FoodGrowthWinter => foodGrowthWinter;
    public float PlantDryGrowth => plantDryGrowth;
    public float PlantWetGrowth => plantWetGrowth;
    public float PlantMoistureHalfLife => plantMoistureHalfLife;
    public bool TreeSeedsEnabled => treeSeedsEnabled;
    public float TreeSeedRate => treeSeedRate;
    public float TreeSeedImmigration => treeSeedImmigration;
    public float TreeSeedCapacity => treeSeedCapacity;
    public float TreeSeedHalfLife => treeSeedHalfLife;
    public float TreeGermination => treeGermination;
    public float TreeChunkCapacity => treeChunkCapacity;
    public float FoodGrowthSummer => foodGrowthSummer;
    public float PastureDepletionPerEat => pastureDepletionPerEat;
    public float PastureRecoveryPerSecond => pastureRecoveryPerSecond;
    public float SoilReturnFraction => soilReturnFraction;
    public float SoilPerDepletion => soilPerDepletion;
    public float CompactionPerSecond => compactionPerSecond;
    public float CompactionHalfLife => compactionHalfLife;
    public float CompactionSpeedMul => compactionSpeedMul;
    public float CompactionFertilityLoss => compactionFertilityLoss;
    public float CompactionBodyEnergy => compactionBodyEnergy;
    public float CompactionReferenceSpeed => compactionReferenceSpeed;
    public float WarmthDecayPerSecond => warmthDecayPerSecond;
    public float WarmthBiomassBonus => warmthBiomassBonus;
    public float WarmthBiomassRef => warmthBiomassRef;
    public float WarmthAltitudeDrop => warmthAltitudeDrop;
    public float WarmthAltitudeMaxLoss => warmthAltitudeMaxLoss;
    public float WarmthAmbientDrainMul => warmthAmbientDrainMul;
    public float WarmthAmbientDrainMin => warmthAmbientDrainMin;
    public float WarmthAmbientDrainMax => warmthAmbientDrainMax;
    public float SeasonPeriod => seasonPeriod;
    public float EcologyTickInterval => ecologyTickInterval;
    public float EcologyMaxStep => ecologyMaxStep;
    public int EcologyMaxChunksPerFrame => ecologyMaxChunksPerFrame;
    public float LargeFoodEnergy => largeFoodEnergy;
    public float LargeFoodWindow => largeFoodWindow;
    public float LargeFoodShare => largeFoodShare;
    public float ToxicNutritionMul => toxicNutritionMul;
    public float ToxicDamage => toxicDamage;
    public float EatSecondsPerEnergy => eatSecondsPerEnergy;
    public float CorpseMinEnergy => corpseMinEnergy;
    public int CorpseSearchCells => corpseSearchCells;
    public int CorpseFallbackCells => corpseFallbackCells;
    public float CorpseSpoilTau => corpseSpoilTau;
    public float CorpseBiteEnergy => corpseBiteEnergy;
    public float CorpseFallbackEnergy => corpseFallbackEnergy;
    public float CarrySpeedMul => carrySpeedMul;
    public float CarryPoiThreshold => carryPoiThreshold;
    public float HungerForageBias => hungerForageBias;
    public float HungerRestDrop => hungerRestDrop;
    public float DietPlantFloor => dietPlantFloor;
    public float DietMeatFloor => dietMeatFloor;
    public float WinterWiltTau => winterWiltTau;
    public float UnreachableFoodSeconds => unreachableFoodSeconds;
}
