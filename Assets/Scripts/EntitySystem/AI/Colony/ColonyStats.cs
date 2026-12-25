using Unity.Mathematics;

public sealed class ColonyStats
{
    public enum AttackTarget : byte { Own = 0, Foreign = 1, Player = 2, Count = 3 }
    public enum EatFail : byte { NoFood = 0, Claim = 1, Empty = 2, LargeNoPartner = 3, Count = 4 }
    public enum TakeFail : byte { NoFood = 0, Kind = 1, Claim = 2, Count = 3 }

    public int   Born;
    public int   Died;
    public float LifespanSum;
    public float LifespanEma;
    public bool  HasLifespan;

    public readonly int[] DeathsByCause   = new int[(int)DeathCause.Lightning + 1];
    public readonly int[] CommandsBySource = new int[(int)CommandSource.Count];
    public readonly int[] PlansStarted    = new int[PlanCatalog.Count];
    public readonly int[] PlansCompleted  = new int[PlanCatalog.Count];
    public readonly int[] PlansFailed     = new int[PlanCatalog.Count];
    public int PlansAgainstAdvice;
    // Things and loads put away from the nest by the free choice, and what became of them (HandleLog).
    public int ThingsPut;
    public double ThingsMovedDistance;
    public int ThingsRetakenSelf;
    public int ThingsRetakenOther;
    public int PilesEatenCritter;
    // Attempts of creatures at making a thing: the scrap, the flawed and the sound ones are all of them.
    public int CraftAttempts;
    public int CraftsScrap;
    public int CraftsFlawed;
    public int CraftsSound;
    // Coins creatures put into slot machines and what they have won less what they paid.
    public int SlotSpins;
    public long SlotNet;
    public readonly int[] PlansInterrupted = new int[PlanCatalog.Count * (int)InterruptCause.Count];
    public readonly double[] PlanPlannedSeconds     = new double[PlanCatalog.Count];
    public readonly double[] PlanActualSeconds      = new double[PlanCatalog.Count];
    public readonly double[] PlanAchievedIdleSeconds = new double[PlanCatalog.Count];
    public readonly int[] Attacks         = new int[(int)AttackTarget.Count];
    public readonly double[] HungryPlanSeconds = new double[PlanCatalog.Count];
    public double HungryTotalSeconds;
    public double HungryIdleSeconds;
    public double HungryNoFoodKnownSeconds;
    public int SeekFailLegs;
    public readonly int[] ActionsStarted  = new int[ActionCatalog.Count];
    public const int PhaseBins = 50;
    public readonly int[] GoalsStarted    = new int[SharedHierarchicalBrain.GoalCount];
    public readonly int[] ActionBigrams   = new int[ActionCatalog.Count * ActionCatalog.Count];
    public readonly int[] GoalPhase       = new int[SharedHierarchicalBrain.GoalCount * PhaseBins];
    public readonly int[] ActionsStartedBySource = new int[ActionCatalog.Count * (int)CommandSource.Count];
    public readonly int[] ActionsCompleted   = new int[ActionCatalog.Count];
    public readonly int[] ActionsFailed      = new int[ActionCatalog.Count];
    public readonly int[] ActionsInterrupted = new int[ActionCatalog.Count];
    public readonly int[] PlansByCaste    = new int[(int)Caste.Count * PlanCatalog.Count];
    public float FarShare;
    public int   GuestDeaths;
    public float GuestLifespanSum;
    public int   GuestFailed;
    public int   Reseeds;
    public double FoodEatenEnergy;
    public int   ForeignHarmTicks;
    public int   WarmthDrawTicks;
    public int   Relocations;
    public int   SiteVotesOutsideMigrate;
    public int   Buds;
    public int   BudMembersMoved;
    public int   AttackFailNoTarget;
    public int   AttackFailTargetLost;
    public int   AttackFailLowEnergy;
    public int   AttackFailLurkTimeout;
    public readonly int[] EatFails  = new int[(int)EatFail.Count];
    public readonly int[] TakeFails = new int[(int)TakeFail.Count];
    public int   BirthsSexual;
    public int   BirthsClonal;
    public int   RestFailBlocked;
    public int   StressedCommands;
    public int   StressedInstinctCommands;
    public int   CalmCommands;
    public int   CalmInstinctCommands;

    public float StorageEaten;
    public float StorageStolen;
    public float StorageStored;
    public int   CellsPlaced;
    public int   CellsDecayed;
    public int   CellsTaken;
    public int   SitesStarted;
    // Money earned by serving others and energy spent keeping the buildings.
    public long   PostIncome;
    public long   RestIncome;
    public double BuildEnergy;
    public double NightSeconds;
    public double NightShelteredSeconds;
    public float MeanFill;
    public float RestAtNestShare;
    public float StorageShare;
    public float DietMean;
    public float GhrelinMean;
    public float HungryShare;

    private float  _deathRateEma;
    private double _lastDeathTime = double.NaN;
    public float DeathRatePerMinute => _deathRateEma;

    public float MeanLifespan => Died > 0 ? LifespanSum / Died : 0f;

