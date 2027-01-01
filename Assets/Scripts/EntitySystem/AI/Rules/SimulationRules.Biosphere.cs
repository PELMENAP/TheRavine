using System;
using UnityEngine;
using Unity.Mathematics;
using TheRavine.EntitySystem.Biosphere;

public sealed partial class SimulationRules
{
    [Serializable]
    public struct ChemTerm
    {
        public int substance;
        public int count;

        public ChemTerm(int substance, int count)
        {
            this.substance = substance;
            this.count = count;
        }
    }

    [Serializable]
    public struct SubstanceRule
    {
        public string name;
        public int4   composition;
        public float  diffusion;
        public float  reference;
        public float  exchange;
        [Tooltip("Harm per unit amount to a body that eats it; 0 for harmless substances.")]
        public float  toxicity;
    }

    [Serializable]
    public struct ReactionRule
    {
        public string name;
        public ChemTerm[] reactants;
        public ChemTerm[] products;
        public float rate;
        public float cellRate;
        public float energyYield;
    }

    [Serializable]
    public struct CellTypeRule
    {
        public string name;
        public float  uptakeMul;
        public float  drainMul;
        public float  fruitEnergy;
        public float  fruitInterval;
        [Tooltip("Weight of this type when bonded cells even out their energy: a cell of pull 3 holds three times the energy of a bonded cell of pull 1. 0 counts as 1.")]
        public float  bondPull;
        public float  visualScale;
        public Color  visualTint;
    }

    [Serializable]
    public struct CellSpeciesRule
    {
        public string name;
        public float  weight;
        public float  founderEnergy;
        public Color  color;
        public CellShape shape;
        public CellGene[] genome;
        [Tooltip("Optional fruiting-body ObjectInfo spawned when a bonded cluster fruits (e.g. a mushroom). Null falls back to generic Plant.")]
        public ObjectInfo fruitingBody;
        [Tooltip("Minimum pooled energy of a bonded cluster (self + bonded neighbours) required to fruit. 0 disables cluster-pool gating.")]
        public float  fruitPoolThreshold;
        [Tooltip("Minimum chunk soil moisture (0..1) required to fruit. 0 disables moisture gating.")]
        [Range(0f, 1f)] public float minMoisture;
        [Tooltip("Minimum SeasonClock.Value (-1..1) required to fruit. -1 allows any season.")]
        [Range(-1f, 1f)] public float minSeason;
        [Tooltip("Minimum local SoilGrid humus before humusStarveDrain applies. 0 disables.")]
        public float  minHumus;
        [Tooltip("Extra basal drain per second when local humus falls below minHumus.")]
        public float  humusStarveDrain;
        [Tooltip("Extra basal drain per second scaled by local SoilGrid compaction (0..1).")]
        public float  compactionDrain;
        [Tooltip("Extra basal drain per second while the terrain tile is burning.")]
        public float  fireDrain;
        [Tooltip("Minimum bonded neighbours required before a cell can emit a fruiting body.")]
        [Range(0, 8)] public int minBondsForFruit;
        [Tooltip("Appearance only: draw subtle pale hyphal web on ground near viewer. Never read by simulation.")]
        public bool   myceliumWeb;
    }

