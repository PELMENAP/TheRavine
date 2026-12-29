using System;
using UnityEngine;

// A tradable object and its price at average density.
[Serializable]
public struct EconomyGood
{
    public int objectId;
    public long basePrice;
}

public sealed partial class SimulationRules
{
    public const int MaxEconomyGoods = 16;
    private const long MaxPriceBound = 1_000_000_000L;
    private const int MaxQuantityBound = 10_000;
    private const int MaxPriceBuckets = 128;
    private const float MaxFee = 0.5f;
    private const int MaxSlotNumber = 10_000;

    [SerializeField] private bool economyEnabled;
    [SerializeField, Range(1, 16)] private int cycleWindow = 2;
    [SerializeField, Range(0, 1)] private float cycleChange = 0.03f;
    [SerializeField, Min(0)] private float debtStressRatio = 1f;
    [SerializeField, Min(1)] private float reserveDaySeconds = 600f;
    public int CycleWindow => Mathf.Clamp(cycleWindow, 1, 16);
    public float CycleChange => cycleChange;
    public float DebtStressRatio => debtStressRatio;
    public float ReserveDaySeconds => TheRavine.Base.WorldDayPhase.Rate > 0 ? 1f / TheRavine.Base.WorldDayPhase.Rate : Mathf.Max(1, reserveDaySeconds);
    [SerializeField] private long playerStartMoney;
    [SerializeField] private long colonyStartMoney = 1000;
    [SerializeField] private long vaultStartMoney = 100000;
    [SerializeField] private float moneyDecayInterval = 600f;
    [SerializeField, Range(0f, 1f)] private float moneyDecayShare = 0.01f;

    // Toadstool, porcini, saffron and the solid block.
    [SerializeField] private EconomyGood[] economyGoods =
    {
        new() { objectId = 12, basePrice = 4 }, new() { objectId = 13, basePrice = 4 },
        new() { objectId = 37, basePrice = 6 }, new() { objectId = 40, basePrice = 5 },
    };
    // The fee on each side of a trade: at a nest without a trading post it goes to the vault, at a post to the colony that owns it.
    [SerializeField, Range(0f, 1f)] private float nestFee = 0.02f;
    [SerializeField, Range(0f, 1f)] private float postFee = 0.01f;
    // A standing site is a trading post from this storage share of its plan and this share of standing cells.
    [SerializeField, Range(0f, 1f)] private float postStorageShare = 0.3f;
    [SerializeField, Range(0f, 1f)] private float postStandingShare = 0.6f;
    // How far from a market terminal a body may stand and trade, metres.
    [SerializeField] private float terminalReach = 5f;
    // What a guest pays the colony of a nest for every interval it heals there as a member would.
    [SerializeField] private long guestRestFee = 1;
    [SerializeField] private float guestRestInterval = 5f;

    // Slot machines, in game money only.
    [SerializeField, FrameField] private bool casinoEnabled;
    // Six plain symbols, a wild and a scatter. The pays are per coin of a line.
    [SerializeField] private SlotSymbol[] slotSymbols = DefaultSlotSymbols();
    [SerializeField] private int slotFreeGames = 5;
    // The most a spin wins, in costs of it.
    [SerializeField] private int slotTopWin = 50;
    // The most coins on one line.
    [SerializeField] private int slotMaxCoins = 50;
    // How long a spin takes any body.
    [SerializeField] private float slotSpinSeconds = 2f;
    // The share of its money the house may lose in a spin: it takes only a cost whose top win fits.
    [SerializeField, Range(0f, 1f)] private float slotMaxWinShare = 0.25f;

    // How often open deals are settled.
    [SerializeField] private float dealStepInterval = 0.5f;
    // Bounties: money promised for energy brought to a colony.
    [SerializeField] private bool bountiesEnabled;
    [SerializeField] private int bountyCapacity = 64;
    [SerializeField] private int bountyMaxPerFunder = 4;
    [SerializeField] private float bountyMaxRate = 100f;
    [SerializeField] private long bountyMaxTotal = 100_000;
    [SerializeField] private float bountyMaxSeconds = 1800f;
    // What a colony offers: money per unit of energy when no food is traded, per unit of fuel heat, the largest total and the time.
    [SerializeField] private float bountyColonyRate = 0.25f;
    [SerializeField] private float bountyFuelRate = 0.5f;
    [SerializeField] private long bountyColonyTotal = 200;
    [SerializeField] private float bountyColonySeconds = 300f;
    [SerializeField] private float bountyRewardPerCoin = 0.02f;
    [SerializeField] private float bountyRewardCap = 0.5f;

