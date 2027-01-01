public struct EnergyFlows
{
    public float RawIntake;
    public float Accepted;
    public float Absorbed;
    public float Eating;
    public float Resting;
    public float Moving;
    public float Working;
    public float Attempts;
    public float FruitsPlaced;
    public float FuelUnits;
    public float LoadMovement;
    public float CancelledFood;
    public float FuelBurn;
    public float CellImport;
    public float CellExport;
    public float FruitSource;
    public float FailedDivisions;
    public float CellStarved;
    public float CellFounded;
    public float BirdSeed;
    public float BirdDrain;
    public float BirdBorn;
    public float BirdDied;
    public float BirdFull;
    public float BirdFood;
    public float WildMigration;
    public float WildBorn;
    public float FreeSpawns;
    public float BirdHunts;
    public float BirdCarrion;
    public float Exposure;
    public float CellApoptosis;
    public float CellCull;
    public float CellReseed;
    public float FoodImport;
    public float FoodExport;
    public float SoilImport;
    public float SoilExport;
    public float MeatImport;
    public float MeatExport;
    public float FoodSpawn;
    public float FoodMaturation;
    public float ChildStart;
    public float BirthTransfer;
    public float FuelHeat;
    public float SpawnStart;
    public float StarvationReturn;
    public float ClampGain;
    public float ViralNet;
    public float RescaleNet;

    public float Basal;
    public float Movement;
    public float DigestionLoss;
    public float Speech;
    public float Threaten;
    public float Dash;
    public float Strike;
    public float Reproduce;
    public float RestHeal;
    public float HealPassive;
    public float CorpseSpoil;
    public float DeathLoss;
    public float YieldLoss;
    public float OverflowLoss;
    public float StoreLoss;
    public float Wilt;
    public float SoilRelease;
    public float WarmthDraw;
    public float WarmthDecay;
    public float Codex;
    public float Social;
    public float Build;
    // The price of holding a reflex back.
    public float Will;
    // What the attempts of creatures at making things cost their bodies.
    public float Craft;

    public float SoilReturn;
    public float WarmthEmit;
    public float MetabolismCredit;

    public float CellSoilIntake;
    public float CellYield;
    public float CellSeed;
    public float CellBasal;
    public float CellDivision;
    public float CellFruitCost;
    public float CellDeath;
    // Energy of children in flight over a chunk border: out when they leave, back as CellSeed on landing or as CellEmigrantReturn when refused.
    public float CellEmigrate;
    public float CellEmigrantReturn;

    public float CritterSeed;
    // Energy of the wood a critter bites: trees are in no stock, so it enters here.
    public float WoodIntake;
    public float CritterEat;
    public float CritterDrain;
    public float CritterBirth;
    public float CritterDeath;

    public float GutHold;
    public float GutRelease;
    // Food a colony bought: its energy left the stock unbooked when the item was picked up.
    public float TradeIntake;
    // Cargo that left the tracked stocks for good: lost on the way or eaten by a player.
    public float CaravanOut;
    // Food a failed craft gave to the soil: an inventory is in no stock, so its energy enters here.
    public float CraftReturn;

    public readonly float Inflow
        => FoodImport + MeatImport + SoilImport + BirdSeed + CellImport + FoodSpawn + FoodMaturation + ChildStart + FuelHeat + SpawnStart + StarvationReturn + ClampGain + ViralNet + RescaleNet
         + CellSoilIntake + CellYield + CellSeed + CellEmigrantReturn + CritterSeed + GutRelease + WoodIntake + TradeIntake + CraftReturn;

    public readonly float Outflow
        => FoodExport + MeatExport + SoilExport + BirdDrain + CellExport + Basal + Movement + DigestionLoss + Speech + Threaten + Dash + Strike + Reproduce + RestHeal + HealPassive
         + CorpseSpoil + DeathLoss + YieldLoss + OverflowLoss + StoreLoss + Wilt + SoilRelease + WarmthDraw + WarmthDecay + Codex + Social + Build + Will + Craft
         + CellBasal + CellDivision + CellFruitCost + CellDeath + CellEmigrate
         + CritterEat + CritterDrain + CritterBirth + CritterDeath + GutHold + CaravanOut;

    public void Add(in EnergyFlows o)
    {
        RawIntake += o.RawIntake;
        Accepted += o.Accepted;
        Absorbed += o.Absorbed;
        Eating += o.Eating;
        Resting += o.Resting;
        Moving += o.Moving;
        Working += o.Working;
        Attempts += o.Attempts;
        FruitsPlaced += o.FruitsPlaced;
        FuelUnits += o.FuelUnits;
        LoadMovement += o.LoadMovement;
        CancelledFood += o.CancelledFood;
        FuelBurn += o.FuelBurn;
        CellImport += o.CellImport;
        CellExport += o.CellExport;
        FruitSource += o.FruitSource;
        FailedDivisions += o.FailedDivisions;
        CellStarved += o.CellStarved;
        CellFounded += o.CellFounded;
        BirdSeed += o.BirdSeed;
        BirdDrain += o.BirdDrain;
        BirdBorn += o.BirdBorn;
        BirdDied += o.BirdDied;
        BirdFull += o.BirdFull;
        BirdFood += o.BirdFood;
        WildMigration += o.WildMigration;
        WildBorn += o.WildBorn;
        FreeSpawns += o.FreeSpawns;
        BirdHunts += o.BirdHunts;
        BirdCarrion += o.BirdCarrion;
        Exposure += o.Exposure;
        CellApoptosis += o.CellApoptosis;
        CellCull += o.CellCull;
        CellReseed += o.CellReseed;
        FoodImport += o.FoodImport;
        FoodExport += o.FoodExport;
        SoilImport += o.SoilImport;
        SoilExport += o.SoilExport;
        MeatImport += o.MeatImport;
        MeatExport += o.MeatExport;
        FoodSpawn        += o.FoodSpawn;
        FoodMaturation   += o.FoodMaturation;
        ChildStart       += o.ChildStart;
        BirthTransfer    += o.BirthTransfer;
        FuelHeat         += o.FuelHeat;
        SpawnStart       += o.SpawnStart;
        StarvationReturn += o.StarvationReturn;
        ClampGain        += o.ClampGain;
        ViralNet         += o.ViralNet;
        RescaleNet       += o.RescaleNet;

        Basal         += o.Basal;
        Movement      += o.Movement;
        DigestionLoss += o.DigestionLoss;
        Speech        += o.Speech;
        Threaten      += o.Threaten;
        Dash          += o.Dash;
        Strike        += o.Strike;
        Reproduce     += o.Reproduce;
        RestHeal      += o.RestHeal;
        HealPassive   += o.HealPassive;
        CorpseSpoil   += o.CorpseSpoil;
        DeathLoss     += o.DeathLoss;
        YieldLoss     += o.YieldLoss;
        OverflowLoss  += o.OverflowLoss;
        StoreLoss     += o.StoreLoss;
        Wilt          += o.Wilt;
        SoilRelease   += o.SoilRelease;
        WarmthDraw    += o.WarmthDraw;
        WarmthDecay   += o.WarmthDecay;
        Codex         += o.Codex;
        Social        += o.Social;
        Build         += o.Build;
        Will          += o.Will;
        Craft         += o.Craft;

        SoilReturn       += o.SoilReturn;
        WarmthEmit       += o.WarmthEmit;
        MetabolismCredit += o.MetabolismCredit;

        CellSoilIntake += o.CellSoilIntake;
        CellYield      += o.CellYield;
        CellSeed       += o.CellSeed;
        CellBasal      += o.CellBasal;
        CellDivision   += o.CellDivision;
        CellFruitCost  += o.CellFruitCost;
        CellDeath      += o.CellDeath;
        CellEmigrate   += o.CellEmigrate;
        CellEmigrantReturn += o.CellEmigrantReturn;

        CritterSeed  += o.CritterSeed;
        WoodIntake   += o.WoodIntake;
        CritterEat   += o.CritterEat;
        CritterDrain += o.CritterDrain;
        CritterBirth += o.CritterBirth;
        CritterDeath += o.CritterDeath;

        GutHold     += o.GutHold;
        GutRelease += o.GutRelease;
        TradeIntake += o.TradeIntake;
        CaravanOut += o.CaravanOut;
        CraftReturn += o.CraftReturn;
    }
}