    [SerializeField, FrameField] private bool biosphereEnabled = true;
    [SerializeField] private int   biosphereFieldSide = 8;
    [SerializeField] private int   biosphereMaxCellsPerChunk = 1024;
    [SerializeField] private int   biosphereFoundersPerChunk = 16;
    [SerializeField] private bool cellSelection;
    [SerializeField, Min(0)] private int cellStreamCache = 32;
    [SerializeField, Range(0f, 1f)] private float cellStructureShare = 0.25f;
    [SerializeField] private float biosphereReseedRate = 0.2f;
    [SerializeField] private float biosphereReseedRareBias = 0f;
    [Tooltip("A chunk gets reseed founders only while it has no cells, so a species that lost a chunk is not revived next to the winner. Off: any chunk below biosphereReseedMaxCells.")]
    [SerializeField] private bool  biosphereReseedEmptyOnly = true;
    [SerializeField] private int   biosphereReseedMaxCells = 64;
    [SerializeField] private int   biosphereFruitPerChunkTick = 4;
    [SerializeField] private int   biosphereFruitSearchCells = 2;
    [Tooltip("Share of a fruit's nutrition an eater carries as a seed instead of digesting it, when its gut is free.")]
    [SerializeField, FrameField, Range(0f, 0.9f)] private float cellSeedShare = 0.25f;
    [Tooltip("Seconds a swallowed seed stays in the gut before it is dropped under the carrier.")]
    [SerializeField, FrameField] private float cellSeedGutSeconds = 30f;
    [Tooltip("Share of a cell's energy and of each substance a critter takes with one graze.")]
    [SerializeField, Range(0f, 1f)] private float cellGrazeFraction = 0.45f;
    [SerializeField] private int   biosphereMorphogens = 2;
    [SerializeField] private float biosphereMorphogenDiffusion0 = 0.2f;
    [SerializeField] private float biosphereMorphogenDiffusion1 = 0.2f;
    [SerializeField] private float biosphereMorphogenDiffusion2 = 0.2f;
    [SerializeField] private float biosphereMorphogenDiffusion3 = 0.2f;
    [SerializeField] private float biosphereMorphogenDecay0 = 0.2f;
    [SerializeField] private float biosphereMorphogenDecay1 = 0.2f;
    [SerializeField] private float biosphereMorphogenDecay2 = 0.2f;
    [SerializeField] private float biosphereMorphogenDecay3 = 0.2f;
    [SerializeField] private float reactionMinExtent = 1e-6f;
    [SerializeField] private float cellUptakeRate = 0.3f;
    [SerializeField] private float cellExcretionRate = 0.05f;
    [SerializeField] private float cellContentCapacity = 2f;
    [SerializeField] private float cellSoilUptake = 0.2f;
    [SerializeField] private float cellBasalDrain = 0.03f;
    [SerializeField] private float cellEnergyMax = 10f;
    [SerializeField] private float cellDivideEnergy = 4f;
    [SerializeField] private float cellDivideCost = 1f;
    [SerializeField] private float cellDivideChildShare = 0.5f;
    [SerializeField] private float cellMutationChance = 0.2f;
    [SerializeField] private float cellMutationSigma = 0.1f;
    [SerializeField] private float cellMorphogenCost = 0.02f;
    [Tooltip("Energy per second an Adhere gene of rate 1 costs, bonded or not.")]
    [SerializeField, Min(0f)] private float cellAdhesionCost = 0.004f;
    [Tooltip("Part of the difference in energy and substances that two cells bonded at strength 1 even out per second. 0 turns the exchange off.")]
    [SerializeField, Min(0f)] private float cellBondShareRate = 0.5f;
    [Tooltip("How much less a critter bites off a cell with all eight neighbours bonded; a rim cell is guarded in proportion to its bonds.")]
    [SerializeField, Range(0f, 1f)] private float cellBondGuard = 0.55f;
    [Tooltip("How much less basal drain a cell with all eight neighbours bonded pays.")]
    [SerializeField, Range(0f, 1f)] private float cellBondDrainSave = 0.6f;
    [Tooltip("Cells a chunk can send over its borders in one tick; a full outbox means no such division. Spores have their own limit.")]
    [SerializeField, Range(0, 64)] private int   biosphereEmigrantsPerChunkTick = 8;
    [Tooltip("Spores a chunk can send in one tick, on top of the border limit, so spores never take the places of border divisions.")]
    [SerializeField, Range(0, 64)] private int   biosphereSporesPerChunkTick = 2;
    [Tooltip("Energy a cell needs before a firing Spore gene emits a spore.")]
    [SerializeField] private float cellSporeEnergy = 3f;
    [Tooltip("Energy a spore costs on top of the child share.")]
    [SerializeField] private float cellSporeCost = 1f;
    [Tooltip("Spore distance in world cells at gene rate 1 (rate × this); 192 is three chunks.")]
    [SerializeField] private float biosphereSporeMaxCells = 192f;
    [Tooltip("Multiplies the dt of the whole biosphere step: cells, reactions, diffusion, exchange, fruit timers and the reseed budget. Soil regeneration outside the biosphere is not scaled.")]
    [SerializeField, Range(0.1f, 8f)] private float biosphereTimeScale = 1f;
    [Tooltip("The cells of a far chunk (lifeFarDistance) take one step in this many ticks, over the whole time that passed; the field keeps its usual steps. 1: every tick. Needs lifeLeversEnabled.")]
    [SerializeField, Range(1, 8)] private int biosphereFarTicks = 2;

