using TheRavine.EntitySystem.AI.Colony;
using System;
using System.Collections.Generic;
using Unity.Mathematics;

public sealed class ColonyState : IDisposable
{
    public readonly int Index;
    public readonly int ColonyId;
    public readonly NestState Nest;
    public SharedHierarchicalBrain Brain { get; private set; }
    public int BrainSlot { get; set; } = -1;
    public bool OwnsBrain { get; set; } = true;
    public int Stage { get; set; }
    public bool IsFar { get; set; }
    internal double LastFarStep = double.NaN;
    internal float FarBuildCredit;
    internal float ProducedFood, ProducedStone, ConsumedFood, ConsumedFuel;
    public bool PersistentSite;
    public int ParentColony;
    public byte PatternCode { get; private set; }

    internal void FoundPattern(ColonyState parent)
    {
        PatternCode = IsWild ? (byte)0 : parent == null ? ColonyPattern.Founder(ColonyId)
            : ColonyPattern.Daughter(parent.PatternCode, ColonyId);
    }
    public float Fuel, Harvest, Cold, UnmetFood, UnmetFuel;
    internal double PressureSince = double.NaN;
    internal double LastCoarseUpdate = double.NaN;
    internal bool PendingSites;
    internal int? WaitingForChunkVersion;
    public string BrainOrigin { get; private set; } = "fresh";
    public int BrainDonorId { get; private set; }
    public const int TrainingGroups = 1 + SharedHierarchicalBrain.GoalCount;
    private readonly long[] _previousTraining = new long[TrainingGroups];

    public long TrainingSteps(int group)
        => _previousTraining[group] + CurrentTrainingSteps(group);

    private long CurrentTrainingSteps(int group)
        => Brain == null ? 0 : group == 0 ? Brain.Coordinator.TotalTrainingSteps : Brain.Executors[group - 1].TotalTrainingSteps;
    public readonly ColonyStats Stats = new();
    public readonly ColonyPoiBoard Pois;
    public readonly ColonyTaskBoard Tasks;
    public readonly BuildSiteBoard Sites;
    public readonly float[] LeaderPlanProbs = new float[PlanCatalog.Count];
    public EntityModel Leader { get; private set; }
    public bool HasLeaderPrior { get; private set; }
    public double NextElection;
    public readonly int[] CasteCounts = new int[(int)Caste.Count];
    public int JuvenileCount;
    public int GuestCount;
    public SkillGraphTopology SkillTopology { get; private set; }
    public double NextSkillSolve;

    public const int NoBucket       = -1;
    public const int JuvenileBucket = (int)Caste.Count;

    public void Count(int bucket, int delta)
    {
        if (bucket == NoBucket) return;
        if (bucket == JuvenileBucket) JuvenileCount += delta;
        else CasteCounts[bucket] += delta;
    }
    public readonly bool IsWild;

    public static int PhenotypeId(ColonyState colony)
        => colony != null && !colony.IsWild ? colony.ColonyId : ColonyPhenotype.NoColony;

    public static float NestDepth(ColonyState colony, float2 position)
        => colony == null || colony.IsWild || colony.Nest == null ? 0f
            : math.saturate(1f - math.distance(position, colony.Nest.Position) / math.max(colony.Nest.Radius, 0.01f));

    public readonly ColonyArm Arm;
    public readonly CrossoverMode Crossover;
    public ColonyGenome Genome { get; private set; }
    public ColonyTradeGenes TradeGenes;
    // What the colony knows how to make; every member and every player in it knows the same.
    public RecipeMemory Recipes;

    // The best match any member has reached, by the number of the recipe.
    private readonly byte[] _craftBest = new byte[CraftAttractor.MaxNumber + 1];
    public ReadOnlySpan<byte> CraftBest => _craftBest;