public sealed class EnergyLedger
{
    public EnergyFlows Flows;
    public EnergyFlows Last;
    public EnergyFlows Window;

    public float StockEntities;
    public float StockNest;
    public float StockFood;
    public float StockCorpses;
    public float StockSoil;
    public float StockWarmth;
    [System.Serializable]
    public struct Trip
    {
        public float seconds, x, z, energy, cost;
        public int units;
    }
    public Trip[] Trips;
    public int TripCount, TripOverflow;
    public float StockBirds;
    public int Birds;
    public float StockFuel;
    [System.Serializable]
    public struct Cohort
    {
        public float seconds, fillSeconds, absorbed, metabolicNet;
    }
    public readonly Cohort[] Cohorts = new Cohort[3 * (int)Caste.Count];
    public float StockDetritus;
    public float StockCells;
    public float StockCritters;
    public float StockCaravans;
    public float Stock;
    public float StockPrev;
    public float Residual;
    public float ResidualSum;
    public float SoilResidual;
    public float SoilResidualSum;
    public float WarmthResidual;
    public float WarmthResidualSum;
    public int   Samples;

    private bool _primed;

    public void ResetWindow() => Window = default;

    public void Sample(float entities, float nest, float food, float corpses, float soil, float warmth, float cells = 0f, float critters = 0f,
        float caravans = 0f)
    {
        float soilPrev   = StockSoil;
        float warmthPrev = StockWarmth;
        StockEntities = entities;
        StockNest     = nest;
        StockFood     = food;
        StockCorpses  = corpses;
        StockSoil     = soil;
        StockWarmth   = warmth;
        StockCells    = cells;
        StockCritters = critters;
        StockCaravans = caravans;

        StockPrev = Stock;
        Stock     = entities + nest + food + corpses + soil + warmth + cells + critters + caravans + StockFuel + StockBirds;
        Last      = Flows;
        Window.Add(in Last);
        Flows     = default;

        if (!_primed)
        {
            _primed        = true;
            Residual       = 0f;
            SoilResidual   = 0f;
            WarmthResidual = 0f;
            return;
        }

        Residual     = Stock - StockPrev - (Last.Inflow - Last.Outflow);
        ResidualSum += Residual;
        SoilResidual     = soil - soilPrev - (Last.SoilReturn - Last.SoilRelease + Last.SoilImport - Last.SoilExport);
        SoilResidualSum += SoilResidual;
        WarmthResidual     = warmth - warmthPrev - (Last.WarmthEmit - Last.WarmthDraw - Last.WarmthDecay);
        WarmthResidualSum += WarmthResidual;
        Samples++;
    }
}