    // Lessons, news of places and paid predictions.
    [SerializeField, FrameField] private bool knowledgeTradeEnabled;
    [SerializeField] private int lessonCapacity = 64;
    [SerializeField] private int lessonOfferCapacity = 32;
    [SerializeField] private float lessonRadius = 6f;
    // The time together that earns the whole price, and the time after which a lesson ends unfinished.
    [SerializeField] private float lessonSeconds = 60f;
    [SerializeField] private float lessonExpirySeconds = 600f;
    // What a creature asks; every finished lesson of its record, up to the cap, raises it by this share.
    [SerializeField] private long lessonPrice = 20;
    [SerializeField] private float lessonRecordBonus = 0.05f;
    [SerializeField] private int lessonRecordCap = 20;
    [SerializeField] private long lessonMaxPrice = 10_000;
    // How many levels below the teacher a lesson stops, and the extra share of an action's experience.
    [SerializeField] private int lessonCapGap = 1;
    [SerializeField, FrameField] private float lessonXpBonus = 1f;
    [SerializeField] private int lessonSearchesPerStep = 4;
    [SerializeField] private int lessonScanPerStep = 64;

    [SerializeField] private int newsOfferCapacity = 32;
    [SerializeField] private int newsMaxPerSeller = 4;
    [SerializeField] private int newsSaleCapacity = 64;
    [SerializeField] private int newsMemory = 256;
    [SerializeField] private long newsMaxPrice = 10_000;
    [SerializeField] private long newsColonyPrice = 10;
    [SerializeField] private float newsOfferSeconds = 600f;
    [SerializeField] private float newsCheckSeconds = 600f;
    [SerializeField] private float newsCheckRadius = 8f;
    [SerializeField] private float newsMergeRadius = 12f;
    [SerializeField] private int newsChecksPerStep = 8;
    // What of a board is worth telling, and what a bought claim puts on the buyer's board.
    [SerializeField] private float newsSellEnergy = 5f;
    [SerializeField] private float newsSellDanger = 0.5f;
    [SerializeField] private float newsFoodEnergy = 10f;
    [SerializeField] private float newsDanger = 0.8f;
    [SerializeField, Range(0f, 1f)] private float newsTrustGain = 0.2f;
    [SerializeField, Range(0f, 1f)] private float newsFalseLoss = 0.5f;
    [SerializeField, Range(0f, 1f)] private float newsStaleLoss = 0.1f;
    [SerializeField] private float newsTrustTau = 3600f;
    [SerializeField] private long predictionPrice = 10;
    [SerializeField] private float predictionSeconds = 600f;

    // Caravans between colonies and their guards.
    [SerializeField] private bool caravansEnabled;
    [SerializeField] private int caravanCapacity = 8;
    [SerializeField] private float caravanSpeed = 2f;
    // How far ahead the way is felt, how long without getting closer before turning back, and how near counts as arrived.
    [SerializeField] private float caravanProbe = 1f;
    [SerializeField] private float caravanStuckSeconds = 60f;
    // The grid the way around water and walls is planned on: its cell, and how far beyond the two ends it looks.
    [SerializeField] private float caravanPathCell = 3f;
    [SerializeField] private float caravanDetour = 60f;
    // Coming closer by less than this does not count as getting on.
    [SerializeField] private float caravanProgressStep = 0.5f;
    [SerializeField] private float caravanArriveRadius = 3f;
    [SerializeField] private float caravanBiteRadius = 3f;
    // The share of the storage norm a selling colony keeps.
    [SerializeField, Range(0f, 1f)] private float caravanFoodKeep = 0.6f;
    // The share of the storage norm below which a colony orders food from another; never above what a seller keeps, or food would go back and forth.
    [SerializeField, Range(0f, 1f)] private float caravanFoodWant = 0.5f;
    // Seconds between two orders of one colony for one kind of cargo, and the least food worth a caravan.
    [SerializeField] private float caravanInterval = 300f;
    [SerializeField] private float caravanMinFood = 15f;
    [SerializeField] private float caravanMaxFood = 200f;
    [SerializeField] private float caravanMaxStone = 16f;
    [SerializeField] private int caravanGuardSlots = 4;
    [SerializeField] private float caravanGuardRadius = 6f;
    [SerializeField] private float caravanGuardGrace = 3f;
    [SerializeField, Range(0f, 1f)] private float caravanGuardShield = 0.2f;
    [SerializeField, Range(0f, 1f)] private float caravanGuardShieldMax = 0.8f;
    // The share of the price the seller puts into the guard fund.
    [SerializeField, Range(0f, 1f)] private float caravanGuardShare = 0.1f;
    [SerializeField] private float caravanRecruitRadius = 20f;

