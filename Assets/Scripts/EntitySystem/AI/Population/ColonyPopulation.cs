using System;
using System.Collections.Generic;
using UnityEngine;
using Unity.Netcode;
using Unity.Mathematics;

using TheRavine.EntityControl.Virology;

public sealed partial class ColonyPopulation
{
    private readonly GameObject   _prefab;
    private readonly Transform    _parent;
    private readonly EntityTuning _tuning;
    private readonly int          _maxPopulation;
    private readonly int          _capacity;
    private readonly float        _spawnRadius;
    private readonly bool         _spawnNetworkObjects;

    private readonly List<EntityModel> _entities;
    private readonly ColonyRegistry    _colonies;
    private readonly ColonyState       _wild;
    private readonly ColonyFood        _food;
    private readonly EvolutionService  _evolution;
    private readonly EntitySpatialGrid _grid;

    private readonly MotionSystem         _motion;
    private readonly InstinctSystem       _instincts;
    private readonly UtilityPriorSystem   _utility;
    private readonly CasteThresholdSystem _thresholds;
    private readonly SkillGraphStore     _skills;
    private readonly BoidSystem           _boids;
    private readonly EnergyLedger         _ledger;
    private readonly SpeechBus            _speech;
    private readonly AgentExperimentLogs   _experimentLogs;
    private readonly NoveltyProgressSystem  _novelty;
    private readonly HelpLog _helpLog;
    private readonly KnowledgeSystem _knowledge;
    private readonly AgentRows _rows;

    public LifeEventLog LifeLog { get; set; }
    public WorldEconomy Economy { get; set; }
    public LineageStore Lineage { get; } = new(SimulationRules.Active.LineageCapacity);

    private struct PendingJoin
    {
        public EntityModel Model;
        public ColonyState Colony;
    }

    private readonly Queue<EntityModel> _pendingDeath = new();
    private readonly Queue<PendingJoin> _pendingJoin = new();
    private EntityModel[] _deferredDispose = Array.Empty<EntityModel>();
    private int _deferredCount;
    private int _nextEntityId;
    internal bool WildFounded;
    private double _nextPredatorTime;

    private readonly EntityModel[] _witnesses = new EntityModel[InfectionService.MaxNeighbors];

    public event Action<EntityModel> Spawned;
    public event Action<EntityModel> Died;
    public event Action<EntityModel> TickUrgent;

    internal void RestoreLastId(int id) => _nextEntityId = id;
    public int LastId => _nextEntityId;
    public int CivilCount => _colonies.Count - (_wild != null ? 1 : 0);
    public int CivilPopulation => _entities.Count - (_wild != null ? _wild.MemberCount : 0);

    public bool HasFreeSlot(ColonyState colony)
    {
        if (colony == null || _entities.Count >= _capacity) return false;
        return colony.IsWild
            ? colony.MemberCount < SimulationRules.Active.PredatorCount
            : CivilPopulation < _maxPopulation;
    }

    internal bool SimulationOnly { get; set; }

    public ColonyPopulation(GameObject prefab, Transform parent, EntityTuning tuning, int maxPopulation, int capacity, float spawnRadius,
        List<EntityModel> entities, ColonyRegistry colonies, ColonyState wild, ColonyFood food, EvolutionService evolution,
        EntitySpatialGrid grid, MotionSystem motion, InstinctSystem instincts, UtilityPriorSystem utility,
        CasteThresholdSystem thresholds, SkillGraphStore skills, BoidSystem boids, EnergyLedger ledger, SpeechBus speech, bool spawnNetworkObjects,
        AgentExperimentLogs experimentLogs = null, NoveltyProgressSystem novelty = null, HelpLog helpLog = null, KnowledgeSystem knowledge = null)
    {
        _spawnNetworkObjects = spawnNetworkObjects;
        _prefab        = prefab;
        _parent        = parent;
        _tuning        = tuning;
        _maxPopulation = maxPopulation;
        _capacity      = capacity;
        _spawnRadius   = spawnRadius;
        _entities      = entities;
        _colonies      = colonies;
        _wild          = wild;
        _food          = food;
        _evolution     = evolution;
        _grid          = grid;
        _motion        = motion;
        _instincts     = instincts;
        _utility       = utility;
        _thresholds    = thresholds;
        _skills        = skills;
        _boids         = boids;
        _ledger        = ledger;
        _speech        = speech;
        _experimentLogs = experimentLogs;
        _novelty       = novelty;
        _helpLog       = helpLog;
        _knowledge     = knowledge;
        _rows = new AgentRows(entities, motion, grid,
            AgentRows.BuildRegistry(instincts, boids, utility, thresholds, skills, speech, experimentLogs, novelty, helpLog, knowledge),
            capacity);
    }