    public enum BirthFailure : byte { Capacity, ParentReserve, ChildReserve, Incompatibility, Spawn, Inviable, NoConsent, Count }
    public readonly int[] BirthFailures = new int[(int)BirthFailure.Count];

    public enum Interaction : byte
    {
        Fed, Groomed, GiftEnergy, FeedNoTarget, FeedRecipientSated, FeedEmpty, GroomNoPatient,
        Spoken, Marked, Threatened, Delivered, DeliveredEnergy, DeliverySeconds,
        RareActionStarted, RareActionCompleted, RareActionReward,
        ObjectsTaken, ObjectsPlaced, ObjectDeliveryEnergy, Count
    }

    public readonly double[] Interactions = new double[(int)Interaction.Count];

    public void RecordInteraction(Interaction kind, double amount = 1d) => Interactions[(int)kind] += amount;

    public enum StressSource : byte { Threat, Hunger, Cold, Lonely, Task, Contagion, Will, Count }

    public readonly double[] StressAdded = new double[(int)StressSource.Count];
    public double StressSeconds;
    public double StressHighSeconds;

    public enum ReliefKind : byte { Comfort, Feed, Rest, Nest, Count }

    public readonly double[] ReliefSum = new double[(int)ReliefKind.Count];
    public int ComfortStarted;
    public int ComfortCompleted;
    public int GiveTransfers;
    public int GiveReciprocal;

    public void RecordRelief(ReliefKind kind, float amount) => ReliefSum[(int)kind] += amount;
    public void RecordComfortStarted() => ComfortStarted++;
    public void RecordComfortCompleted() => ComfortCompleted++;

    // Seconds a creature must live after it held a panic back to count as a survivor.
    public const float WillSurvivalSeconds = 30f;

    // Reflexes the brain was asked about and those it held back, by InstinctBits.GroupOf.
    public readonly int[] WillContests = new int[InstinctBits.GroupCount];
    public readonly int[] WillHeld     = new int[InstinctBits.GroupCount];
    public double WillEnergy;
    public int    WillHeldDeaths;
    public int    WillPanicSurvived;
    public int    WillPanicDied;

    public void RecordStress(StressSource source, float amount) => StressAdded[(int)source] += amount;

    public void RecordStressTime(float dt, bool high)
    {
        StressSeconds += dt;
        if (high) StressHighSeconds += dt;
    }

    public void RecordBirth() => Born++;

    public void RecordDeath(float lifespan, DeathCause cause)
    {
        Died++;
        LifespanSum += lifespan;
        DeathsByCause[(int)cause]++;

        float a = SimulationRules.Active.StatsEmaAlpha;
        LifespanEma = HasLifespan ? math.lerp(LifespanEma, lifespan, a) : lifespan;
        HasLifespan = true;

        double now = SimulationClock.TimeD;
        if (!double.IsNaN(_lastDeathTime))
        {
            float gap  = (float)math.max(now - _lastDeathTime, 1e-3);
            float rate = 60f / gap;
            _deathRateEma = math.lerp(_deathRateEma, rate, a);
        }
        _lastDeathTime = now;
    }

    public void RecordAttack(AttackTarget target) => Attacks[(int)target]++;
    public void RecordForeignHarm() => ForeignHarmTicks++;
    public void RecordWarmthDraw() => WarmthDrawTicks++;
    public void RecordAction(int action) { if ((uint)action < (uint)ActionsStarted.Length) ActionsStarted[action]++; }
    public void RecordGuestDeath(float lifespan)
    {
        GuestDeaths++;
        GuestLifespanSum += lifespan;
    }

    public void RecordGuestFailed() => GuestFailed++;
    public void RecordHabit(int previous, int action, int goal, float dayPhase)
    {
        if ((uint)goal >= (uint)GoalsStarted.Length) return;
        GoalsStarted[goal]++;
        int bin = math.clamp((int)(math.frac(dayPhase) * PhaseBins), 0, PhaseBins - 1);
        GoalPhase[goal * PhaseBins + bin]++;
        if ((uint)previous < (uint)ActionCatalog.Count && (uint)action < (uint)ActionCatalog.Count)
            ActionBigrams[previous * ActionCatalog.Count + action]++;
    }
    public void RecordActionSource(int action, CommandSource source) { if ((uint)action < (uint)ActionsStarted.Length) ActionsStartedBySource[action * (int)CommandSource.Count + (int)source]++; }
    public void RecordCompleted(int action) { if ((uint)action < (uint)ActionsCompleted.Length) ActionsCompleted[action]++; }
    public void RecordFailed(int action) { if ((uint)action < (uint)ActionsFailed.Length) ActionsFailed[action]++; }
    public void RecordInterrupted(int action) { if ((uint)action < (uint)ActionsInterrupted.Length) ActionsInterrupted[action]++; }
    public void RecordRelocation() => Relocations++;
    public void RecordOutsideVote() => SiteVotesOutsideMigrate++;
    public void RecordBud(int membersMoved) { Buds++; BudMembersMoved += membersMoved; }
    public void RecordAttackFailNoTarget()    => AttackFailNoTarget++;
    public void RecordAttackFailTargetLost()  => AttackFailTargetLost++;
    public void RecordAttackFailLowEnergy()   => AttackFailLowEnergy++;
    public void RecordAttackFailLurkTimeout() => AttackFailLurkTimeout++;
    public void RecordEatFail(EatFail reason)   => EatFails[(int)reason]++;
    public void RecordTakeFail(TakeFail reason) => TakeFails[(int)reason]++;
    public void RecordRestFailBlocked()         => RestFailBlocked++;