    // Peddlers: while the market maker holds fewer goods than the shelf, one sets out every interval to gather mushrooms and rocks far from the
    // nests and carry them to the nearest nest.
    [SerializeField] private bool peddlersEnabled = true;
    [SerializeField] private int peddlerCapacity = 2;
    [SerializeField] private float peddlerInterval = 240f;
    [SerializeField] private int peddlerShelf = 60;
    [SerializeField] private float peddlerLoad = 24f;
    [SerializeField] private float peddlerAway = 60f;
    [SerializeField] private float peddlerReach = 1.5f;
    // The share of the goods of a place it leaves to grow.
    [SerializeField, Range(0f, 1f)] private float peddlerLeaveShare = 0.5f;
    // What the colony of the nest gets from the vault, of the value of the load.
    [SerializeField, Range(0f, 1f)] private float peddlerToll = 0.1f;

    // Loans to young colonies, in two parts.
    [SerializeField] private bool loansEnabled;
    [SerializeField] private int loanCapacity = 32;
    [SerializeField] private float loanYoungSeconds = 600f;
    [SerializeField] private int loanMinAmount = 20;
    [SerializeField] private int loanMaxAmount = 200;
    // A colony borrows only while its treasury is below this.
    [SerializeField] private int loanWantBelow = 100;
    [SerializeField, Range(0f, 1f)] private float loanFirstShare = 0.5f;
    [SerializeField] private float loanSecondSeconds = 180f;
    [SerializeField] private float loanGraceSeconds = 300f;
    [SerializeField] private float loanDueSeconds = 1200f;
    // Interest of each part: the base and what the risk adds.
    [SerializeField, Range(0f, 1f)] private float loanBaseRate = 0.05f;
    [SerializeField, Range(0f, 1f)] private float loanRiskRate = 0.4f;
    // Fewer members than this count as risk.
    [SerializeField] private int loanSafeMembers = 10;
    [SerializeField, Range(0f, 1f)] private float loanVaultShare = 0.1f;
    [SerializeField, Range(0f, 1f)] private float loanVaultRisk = 0.6f;
    // Accounts looked through for a creature that lends.
    [SerializeField] private int loanScan = 64;
    [SerializeField] private Vector2 tradeLendRange = new(0f, 1f);
    [SerializeField] private float tradeLendStep = 0.2f;

    // Branch, bark, resin, porcini, stone maul and radio, the toadstool as the wild and the torch as the scatter.
    private static SlotSymbol[] DefaultSlotSymbols() => new SlotSymbol[]
    {
        new() { objectId = 45, weight = 7, pay3 = 3, pay4 = 5, pay5 = 10 }, new() { objectId = 46, weight = 6, pay3 = 3, pay4 = 6, pay5 = 12 },
        new() { objectId = 47, weight = 5, pay3 = 4, pay4 = 8, pay5 = 16 }, new() { objectId = 13, weight = 3, pay3 = 6, pay4 = 12, pay5 = 24 },
        new() { objectId = 53, weight = 3, pay3 = 10, pay4 = 20, pay5 = 40 }, new() { objectId = 54, weight = 2, pay3 = 15, pay4 = 30, pay5 = 50 },
        new() { objectId = 12, role = SlotRole.Wild, weight = 4 }, new() { objectId = 50, role = SlotRole.Scatter, weight = 2 },
    };
    [SerializeField] private float lotLifetime = 600f;
    [SerializeField] private int maxLotsPerOwnerPerGood = 4;
    [SerializeField] private int maxOrderQuantity = 64;
    [SerializeField] private long maxOrderPrice = 1_000_000;
    [SerializeField] private int censusChunksPerStep = 16;
    [SerializeField] private float censusStepInterval = 0.5f;
    [SerializeField] private float censusAverageSeconds = 600f;
    [SerializeField, Range(0, 120)] private int marketWarmupSteps = 36;
    public int MarketWarmupSteps => Mathf.Clamp(marketWarmupSteps, 0, 120);
    [SerializeField] private float makerInterval = 30f;
    [SerializeField] private int makerQuantity = 8;
    [SerializeField, Range(0f, 0.9f)] private float makerSpread = 0.1f;
    [SerializeField] private float priceElasticity = 0.5f;
    [SerializeField] private float priceMinMul = 0.25f;
    [SerializeField] private float priceMaxMul = 4f;

    [SerializeField] private float priceBucketSeconds = 60f;
    [SerializeField] private int priceBucketCount = 60;