    public void StartPredatorClock(double now) => _nextPredatorTime = now;

    public EntityModel SpawnEntity(Vector3 position, ColonyState colony, EntityBrainContext inheritedCtx = null, IBreeder parent = null, IBreeder mate = null, float2? birthVitals = null,
        TheRavine.Base.PopulationSnapshot.Agent? saved = null, uint mateLoci = 0u)
    {
        if (!TheRavine.Base.WorldAuthority.IsAuthority || !HasFreeSlot(colony) ||
            (parent != null && !birthVitals.HasValue && SimulationRules.Active.ReproductionTransferEnabled))
        {
            inheritedCtx?.Dispose();
            return null;
        }

        var ctx = inheritedCtx ?? colony.Brain.CreateContext();
        var model = new EntityModel();
        GameObject go = null;
        try
        {
            go = UnityEngine.Object.Instantiate(_prefab, position, Quaternion.identity, _parent);
            RegisterEntity(go, model, position, colony, ctx, parent, mate, birthVitals, saved, mateLoci);
            return model;
        }
        catch
        {
            if (_rows.RowOf(model) >= 0) RemoveEntitySwapBack(model);
            if (model.Brain == null) ctx.Dispose();
            model.Dispose();
            if (go != null) UnityEngine.Object.Destroy(go);
            throw;
        }
    }

    private void RegisterEntity(GameObject go, EntityModel model, Vector3 position, ColonyState colony, EntityBrainContext ctx,
        IBreeder parent, IBreeder mate, float2? birthVitals, TheRavine.Base.PopulationSnapshot.Agent? saved, uint mateLoci)
    {
        if (!SimulationOnly && _spawnNetworkObjects && NetworkManager.Singleton != null && NetworkManager.Singleton.IsServer &&
            go.TryGetComponent<NetworkObject>(out var netObj)) netObj.Spawn();

        var viewModel = go.GetComponent<EntityViewModel>();

        viewModel.BindMotion(_motion);

        model.AssignId(saved?.Id ?? ++_nextEntityId);

        model.Configure(colony, ctx, viewModel, viewModel, go, _tuning, parent);
        model.SetLineage(saved?.Mate ?? mate?.EntityId ?? 0, saved?.MateLoci ?? mateLoci);
        if (birthVitals.HasValue)
        {
            model.Stats.En = birthVitals.Value.x;
            model.Stats.Hp = birthVitals.Value.y;
        }
        model.Init();
        if (!SimulationOnly)
        {
            var view = go.GetComponent<EntityView>();
            viewModel.Initialize(model);
            view.Initialize(viewModel);
            model.VisualCulling = new VisualCullingComponent(go, view.LabelObject);
        }
        model.SetUp();

        float startEnergy = model.BodyEnergy;
        if (saved.HasValue) model.RestoreCondition(saved.Value);
        else if (parent != null)
        {
            float energyCost = parent.ReproduceEnergyCost;
            float healthCost = parent.ReproduceHealthCost;
            parent.Stats.En -= energyCost;
            parent.Stats.Hp -= healthCost;
            BookBirth(parent, energyCost, startEnergy, birthVitals.HasValue);
        }
        else
        {
            _ledger.Flows.SpawnStart += startEnergy;
            if (colony.IsWild) _ledger.Flows.WildMigration++;
            else _ledger.Flows.FreeSpawns++;
        }

        model.Mortality.Died += () => HandleEntityDied(model);
        model.OnReproduceRequest += SpawnChild;
        model.OnJoinColony += QueueJoin;
        model.OnUrgentTick += RaiseTickUrgent;

        _rows.Append(model, position);
        colony.AddMember(model);
        model.SyncCount();
        if (!saved.HasValue) colony.Stats.RecordBirth();
        _instincts.Reset(model.ManagerIndex, InstinctGenes.From(in ctx.CoordMLP.Params));
        _utility.Write(model.ManagerIndex, default);
        _thresholds.Reset(model.ManagerIndex, CasteThresholdSystem.Initial());
        _skills.Reset(model.ManagerIndex, in ctx.CoordMLP.Params, colony.SkillTopology, SkillAtlas.Active);
        _skills.SetColony(model.ManagerIndex, colony.Index);
        ref readonly var rules = ref SimulationRules.Frame;
        bool muted = rules.SpeechMuteSampling && !colony.IsWild && RavineRandom.RangeFloat() < rules.SpeechMuteFraction;
        model.Speech.SetMuted(muted);
        _speech.Reset(model.ManagerIndex, model.ColonyIndex, model.EntityId, muted, colony.Arm);
        _experimentLogs?.Reset(model.ManagerIndex);
        _novelty?.Reset(model.ManagerIndex);
        _helpLog?.Reset(model.ManagerIndex);
        _knowledge?.Reset(model.ManagerIndex);
        if (saved.HasValue)
        {
            model.RestoreHelp(saved.Value);
            model.RestoreBelief(saved.Value);
            model.Memory?.Restore(saved.Value);
        }
        Lineage.Birth(model.EntityId, saved?.Parent ?? parent?.EntityId ?? 0, model.MateId,
            SimulationClock.Time - (saved?.Age ?? 0f), model.MateLoci);
        if (!saved.HasValue)
        {
            LifeLog?.Birth(model, parent, mate);
            Spawned?.Invoke(model);
        }
    }

