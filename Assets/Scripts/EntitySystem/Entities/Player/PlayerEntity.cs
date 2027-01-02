using Unity.Mathematics;

using TheRavine.Base;
using TheRavine.EntityControl.Virology;
using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public partial class PlayerEntity : AEntity
    {
        private static readonly StandingObjects SlotMachines = new(static info => info.IsSlotMachine);

        public PlayerControlMode ControlMode { get; private set; }
        private PlayerController playerController;
        internal void DrawPattern(TheRavine.EntitySystem.Entities.ColonyPatternRenderer batch)
        {
            if (playerController != null && playerController.IsSpawned && playerController.PatternCode != 0)
                batch.Body(playerController.transform.position, playerController.PatternCode);
        }
        private StatsComponent stats;
        private MortalityComponent mortality;
        private VirologyComponent virology;
        private EnergyComponent energy;
        private DigestionComponent digestion;
        private DayCycle dayCycle;
        private TransformComponent transformComponent;
        private bool harmSounded;
        private MapGenerator map;
        private float immuneUpkeepMul = 1f;
        private PlayerSkillGraph skills;
        private readonly PlayerStress stress = new();
        private EntitySpatialGrid grid;
        private ChunkFoodIndex foodIndex;
        private WarmthField warmth;
        private EnergyLedger energyLedger;
        private PlayerBody body;
        private ColonyRegistry colonies;
        private ColonyPopulation population;
        private WorldEconomy economy;
        private GuestRest guestRest;
        private int pendingColonyId;
        private bool succeeding;
        private float startHealthFraction;
        private float startEnergyFraction;
        private PlayerRest rest;
        private readonly LineChronicle chronicle = new();
        private RecipeMemory lineRecipes;
        private double lastCycleTime;
        private int windStepSeen = -1;
        private int lightningStepSeen = -1;
        private int tornadoStepSeen = -1;
        private int fireStepSeen = -1;
        private ulong clientId;

        public void AddComponentsToEntity(EntityInfo entityInfo, AEntityViewModel aEntityModelView, ulong clientId)
        {
            playerController = aEntityModelView.gameObject.GetComponent<PlayerController>();
            base.AddComponentToEntity(new EventBusComponent());
            AddCreatureComponents(entityInfo.EnergyInfo, aEntityModelView is Unity.Netcode.NetworkBehaviour network && network.IsServer && network.IsOwner);
            base.AddComponentToEntity(new MainComponent(entityInfo.name, entityInfo.Prefab, clientId));
            base.AddComponentToEntity(new MovementComponent(entityInfo.MovementInfo));
            base.AddComponentToEntity(new AimComponent(entityInfo.AimStatsInfo));
            transformComponent = new TransformComponent(aEntityModelView.transform, aEntityModelView.transform);
            base.AddComponentToEntity(transformComponent);
            this.clientId = clientId;
        }

        private void AddCreatureComponents(EnergyInfo energyInfo, bool savesSkills)
        {
            var rules = SimulationRules.Active;
            var genes = PlayerBodyGenes.NewBody();

            PlayerSkillSave saved = null;
            if (savesSkills && ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
                saved = registry.GetCurrentState().playerSkills;
            skills = PlayerSkillGraph.Create(SkillAtlas.Active, ref genes, saved, WorldAuthority.IsAuthority);
            var tuning = PlayerBody.Express(default, in genes, skills);

            stats = new StatsComponent();
            stats.FillComponent(tuning.MaxHealth, tuning.MaxEnergy);
            float startFraction = energyInfo.MaxEnergy > 0f ? math.saturate(energyInfo.Energy / energyInfo.MaxEnergy) : 1f;
            stats.En = startFraction * stats.MaxEnergy;
            startHealthFraction = stats.Hp / stats.MaxHealth;
            startEnergyFraction = stats.En / stats.MaxEnergy;
            energy = new EnergyComponent(stats);
            digestion = new DigestionComponent();
            digestion.Configure(stats.MaxEnergy * rules.StomachCapacityFraction);
            mortality = new MortalityComponent(stats);
            mortality.Died += OnDied;
            virology = CreatureCore.CreateVirology(in genes, null, rules);
            immuneUpkeepMul = CreatureCore.ImmuneUpkeepMul(in genes, rules);
            lastCycleTime = SimulationClock.TimeD;

            body = new PlayerBody();
            body.Configure(in genes, 0f, 0u, stats, mortality, virology, rules);
            body.BindSkills(skills);
            body.BindBirthReport(ReportBirth);

            base.AddComponentToEntity(stats);
            base.AddComponentToEntity(energy);
            base.AddComponentToEntity(digestion);
            base.AddComponentToEntity(mortality);
            base.AddComponentToEntity(virology);
            base.AddComponentToEntity(skills);
            base.AddComponentToEntity(body);
        }

        public void AddWorldComponents(WorldRegistry worldRegistry)
        {
            if (!HasComponent<CurrencyComponent>())
                base.AddComponentToEntity(new CurrencyComponent(worldRegistry.GetCurrentState().currency));
        }

        // The wallet shows the server balance; a remote owner gets its component with the first value.
        public void MirrorMoney(long balance)
        {
            if (IsDisposed) return;
            if (!HasComponent<CurrencyComponent>()) AddComponentToEntity(new CurrencyComponent());
            GetEntityComponent<CurrencyComponent>().ApplyServerValue(CurrencyComponent.AccessToken, (int)math.min(balance, int.MaxValue));
        }

        public override void Init()
        {
            playerController.SetInitialValues(this);
        }

        public override void SetUp()
        {
            playerController.SetUp();
            if (ServiceLocator.GetService<EntitySystem>().GameplayReady) SetControlMode(PlayerControlMode.Active);
        }
        public override void UpdateEntityCycle()
        {
            if (!base.IsActive.Value || !playerController.ProfileAuthorityReady) return;
            if (WorldAuthority.IsAuthority)
            {
                TickMetabolism();
                skills.Tick(SimulationClock.Time);
            }
            RefreshSkillEffects();
            if (ControlMode == PlayerControlMode.Active && playerController.IsOwner)
                playerController.ProcessInput();
            RaiseUpdate();
        }

        private void TickMetabolism()
        {
            if (stats == null || stats.IsDisposed || mortality.IsDead)
            {
                EndRest(RestResult.Dead);
                return;
            }

            ref readonly var rules = ref SimulationRules.Frame;
            double now = SimulationClock.TimeD;
            float dt = math.min((float)(now - lastCycleTime), rules.MaxCycleDt);
            if (dt <= 0f) return;
            lastCycleTime = now;

            float3 position = transformComponent != null ? (float3)transformComponent.GetEntityPosition() : float3.zero;
            float2 here = position.xz;
            ResolveSimulation();
            body.SetPosition(position);
            if (body.StepAge(dt, in rules))
            {
                body.DropHeldSeed(foodIndex, energyLedger, here, false);
                EndRest(RestResult.Dead);
                return;
            }
            body.StepSeedGut(dt, foodIndex, energyLedger, here);
            body.StepHunger(digestion);
            if (rest.Check(body, out RestResult ended)) playerController.NotifyRest((byte)ended, false);

            bool night  = CreatureCore.IsNightPhase(CreatureCore.DayPhase(ref dayCycle), in rules);
            bool winter = SeasonClock.IsWinter((float)now);

            stats.Open();
            var host = new HostState
            {
                HpFraction     = stats.Hp / stats.MaxHealth,
                Night          = night,
                Crowd          = 0,
                WeakThreshold  = rules.SkipWeakHpFraction,
                CrowdThreshold = rules.SkipCrowdCount,
                AtNest         = false,
                HomeCrowd      = rules.HomeCompulsionCrowd,
            };
            CreatureCore.StepVirology(virology, stats, mortality, dt, in host);
            ref var mods = ref virology.Modifiers;
            bool atNest = body.StepAtNest(here, in rules);
            var tuning = body.Tuning;
            digestion.Tick(stats, dt, rest.Resting, tuning.DigestionMul, mods.RegenMultiplier, in rules, out _, out _);
            if (rest.Resting)
            {
                NestState nest = body.Nest;
                bool served = atNest;
                if (!served && TryGuestRest(here, dt, in rules, out NestState hostNest))
                {
                    nest = hostNest;
                    served = true;
                }
                CreatureCore.StepRestHeal(stats, dt, served, body.RestHealMul, CreatureCore.NurseAura(nest, served, in rules), in rules);
            }
            CreatureCore.StepPassiveHeal(stats, digestion.WellFed, dt, in rules);

            if (map == null) ServiceLocator.Services.TryGet(out map);
            if (foodIndex == null) ServiceLocator.Services.TryGet(out foodIndex);
            if (energyLedger == null) ServiceLocator.Services.TryGet(out energyLedger);
            playerController?.TickCarriedFood(here, foodIndex, energyLedger);
            bool sheltered = CreatureCore.Sheltered(map, here, in rules);
            bool exposedAtNight = CreatureCore.ExposedAtNight(night, atNest, sheltered);
            float ambientWarmth = CreatureCore.AmbientWarmth(map, foodIndex, here, in rules, body.Practice.ColdResist);
            float environmentMul = CreatureCore.EnvironmentDrainMul(digestion.WellFed, exposedAtNight, mods.Fever, winter, in rules, false, ambientWarmth, body.Practice.ColdResist, body.Equipment.ColdDrainMul);
            body.StepEquipmentCold(dt, winter || exposedAtNight);
            stats.FamiliarityRate = body.Practice.FamiliarityRate;
            body.PracticeTime.Live(body, dt, rest.Resting, winter, body.Hand.IsFlame, stress.Stress > 0f, stats.LastEncounter > SimulationClock.TimeD - dt);
            StepStress(dt, environmentMul, night || winter, in rules);
            float basalMul = tuning.BasalDrainMul * environmentMul * CreatureCore.StressDrainMul(stress.Effect, in rules) * immuneUpkeepMul * body.UpkeepMul(in rules);
            if (warmth == null) ServiceLocator.Services.TryGet(out warmth);
            CreatureCore.StepWarmth(warmth, here, stats, mortality, dt, 0f, mods.MetabolismMultiplier, basalMul,
                in rules, out float metabolismCredit, out _, out _, out _, out _, out _, out _);
            virology.CreditDurableEffects(0f, metabolismCredit, stats.MaxEnergy);
            if (body.Hand.IsFlame)
            {
                if (energyLedger == null) ServiceLocator.Services.TryGet(out energyLedger);
                body.StepFlame(warmth, energyLedger, here, dt, in rules);
            }
            float burn = BurnDamage(dt) * body.Practice.HazardResist;
            if (burn > 0f)
            {
                mortality.NoteHarm(DeathCause.Burn, stats.Hp - burn);
                stats.Hp -= burn;
                SoundHarm(DeathCause.Burn, burn);
            }
            float gust = (WindDamage(dt) + TornadoDamage()) * body.Practice.HazardResist;
            if (gust > 0f)
            {
                mortality.NoteHarm(DeathCause.Wind, stats.Hp - gust);
                stats.Hp -= gust;
                SoundHarm(DeathCause.Wind, gust);
            }
            float bolt = LightningDamage() * body.Practice.HazardResist;
            if (bolt + burn + gust > 0f) body.PracticeTime.Hazard(body);
            if (bolt > 0f)
            {
                mortality.NoteHarm(DeathCause.Lightning, stats.Hp - bolt);
                stats.Hp -= bolt;
                SoundHarm(DeathCause.Lightning, bolt);
            }
            if (burn > 0f) body.MarkHazard(here, 1f, in rules);
            float harm = burn + gust + bolt;
            if (harm > 0f) body.MarkHarm(here, harm, in rules);
            body.StepWill(here, dt, stress.Stress, stress.Effect, in rules, out float willStress);
            stress.Add(willStress * body.Practice.StressGain, in rules);
            stats.Commit();
            energy.Sync();
            StepColony(here, dt, in rules);
            StepChronicle(here, dt, winter, in rules);
        }

        public LineChronicle Chronicle => chronicle;

        public RecipeMemory LineRecipes => lineRecipes;

        // What the line knows and what the present colony knows. Kept by the server; a client reads what its controller was told.
        public RecipeMemory KnownRecipes
        {
            get
            {
                RecipeMemory known = lineRecipes;
                if (body?.Colony != null) known.Join(body.Colony.Recipes);
                return known;
            }
        }

        public RecipeMemory ToldRecipes => playerController != null ? playerController.KnownRecipes : default;

        public CraftSurroundings ToldSurroundings => playerController != null ? playerController.Surroundings : default;

        public void LearnRecipe(int number)
        {
            lineRecipes.Learn(number);
            body?.Colony?.Recipes.Learn(number);
        }

        // An attempt of a member counts for the colony whoever makes it; the reward is for brains.
        public void NoteCraft(in CraftOutcome outcome)
        {
            if (outcome.Teaches) lineRecipes.Learn(outcome.Number);
            body?.Colony?.NoteCraft(in outcome, in SimulationRules.Frame);
        }

        public void RestoreLineRecipes(ulong bits) => lineRecipes = new RecipeMemory(bits);

        private void StepChronicle(float2 here, float dt, bool winter, in SimulationRules.RulesFrame rules)
        {
            if (mortality.IsDead) return;
            NestState nest = body.Nest;
            virology.TryGetViralInputs(out float load, out _, out _);
            var step = new ChronicleStep
            {
                Dt = dt,
                HpFraction = stats.Hp / stats.MaxHealth,
                NestDistance = nest != null ? math.distance(here, nest.Position) : 0f,
                HasNest = nest != null,
                AtNest = body.AtNest,
                Winter = winter,
                Sick = ColonyMarks.IsSick(virology.Modifiers.Fever, load, in rules),
            };
            chronicle.Step(in step, SimulationRules.Active);
        }

        public HeirPreview PreviewHeir()
        {
            ResolveSimulation();
            if (body == null || population == null || transformComponent == null) return default;
            return population.PreviewHeir(body.EntityId, (float3)transformComponent.GetEntityPosition());
        }

        public bool Resting => rest.Resting;

        // A guest that pays heals as at its own nest; nothing is charged while there is nothing to heal.
        private bool TryGuestRest(float2 here, float dt, in SimulationRules.RulesFrame rules, out NestState nest)
        {
            nest = null;
            if (colonies == null || !CreatureCore.CanHeal(stats, in rules)) return false;
            if (economy == null && !ServiceLocator.Services.TryGet(out economy)) return false;
            ColonyState host = SiteServices.HostAt(colonies, body.Colony, here);
            if (!guestRest.Step(economy, host, CodexAuthor.ForPlayer(playerController.OwnerClientId), dt, SimulationRules.Active)) return false;
            nest = host.Nest;
            return true;
        }

        public RestResult ToggleRest()
        {
            if (IsDisposed || !IsActive.Value || stats == null || stats.IsDisposed) return RestResult.NotReady;
            return rest.Toggle(body);
        }

        public bool NoteMoveRequest(float speed, float minimum) => rest.NoteMove(speed, minimum);

        private void EndRest(RestResult reason)
        {
            if (!rest.Resting) return;
            rest.Clear();
            playerController.NotifyRest((byte)reason, false);
        }

        private void ResolveSimulation()
        {
            ServiceLocator.Services.TryGet(out population);
            ServiceLocator.Services.TryGet(out colonies);
        }

        private void StepColony(float2 here, float dt, in SimulationRules.RulesFrame rules)
        {
            if (colonies == null) return;
            if (pendingColonyId != 0 && colonies.Count > 0)
            {
                if (colonies.TryGetById(pendingColonyId, out var saved) && !saved.IsWild) body.SetColony(saved);
                pendingColonyId = 0;
            }
            var joined = body.StepResidence(colonies, here, dt, in rules);
            if (joined != null && (population == null || population.HasFreeSlot(joined))) body.SetColony(joined);
            body.MarkPresence(here, dt, in rules);
            if (foodIndex != null || ServiceLocator.Services.TryGet(out foodIndex)) body.MarkFood(foodIndex, here, dt, in rules);
            body.MarkSickness(here, dt, in rules);
        }

        private void StepStress(float dt, float environmentMul, bool exposed, in SimulationRules.RulesFrame rules)
        {
            int alarmed = 0, near = 0;
            if (rules.StressSourcesEnabled && rules.PlayerStressEnabled && rules.StressContagionEnabled && transformComponent != null
                && (grid != null || ServiceLocator.Services.TryGet(out grid)))
                alarmed = grid.CountAlarmed(transformComponent.GetEntityPosition(), rules.StressContagionRadius, out near);
            float energyFraction = stats.MaxEnergy > 0f ? stats.En / stats.MaxEnergy : 1f;
            stress.Step(dt, energyFraction, environmentMul, exposed, alarmed, near, in rules, body.Practice.StressGain);
        }

        public PlayerStress Stress => stress;

        private void RefreshSkillEffects()
        {
            skills.Refresh();
            if (!skills.ConsumeModifiersChanged() || stats == null || stats.IsDisposed) return;

            RescaleBudget();
        }

        private void RescaleBudget()
        {
            var tuning = body.Tuning;
            stats.Rescale(tuning.MaxHealth, tuning.MaxEnergy);
            digestion.Resize(stats.MaxEnergy * SimulationRules.Active.StomachCapacityFraction);
            energy.Sync();
        }

        public PlayerSkillGraph SkillGraph => skills;

        public void AwardSkillXp(EntityAction action) => skills?.Award(action, SimulationClock.Time);

        public void CaptureSkills(WorldRegistry registry)
        {
            if (skills == null || !skills.IsAuthority) return;
            registry.UpdateState(s =>
            {
                s.playerSkills ??= new PlayerSkillSave();
                skills.Capture(s.playerSkills, SimulationClock.Time);
            });
        }

        public PlayerSkillSave CaptureProfileSkills()
        {
            if (skills == null || !skills.IsAuthority) return null;
            var save = new PlayerSkillSave();
            skills.Capture(save, SimulationClock.Time);
            return save;
        }

        public bool RestoreProfileSkills(PlayerSkillSave save)
        {
            if (save == null) return true;
            if (!PlayerSkillGraph.TryCreateSaved(SkillAtlas.Active, ref body.GenesRef, save, out var restored)) return false;
            RemoveComponent<PlayerSkillGraph>();
            skills = restored;
            AddComponentToEntity(skills);
            body.BindSkills(skills);
            playerController.BindProfileSkillGraph(skills);
            RefreshSkillEffects();
            return true;
        }

        public PlayerBody Body => body;

        public PlayerBodySave CaptureProfileBody() => PlayerBodyGenes.ToSave(body);

        public bool RestoreProfileBody(PlayerBodySave save)
        {
            if (save == null) return true;
            if (!PlayerBodyGenes.TryRestore(save.Genes, out var genes)) return false;
            AdoptGenes(in genes);
            body.Configure(in genes, save.Age, save.MateLoci, stats, mortality, virology, SimulationRules.Active);
            body.BindSkills(skills);
            RescaleBudget();
            body.SetLineage(save.ParentId, save.MateId, save.MateLoci);
            body.AssignId(save.BodyId);
            pendingColonyId = save.ColonyId;
            ResolveSimulation();
            population?.EnrollBody(body);
            return true;
        }

        public CourtResult TryCourt()
        {
            ResolveSimulation();
            ref readonly var r = ref SimulationRules.Frame;
            bool present = body != null && body.HasVitals && population != null;
            var colony = present ? body.Colony : null;
            bool civil = colony != null && !colony.IsWild;
            CourtResult result = CourtGate.Evaluate(present,
                present && body.IsDead,
                present && body.IsCourting,
                civil,
                civil && population.HasFreeSlot(colony),
                present && CreatureCore.CanReproduce(body.Stats.En, body.Stats.Hp, body.ReproduceEnergyCost, body.ReproduceHealthCost));
            if (result != CourtResult.Queued) return result;
            body.NoteCourt(SimulationClock.TimeD, in r);
            population.QueueChildOf(body);
            return result;
        }

        public float StaminaRatio => playerController != null ? playerController.StaminaRatio : 0f;
        public bool HasStartedFallingOrLanded => playerController != null && playerController.HasStartedFallingOrLanded;

        // The nearest food within the detection radius of the body, by the same search agents use.
        public bool TrySenseFood(out float2 at, out float distance)
        {
            at = float2.zero;
            distance = -1f;
            if (body == null || transformComponent == null || (foodIndex == null && !ServiceLocator.Services.TryGet(out foodIndex))) return false;

            float2 here = ((float3)transformComponent.GetEntityPosition()).xz;
            int colonyId = body.Colony != null ? body.Colony.ColonyId : 0;
            if (!foodIndex.TryFindNearestFood(here.x, here.y, body.DetectionRadius, out long cell, out distance, colonyId)) return false;
            at = ChunkFoodIndex.CellCenter(cell);
            return true;
        }

        // Fuel when it is the nearest thing the body could carry, by the same search and radius agents use.
        public bool TrySenseFuel(out float2 at)
        {
            at = float2.zero;
            if (transformComponent == null || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return false;

            float2 here = ((float3)transformComponent.GetEntityPosition()).xz;
            return ObjectSensor.TryFindNearest(map, objects.infoRegistry, in here, SimulationRules.Frame.ObjectSenseRadius, out at, out _, out int prefabId)
                && ObjectSensor.IsFuel(objects.GetInfo(prefabId));
        }

        public bool AtMarketTerminal()
        {
            if (transformComponent == null || !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return false;
            return MarketTerminals.IsNear(map, objects.infoRegistry, transformComponent.GetEntityPosition(), SimulationRules.Active);
        }

        // The slot machine within reach of the hand; cell and level name it to the server.
        public bool TryFindSlotMachine(out long cell, out byte level)
        {
            cell = 0;
            level = 0;
            if (IsDisposed || !IsActive.Value || mortality == null || mortality.IsDead || playerController == null || transformComponent == null ||
                !ServiceLocator.Services.TryGet(out ObjectSystem objects)) return false;
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return false;

            float3 here = transformComponent.GetEntityPosition();
            float reach = playerController.HandReach;
            if (!SlotMachines.TryFindNearest(map, objects.infoRegistry, here, reach, out cell, out ObjectInstInfo nearest) ||
                !WorldEdits.InReach(here.xz, cell, reach)) return false;
            level = nearest.BaseLevel;
            return true;
        }

        public void QueueGesture(GestureBinding binding)
        {
            if (!IsDisposed && IsActive.Value && playerController != null) playerController.QueueGesture(binding);
        }

        public bool TryReadNeeds(out ColonyNeedsReading reading)
        {
            reading = default;
            return playerController != null && !IsDisposed && IsActive.Value && playerController.TryReadNeeds(out reading);
        }

        public System.ReadOnlySpan<BoardPlace> BoardPlaces => playerController != null && !IsDisposed ? playerController.BoardPlaces : default;
        public float BoardReach => playerController != null ? playerController.BoardReach : 0f;
        public bool RequestBoardWatch(bool open) => playerController != null && playerController.RequestBoardWatch(open);

        public bool RequestChronicleWatch(bool open) => playerController != null && playerController.RequestChronicleWatch(open);

        public BodyReadStatus TryRead(BodyReading into)
        {
            if (into == null) return BodyReadStatus.NotReady;
            into.AgeFraction = 0f;
            into.SpeedMul = 0f;
            into.ColonyId = ColonyPhenotype.NoColony;
            into.NestDepth = 0f;
            if (playerController == null || !playerController.IsOwner || IsDisposed) return into.Status = BodyReadStatus.NotReady;
            if (IsRemoteOwner) return into.Status = BodyReadStatus.RemoteOwner;
            if (body == null || !body.HasVitals || !IsActive.Value) return into.Status = BodyReadStatus.NotReady;
            if (body.IsDead) return into.Status = BodyReadStatus.Dead;

            ResolveSimulation();
            if (map == null) ServiceLocator.Services.TryGet(out map);
            if (warmth == null) ServiceLocator.Services.TryGet(out warmth);
            if (foodIndex == null) ServiceLocator.Services.TryGet(out foodIndex);
            ref readonly var r = ref SimulationRules.Frame;
            double now = SimulationClock.TimeD;
            float2 here = transformComponent != null ? ((float3)transformComponent.GetEntityPosition()).xz : float2.zero;

            var cold = new ColdInput
            {
                WellFed = 0f,
                Fever = virology != null ? virology.Modifiers.Fever : 0f,
                Warmth = CreatureCore.ReadWarmth(warmth, map, foodIndex, here, in r),
                Night = CreatureCore.IsNightPhase(CreatureCore.DayPhase(ref dayCycle), in r),
                AtNest = body.AtNest,
                Sheltered = CreatureCore.Sheltered(map, here, in r),
                Winter = SeasonClock.IsWinter((float)now),
                Dormant = false,
            };
            var colony = body.Colony;
            bool civil = colony != null && !colony.IsWild;
            bool freeSlot;
            if (civil)
                freeSlot = population != null && population.HasFreeSlot(colony);
            else if (body.ResidenceSeconds >= r.ColonyJoinSeconds)
            {
                var waiting = colonies != null ? colonies.NestAt(here) : null;
                freeSlot = waiting != null && !waiting.IsWild && (population == null || population.HasFreeSlot(waiting));
            }
            else
                freeSlot = false;
            var court = CourtInput.Of(body, freeSlot, body.ResidenceSeconds, SimulationRules.Active);

            CreatureCore.ReadVitals(stats, virology, out into.Health, out into.Energy, out _);
            into.Stress = stress.Smooth;
            into.Warmth = cold.Warmth;
            into.AgeFraction = math.saturate(body.AgeFraction);
            into.SpeedMul = body.SpeedMul(in r);
            into.ColonyId = ColonyState.PhenotypeId(body.Colony);
            into.NestDepth = ColonyState.NestDepth(body.Colony, here);
            into.Count = CreatureReasons.Fill(into.Rows, in cold, into.Energy, in court, in r);
            into.CourtResult = playerController.LastCourtResult;
            into.CourtOutcome = playerController.LastCourtOutcome;
            return into.Status = BodyReadStatus.Ok;
        }

        private void ReportBirth(byte outcome)
        {
            if (outcome == BirthOutcome.Born) chronicle.Note(Deed.Child);
            if (playerController != null) playerController.NotifyCourtOutcome(outcome);
        }

        private void AdoptGenes(in GeneticParameters genes, SkillInheritance inherited = null)
        {
            var rules = SimulationRules.Active;
            var previous = virology;
            virology = CreatureCore.CreateVirology(in genes, null, rules);
            RemoveComponent<VirologyComponent>();
            AddComponentToEntity(virology);
            previous?.Dispose();
            immuneUpkeepMul = CreatureCore.ImmuneUpkeepMul(in genes, rules);

            var copy = genes;
            var created = PlayerSkillGraph.CreateInherited(SkillAtlas.Active, ref copy, inherited, WorldAuthority.IsAuthority);
            RemoveComponent<PlayerSkillGraph>();
            skills = created;
            AddComponentToEntity(skills);
            playerController.BindProfileSkillGraph(skills);
        }

        private void ApplySuccession(BodyHeir heir)
        {
            succeeding = false;
            if (stats == null || stats.IsDisposed || body == null) return;

            DeathCause cause = mortality.Cause;
            // With an heir the account stays with the player, who also takes what the heir had; without one the money stays with
            // the dead body's colony or the vault.
            if (ServiceLocator.Services.TryGet(out WorldEconomy economy))
            {
                if (heir.Found) economy.CreatureBecomes(heir.EntityId, CodexAuthor.ForPlayer(clientId));
                else economy.Inherit(CodexAuthor.ForPlayer(clientId), body.Colony);
            }

            var rules = SimulationRules.Active;
            GeneticParameters genes = heir.Found ? heir.Genes : PlayerBodyGenes.NewBody();
            AdoptGenes(in genes, heir.Found ? heir.Skills : null);
            if (heir.Found)
            {
                body.Configure(in genes, heir.Age, heir.MateLoci, stats, mortality, virology, rules);
                body.SetLineage(heir.ParentId, heir.MateId, heir.MateLoci);
                body.AssignId(heir.EntityId);
                body.SetColony(heir.Colony);
            }
            else
            {
                body.Configure(in genes, 0f, 0u, stats, mortality, virology, rules);
                body.SetLineage(0, 0, 0u);
                body.AssignId(0);
                body.SetColony(null);
            }
            if (heir.Found) chronicle.Pass(cause == DeathCause.Age, rules);
            else chronicle.End();
            lineRecipes = lineRecipes.Passed(heir.Found);
            body.BindSkills(skills);
            pendingColonyId = 0;
            ResolveSimulation();
            population?.EnrollBody(body);

            mortality.Revive();
            rest.Clear();
            var budget = body.Tuning;
            stats.Rescale(budget.MaxHealth, budget.MaxEnergy);
            float health = heir.Found ? heir.HealthFraction : startHealthFraction;
            float stored = heir.Found ? math.min(heir.Energy, stats.MaxEnergy) : startEnergyFraction * stats.MaxEnergy;
            stats.En = stored;
            stats.Hp = health * stats.MaxHealth;
            digestion.Configure(stats.MaxEnergy * rules.StomachCapacityFraction);
            energy.Sync();
            lastCycleTime = SimulationClock.TimeD;
            playerController.ChangeBody(heir.Found, heir.Position, cause);
        }

        private float BurnDamage(float dt)
        {
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return 0f;
            FireEvent fire = map.Events?.Fire;
            if (fire == null || fire.BurningCount == 0 || transformComponent == null) return 0f;

            var p = transformComponent.GetEntityPosition();
            var at = new float2(p.x, p.z);
            if (fire.StepIndex != fireStepSeen)
            {
                fireStepSeen = fire.StepIndex;
                ref readonly var r = ref SimulationRules.Frame;
                if (r.FireSenseRadius > 0 && fire.TryFindNearestBurning(at, r.FireSenseRadius, out float2 source, out _))
                    body.ReportHazard(source, in r);
            }
            return fire.HeatDamageAt(at) * dt;
        }

        private float WindDamage(float dt)
        {
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return 0f;
            WildWindEvent wind = map.Events?.Wind;
            if (wind == null || wind.IsDisposed || !wind.Active || transformComponent == null) return 0f;

            float3 p = transformComponent.GetEntityPosition();
            if (!wind.InBand(p.y)) return 0f;
            if (wind.StepIndex != windStepSeen)
            {
                windStepSeen = wind.StepIndex;
                wind.ReportCreature(p);
            }
            return wind.DamageAt(p) * dt;
        }

        private float LightningDamage()
        {
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return 0f;
            WeatherEvent weather = map.Events?.Weather;
            if (weather == null || weather.IsDisposed || transformComponent == null) return 0f;
            if (weather.StepIndex == lightningStepSeen) return 0f;
            lightningStepSeen = weather.StepIndex;

            float3 p = transformComponent.GetEntityPosition();
            ref readonly var r = ref SimulationRules.Frame;
            float sense = r.FireSenseRadius * MapGenerator.TerrainScale;
            if (sense > 0f && weather.StepGroundStrikes > 0 && weather.TryFindNearestStrike(p.xz, sense, out float2 source, out _))
                body.ReportHazard(source, in r);
            return weather.LightningDamageAt(p.xz);
        }

        private float TornadoDamage()
        {
            if (map == null && !ServiceLocator.Services.TryGet(out map)) return 0f;
            WeatherEvent weather = map.Events?.Weather;
            if (weather == null || weather.IsDisposed || transformComponent == null) return 0f;
            if (weather.StepIndex == tornadoStepSeen) return 0f;
            tornadoStepSeen = weather.StepIndex;
            float3 p = transformComponent.GetEntityPosition();
            if (weather.TornadoCount > 0 && weather.TryFindNearestTornado(p.xz, weather.Rules.tornadoSenseRadius, out float2 source, out _))
                body.ReportHazard(source, in SimulationRules.Frame);
            return weather.TornadoDamageAt(p);
        }

        private void OnDied()
        {
            RavineLog.Warning($"Player {clientId} died: {mortality.Cause}");
            EndRest(RestResult.Dead);
            if (!WorldAuthority.IsAuthority || succeeding || body == null) return;
            succeeding = true;
            // The dead body's lots end at once: goods come back to the inventory it drops, money to the account.
            playerController.CancelMarketLots();
            float3 position = transformComponent != null ? (float3)transformComponent.GetEntityPosition() : float3.zero;
            ResolveSimulation();
            body.DropHeldSeed(foodIndex, energyLedger, position.xz, false);
            if (population != null) population.QueueSuccession(body, position, mortality.Cause, ApplySuccession);
            else ApplySuccession(default);
        }

        public bool Teleport(float x, float z, float? y = null) => playerController != null && playerController.TeleportTo(x, z, y);

        public bool IsRemoteOwner => playerController.IsOwner && !playerController.IsServer;
        public bool ProfileFailed { get; internal set; }
        public bool ProfileInventoryReady => playerController.ProfileInventoryReady;
        public SerializableInventorySlot[] ProfileInventory => playerController.ProfileInventory;
        public bool ProfileHasInventoryLayout => playerController.ProfileHasInventoryLayout;

        public bool RequestEat(int objectId, int sourceSlot, ItemQuality quality) => playerController != null && playerController.RequestEat(objectId, sourceSlot, quality);

        public bool RequestMarketOrder(int objectId, OrderSide side, int quantity, long price)
            => playerController != null && playerController.RequestMarketOrder(objectId, side, quantity, price);
        public bool RequestMarketCancel(int lotId) => playerController != null && playerController.RequestMarketCancel(lotId);
        public bool RequestMarketQuote(int objectId) => playerController != null && playerController.RequestMarketQuote(objectId);
        public bool RequestMarketWatch(int objectId) => playerController != null && playerController.RequestMarketWatch(objectId);
        public bool RequestCasino(CasinoVerb verb, long cell, byte level, int lines, int coins)
            => playerController != null && playerController.RequestCasino(verb, cell, level, lines, coins);
        public bool RequestDeal(in DealRequest request) => playerController != null && playerController.RequestDeal(in request);
        public bool RequestDealView(int tab, bool keep) => playerController != null && playerController.RequestDealView(tab, keep);
        public void BeginCodexRead() => playerController?.WatchCodex(true);
        public void EndCodexRead() => playerController?.WatchCodex(false);
        public void BindHostEquipmentBreak() => playerController?.BindHostEquipmentBreak(body);
        public TheRavine.EntitySystem.AI.Codex.CodexReading ReadCodex() => playerController != null ? playerController.ReadCodex() : null;
        public long LawsMoney => playerController != null ? playerController.LawsMoney : -1;
        public bool LawsPending => playerController != null && playerController.LawsPending;
        public bool RequestLawPayment(LobbyAction action, int target, float[] delta, float energy, long offer, int colony)
            => playerController != null && playerController.RequestLawPayment(action, target, delta, energy, offer, colony);
        public bool TakeLawResult(out LobbyResultEvent result)
        {
            result = default;
            return playerController != null && playerController.TakeLawResult(out result);
        }

        public bool RequestLobby(LobbyAction action, int target, float[] delta, float energy, long offer)
            => playerController != null && playerController.RequestLobby(action, target, delta, energy, offer);

        public EatResult TryEat(ObjectInfo info, PlayerItemLedger ledger, ItemQuality quality = default, float roll = 1f)
        {
            if (IsDisposed || !IsActive.Value || stats == null || stats.IsDisposed || mortality.IsDead) return EatResult.Dead;

            EatResult result = PlayerEating.Try(body, digestion, info, ledger, in SimulationRules.Frame, out _, out float damage, quality, roll);
            if (result == EatResult.Ok && damage > 0f)
            {
                mortality.NoteHarm(DeathCause.Toxic, stats.Hp - damage);
                stats.Hp -= damage;
            }
            return result;
        }

        public EatResult TryEatCarried(ObjectInfo info, PlayerItemLedger ledger, PlayerCarriedFood carriedFood, float2 at,
            ChunkFoodIndex foodIndex, EnergyLedger energy, InfectionService infection, ItemQuality quality = default, float roll = 1f)
        {
            if (IsDisposed || !IsActive.Value || stats == null || stats.IsDisposed || mortality.IsDead) return EatResult.Dead;

            EatResult result = PlayerEating.TryCarried(body, digestion, info, ledger, carriedFood, at, foodIndex, energy, infection,
                in SimulationRules.Frame, out _, out float damage, quality, roll);
            if (result == EatResult.Ok && damage > 0f)
            {
                mortality.NoteHarm(DeathCause.Toxic, stats.Hp - damage);
                stats.Hp -= damage;
            }
            return result;
        }

        public ForageResult TryForage()
        {
            if (IsDisposed || !IsActive.Value || stats == null || stats.IsDisposed || mortality.IsDead) return ForageResult.Dead;

            ResolveSimulation();
            if (foodIndex == null) ServiceLocator.Services.TryGet(out foodIndex);
            if (energyLedger == null) ServiceLocator.Services.TryGet(out energyLedger);
            ServiceLocator.Services.TryGet(out InfectionService infection);
            float2 here = transformComponent != null ? ((float3)transformComponent.GetEntityPosition()).xz : float2.zero;
            ForageResult result = PlayerForaging.Try(body, digestion, foodIndex, colonies, infection, energyLedger, here, in SimulationRules.Frame, out float damage);
            if (result == ForageResult.Hunted) chronicle.Note(Deed.Hunt);
            if (damage > 0f)
            {
                mortality.NoteHarm(DeathCause.Toxic, stats.Hp - damage);
                stats.Hp -= damage;
            }
            return result;
        }

        private void SoundHarm(DeathCause cause, float amount)
        {
            if (!(amount > 0f) || transformComponent == null) return;
            EntityModel.SubmitDamageCue(cause, transformComponent.GetEntityTransform().position, amount, stats.MaxHealth);
            harmSounded = true;
        }

        // True when harm since the last call already had its sound: on a host the owner's feedback must not repeat it.
        internal bool TakeHarmSounded()
        {
            bool sounded = harmSounded;
            harmSounded = false;
            return sounded;
        }

        public ulong ClientId => playerController != null ? playerController.OwnerClientId : 0ul;

        // A server-side bite of a caravan in reach.
        public DealResult RaidCaravan(CaravanTrade trade, int account, int id)
        {
            if (IsDisposed || !IsActive.Value || stats == null || stats.IsDisposed || mortality.IsDead) return DealResult.Dead;
            var at = body.Position;
            return CaravanRaid.Try(body, digestion, trade, new float2(at.x, at.z), account, id, in SimulationRules.Frame, out _);
        }

        public bool RequestPlace(long position, int objectId, byte level = 0) => playerController.RequestPlace(position, objectId, level);
        public bool RequestPickUp(long position, byte level = 0) => playerController.RequestPickUp(position, level);
        public bool RequestCraft(in CraftMix mix, CraftAmbient ambient) => playerController != null && playerController.RequestCraft(in mix, ambient);
        public bool RequestTakeApart(int objectId, ItemQuality quality) => playerController != null && playerController.RequestTakeApart(objectId, quality);
        public ulong RequestInventoryLayout(SerializableInventorySlot[] slots) => playerController.RequestInventoryLayout(slots);
        public bool IsInventoryLayoutAcknowledged(ulong sequence) => playerController.IsInventoryLayoutAcknowledged(sequence);

        public void RestoreProfileVitals(float health, float energyValue)
        {
            if (stats == null || stats.IsDisposed) return;
            stats.En = math.clamp(energyValue, 0f, stats.MaxEnergy);
            stats.Hp = math.clamp(health, 0f, stats.MaxHealth);
            energy.Sync();
        }

        public void ApplyServerVitals(float health, float energyValue)
        {
            if (stats == null || stats.IsDisposed) return;
            stats.En = energyValue;
            stats.Hp = health;
            energy.Sync();
        }

        public bool SetControlMode(PlayerControlMode mode)
        {
            if (IsDisposed || mode == ControlMode) return false;
            bool wasActive = ControlMode == PlayerControlMode.Active;
            ControlMode = mode;
            if (playerController != null && wasActive != (mode == PlayerControlMode.Active))
                playerController.ApplyControlMode(mode);
            return true;
        }

        public override void DeepClean()
        {
            ServiceLocator.Players.UnregisterPlayer(this);
        }
    }
}