    [SerializeField] private bool  biosphereViewEnabled = true;
    [SerializeField] private float biosphereViewRadius = 120f;
    [SerializeField] private float biosphereViewRefreshDistance = 20f;
    [SerializeField] private int   biosphereViewMaxInstances = 60000;
    [SerializeField] private float biosphereViewCellSize = 1.4f;
    [SerializeField] private float biosphereViewEnergyScaleMin = 0.6f;
    [SerializeField] private Material biosphereViewMaterial;
    [Tooltip("Appearance only: max alpha of the pale hyphal ground web signifier.")]
    [SerializeField, Range(0f, 1f)] private float myceliumWebAlpha = 0.45f;
    [Tooltip("Appearance only: bonded mycelium neighbour share corresponding to full web opacity.")]
    [SerializeField, Range(0.05f, 1f)] private float myceliumWebDensityRef = 0.625f;

    [SerializeField] private string[] biosphereElements = { "C", "H", "O", "N" };

    [SerializeField] private SubstanceRule[] biosphereSubstances =
    {
        new SubstanceRule { name = "Water",         composition = new int4(0, 2, 1, 0),  diffusion = 0.05f, reference = 4f,   exchange = 0.02f },
        new SubstanceRule { name = "CarbonDioxide", composition = new int4(1, 0, 2, 0),  diffusion = 0.1f,  reference = 2f,   exchange = 0.02f },
        new SubstanceRule { name = "Oxygen",        composition = new int4(0, 0, 2, 0),  diffusion = 0.1f,  reference = 3f,   exchange = 0.02f },
        new SubstanceRule { name = "Glucose",       composition = new int4(6, 12, 6, 0), diffusion = 0.02f, reference = 0.5f, exchange = 0.05f },
        new SubstanceRule { name = "Ammonia",       composition = new int4(0, 3, 0, 1),  diffusion = 0.08f, reference = 0.5f, exchange = 0.02f },
        new SubstanceRule { name = "Glycine",       composition = new int4(2, 5, 2, 1),  diffusion = 0.02f, reference = 0.1f, exchange = 0.01f },
        new SubstanceRule { name = "Urea",          composition = new int4(1, 4, 1, 2),  diffusion = 0.03f, reference = 0f,   exchange = 0.02f },
        new SubstanceRule { name = "Ethanol",       composition = new int4(2, 6, 1, 0),  diffusion = 0.05f, reference = 0f,   exchange = 0.03f },
    };

    [SerializeField] private ReactionRule[] biosphereReactions =
    {
        new ReactionRule
        {
            name = "Respiration",
            reactants = new[] { new ChemTerm(3, 1), new ChemTerm(2, 6) },
            products  = new[] { new ChemTerm(1, 6), new ChemTerm(0, 6) },
            rate = 0f, cellRate = 0.5f, energyYield = 10f
        },
        new ReactionRule
        {
            name = "Fermentation",
            reactants = new[] { new ChemTerm(3, 1) },
            products  = new[] { new ChemTerm(7, 2), new ChemTerm(1, 2) },
            rate = 0.002f, cellRate = 0.2f, energyYield = 1.5f
        },
        new ReactionRule
        {
            name = "EthanolOxidation",
            reactants = new[] { new ChemTerm(7, 1), new ChemTerm(2, 3) },
            products  = new[] { new ChemTerm(1, 2), new ChemTerm(0, 3) },
            rate = 0f, cellRate = 0.3f, energyYield = 4f
        },
        new ReactionRule
        {
            name = "GlycineCatabolism",
            reactants = new[] { new ChemTerm(5, 2), new ChemTerm(2, 3) },
            products  = new[] { new ChemTerm(1, 4), new ChemTerm(4, 2), new ChemTerm(0, 2) },
            rate = 0f, cellRate = 0.1f, energyYield = 5f
        },
        new ReactionRule
        {
            name = "GlycineSynthesis",
            reactants = new[] { new ChemTerm(1, 4), new ChemTerm(4, 2), new ChemTerm(0, 2) },
            products  = new[] { new ChemTerm(5, 2), new ChemTerm(2, 3) },
            rate = 0f, cellRate = 0.05f, energyYield = -6f
        },
        new ReactionRule
        {
            name = "UreaHydrolysis",
            reactants = new[] { new ChemTerm(6, 1), new ChemTerm(0, 1) },
            products  = new[] { new ChemTerm(1, 1), new ChemTerm(4, 2) },
            rate = 0.01f, cellRate = 0.1f, energyYield = 0.5f
        },
        new ReactionRule
        {
            name = "UreaSynthesis",
            reactants = new[] { new ChemTerm(1, 1), new ChemTerm(4, 2) },
            products  = new[] { new ChemTerm(6, 1), new ChemTerm(0, 1) },
            rate = 0f, cellRate = 0.05f, energyYield = -0.6f
        },
    };