    public bool SpawnChild(IBreeder parent) => TryBirth(parent, out _);

    private bool TryBirth(IBreeder parent, out byte outcome)
    {
        outcome = BirthOutcome.NotAttempted;
        var colony = parent.Colony;
        if (colony == null) return false;
        if (parent.IsWild && (!SimulationRules.Frame.WildBirths || !SimulationRules.Active.ReproductionTransferEnabled
            || parent is EntityModel { IsJuvenile: true })) return false;
        var rules = SimulationRules.Active;
        if (!BirthRule.CheckParent(parent, HasFreeSlot(colony), rules, out var failure)) return RejectBirth(colony, failure, out outcome);

        var mate = _evolution.SelectMate(parent, out bool declined);
        var plan = BirthRule.Resolve(parent, mate, declined, in _tuning, rules);
        if (plan.ChargeParent)
        {
            parent.Stats.En -= plan.EnergyCost;
            if (parent.Accounted) _ledger.Flows.Reproduce += plan.EnergyCost;
        }
        if (!plan.Ok) return RejectBirth(colony, plan.Failure, out outcome);

        var childCtx = colony.Brain.CreateContext(plan.ChildGenes);
        var pos      = parent.Position
                     + (Vector3)RavineRandom.GetInsideCircle().normalized * rules.ChildSpawnOffset
                     + Vector3.up * rules.ChildSpawnLift;
        float2? birthVitals = plan.HasVitals ? plan.Vitals : null;

        if (SpawnEntity(pos, colony, childCtx, parent, mate, birthVitals, null, plan.ChildLoci) != null)
        {
            if (parent.IsWild) _ledger.Flows.WildBorn++;
            colony.Stats.RecordBirthKind(mate != null);
            outcome = BirthOutcome.Born;
            return true;
        }
        return RejectBirth(colony, ColonyStats.BirthFailure.Spawn, out outcome);
    }

    private void BookBirth(IBreeder parent, float energyCost, float startEnergy, bool transfer)
    {
        if (!parent.Accounted)
        {
            _ledger.Flows.ChildStart += startEnergy;
            return;
        }
        if (transfer)
        {
            _ledger.Flows.BirthTransfer += startEnergy;
            _ledger.Flows.Reproduce += energyCost - startEnergy;
            return;
        }
        _ledger.Flows.ChildStart += startEnergy;
        _ledger.Flows.Reproduce += energyCost;
    }

    private bool SpawnChildOf(TheRavine.EntityControl.PlayerBody body)
    {
        if (body == null || !body.IsAvailable) return false;
        body.BindTuning(in _tuning);
        bool born = TryBirth(body, out byte outcome);
        body.ReportBirth(outcome);
        if (born) body.Fitness.Register(EntityModel.FitnessEvent.Reproduced, 0f);
        return born;
    }

    public static bool TryBirthTransfer(float2 costs, float2 childLimits, SimulationRules rules, out float2 transfer)
    {
        transfer = math.min(childLimits, costs * new float2(rules.BirthEnergyTransfer, rules.BirthHealthTransfer));
        return math.all(math.isfinite(transfer)) && math.all(transfer > 0f)
            && math.all(transfer >= childLimits * rules.BirthChildReserve);
    }

    private static bool RejectBirth(ColonyState colony, ColonyStats.BirthFailure reason, out byte outcome)
    {
        colony.Stats.BirthFailures[(int)reason]++;
        outcome = BirthOutcome.Failed(reason);
        return false;
    }

    public Vector3 RandomPosition(ColonyState colony)
    {
        var v    = RavineRandom.GetInsideCircle(_spawnRadius);
        var home = colony.Nest.Position;
        return new Vector3(home.x + v.x, _parent.position.y, home.y + v.y);
    }

    private void RaiseTickUrgent(EntityModel model) => TickUrgent?.Invoke(model);