    [SerializeField] private float tradeWindow = 60f;
    [SerializeField] private int tradeMaxQuantity = 8;
    // Heritable trading genes of a colony: bounds and the largest step of one mutation.
    [SerializeField] private Vector2 tradeReserveRange = new(0f, 0.8f);
    [SerializeField] private float tradeReserveStep = 0.1f;
    [SerializeField] private Vector2 tradeToleranceRange = new(0.1f, 2f);
    [SerializeField] private float tradeToleranceStep = 0.2f;

    public bool EconomyEnabled => economyEnabled;
    public long PlayerStartMoney => playerStartMoney;
    public long ColonyStartMoney => colonyStartMoney;
    public long VaultStartMoney => vaultStartMoney;
    public float MoneyDecayInterval => moneyDecayInterval;
    public float MoneyDecayShare => moneyDecayShare;
    public int EconomyGoodCount => economyGoods != null ? Math.Min(economyGoods.Length, MaxEconomyGoods) : 0;
    public EconomyGood GoodAt(int index) => economyGoods[index];
    public float DealStepInterval => dealStepInterval;
    public bool BountiesEnabled => economyEnabled && bountiesEnabled;
    public int BountyCapacity => bountyCapacity;
    public int BountyMaxPerFunder => bountyMaxPerFunder;
    public float BountyMaxRate => bountyMaxRate;
    public long BountyMaxTotal => bountyMaxTotal;
    public float BountyMaxSeconds => bountyMaxSeconds;
    public float BountyColonyRate => bountyColonyRate;
    public float BountyFuelRate => bountyFuelRate;
    public long BountyColonyTotal => bountyColonyTotal;
    public float BountyColonySeconds => bountyColonySeconds;
    public float BountyRewardPerCoin => bountyRewardPerCoin;
    public float BountyRewardCap => bountyRewardCap;
    public bool KnowledgeTradeEnabled => economyEnabled && knowledgeTradeEnabled;
    public int LessonCapacity => lessonCapacity;
    public int LessonOfferCapacity => lessonOfferCapacity;
    public float LessonRadius => lessonRadius;
    public float LessonSeconds => lessonSeconds;
    public float LessonExpirySeconds => lessonExpirySeconds;
    public long LessonPrice => lessonPrice;
    public float LessonRecordBonus => lessonRecordBonus;
    public int LessonRecordCap => lessonRecordCap;
    public long LessonMaxPrice => lessonMaxPrice;
    public int LessonCapGap => lessonCapGap;
    public int LessonSearchesPerStep => lessonSearchesPerStep;
    public int LessonScanPerStep => lessonScanPerStep;
    public int NewsOfferCapacity => newsOfferCapacity;
    public int NewsMaxPerSeller => newsMaxPerSeller;
    public int NewsSaleCapacity => newsSaleCapacity;
    public int NewsMemory => newsMemory;
    public long NewsMaxPrice => newsMaxPrice;
    public long NewsColonyPrice => newsColonyPrice;
    public float NewsOfferSeconds => newsOfferSeconds;
    public float NewsCheckSeconds => newsCheckSeconds;
    public float NewsCheckRadius => newsCheckRadius;
    public float NewsMergeRadius => newsMergeRadius;
    public int NewsChecksPerStep => newsChecksPerStep;
    public float NewsSellEnergy => newsSellEnergy;
    public float NewsSellDanger => newsSellDanger;
    public float NewsFoodEnergy => newsFoodEnergy;
    public float NewsDanger => newsDanger;
    public float NewsTrustGain => newsTrustGain;
    public float NewsFalseLoss => newsFalseLoss;
    public float NewsStaleLoss => newsStaleLoss;
    public float NewsTrustTau => newsTrustTau;
    public long PredictionPrice => predictionPrice;
    public float PredictionSeconds => predictionSeconds;
    public bool CaravansEnabled => economyEnabled && caravansEnabled;
    public int CaravanCapacity => caravanCapacity;
    public float CaravanSpeed => caravanSpeed;
    public float CaravanProbe => caravanProbe;
    public float CaravanStuckSeconds => caravanStuckSeconds;
    public float CaravanProgressStep => caravanProgressStep;
    public float CaravanArriveRadius => caravanArriveRadius;
    public float CaravanBiteRadius => caravanBiteRadius;
    public float CaravanFoodKeep => caravanFoodKeep;
    public float CaravanFoodWant => caravanFoodWant;
    public float CaravanInterval => caravanInterval;
    public float CaravanMinFood => caravanMinFood;
    public float CaravanMaxFood => caravanMaxFood;
    public float CaravanMaxStone => caravanMaxStone;
    public int CaravanGuardSlots => caravanGuardSlots;
    public float CaravanGuardRadius => caravanGuardRadius;
    public float CaravanGuardGrace => caravanGuardGrace;
    public float CaravanGuardShield => caravanGuardShield;
    public float CaravanGuardShieldMax => caravanGuardShieldMax;
    public float CaravanGuardShare => caravanGuardShare;
    public float CaravanRecruitRadius => caravanRecruitRadius;
    public float CaravanPathCell => caravanPathCell;
    public float CaravanDetour => caravanDetour;
    public bool PeddlersEnabled => economyEnabled && peddlersEnabled;
    public int PeddlerCapacity => peddlerCapacity;
    public float PeddlerInterval => peddlerInterval;
    public int PeddlerShelf => peddlerShelf;
    public float PeddlerLoad => peddlerLoad;
    public float PeddlerAway => peddlerAway;
    public float PeddlerReach => peddlerReach;
    public float PeddlerLeaveShare => peddlerLeaveShare;
    public float PeddlerToll => peddlerToll;
    public bool LoansEnabled => economyEnabled && loansEnabled;
    public int LoanCapacity => loanCapacity;
    public float LoanYoungSeconds => loanYoungSeconds;
    public int LoanMinAmount => loanMinAmount;
    public int LoanMaxAmount => loanMaxAmount;
    public int LoanWantBelow => loanWantBelow;
    public float LoanFirstShare => loanFirstShare;
    public float LoanSecondSeconds => loanSecondSeconds;
    public float LoanGraceSeconds => loanGraceSeconds;
    public float LoanDueSeconds => loanDueSeconds;
    public float LoanBaseRate => loanBaseRate;
    public float LoanRiskRate => loanRiskRate;
    public int LoanSafeMembers => loanSafeMembers;
    public float LoanVaultShare => loanVaultShare;
    public float LoanVaultRisk => loanVaultRisk;
    public int LoanScan => loanScan;
    public Vector2 TradeLendRange => tradeLendRange;
    public float TradeLendStep => tradeLendStep;
    public bool CasinoEnabled => casinoEnabled;
    public SlotSet Slot => new(slotSymbols, slotFreeGames, slotTopWin, slotMaxCoins);
    public float SlotSpinSeconds => slotSpinSeconds;
    public float SlotMaxWinShare => slotMaxWinShare;
    public float NestFee => nestFee;
    public float PostFee => postFee;
    public float PostStorageShare => postStorageShare;
    public float PostStandingShare => postStandingShare;
    public float TerminalReach => terminalReach;
    public long GuestRestFee => guestRestFee;
    public float GuestRestInterval => guestRestInterval;
    public float LotLifetime => lotLifetime;
    public int MaxLotsPerOwnerPerGood => maxLotsPerOwnerPerGood;
    public int MaxOrderQuantity => maxOrderQuantity;
    public long MaxOrderPrice => maxOrderPrice;
    public int CensusChunksPerStep => censusChunksPerStep;
    public float CensusStepInterval => censusStepInterval;
    public float CensusAverageSeconds => censusAverageSeconds;
    public float MakerInterval => makerInterval;
    public int MakerQuantity => makerQuantity;
    public float MakerSpread => makerSpread;
    public float PriceElasticity => priceElasticity;
    public float PriceMinMul => priceMinMul;
    public float PriceMaxMul => priceMaxMul;
    public float PriceBucketSeconds => priceBucketSeconds;
    public int PriceBucketCount => priceBucketCount;
    public float TradeWindow => tradeWindow;
    public int TradeMaxQuantity => tradeMaxQuantity;
    public Vector2 TradeReserveRange => tradeReserveRange;
    public float TradeReserveStep => tradeReserveStep;
    public Vector2 TradeToleranceRange => tradeToleranceRange;
    public float TradeToleranceStep => tradeToleranceStep;