    [SerializeField] private CellTypeRule[] biosphereCellTypes =
    {
        new CellTypeRule { name = "Base",  uptakeMul = 1f,   drainMul = 1f,   fruitEnergy = 0f, fruitInterval = 0f, bondPull = 1f, visualScale = 1f, visualTint = Color.white },
        new CellTypeRule { name = "Root",  uptakeMul = 2f,   drainMul = 1.2f, fruitEnergy = 0f, fruitInterval = 0f, bondPull = 1f, visualScale = 0.7f, visualTint = new Color(0.6f, 0.6f, 0.6f, 1f) },
        new CellTypeRule { name = "Fruit", uptakeMul = 0.5f, drainMul = 1.5f, fruitEnergy = 6f, fruitInterval = 20f, bondPull = 3f, visualScale = 1.4f, visualTint = new Color(1.3f, 1.3f, 1.3f, 1f) },
    };

    [SerializeField] private CellSpeciesRule[] cellSpecies =
    {
        new CellSpeciesRule
        {
            name = "Colony", weight = 1f, founderEnergy = 3f,
            color = new Color(0.35f, 0.8f, 0.35f, 1f), shape = CellShape.Sphere,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.3f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.6f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.8f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 30f, rate = 0f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 0, threshold = 0f, rate = 0.8f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 12f, rate = 0.25f },
            }
        },
        new CellSpeciesRule
        {
            name = "Pioneer", weight = 1f, founderEnergy = 3f,
            color = new Color(0.95f, 0.75f, 0.2f, 1f), shape = CellShape.Cube,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.5f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.8f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 12f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Apoptosis, arg = 0, threshold = 24f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 4f, rate = 0.6f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 1, threshold = 4f, rate = 0.5f },
            }
        },
        new CellSpeciesRule
        {
            name = "Fruiter", weight = 1f, founderEnergy = 4f,
            color = new Color(0.9f, 0.25f, 0.4f, 1f), shape = CellShape.Capsule,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.3f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.55f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.55f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 40f, rate = 0f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 2, threshold = 0f, rate = 0.8f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 9f, rate = 0.15f },
            }
        },
        new CellSpeciesRule
        {
            name = "Loner", weight = 0.5f, founderEnergy = 3f,
            color = new Color(0.3f, 0.6f, 0.95f, 1f), shape = CellShape.Cylinder,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 1, threshold = 0f, rate = 0.4f },
                new CellGene { sensor = GeneSensor.Morphogen1, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 1, threshold = 1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 25f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen1, compare = GeneCompare.Above, action = GeneAction.Apoptosis, arg = 0, threshold = 8f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen1, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 2.5f, rate = 0.4f },
            }
        },
        new CellSpeciesRule
        {
            name = "AspenBoleteMycelium", weight = 0.4f, founderEnergy = 4f,
            color = new Color(0.86f, 0.80f, 0.66f, 1f), shape = CellShape.Sphere,
            fruitPoolThreshold = 10f, minMoisture = 0.25f, minSeason = -0.35f,
            minHumus = 0.08f, humusStarveDrain = 0.25f, compactionDrain = 0.2f, fireDrain = 2f,
            minBondsForFruit = 1, myceliumWeb = true,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.2f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 10, threshold = 0f, rate = 0.9f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Detritus, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 0.05f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 28f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 12f, rate = 0.2f },
            }
        },
        new CellSpeciesRule
        {
            name = "BirchBoleteMycelium", weight = 0.4f, founderEnergy = 4f,
            color = new Color(0.82f, 0.79f, 0.71f, 1f), shape = CellShape.Sphere,
            fruitPoolThreshold = 10f, minMoisture = 0.25f, minSeason = -0.35f,
            minHumus = 0.08f, humusStarveDrain = 0.25f, compactionDrain = 0.2f, fireDrain = 2f,
            minBondsForFruit = 1, myceliumWeb = true,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.2f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 11, threshold = 0f, rate = 0.9f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Detritus, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 0.05f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 28f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 12f, rate = 0.2f },
            }
        },
        new CellSpeciesRule
        {
            name = "PorchiniMycelium", weight = 0.35f, founderEnergy = 4.5f,
            color = new Color(0.88f, 0.82f, 0.62f, 1f), shape = CellShape.Sphere,
            fruitPoolThreshold = 12f, minMoisture = 0.28f, minSeason = -0.30f,
            minHumus = 0.10f, humusStarveDrain = 0.28f, compactionDrain = 0.22f, fireDrain = 2f,
            minBondsForFruit = 1, myceliumWeb = true,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.22f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 12, threshold = 0f, rate = 0.92f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Detritus, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 0.05f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 32f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 13f, rate = 0.18f },
            }
        },
        new CellSpeciesRule
        {
            name = "SaffronMycelium", weight = 0.35f, founderEnergy = 4f,
            color = new Color(0.90f, 0.78f, 0.56f, 1f), shape = CellShape.Sphere,
            fruitPoolThreshold = 10f, minMoisture = 0.30f, minSeason = -0.25f,
            minHumus = 0.08f, humusStarveDrain = 0.25f, compactionDrain = 0.2f, fireDrain = 2f,
            minBondsForFruit = 1, myceliumWeb = true,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.2f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 13, threshold = 0f, rate = 0.9f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Detritus, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 0.05f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 28f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 12f, rate = 0.2f },
            }
        },
        new CellSpeciesRule
        {
            name = "ToadstoolMycelium", weight = 0.35f, founderEnergy = 4f,
            color = new Color(0.88f, 0.77f, 0.74f, 1f), shape = CellShape.Sphere,
            fruitPoolThreshold = 9f, minMoisture = 0.20f, minSeason = -0.50f,
            minHumus = 0.06f, humusStarveDrain = 0.22f, compactionDrain = 0.2f, fireDrain = 2f,
            minBondsForFruit = 1, myceliumWeb = true,
            genome = new[]
            {
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Produce, arg = 0, threshold = 0f, rate = 0.2f },
                new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Above, action = GeneAction.Adhere, arg = 14, threshold = 0f, rate = 0.9f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Below, action = GeneAction.SetType, arg = 1, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Bonds, compare = GeneCompare.Above, action = GeneAction.SetType, arg = 2, threshold = 0.1f, rate = 0f },
                new CellGene { sensor = GeneSensor.Detritus, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 0.05f, rate = 0f },
                new CellGene { sensor = GeneSensor.Timer, compare = GeneCompare.Above, action = GeneAction.Divide, arg = 0, threshold = 26f, rate = 0f },
                new CellGene { sensor = GeneSensor.Morphogen0, compare = GeneCompare.Above, action = GeneAction.Spore, arg = 0, threshold = 11f, rate = 0.22f },
            }
        },
    };

    public bool BiosphereEnabled => biosphereEnabled;
    public float CellSeedShare => cellSeedShare;
    public float CellSeedGutSeconds => cellSeedGutSeconds;
    public bool BiosphereViewEnabled => biosphereViewEnabled;
    public float BiosphereViewRadius => biosphereViewRadius;
    public float BiosphereViewRefreshDistance => biosphereViewRefreshDistance;
    public int BiosphereViewMaxInstances => biosphereViewMaxInstances;
    public float BiosphereViewCellSize => biosphereViewCellSize;
    public float BiosphereViewEnergyScaleMin => biosphereViewEnergyScaleMin;
    public Material BiosphereViewMaterial => biosphereViewMaterial;
    public float MyceliumWebAlpha => myceliumWebAlpha;
    public float MyceliumWebDensityRef => myceliumWebDensityRef;

    public enum BiosphereRuleVariant : byte
    {
        SolitarySporers = 0,
        MycelialWeb = 1,
        ChemicalCompetitors = 2,
    }

    public static bool TryParseBiosphereVariant(string name, out BiosphereRuleVariant variant)
    {
        variant = BiosphereRuleVariant.SolitarySporers;
        if (string.IsNullOrWhiteSpace(name)) return false;
        return Enum.TryParse(name.Trim(), true, out variant) && Enum.IsDefined(typeof(BiosphereRuleVariant), variant);
    }

    // Applies a data-only biosphere comparison profile to this in-memory rules instance without touching the asset file.
    public void ApplyBiosphereVariant(BiosphereRuleVariant variant)
    {
        switch (variant)
        {
            case BiosphereRuleVariant.SolitarySporers:
                cellAdhesionCost *= 2f;
                cellBondShareRate *= 0.25f;
                biosphereSporeMaxCells *= 1.75f;
                biosphereSporesPerChunkTick = math.min(biosphereSporesPerChunkTick + 2, 64);
                cellSporeEnergy *= 0.75f;
                break;

            case BiosphereRuleVariant.MycelialWeb:
                cellAdhesionCost *= 0.5f;
                cellBondShareRate *= 2f;
                cellBondDrainSave = math.max(cellBondDrainSave, 0.75f);
                cellBondGuard = math.max(cellBondGuard, 0.70f);
                if (biosphereCellTypes != null && biosphereCellTypes.Length > 2)
                    biosphereCellTypes[2].bondPull = math.max(biosphereCellTypes[2].bondPull, 4.5f);
                break;

            case BiosphereRuleVariant.ChemicalCompetitors:
                cellMorphogenCost *= 0.5f;
                biosphereMorphogenDiffusion0 *= 1.4f;
                biosphereMorphogenDiffusion1 *= 1.4f;
                biosphereMorphogenDiffusion2 *= 1.4f;
                biosphereMorphogenDiffusion3 *= 1.4f;
                cellUptakeRate *= 1.5f;
                cellExcretionRate *= 1.6f;
                if (biosphereSubstances != null)
                {
                    for (int i = 0; i < biosphereSubstances.Length; i++)
                    {
                        if (biosphereSubstances[i].name == "Ethanol" || biosphereSubstances[i].name == "Urea")
                            biosphereSubstances[i].toxicity = math.max(biosphereSubstances[i].toxicity, 0.25f);
                    }
                }
                break;
        }
        ValidateBiosphere();
    }
    public string[] BiosphereElements => biosphereElements;
    public SubstanceRule[] BiosphereSubstances => biosphereSubstances;
    public ReactionRule[] BiosphereReactions => biosphereReactions;
    public CellTypeRule[] BiosphereCellTypes => biosphereCellTypes;
    public CellSpeciesRule[] BiosphereSpecies => cellSpecies;
    public int BiosphereMorphogens => biosphereMorphogens;

    public float BiosphereMorphogenDiffusion(int channel)
    {
        switch (channel)
        {
            case 0: return biosphereMorphogenDiffusion0;
            case 1: return biosphereMorphogenDiffusion1;
            case 2: return biosphereMorphogenDiffusion2;
            default: return biosphereMorphogenDiffusion3;
        }
    }

    public float BiosphereMorphogenDecay(int channel)
    {
        switch (channel)
        {
            case 0: return biosphereMorphogenDecay0;
            case 1: return biosphereMorphogenDecay1;
            case 2: return biosphereMorphogenDecay2;
            default: return biosphereMorphogenDecay3;
        }
    }

    private static int NormalizeFieldSide(int value)
        => math.clamp(math.ceilpow2(math.max(value, 1)), 1, CellTickJob.ChunkSide);

    public BiosphereParams BuildBiosphereParams()
    {
        int side = NormalizeFieldSide(biosphereFieldSide);
        return new BiosphereParams
        {
            Enabled           = biosphereEnabled,
            FieldSide         = side,
            MaxCellsPerChunk  = math.clamp(biosphereMaxCellsPerChunk, 1, 4095),
            FoundersPerChunk  = math.max(biosphereFoundersPerChunk, 0),
            Selection = cellSelection,
            StreamCache = math.max(0, cellStreamCache),
            StructureShare = math.saturate(cellStructureShare),
            ReseedRate        = math.max(biosphereReseedRate, 0f),
            ReseedRareBias    = math.max(biosphereReseedRareBias, 0f),
            ReseedMaxCells    = math.clamp(biosphereReseedMaxCells, 0, 4095),
            FruitPerChunkTick = math.max(biosphereFruitPerChunkTick, 0),
            FruitSearchCells  = math.max(biosphereFruitSearchCells, 0),
            Morphogens        = math.clamp(biosphereMorphogens, 0, CellProgram.MaxMorphogens),
            ReactionMinExtent = math.max(reactionMinExtent, 0f),
            UptakeRate        = math.max(cellUptakeRate, 0f),
            ExcretionRate     = math.max(cellExcretionRate, 0f),
            ContentCapacity   = math.max(cellContentCapacity, 0f),
            SoilUptake        = math.max(cellSoilUptake, 0f),
            BasalDrain        = math.max(cellBasalDrain, 0f),
            EnergyMax         = math.max(cellEnergyMax, 1e-3f),
            DivideEnergy      = math.max(cellDivideEnergy, 0f),
            DivideCost        = math.clamp(cellDivideCost, 0f, math.max(cellDivideEnergy, 0f)),
            DivideChildShare  = math.saturate(cellDivideChildShare),
            MutationChance    = math.saturate(cellMutationChance),
            MutationSigma     = math.max(cellMutationSigma, 0f),
            MorphogenCost     = math.max(cellMorphogenCost, 0f),
            GrazeFraction     = math.saturate(cellGrazeFraction),
            AdhesionCost      = math.max(cellAdhesionCost, 0f),
            BondShareRate     = math.max(cellBondShareRate, 0f),
            BondGuard         = math.saturate(cellBondGuard),
            BondDrainSave     = math.saturate(cellBondDrainSave),
            EmigrantsPerChunkTick = math.clamp(biosphereEmigrantsPerChunkTick, 0, 64),
            SporesPerChunkTick = math.clamp(biosphereSporesPerChunkTick, 0, 64),
            SporeEnergy       = math.max(cellSporeEnergy, math.max(cellSporeCost, 0f)),
            SporeCost         = math.max(cellSporeCost, 0f),
            SporeMaxCells     = math.max(biosphereSporeMaxCells, 1f),
            TimeScale         = math.clamp(biosphereTimeScale, 0.1f, 8f),
            ReseedEmptyOnly   = biosphereReseedEmptyOnly,
            FarTicks          = LeverTicks(biosphereFarTicks),
            FarDistance       = math.max(lifeFarDistance, 0f),
            MyceliumWebAlpha  = math.saturate(myceliumWebAlpha),
            MyceliumWebDensityRef = math.clamp(myceliumWebDensityRef, 0.05f, 1f)
        };
    }

    private void ValidateBiosphere()
    {
        biosphereViewRadius = math.max(biosphereViewRadius, 0f);
        biosphereViewRefreshDistance = math.max(biosphereViewRefreshDistance, 0.1f);
        biosphereViewMaxInstances = math.clamp(biosphereViewMaxInstances, 0, 200000);
        biosphereViewCellSize = math.max(biosphereViewCellSize, 0.01f);
        biosphereViewEnergyScaleMin = math.saturate(biosphereViewEnergyScaleMin);
        myceliumWebAlpha = math.saturate(myceliumWebAlpha);
        myceliumWebDensityRef = math.clamp(myceliumWebDensityRef, 0.05f, 1f);
        biosphereFieldSide = NormalizeFieldSide(biosphereFieldSide);
        biosphereMaxCellsPerChunk = math.clamp(biosphereMaxCellsPerChunk, 1, 4095);
        biosphereFoundersPerChunk = math.max(biosphereFoundersPerChunk, 0);
        biosphereReseedRate = math.max(biosphereReseedRate, 0f);
        biosphereReseedRareBias = math.max(biosphereReseedRareBias, 0f);
        biosphereReseedMaxCells = math.clamp(biosphereReseedMaxCells, 0, 4095);
        biosphereFruitPerChunkTick = math.max(biosphereFruitPerChunkTick, 0);
        biosphereFruitSearchCells = math.max(biosphereFruitSearchCells, 0);
        biosphereEmigrantsPerChunkTick = math.clamp(biosphereEmigrantsPerChunkTick, 0, 64);
        biosphereSporesPerChunkTick = math.clamp(biosphereSporesPerChunkTick, 0, 64);
        cellSporeCost = math.max(cellSporeCost, 0f);
        cellSporeEnergy = math.max(cellSporeEnergy, cellSporeCost);
        biosphereSporeMaxCells = math.max(biosphereSporeMaxCells, 1f);
        biosphereTimeScale = math.clamp(biosphereTimeScale, 0.1f, 8f);
        biosphereFarTicks = math.clamp(biosphereFarTicks, 1, 8);
        cellSeedShare = math.clamp(cellSeedShare, 0f, 0.9f);
        cellSeedGutSeconds = math.max(cellSeedGutSeconds, 1f);
        cellGrazeFraction = math.saturate(cellGrazeFraction);
        cellAdhesionCost = math.max(cellAdhesionCost, 0f);
        cellBondShareRate = math.max(cellBondShareRate, 0f);
        cellBondGuard = math.saturate(cellBondGuard);
        cellBondDrainSave = math.saturate(cellBondDrainSave);
        if (biosphereSubstances != null)
            for (int i = 0; i < biosphereSubstances.Length; i++) biosphereSubstances[i].toxicity = math.max(biosphereSubstances[i].toxicity, 0f);
        biosphereMorphogens = math.clamp(biosphereMorphogens, 0, CellProgram.MaxMorphogens);
        if (biosphereElements == null || biosphereElements.Length != ChemistryTable.MaxElements)
            Array.Resize(ref biosphereElements, ChemistryTable.MaxElements);
        if (biosphereSubstances == null || biosphereSubstances.Length == 0) biosphereSubstances = new SubstanceRule[1];
        if (biosphereSubstances.Length > ChemistryTable.MaxSubstances) Array.Resize(ref biosphereSubstances, ChemistryTable.MaxSubstances);
        if (biosphereReactions == null) biosphereReactions = Array.Empty<ReactionRule>();
        if (biosphereReactions.Length > ChemistryTable.MaxReactions) Array.Resize(ref biosphereReactions, ChemistryTable.MaxReactions);
        if (biosphereCellTypes == null || biosphereCellTypes.Length == 0) biosphereCellTypes = new CellTypeRule[1];
        if (biosphereCellTypes.Length > CellProgram.MaxTypes) Array.Resize(ref biosphereCellTypes, CellProgram.MaxTypes);
        if (cellSpecies == null || cellSpecies.Length == 0) cellSpecies = new CellSpeciesRule[1];
        if (cellSpecies.Length > CellProgram.MaxSpecies) Array.Resize(ref cellSpecies, CellProgram.MaxSpecies);
        for (int i = 0; i < cellSpecies.Length; i++)
        {
            cellSpecies[i].weight = math.max(cellSpecies[i].weight, 0f);
            cellSpecies[i].founderEnergy = math.max(cellSpecies[i].founderEnergy, 0f);
            cellSpecies[i].fruitPoolThreshold = math.max(cellSpecies[i].fruitPoolThreshold, 0f);
            cellSpecies[i].minMoisture = math.saturate(cellSpecies[i].minMoisture);
            cellSpecies[i].minSeason = math.clamp(cellSpecies[i].minSeason, -1f, 1f);
            cellSpecies[i].minHumus = math.max(cellSpecies[i].minHumus, 0f);
            cellSpecies[i].humusStarveDrain = math.max(cellSpecies[i].humusStarveDrain, 0f);
            cellSpecies[i].compactionDrain = math.max(cellSpecies[i].compactionDrain, 0f);
            cellSpecies[i].fireDrain = math.max(cellSpecies[i].fireDrain, 0f);
            cellSpecies[i].minBondsForFruit = math.clamp(cellSpecies[i].minBondsForFruit, 0, 8);
            if (cellSpecies[i].genome == null) cellSpecies[i].genome = Array.Empty<CellGene>();
            if (cellSpecies[i].genome.Length > CellProgram.GenomeSize) Array.Resize(ref cellSpecies[i].genome, CellProgram.GenomeSize);
        }
        cellDivideCost = math.clamp(cellDivideCost, 0f, math.max(cellDivideEnergy, 0f));
    }
}