    private void HandleEntityDied(EntityModel model)
    {
        if (model == null || model.IsDisposed || model.IsDeathPending) return;
        model.DeathPosition = model.Position2D;
        model.MarkDeathPending();
        _pendingDeath.Enqueue(model);
    }

    public void ProcessPendingDeaths()
    {
        while (_pendingDeath.Count > 0)
        {
            var model = _pendingDeath.Dequeue();
            if (model == null || model.IsDisposed) continue;

            model.OnReproduceRequest -= SpawnChild;
            model.OnJoinColony -= QueueJoin;
            model.CaptureFinalFitness();
            var cause = model.Mortality != null ? model.Mortality.Cause : DeathCause.Age;
            model.Colony?.Stats.RecordDeath(model.TimeAlive, cause);
            if (model.IsGuest) model.Colony?.Stats.RecordGuestDeath(model.TimeAlive);
            model.NoteWillAtDeath();
            HandleLeaderDeath(model);
            BroadcastDeath(model.Colony, model.DeathPosition, model.LineageId, model, cause);
            model.DropHeldObject(model.DeathPosition);
            _food.DropCorpse(model, cause);
            model.Brain?.CompleteTerminal(_evolution.TerminalPenaltyFor(model, cause), SimulationClock.Time);
            LifeLog?.Death(model, cause);
            Lineage.Death(model.EntityId, SimulationClock.Time);
            RemoveEntitySwapBack(model);
            Economy?.CreatureDied(model.EntityId, model.Colony);
            Died?.Invoke(model);

            if (_deferredCount == _deferredDispose.Length)
                Array.Resize(ref _deferredDispose, Math.Max(_deferredDispose.Length << 1, 8));
            _deferredDispose[_deferredCount++] = model;
        }
    }

    private void BroadcastDeath(ColonyState colony, float2 at, ulong lineage, EntityModel model, DeathCause cause)
    {
        if (colony == null) return;

        var r    = SimulationRules.Active;
        var nest = colony.Nest;

        nest.Mark(ColonyChannel.KinDeath, at, r.KinDeathMark);
        float poiDanger = cause == DeathCause.Killed || cause == DeathCause.Virus || cause == DeathCause.Toxic
            ? r.ColonyPoiDeathDanger : 0f;
        if (poiDanger > 0f) colony.Pois.Offer(at, 0f, poiDanger);

        if (cause == DeathCause.Killed) colony.RaisePressure(r.PressureFromKill);
        if (cause == DeathCause.Killed || cause == DeathCause.Virus)
        {
            nest.Mark(ColonyChannel.Danger, at, r.KinDeathDangerMark);
            nest.RaiseAlarm(r.KinDeathAlarm);
        }
        if (cause == DeathCause.Starved) nest.RaiseHunger(r.StarvedHungerRise);
        if (cause == DeathCause.Virus || cause == DeathCause.Toxic) nest.Mark(ColonyChannel.Danger, at, r.CorpseDangerMark);

        int found = _grid.FindInRadius(new Vector3(at.x, 0f, at.y), model, r.KinDeathRadius, _witnesses);
        for (int i = 0; i < found; i++)
        {
            var w = _witnesses[i];
            _witnesses[i] = null;
            if (w == null || w.IsDisposed || w.IsDeathPending) continue;

            float kin = 0f;
            if (w.Colony == colony) kin += r.KinColonyWeight;
            if (lineage != 0UL && w.LineageId == lineage) kin += r.KinLineageWeight;
            kin = math.saturate(kin);
            if (kin <= 0f) continue;

            w.AddStress(r.KinDeathStress * kin);
            w.AddExtrinsicReward(r.WitnessPenalty * kin);
        }
    }

    public void FlushDeferredDisposals()
    {
        for (int i = 0; i < _deferredCount; i++)
        {
            _deferredDispose[i].Dispose();
            _deferredDispose[i] = null;
        }
        _deferredCount = 0;
    }

    internal void DiscardEntities()
    {
        while (_entities.Count > 0)
        {
            var model = _entities[_entities.Count - 1];
            RemoveEntitySwapBack(model);
            model.Dispose();
            if (model.SelfObject != null) UnityEngine.Object.Destroy(model.SelfObject);
        }
    }

    private void RemoveEntitySwapBack(EntityModel model)
    {
        if (_rows.RowOf(model) >= 0)
        {
            model.ClearCount();
            if (model.IsGuest && model.Colony != null) model.Colony.GuestCount--;
        }
        _rows.Remove(model, model.Colony);
    }