    public int EconomyGoodIndex(int objectId)
    {
        for (int i = 0; i < EconomyGoodCount; i++)
            if (economyGoods[i].objectId == objectId) return i;
        return -1;
    }

    private void ValidateEconomy()
    {
        playerStartMoney = System.Math.Max(playerStartMoney, 0L);
        colonyStartMoney = System.Math.Max(colonyStartMoney, 0L);
        vaultStartMoney = System.Math.Max(vaultStartMoney, 0L);
        if (!(moneyDecayInterval >= 1f)) moneyDecayInterval = 1f;
        moneyDecayShare = moneyDecayShare >= 0f ? Mathf.Min(moneyDecayShare, 1f) : 0f;

        economyGoods ??= Array.Empty<EconomyGood>();
        if (economyGoods.Length > MaxEconomyGoods) Array.Resize(ref economyGoods, MaxEconomyGoods);
        for (int i = 0; i < economyGoods.Length; i++)
            economyGoods[i].basePrice = Math.Clamp(economyGoods[i].basePrice, 1L, MaxPriceBound);
        nestFee = nestFee >= 0f ? Mathf.Min(nestFee, MaxFee) : 0f;
        postFee = postFee >= 0f ? Mathf.Min(postFee, nestFee) : 0f;
        postStorageShare = postStorageShare >= 0f ? Mathf.Min(postStorageShare, 1f) : 1f;
        postStandingShare = postStandingShare > 0f ? Mathf.Min(postStandingShare, 1f) : 1f;
        if (!(terminalReach >= 0f)) terminalReach = 0f;
        guestRestFee = System.Math.Clamp(guestRestFee, 0L, MaxPriceBound);
        if (!(guestRestInterval >= 1f)) guestRestInterval = 1f;
        if (!(dealStepInterval >= 0.05f)) dealStepInterval = 0.05f;
        bountyCapacity = Mathf.Clamp(bountyCapacity, 1, DealPacket.MaxRows);
        bountyMaxPerFunder = Mathf.Clamp(bountyMaxPerFunder, 1, bountyCapacity);
        bountyMaxRate = bountyMaxRate > 0f ? Mathf.Min(bountyMaxRate, 1e6f) : 1f;
        bountyMaxTotal = System.Math.Clamp(bountyMaxTotal, 1L, MaxPriceBound);
        if (!(bountyMaxSeconds >= 1f)) bountyMaxSeconds = 1f;
        bountyColonyRate = bountyColonyRate > 0f ? Mathf.Min(bountyColonyRate, bountyMaxRate) : 0f;
        bountyFuelRate = bountyFuelRate > 0f ? Mathf.Min(bountyFuelRate, bountyMaxRate) : 0f;
        bountyColonyTotal = System.Math.Clamp(bountyColonyTotal, 0L, bountyMaxTotal);
        bountyColonySeconds = bountyColonySeconds >= 1f ? Mathf.Min(bountyColonySeconds, bountyMaxSeconds) : 1f;
        if (!(bountyRewardPerCoin >= 0f)) bountyRewardPerCoin = 0f;
        if (!(bountyRewardCap >= 0f)) bountyRewardCap = 0f;
        lessonCapacity = Mathf.Clamp(lessonCapacity, 1, 1024);
        lessonOfferCapacity = Mathf.Clamp(lessonOfferCapacity, 1, 1024);
        if (!(lessonRadius >= 0f)) lessonRadius = 0f;
        if (!(lessonSeconds >= 1f)) lessonSeconds = 1f;
        if (!(lessonExpirySeconds >= lessonSeconds)) lessonExpirySeconds = lessonSeconds;
        lessonMaxPrice = System.Math.Clamp(lessonMaxPrice, 1L, MaxPriceBound);
        lessonPrice = System.Math.Clamp(lessonPrice, 1L, lessonMaxPrice);
        lessonRecordBonus = lessonRecordBonus >= 0f ? Mathf.Min(lessonRecordBonus, 10f) : 0f;
        lessonRecordCap = Mathf.Clamp(lessonRecordCap, 0, 1000);
        lessonCapGap = Mathf.Max(lessonCapGap, 1);
        if (!(lessonXpBonus >= 0f)) lessonXpBonus = 0f;
        lessonSearchesPerStep = Mathf.Max(lessonSearchesPerStep, 1);
        lessonScanPerStep = Mathf.Max(lessonScanPerStep, lessonSearchesPerStep);
        newsOfferCapacity = Mathf.Clamp(newsOfferCapacity, 1, 1024);
        newsMaxPerSeller = Mathf.Clamp(newsMaxPerSeller, 1, newsOfferCapacity);
        newsSaleCapacity = Mathf.Clamp(newsSaleCapacity, 1, 1024);
        newsMemory = Mathf.Clamp(newsMemory, 1, 4096);
        newsMaxPrice = System.Math.Clamp(newsMaxPrice, 2L, MaxPriceBound);
        newsColonyPrice = System.Math.Clamp(newsColonyPrice, 2L, newsMaxPrice);
        if (!(newsOfferSeconds >= 1f)) newsOfferSeconds = 1f;
        if (!(newsCheckSeconds >= 1f)) newsCheckSeconds = 1f;
        if (!(newsCheckRadius > 0f)) newsCheckRadius = 1f;
        if (!(newsMergeRadius >= 0f)) newsMergeRadius = 0f;
        newsChecksPerStep = Mathf.Max(newsChecksPerStep, 1);
        newsTrustGain = Mathf.Clamp01(newsTrustGain);
        newsFalseLoss = Mathf.Clamp01(newsFalseLoss);
        newsStaleLoss = Mathf.Clamp(newsStaleLoss, 0f, newsFalseLoss);
        if (!(newsTrustTau >= 1f)) newsTrustTau = 1f;
        predictionPrice = System.Math.Clamp(predictionPrice, 2L, MaxPriceBound);
        if (!(predictionSeconds >= 1f)) predictionSeconds = 1f;
        caravanCapacity = Mathf.Clamp(caravanCapacity, 1, 32);
        if (!(caravanSpeed > 0f)) caravanSpeed = 0.1f;
        if (!(caravanProbe > 0f)) caravanProbe = 0.1f;
        if (!(caravanStuckSeconds >= 1f)) caravanStuckSeconds = 1f;
        if (!(caravanProgressStep >= 0f)) caravanProgressStep = 0f;
        if (!(caravanArriveRadius > 0f)) caravanArriveRadius = 1f;
        if (!(caravanBiteRadius >= 0f)) caravanBiteRadius = 0f;
        caravanFoodKeep = caravanFoodKeep >= 0f ? Mathf.Min(caravanFoodKeep, 1f) : 1f;
        caravanFoodWant = caravanFoodWant >= 0f ? Mathf.Min(caravanFoodWant, caravanFoodKeep) : 0f;
        if (!(caravanInterval >= 0f)) caravanInterval = 0f;
        if (!(caravanPathCell >= 1f)) caravanPathCell = 1f;
        if (!(caravanDetour >= 0f)) caravanDetour = 0f;
        peddlerCapacity = Mathf.Clamp(peddlerCapacity, 0, 16);
        if (!(peddlerInterval >= 1f)) peddlerInterval = 1f;
        peddlerShelf = Mathf.Max(peddlerShelf, 0);
        if (!(peddlerLoad >= 1f)) peddlerLoad = 1f;
        if (!(peddlerAway >= 0f)) peddlerAway = 0f;
        if (!(peddlerReach >= 0.5f)) peddlerReach = 0.5f;
        peddlerLeaveShare = Mathf.Clamp01(peddlerLeaveShare);
        peddlerToll = Mathf.Clamp01(peddlerToll);
        if (!(caravanMaxFood >= 1f)) caravanMaxFood = 1f;
        caravanMinFood = caravanMinFood >= 1f ? Mathf.Min(caravanMinFood, caravanMaxFood) : 1f;
        if (!(caravanMaxStone >= 1f)) caravanMaxStone = 1f;
        caravanGuardSlots = Mathf.Clamp(caravanGuardSlots, 1, Caravan.MaxGuards);
        if (!(caravanGuardRadius >= 0f)) caravanGuardRadius = 0f;
        if (!(caravanGuardGrace >= 0f)) caravanGuardGrace = 0f;
        caravanGuardShield = Mathf.Clamp01(caravanGuardShield);
        caravanGuardShieldMax = Mathf.Clamp01(caravanGuardShieldMax);
        caravanGuardShare = Mathf.Clamp01(caravanGuardShare);
        if (!(caravanRecruitRadius >= 0f)) caravanRecruitRadius = 0f;
        loanCapacity = Mathf.Clamp(loanCapacity, 1, 256);
        if (!(loanYoungSeconds >= 0f)) loanYoungSeconds = 0f;
        loanMinAmount = Mathf.Max(loanMinAmount, 2);
        loanMaxAmount = Mathf.Max(loanMaxAmount, loanMinAmount);
        loanWantBelow = Mathf.Max(loanWantBelow, 0);
        loanFirstShare = Mathf.Clamp01(loanFirstShare);
        if (!(loanSecondSeconds >= 0f)) loanSecondSeconds = 0f;
        // The second part is decided before the first repayment, and the whole treasury is taken only after that.
        if (!(loanGraceSeconds >= loanSecondSeconds)) loanGraceSeconds = loanSecondSeconds;
        if (!(loanDueSeconds >= loanGraceSeconds)) loanDueSeconds = loanGraceSeconds;
        loanBaseRate = Mathf.Clamp01(loanBaseRate);
        loanRiskRate = Mathf.Clamp01(loanRiskRate);
        loanSafeMembers = Mathf.Max(loanSafeMembers, 1);
        loanVaultShare = Mathf.Clamp01(loanVaultShare);
        loanVaultRisk = Mathf.Clamp01(loanVaultRisk);
        loanScan = Mathf.Clamp(loanScan, 1, 1024);
        tradeLendRange.x = Mathf.Clamp01(tradeLendRange.x);
        tradeLendRange.y = Mathf.Clamp(tradeLendRange.y, tradeLendRange.x, 1f);
        tradeLendStep = Mathf.Max(tradeLendStep, 0f);
        ValidateSlot();
        if (!(lotLifetime >= 1f)) lotLifetime = 1f;
        maxLotsPerOwnerPerGood = Mathf.Clamp(maxLotsPerOwnerPerGood, 2, 64);
        maxOrderQuantity = Mathf.Clamp(maxOrderQuantity, 1, MaxQuantityBound);
        maxOrderPrice = Math.Clamp(maxOrderPrice, 1L, MaxPriceBound);
        censusChunksPerStep = Mathf.Max(censusChunksPerStep, 1);
        if (!(censusStepInterval >= 0.05f)) censusStepInterval = 0.05f;
        if (!(censusAverageSeconds >= 1f)) censusAverageSeconds = 1f;
        if (!(makerInterval >= 1f)) makerInterval = 1f;
        makerQuantity = Mathf.Max(makerQuantity, 0);
        makerSpread = makerSpread >= 0f ? Mathf.Min(makerSpread, 0.9f) : 0f;
        if (!(priceElasticity >= 0f)) priceElasticity = 0f;
        if (!(priceMinMul > 0f)) priceMinMul = 0.01f;
        if (!(priceMaxMul >= priceMinMul)) priceMaxMul = priceMinMul;
        if (!(priceBucketSeconds >= 1f)) priceBucketSeconds = 1f;
        priceBucketCount = Mathf.Clamp(priceBucketCount, 1, MaxPriceBuckets);
        if (!(tradeWindow >= 1f)) tradeWindow = 1f;
        tradeMaxQuantity = Mathf.Clamp(tradeMaxQuantity, 0, MaxQuantityBound);
        tradeReserveRange.x = Mathf.Clamp01(tradeReserveRange.x);
        tradeReserveRange.y = Mathf.Clamp(tradeReserveRange.y, tradeReserveRange.x, 1f);
        tradeReserveStep = Mathf.Max(tradeReserveStep, 0f);
        tradeToleranceRange.x = Mathf.Max(tradeToleranceRange.x, 0f);
        tradeToleranceRange.y = Mathf.Max(tradeToleranceRange.y, tradeToleranceRange.x);
        tradeToleranceStep = Mathf.Max(tradeToleranceStep, 0f);
    }