    // A colony founded anew from a donor knows what the donor knew, a fresh one nothing. Without a donor it keeps its memory with its brain.
    public void AdoptRecipes(ColonyState donor, ReseedMode mode)
    {
        if (mode == ReseedMode.Fresh)
        {
            Recipes = default;
            Array.Clear(_craftBest, 0, _craftBest.Length);
        }
        else if (donor != null)
        {
            Recipes = donor.Recipes;
            donor._craftBest.CopyTo(_craftBest, 0);
        }
    }

    public void JoinRecipes(ColonyState other)
    {
        Recipes.Join(other.Recipes);
        for (int i = 0; i < _craftBest.Length; i++) _craftBest[i] = Math.Max(_craftBest[i], other._craftBest[i]);
    }

    // What an attempt of a member is worth to the colony: how far it beat the best match so far, and once for the first sound result of a recipe.
    public float NoteCraft(in CraftOutcome outcome, in SimulationRules.RulesFrame r)
    {
        if (outcome.Refused || outcome.Number >= _craftBest.Length) return 0f;
        float worth = 0f;
        int gain = outcome.Match - _craftBest[outcome.Number];
        if (gain > 0)
        {
            worth += r.CraftGainReward * gain * 0.01f;
            _craftBest[outcome.Number] = outcome.Match;
        }
        if (outcome.Teaches && !Recipes.Knows(outcome.Number))
        {
            worth += r.CraftSoundReward;
            Recipes.Learn(outcome.Number);
        }
        return worth;
    }

    public float Scarcity;
    public float Pressure { get; private set; }
    public float2 PackCentre { get; private set; }
    public int    PackCount  { get; private set; }

    public void RaisePressure(float amount) => Pressure = math.saturate(Pressure + math.max(0f, amount));

    public void SetPack(float2 centre, int count)
    {
        PackCentre = centre;
        PackCount  = count;
    }
    public bool  QuorumReady { get; private set; }

    // TerrainSiteScore of the nest's own place, refreshed once per colony window; 0 under water or on unsuitable ground.
    // Unknown until the terrain at the nest has been sampled: a colony does not bud against a score it has not measured.
    public float NestScore { get; private set; }
    public bool  NestScoreKnown { get; private set; }
    public double LastBudTime { get; private set; } = double.NegativeInfinity;

    public void SetNestScore(float quality)
    {
        NestScore = quality > 0f ? quality : 0f;
        NestScoreKnown = true;
    }

    // One bud: the sites and their votes start over and the cooldown starts.
    public void NoteBud(double now)
    {
        ClearSites();
        LastBudTime = now;
    }

    public float StorageEma;
    public float PopulationEma;
    public float HungerEma;
    public bool  EmaPrimed;
    public double ExtinctSince = double.NaN;
    // When the colony was founded or re-founded, and since when it has fewer members than colonyMergeMembers (NaN: it has enough).
    public double FoundedAt = SimulationClock.TimeD;
    public double SmallSince = double.NaN;

    public float Score
    {
        get
        {
            ref readonly var r = ref SimulationRules.Frame;
            return StorageEma + PopulationEma / math.max(r.ColonyPopulationNorm, 1f) - HungerEma;
        }
    }

    public void TickEma(float dt)
    {
        ref readonly var r = ref SimulationRules.Frame;
        Pressure *= math.exp(-math.max(dt, 0f) / math.max(r.PressureTau, 1e-3f));
        float storage = math.saturate(Nest.Storage / math.max(r.NestStorageNorm, 1e-3f));
        if (!EmaPrimed)
        {
            StorageEma    = storage;
            PopulationEma = _memberCount;
            HungerEma     = Nest.Hunger;
            EmaPrimed     = true;
            return;
        }
        float k = 1f - math.exp(-math.max(dt, 0f) / math.max(r.ColonyEmaTau, 1e-3f));
        StorageEma    = math.lerp(StorageEma, storage, k);
        PopulationEma = math.lerp(PopulationEma, _memberCount, k);
        HungerEma     = math.lerp(HungerEma, Nest.Hunger, k);
    }