    public void RecordBirthKind(bool sexual)
    {
        if (sexual) BirthsSexual++;
        else BirthsClonal++;
    }

    public void RecordCastePlan(Caste caste, PlanKind plan)
    {
        if (caste >= Caste.Count || plan >= PlanKind.Count) return;
        PlansByCaste[(int)caste * PlanCatalog.Count + (int)plan]++;
    }

    public PlanKind TopPlan(Caste caste)
    {
        int row = (int)caste * PlanCatalog.Count, best = -1, bestCount = 0;
        for (int p = 0; p < PlanCatalog.Count; p++)
            if (PlansByCaste[row + p] > bestCount) { bestCount = PlansByCaste[row + p]; best = p; }
        return best < 0 ? PlanKind.Count : (PlanKind)best;
    }
    public void RecordStorageEaten(float amount)  => StorageEaten  += amount;
    public void RecordStorageStolen(float amount) => StorageStolen += amount;
    public void RecordCellPlaced() => CellsPlaced++;
    public void RecordCellDecayed() => CellsDecayed++;
    public void RecordCellTaken() => CellsTaken++;
    public void RecordSiteStarted() => SitesStarted++;

    public void RecordNight(float dt, bool sheltered)
    {
        NightSeconds += dt;
        if (sheltered) NightShelteredSeconds += dt;
    }
    public void RecordThingPut(float moved)
    {
        ThingsPut++;
        ThingsMovedDistance += math.max(moved, 0f);
    }

    public void RecordCraft(in CraftOutcome outcome)
    {
        CraftAttempts++;
        if (!outcome.Made) CraftsScrap++;
        else if (outcome.Quality.IsSound) CraftsSound++;
        else CraftsFlawed++;
    }

    public void RecordSpin(long net)
    {
        SlotSpins++;
        SlotNet += net;
    }

    public void RecordThingRetaken(bool self)
    {
        if (self) ThingsRetakenSelf++;
        else ThingsRetakenOther++;
    }

    public void RecordPileEatenByCritter() => PilesEatenCritter++;

    public void RecordFoodEaten(float amount)     => FoodEatenEnergy += amount;
    public void RecordStorageStored(float amount) => StorageStored += amount;

    public void SampleMembers(float meanFill, float restAtNestShare, float storageShare)
    {
        MeanFill        = meanFill;
        RestAtNestShare = restAtNestShare;
        StorageShare    = storageShare;
    }

    public void SampleDiagnostics(float diet, float ghrelin, float hungry)
    {
        DietMean    = diet;
        GhrelinMean = ghrelin;
        HungryShare = hungry;
    }

    public float PlanShare(PlanKind plan)
    {
        int total = 0;
        for (int i = 0; i < PlansStarted.Length; i++) total += PlansStarted[i];
        return total > 0 ? PlansStarted[(int)plan] / (float)total : 0f;
    }

    public void RecordCommand(CommandSource source) => CommandsBySource[(int)source]++;

    public void RecordCommandStress(bool stressed, CommandSource source)
    {
        bool instinct = source == CommandSource.Instinct;
        if (stressed) { StressedCommands++; if (instinct) StressedInstinctCommands++; }
        else { CalmCommands++; if (instinct) CalmInstinctCommands++; }
    }

    public void RecordPlan(PlanKind plan, EntityCommandStatus status, InterruptCause cause, float plannedSeconds, float actualSeconds, float achievedIdleSeconds,
        bool againstAdvice = false)
    {
        if (plan >= PlanKind.Count) return;
        int p = (int)plan;
        PlansStarted[p]++;
        if (againstAdvice) PlansAgainstAdvice++;
        if (status == EntityCommandStatus.Completed) PlansCompleted[p]++;
        else if (status == EntityCommandStatus.Failed) PlansFailed[p]++;
        else if (status == EntityCommandStatus.Interrupted && cause < InterruptCause.Count) PlansInterrupted[p * (int)InterruptCause.Count + (int)cause]++;
        PlanPlannedSeconds[p] += plannedSeconds;
        PlanActualSeconds[p] += actualSeconds;
        PlanAchievedIdleSeconds[p] += achievedIdleSeconds;
    }

    public float SourceFraction(CommandSource source)
    {
        int total = 0;
        for (int i = 0; i < CommandsBySource.Length; i++) total += CommandsBySource[i];
        return total > 0 ? CommandsBySource[(int)source] / (float)total : 0f;
    }
}