    private void ValidateSlot()
    {
        if (!HasSlotRoles(slotSymbols)) slotSymbols = DefaultSlotSymbols();
        int weight = 0;
        for (int i = 0; i < slotSymbols.Length; i++)
        {
            ref SlotSymbol symbol = ref slotSymbols[i];
            symbol.weight = Mathf.Clamp(symbol.weight, 0, MaxSlotNumber);
            symbol.pay3 = Mathf.Clamp(symbol.pay3, 0, MaxSlotNumber);
            symbol.pay4 = Mathf.Clamp(symbol.pay4, symbol.pay3, MaxSlotNumber);
            symbol.pay5 = Mathf.Clamp(symbol.pay5, symbol.pay4, MaxSlotNumber);
            weight += symbol.weight;
        }
        if (weight == 0) slotSymbols = DefaultSlotSymbols();
        slotFreeGames = Mathf.Clamp(slotFreeGames, 0, SlotLaw.MaxFreeGames);
        slotTopWin = Mathf.Clamp(slotTopWin, 1, MaxSlotNumber);
        slotMaxCoins = Mathf.Clamp(slotMaxCoins, 1, MaxSlotNumber);
        if (!(slotSpinSeconds > 0f)) slotSpinSeconds = 0.1f;
        slotMaxWinShare = slotMaxWinShare >= 0f ? Mathf.Min(slotMaxWinShare, 1f) : 0f;

        double back = SlotLaw.Return(Slot);
        if (back >= 1d) Debug.LogWarning($"SimulationRules: a slot machine returns {back:0.###} of its cost, the house loses");
    }

    private static bool HasSlotRoles(SlotSymbol[] symbols)
    {
        if (symbols == null || symbols.Length != SlotLaw.Symbols) return false;
        int wilds = 0, scatters = 0;
        foreach (SlotSymbol symbol in symbols)
        {
            if (symbol.role == SlotRole.Wild) wilds++;
            else if (symbol.role == SlotRole.Scatter) scatters++;
            else if (symbol.role != SlotRole.Plain) return false;
        }
        return wilds == 1 && scatters == 1;
    }
}