    private float2[] _sitePos;
    private int[]    _siteVotes;
    private float[]  _siteWeight;
    private double[] _siteUpdated;
    private float[]  _siteQuality;
    // The part of _siteWeight cast under the Migrate plan: only it readies a relocation; budding reads the whole weight.
    private float[]  _siteMigrateWeight;
    private int[]    _siteVoters;
    private int      _voterStride;

    public static float SiteScore(in SimulationRules.RulesFrame r, in TerrainSample terrain, float foodField, float nestDistance)
    {
        if (!(nestDistance >= r.QuorumMinDistance && nestDistance <= r.QuorumMaxDistance)) return 0f;
        return TerrainSiteScore(in r, in terrain, foodField);
    }

    // 0 at buddingMinAdults, 1 at buddingCrowdAdults: how much a grown colony is pressed to split.
    public float Crowding(in SimulationRules.RulesFrame r)
        => math.saturate((AdultCount - r.BuddingMinAdults) / (float)math.max(r.BuddingCrowdAdults - r.BuddingMinAdults, 1));

    // What a site must score above the nest: the more crowded the colony, the less picky it is.
    public float BuddingMargin(in SimulationRules.RulesFrame r) => r.BuddingScoreMargin * (1f - Crowding(in r));

    // A nest keeps buddingMinDistance from every other civil nest; a daughter keeps it from the nest of its parent too.
    private bool HasSpace(in SimulationRules.RulesFrame r, float2 site, bool relocation)
    {
        float min2 = r.BuddingMinDistance * r.BuddingMinDistance;
        if (!relocation && math.distancesq(site, Nest.Position) < min2) return false;
        for (int c = 0; _registry != null && c < _registry.Count; c++)
        {
            var other = _registry[c];
            if (!ReferenceEquals(other, this) && !other.IsWild && math.distancesq(site, other.Nest.Position) < min2) return false;
        }
        return true;
    }

    public static float TerrainSiteScore(in SimulationRules.RulesFrame r, in TerrainSample terrain, float foodField)
    {
        float flat   = math.saturate(1f - terrain.Slope / math.max(r.QuorumSlopeLimit, 1e-3f));
        float height = math.saturate(1f + math.min(terrain.RelativeHeight, 0f) * r.QuorumDepressionMul);
        float food   = math.saturate(foodField / math.max(r.QuorumFoodNorm, 1e-3f));
        float total  = r.QuorumSlopeWeight + r.QuorumHeightWeight + r.QuorumFoodWeight;
        if (total <= 0f) return 1f;
        return (flat * r.QuorumSlopeWeight + height * r.QuorumHeightWeight + food * r.QuorumFoodWeight) / total;
    }

    // quality: the site score the voter saw (0..1); a site's quality is the mean over its voters.
    // migrating: the vote was cast under the Migrate plan and also counts towards a relocation.
    public void VoteNestSite(float2 position, int voterId, float weight = 1f, float quality = 1f, bool migrating = true)
    {
        ref readonly var r = ref SimulationRules.Frame;
        double now = SimulationClock.TimeD;
        float merge2 = r.QuorumMergeRadius * r.QuorumMergeRadius;
        int free = -1, oldest = 0;

        for (int i = 0; i < _sitePos.Length; i++)
        {
            if (_siteVotes[i] > 0 && now - _siteUpdated[i] > r.QuorumWindow) { _siteVotes[i] = 0; _siteWeight[i] = 0f; _siteMigrateWeight[i] = 0f; }
            if (_siteVotes[i] == 0) { if (free < 0) free = i; continue; }
            if (_siteUpdated[i] < _siteUpdated[oldest]) oldest = i;
            if (math.distancesq(_sitePos[i], position) > merge2) continue;

            int baseIdx = i * _voterStride;
            int votes   = _siteVotes[i];
            for (int v = 0; v < votes; v++)
                if (_siteVoters[baseIdx + v] == voterId) { _siteUpdated[i] = now; return; }
            if (votes < _voterStride)
            {
                _siteVoters[baseIdx + votes] = voterId;
                _sitePos[i] = math.lerp(_sitePos[i], position, 1f / (votes + 1));
                _siteQuality[i] = math.lerp(_siteQuality[i], quality, 1f / (votes + 1));
                _siteVotes[i] = votes + 1;
                _siteWeight[i] += weight;
                if (migrating) _siteMigrateWeight[i] += weight;
            }
            _siteUpdated[i] = now;
            RefreshQuorum();
            return;
        }

        int slot = free >= 0 ? free : oldest;
        _sitePos[slot]     = position;
        _siteVotes[slot]   = 1;
        _siteWeight[slot]  = weight;
        _siteMigrateWeight[slot] = migrating ? weight : 0f;
        _siteQuality[slot] = quality;
        _siteUpdated[slot] = now;
        _siteVoters[slot * _voterStride] = voterId;
        RefreshQuorum();
    }