    public EntityModel ElectLeader(ColonyState colony)
    {
        var members = colony.Members;
        EntityModel best = null;
        float bestRating = float.MinValue;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (e.IsDisposed || e.IsDeathPending || e.IsJuvenile) continue;
            float rating = e.GetFitness() * e.TimeAlive;
            if (rating <= bestRating) continue;
            bestRating = rating;
            best = e;
        }
        return best;
    }

    private void HandleLeaderDeath(EntityModel model)
    {
        var colony = model.Colony;
        if (colony == null || !ReferenceEquals(colony.Leader, model)) return;

        colony.SetLeader(null);
        colony.NextElection = 0d;

        float stress = SimulationRules.Active.LeaderSuccessionStress;
        var members = colony.Members;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (!ReferenceEquals(e, model) && !e.IsDisposed) e.AddStress(stress);
        }

        colony.SetLeader(ElectLeader(colony));
    }

    public void CheckExtinctions()
    {
        var r = SimulationRules.Active;
        double now = SimulationClock.TimeD;
        for (int c = 0; c < _colonies.Count; c++)
        {
            var colony = _colonies[c];
            if (colony.IsWild) continue;
            if (colony.MemberCount > 0)
            {
                colony.ExtinctSince = double.NaN;
                continue;
            }
            Economy?.ColonyExtinct(colony);
            if (double.IsNaN(colony.ExtinctSince)) { colony.ExtinctSince = now; continue; }
            if (colony.PersistentSite) continue;
            if (now - colony.ExtinctSince < r.ColonyRespawnDelay + (r.BuddingEnabled ? r.BuddingSlotWait : 0f)) continue;
            var parent = r.FissionEnabled ? PickFissionParent(_colonies, colony, r.FissionMembers) : null;
            ReseedColony(colony, parent ?? PickDonor(_colonies, colony), parent != null);
        }
    }

    public static ColonyState PickFissionParent(ColonyRegistry colonies, ColonyState exclude, int minAdults)
    {
        ColonyState best = null;
        int bestAdults = minAdults;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony == exclude || colony.IsWild || colony.Arm != exclude.Arm || colony.Crossover != exclude.Crossover) continue;
            int adults = colony.AdultCount;
            if (adults <= bestAdults) continue;
            bestAdults = adults;
            best = colony;
        }
        return best;
    }

    public static ColonyState PickDonor(ColonyRegistry colonies, ColonyState exclude)
    {
        ColonyState best = null;
        float bestScore = float.MinValue;
        for (int c = 0; c < colonies.Count; c++)
        {
            var colony = colonies[c];
            if (colony == exclude || colony.IsWild || colony.MemberCount == 0 || colony.Arm != exclude.Arm || colony.Crossover != exclude.Crossover) continue;
            float score = colony.Score;
            if (score <= bestScore) continue;
            bestScore = score;
            best = colony;
        }
        return best;
    }

    private readonly List<EntityModel> _moveScratch = new();

    private void ReseedColony(ColonyState colony, ColonyState donor, bool fission)
    {
        var rules = SimulationRules.Active;
        var mode  = rules.ReseedMode;
        colony.ExtinctSince = double.NaN;
        colony.EmaPrimed    = false;
        colony.FoundedAt    = SimulationClock.TimeD;
        colony.Stats.Reseeds++;

        colony.ParentColony = fission && donor != null ? donor.ColonyId : 0;
        colony.FoundPattern(fission ? donor : null);
        AdoptDonor(colony, donor, fission ? "fission" : "reseeded");
        Economy?.ColonyReseeded(colony);

        if (fission && donor != null && MoveFissionShare(donor, colony, rules.FissionShare) > 0) return;

        int count = rules.ColonyRespawnCount;
        var donorMembers = donor != null && mode != ReseedMode.Fresh ? donor.Members : default;
        for (int i = 0; i < count && HasFreeSlot(colony); i++)
        {
            GeneticParameters genes = donorMembers.Length > 0
                ? _entities[donorMembers[RavineRandom.RangeInt(0, donorMembers.Length)]].Brain.Context.CoordMLP.Params.GetMutatedGeneticParameters()
                : GeneticParameters.Default;
            SpawnEntity(RandomPosition(colony), colony, colony.Brain.CreateContext(genes));
            if (donor != null) donorMembers = donor.Members;
        }
    }

    // The brain and colony genome of a colony re-founded from a donor, in the configured reseed mode; origin is "reseeded", "fission" or "bud".
    private void AdoptDonor(ColonyState colony, ColonyState donor, string kind)
    {
        var rules = SimulationRules.Active;
        var mode  = rules.ReseedMode;
        string origin = kind + (mode == ReseedMode.MutatedClone ? "_mutated" : mode == ReseedMode.Fresh ? "_fresh" : "");
        colony.AdoptRecipes(donor, mode);
        if (!colony.OwnsBrain)
        {
            if (mode == ReseedMode.Fresh)
            {
                colony.ResetGenome();
                ReplaceColonyBrain(colony, colony.Brain, origin, 0, disposeOld: false);
            }
            else if (donor != null && donor.Brain != null)
            {
                colony.InheritGenome(donor.Genome, donor.TradeGenes);
                colony.BrainSlot = donor.BrainSlot;
                ReplaceColonyBrain(colony, donor.Brain, origin, donor.ColonyId, disposeOld: false);
            }
            return;
        }
        if (mode == ReseedMode.Fresh)
        {
            var old = colony.Brain;
            colony.ResetGenome();
            ReplaceColonyBrain(colony, new SharedHierarchicalBrain(old.InputSize, old.LstmHidden, old.WideSocialExecutor), origin, 0);
        }
        else if (donor != null)
        {
            colony.InheritGenome(donor.Genome, donor.TradeGenes);
            var brain = new SharedHierarchicalBrain(donor.Brain);
            if (mode == ReseedMode.MutatedClone) brain.AddWeightNoise(rules.ReseedWeightSigma);
            ReplaceColonyBrain(colony, brain, origin, donor.ColonyId);
        }
    }

    // Adds a civil colony at runtime (EntityManager: brain, skill topology, views); null when none can be added.
    public Func<float2, ColonyArm, CrossoverMode, ColonyState> ColonyFactory { get; set; }

    private readonly List<EntityModel> _budAdults = new();
    private readonly List<EntityModel> _budJuveniles = new();

    // Once per colony window: every civil colony that meets the budding rules founds a daughter colony at its quorum site.
    public System.Func<float2, float> SurveyBud;

    public int TickBudding()
    {
        var rules = SimulationRules.Active;
        if (!rules.BuddingEnabled || !TheRavine.Base.WorldAuthority.IsAuthority) return 0;

        double now = SimulationClock.TimeD;
        int buds = 0;
        int count = _colonies.Count;
        for (int c = 0; c < count; c++)
        {
            var parent = _colonies[c];
            if (!ColonyBudding.Sustained(parent, now, rules) ||
                !ColonyBudding.CanBud(parent, now, rules, out float2 site)) continue;
            int eligible = 0;
            foreach (int row in parent.Members)
            {
                var member = _entities[row];
                if (!member.IsDisposed && !member.IsDeathPending && !member.IsGuest && !member.IsJuvenile) eligible++;
            }
            ColonyBudding.PlanMove(eligible, 0, rules, out int founders, out _);
            if (eligible < rules.BuddingMinAdults || founders == 0 ||
                math.distance(site, _colonies.Nearest(site).Nest.Position) < rules.BuddingMinDistance ||
                (SurveyBud != null && SurveyBud(site) <= 0)) continue;

            var child = ColonyBudding.PickExtinctSlot(_colonies, parent);
            bool added = false;
            if (child == null)
            {
                if (ColonyFactory == null || !ColonyBudding.HasRoomForNewColony(_colonies, rules)) continue;
                child = ColonyFactory(site, parent.Arm, parent.Crossover);
                added = true;
            }
            if (child == null) continue;

            Bud(parent, child, site, now, added, rules);
            buds++;
        }
        return buds;
    }

    private void Bud(ColonyState parent, ColonyState child, float2 site, double now, bool added, SimulationRules rules)
    {
        if (!added)
        {
            child.ExtinctSince = double.NaN;
            child.EmaPrimed    = false;
            child.FoundedAt    = now;
            child.Found(site, _food != null ? _food.Index : null);
        }
        AdoptDonor(child, parent, "bud");

        _budAdults.Clear();
        _budJuveniles.Clear();
        var members = parent.Members;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (e.IsDisposed || e.IsDeathPending || e.IsGuest) continue;
            (e.IsJuvenile ? _budJuveniles : _budAdults).Add(e);
        }

        ColonyBudding.PlanMove(_budAdults.Count, _budJuveniles.Count, rules, out int moveAdults, out int moveJuveniles);
        int moved = MoveShuffled(_budAdults, moveAdults, child) + MoveShuffled(_budJuveniles, moveJuveniles, child);
        _budAdults.Clear();
        _budJuveniles.Clear();

        child.ParentColony = parent.ColonyId;
        child.FoundPattern(parent);
        child.PersistentSite = true;
        child.JoinRecipes(parent);
        parent.PressureSince = double.NaN;
        float stone = parent.Nest.Stone * rules.BuddingStorageShare;
        float fuel = parent.Fuel * rules.BuddingStorageShare;
        parent.Nest.Stone -= stone;
        child.Nest.Stone += stone;
        parent.Fuel -= fuel;
        child.Fuel += fuel;
        ColonyBudding.MoveStorage(parent, child, rules.BuddingStorageShare);
        Economy?.ColonyBudded(parent, child, rules.BuddingStorageShare);
        parent.NoteBud(now);
        child.NoteBud(now);
        parent.Stats.RecordBud(moved);
    }

    // Once per colony window: one member of the smallest dying colony joins the nearest one and walks to its nest; the last one takes the
    // belongings of the colony. The slot is then an extinct one. Player bodies are not members and stay where they are.
    public bool TickMerging()
    {
        var rules = SimulationRules.Active;
        if (!rules.ColonyMergeEnabled || !TheRavine.Base.WorldAuthority.IsAuthority) return false;

        var from = ColonyMerging.PickSmall(_colonies, SimulationClock.TimeD, rules);
        var to = from != null ? ColonyMerging.PickTarget(_colonies, from) : null;
        if (to == null) return false;

        var members = from.Members;
        for (int i = 0; i < members.Length; i++)
        {
            var model = _entities[members[i]];
            if (!Transfer(model, from, to, true, false)) continue;
            if (from.MemberCount == 0) ColonyMerging.MoveBelongings(from, to, Economy);
            return true;
        }
        return false;
    }

    private int MoveShuffled(List<EntityModel> pool, int want, ColonyState child)
    {
        int total = pool.Count;
        int moved = 0;
        for (int k = 0; k < want && k < total; k++)
        {
            int pick = RavineRandom.RangeInt(k, total);
            (pool[k], pool[pick]) = (pool[pick], pool[k]);
            if (MoveMember(pool[k], child, true)) moved++;
        }
        return moved;
    }

    private void ReplaceColonyBrain(ColonyState colony, SharedHierarchicalBrain brain, string origin, int donorColonyId, bool disposeOld = true)
    {
        var old = colony.Brain;
        colony.ReplaceBrain(brain, origin, donorColonyId);
        if (old == null || ReferenceEquals(old, brain)) return;

        if (!disposeOld)
        {
            var members = colony.Members;
            for (int i = 0; i < members.Length; i++)
            {
                var e = _entities[members[i]];
                if (e != null && !e.IsDisposed && e.Brain != null) e.Brain.ReplaceBrain(brain);
            }
            return;
        }

        for (int i = 0; i < _entities.Count; i++)
        {
            var e = _entities[i];
            if (e.Brain != null && e.Brain.Uses(old)) e.Brain.ReplaceBrain(brain);
        }
        old.Dispose();
    }

    private int MoveFissionShare(ColonyState parent, ColonyState child, float share)
    {
        _moveScratch.Clear();
        var members = parent.Members;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (!e.IsDisposed && !e.IsDeathPending) _moveScratch.Add(e);
        }

        int total = _moveScratch.Count;
        int want = math.clamp((int)math.round(total * share), 0, total - 1);
        int moved = 0;
        for (int k = 0; k < want; k++)
        {
            int pick = RavineRandom.RangeInt(k, total);
            (_moveScratch[k], _moveScratch[pick]) = (_moveScratch[pick], _moveScratch[k]);
            if (MoveMember(_moveScratch[k], child, true)) moved++;
        }
        _moveScratch.Clear();
        return moved;
    }

    private bool[] _transplantDone = Array.Empty<bool>();

    public void TickTransplants()
    {
        var schedule = SimulationRules.Active.TransplantSchedule;
        if (schedule.Length == 0) return;
        if (_transplantDone.Length != schedule.Length) _transplantDone = new bool[schedule.Length];

        double now = SimulationClock.TimeD;
        for (int i = 0; i < schedule.Length; i++)
        {
            if (_transplantDone[i] || now < schedule[i].time) continue;
            _transplantDone[i] = true;
            Transplant(schedule[i]);
        }
    }

    private int Transplant(in TransplantEntry entry)
    {
        if (!_colonies.TryGetById(entry.fromColonyId, out var origin) || !_colonies.TryGetById(entry.toColonyId, out var to)
            || ReferenceEquals(origin, to) || origin.IsWild || to.IsWild) return 0;

        _moveScratch.Clear();
        var members = origin.Members;
        for (int i = 0; i < members.Length; i++)
        {
            var e = _entities[members[i]];
            if (!e.IsDisposed && !e.IsDeathPending && e.CasteFixed && !e.IsJuvenile && !e.IsGuest) _moveScratch.Add(e);
        }

        int total = _moveScratch.Count;
        int want = math.min(entry.count, total);
        int moved = 0;
        for (int k = 0; k < want; k++)
        {
            int pick = RavineRandom.RangeInt(k, total);
            (_moveScratch[k], _moveScratch[pick]) = (_moveScratch[pick], _moveScratch[k]);
            if (MoveMember(_moveScratch[k], to, false)) moved++;
        }
        _moveScratch.Clear();
        return moved;
    }

    public bool MoveMember(EntityModel model, ColonyState to, bool bindToTargetBrain)
    {
        var origin = model != null ? model.Colony : null;
        if (origin == null || to == null || ReferenceEquals(origin, to) || origin.IsWild || to.IsWild) return false;
        return Transfer(model, origin, to, bindToTargetBrain, true);
    }

    public bool JoinColony(EntityModel model, ColonyState to)
    {
        var origin = model != null ? model.Colony : null;
        if (origin == null || to == null || !origin.IsWild || to.IsWild || !HasFreeSlot(to)) return false;
        if (!Transfer(model, origin, to, true, false)) return false;
        model.AssignCaste(Caste.Worker);
        return true;
    }

    private void QueueJoin(EntityModel model, ColonyState to) => _pendingJoin.Enqueue(new PendingJoin { Model = model, Colony = to });

    public void ProcessPendingJoins()
    {
        while (_pendingJoin.Count > 0)
        {
            var join = _pendingJoin.Dequeue();
            if (join.Model != null && !join.Model.IsDisposed) JoinColony(join.Model, join.Colony);
        }
    }

    private bool Transfer(EntityModel model, ColonyState origin, ColonyState to, bool bindToTargetBrain, bool relocate)
    {
        if (model.IsDisposed || model.IsDeathPending) return false;

        int idx = model.ManagerIndex;
        if ((uint)idx >= (uint)_entities.Count || !ReferenceEquals(_entities[idx], model)) return false;

        if (ReferenceEquals(origin.Leader, model))
        {
            origin.SetLeader(null);
            origin.NextElection = 0d;
        }

        model.ClearCount();
        origin.RemoveMember(model, _entities);
        if (model.IsGuest)
        {
            origin.GuestCount--;
            model.SetGuestOf(0);
        }
        model.Rebind(to);
        to.AddMember(model);
        model.SyncCount();

        var ctx = model.Brain.Context;
        ctx.TrainOff = false;
        if (!bindToTargetBrain)
        {
            model.SetGuestOf(origin.ColonyId);
            to.GuestCount++;
            ctx.TrainOff = !SimulationRules.Active.TransplantTrainGuests;
        }

        _speech.SetColony(idx, to.Index);
        _skills.Reset(idx, in model.Brain.Context.CoordMLP.Params, to.SkillTopology, SkillAtlas.Active);
        _skills.SetColony(idx, to.Index);
        _skills.MarkDirty(idx);
        if (bindToTargetBrain) model.Brain.ReplaceBrain(to.Brain);

        if (relocate) _motion.SetPosition(idx, RandomPosition(to));
        _grid.MarkStale();
        return true;
    }

    public void TickPredators()
    {
        var wild = _wild;
        if (wild == null) return;
        var r = SimulationRules.Active;
        double now = SimulationClock.TimeD;
        if (wild.MemberCount != 0) WildFounded = true;
        if (SimulationRules.Frame.WildBirths && WildFounded) return;
        if (now < _nextPredatorTime || wild.MemberCount >= r.PredatorCount || CivilCount == 0) return;
        _nextPredatorTime = now + r.PredatorRespawnInterval;

        var members = wild.Members;
        float2 home;
        float  spread;
        if (members.Length > 0)
        {
            home   = _entities[members[RavineRandom.RangeInt(0, members.Length)]].Position2D;
            spread = r.PredatorPackSpread;
        }
        else
        {
            int civil = RavineRandom.RangeInt(0, CivilCount);
            home = _colonies[civil < wild.Index ? civil : civil + 1].Nest.Position;
            spread = r.PredatorSpawnDistance;
        }
        float a = RavineRandom.RangeFloat(0f, 2f * math.PI);
        math.sincos(a, out float sa, out float ca);
        var p = home + new float2(ca, sa) * spread;
        var ctx = members.Length > 0
            ? wild.Brain.CreateContext(_entities[members[RavineRandom.RangeInt(0, members.Length)]].Brain.Context.CoordMLP.Params.GetMutatedGeneticParameters())
            : null;
        if (SpawnEntity(new Vector3(p.x, _parent.position.y, p.y), wild, ctx) != null) WildFounded = true;
    }
}