    public void RefreshQuorum()
        => QuorumReady = SimulationRules.Frame.NestRelocationEnabled && !IsWild && TryGetQuorumSite(out float2 site, out _, true) && !Nest.Contains(site);

    // A member's vote at the end of an exploratory move. Under the Migrate plan the vote is as it always was; under any other plan it needs
    // buddingEnabled, a known nest score, and a site that beats it by BuddingMargin. Dry, far enough from other nests, outside the nest and away from danger in both cases.
    public bool CastSiteVote(in SimulationRules.RulesFrame r, in TerrainSample terrain, float2 here, int voterId, bool scout, bool migrating, bool dry)
    {
        if (IsWild || !dry || Nest.Contains(here) || Nest.FieldAt(ColonyChannel.Danger, here) >= r.QuorumMaxDanger) return false;

        float score = SiteScore(in r, in terrain, Nest.FieldAt(ColonyChannel.Food, here), math.distance(here, Nest.Position));
        if (!(score > 0f)) return false;
        if (!migrating && !(r.BuddingEnabled && NestScoreKnown && score > NestScore + BuddingMargin(in r))) return false;
        if (!HasSpace(in r, here, migrating)) return false;

        VoteNestSite(here, voterId, (scout ? r.ScoutVoteWeight : 1f) * score, score, migrating);
        if (!migrating) Stats.RecordOutsideVote();
        return true;
    }

    public bool TryGetQuorumSite(out float2 site) => TryGetQuorumSite(out site, out _);

    // migrateOnly: count only the votes cast under the Migrate plan (a relocation); otherwise every vote (a bud).
    public bool TryGetQuorumSite(out float2 site, out float quality, bool migrateOnly = false)
    {
        float[] weight = migrateOnly ? _siteMigrateWeight : _siteWeight;
        ref readonly var r = ref SimulationRules.Frame;
        double now = SimulationClock.TimeD;
        float needed = math.max(1f, r.QuorumSize * (1f - Pressure * r.PressureQuorumRelief));
        int best = -1;
        for (int i = 0; i < _sitePos.Length; i++)
        {
            if (weight[i] < needed || now - _siteUpdated[i] > r.QuorumWindow) continue;
            float distanceSq = math.distancesq(Nest.Position, _sitePos[i]);
            if (!(distanceSq >= r.QuorumMinDistance * r.QuorumMinDistance &&
                  distanceSq <= r.QuorumMaxDistance * r.QuorumMaxDistance)) continue;
            if (best >= 0 && weight[i] <= weight[best]) continue;
            if (HasSpace(in r, _sitePos[i], migrateOnly)) best = i;
        }
        site = best >= 0 ? _sitePos[best] : default;
        quality = best >= 0 ? _siteQuality[best] : 0f;
        return best >= 0;
    }

    public int SiteVotesMax
    {
        get
        {
            float m = 0f;
            for (int i = 0; i < _siteWeight.Length; i++) m = math.max(m, _siteWeight[i]);
            return (int)m;
        }
    }

    private void ClearSites()
    {
        Array.Clear(_siteVotes, 0, _siteVotes.Length);
        Array.Clear(_siteWeight, 0, _siteWeight.Length);
        Array.Clear(_siteMigrateWeight, 0, _siteMigrateWeight.Length);
        QuorumReady = false;
    }

    public void SetLeader(EntityModel leader)
    {
        if (ReferenceEquals(Leader, leader)) return;
        Leader?.SetLeader(false);
        Leader = leader;
        HasLeaderPrior = false;
        leader?.SetLeader(true);
    }

    public void PublishLeaderPrior(System.ReadOnlySpan<float> probs)
    {
        int n = System.Math.Min(probs.Length, LeaderPlanProbs.Length);
        for (int i = 0; i < n; i++) LeaderPlanProbs[i] = probs[i];
        HasLeaderPrior = true;
    }

    private int[] _members;
    private int   _memberCount;

    public int MemberCount => _memberCount;
    public ReadOnlySpan<int> Members => new(_members, 0, _memberCount);

    private readonly ColonyRegistry _registry;

    public ColonyState NestAt(float2 p) => _registry?.NestAt(p);

    public ColonyRegistry Registry => _registry;

    public ColonyState(ColonyRegistry registry, int index, int colonyId, float2 position, SharedHierarchicalBrain brain, int capacity,
        bool wild = false, TheRavine.Base.PopulationSnapshot.Colony? saved = null, ColonyArm? arm = null, CrossoverMode? crossover = null,
        int brainSlot = -1, bool ownsBrain = true)
    {
        IsWild = wild;
        var rules = SimulationRules.Active;
        Arm = saved.HasValue ? (ColonyArm)saved.Value.Arm : arm ?? ColonyArms.Draw(rules, wild);
        Crossover = saved.HasValue ? (CrossoverMode)saved.Value.Crossover : crossover ?? CrossoverModes.Draw(rules, wild);
        int sites = math.max(rules.QuorumSites, 1);
        _voterStride = math.max(rules.QuorumSize, 1) * 2;
        _sitePos     = new float2[sites];
        _siteVotes   = new int[sites];
        _siteWeight  = new float[sites];
        _siteUpdated = new double[sites];
        _siteQuality = new float[sites];
        _siteMigrateWeight = new float[sites];
        _siteVoters  = new int[sites * _voterStride];
        _registry = registry;
        Index    = index;
        ColonyId = colonyId;
        FoundPattern(null);
        Nest     = new NestState(position);
        Pois     = new ColonyPoiBoard(SimulationRules.Active.ColonyPoiCount);
        Tasks    = new ColonyTaskBoard(SimulationRules.Active.TaskCapacity);
        if (rules.BuildingsEnabled && !wild) Sites = new BuildSiteBoard();
        Brain    = brain;
        OwnsBrain = ownsBrain;
        BrainSlot = saved.HasValue && saved.Value.BrainSlot >= 0 ? saved.Value.BrainSlot : brainSlot;
        Stage = saved.HasValue ? saved.Value.Stage : 0;
        if (saved is { } c)
        {
            if (!wild && c.PatternCode is > 0 and <= ColonyPattern.MaxCode) PatternCode = c.PatternCode;
            else if (!wild && c.ParentColony > 0) PatternCode = ColonyPattern.Daughter(ColonyPattern.Founder(c.ParentColony), colonyId);
            Genome = new ColonyGenome { BaseLearningRate = c.LearningRate, MaxGradientNorm = c.GradientNorm, EntropyRegularization = c.Entropy };
            Nest.Storage = c.Storage;
            Recipes = new RecipeMemory(c.Recipes);
            c.CraftBest?.CopyTo(_craftBest, 0);
            Nest.RaiseHunger(c.Hunger);
            Sites?.Restore(c.Sites, BuildingLimits.From(in SimulationRules.Frame), SimulationClock.TimeD);
        }
        else Genome = ColonyGenome.Initial(rules.ColonyGenomeInitialSpread);
        if (rules.EconomyEnabled) TradeGenes = ColonyTradeGenes.Initial(rules);
        if (ownsBrain)
        {
            brain?.SetArm(Arm, true);
            brain?.SetLearningGenes(Genome);
        }
        _members = new int[math.max(capacity, 4)];
        SkillTopology = SkillGraphTopology.Create(SkillAtlas.Active, SkillGraphTopology.DrawForestGenes());
    }

    public void ReplaceBrain(SharedHierarchicalBrain brain, string origin = "reseeded", int donorColonyId = 0)
    {
        if (ReferenceEquals(Brain, brain)) return;
        for (int i = 0; i < TrainingGroups; i++) _previousTraining[i] += CurrentTrainingSteps(i);
        BrainOrigin = origin;
        BrainDonorId = donorColonyId;
        Brain = brain;
        if (OwnsBrain)
        {
            brain?.SetArm(Arm, false);
            brain?.SetLearningGenes(Genome);
        }
    }

    public int AdultCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < CasteCounts.Length; i++) n += CasteCounts[i];
            return n;
        }
    }

    public void ResetGenome()
    {
        Genome = ColonyGenome.Initial(SimulationRules.Active.ColonyGenomeInitialSpread);
        if (SimulationRules.Active.EconomyEnabled) TradeGenes = ColonyTradeGenes.Initial(SimulationRules.Active);
        Brain?.SetLearningGenes(Genome);
    }

    public void InheritGenome(in ColonyGenome parent, ColonyTradeGenes? trade = null)
    {
        Genome = parent.Inherited(math.saturate(SimulationRules.Active.ColonyGenomeMutationChance));
        if (SimulationRules.Active.EconomyEnabled && trade is { } donor) TradeGenes = donor.Inherited(SimulationRules.Active);
        Brain?.SetLearningGenes(Genome);
    }

    public void Relocate(float2 position, ChunkFoodIndex food)
    {
        Stats.RecordRelocation();
        MoveNest(position, food);
    }

    // The nest of an extinct colony moves to the site of a bud: the same move as a relocation, not counted as one.
    public void Found(float2 position, ChunkFoodIndex food)
    {
        MoveNest(position, food);
        NestScoreKnown = false;
    }

    private void MoveNest(float2 position, ChunkFoodIndex food)
    {
        var r = SimulationRules.Active;
        float2 old     = Nest.Position;
        float  storage = Nest.Storage;
        Nest.Storage = 0f;
        Nest.Relocate(position);
        ClearSites();
        Tasks.Clear();

        if (storage > 0f && food != null)
        {
            float chunk = math.max(r.CacheChunkEnergy, r.CorpseMinEnergy + 1e-3f);
            while (storage > r.CorpseMinEnergy)
            {
                float e = math.min(storage, chunk);
                ViralPayload none = default;
                if (!food.TryAddCorpse(old, e, ref none, false)) break;
                storage -= e;
            }
            Pois.Offer(old, chunk, 0f);
        }

        _registry?.RefreshViews();
    }

    public void AddMember(EntityModel model)
    {
        if (_memberCount == _members.Length) Array.Resize(ref _members, _members.Length << 1);
        model.ColonySlot = _memberCount;
        _members[_memberCount++] = model.ManagerIndex;
    }

    public void RemoveMember(EntityModel model, List<EntityModel> entities)
    {
        int slot = model.ColonySlot;
        model.ColonySlot = -1;
        if ((uint)slot >= (uint)_memberCount) return;

        int last = --_memberCount;
        if (slot != last)
        {
            int moved = _members[last];
            _members[slot] = moved;
            if ((uint)moved < (uint)entities.Count) entities[moved].ColonySlot = slot;
        }
        _members[last] = -1;
    }

    public void RemapMember(int slot, int managerIndex)
    {
        if ((uint)slot < (uint)_memberCount) _members[slot] = managerIndex;
    }

    public void Dispose()
    {
        Nest.Dispose();
        SkillTopology?.Dispose();
        SkillTopology = null;
        if (OwnsBrain) Brain?.Dispose();
        Brain = null;
        _memberCount = 0;
    }
}
