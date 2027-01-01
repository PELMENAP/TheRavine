using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

public static class InstinctBits
{
    public const uint Hungry = 1u << 0;
    public const uint Panic  = 1u << 1;
    public const uint Night  = 1u << 2;
    public const uint Carry  = 1u << 3;
    public const uint Tether = 1u << 4;
    public const uint Eat    = 1u << 5;
    public const uint Leash  = 1u << 6;
    public const uint Seek   = 1u << 7;
    public const uint Sick   = 1u << 8;
    public const uint Troph  = 1u << 9;
    public const uint Recruit = 1u << 10;
    public const uint Nursery = 1u << 11;
    public const uint Feeding = 1u << 12;
    public const uint Threat  = 1u << 13;
    public const uint Startle = 1u << 14;
    public const uint Pack    = 1u << 15;

    public const byte NoReflex = byte.MaxValue;
    public const int  Count    = 16;

    // What a reflex is about, for the brain and the log: flight, home, food, kin.
    public const int GroupCount = 4;
    private const uint HomeGroup = Night | Leash | Nursery | Sick;
    private const uint FoodGroup = Carry | Seek | Eat;

    public static int GroupOf(uint bit)
        => (bit & Panic) != 0 ? 0 : (bit & HomeGroup) != 0 ? 1 : (bit & FoodGroup) != 0 ? 2 : 3;

    // A value per reflex in a float4x4: column of the bit index / 4, row of the bit index % 4.
    public static float Slot(in float4x4 table, uint bit)
    {
        int b = math.tzcnt(bit);
        return table[b >> 2][b & 3];
    }

    public static void SetSlot(ref float4x4 table, uint bit, float value)
    {
        int b = math.tzcnt(bit);
        table[b >> 2][b & 3] = value;
    }

    // The panic latch of every body: health or danger set it off, a wider margin lets it go.
    public static bool PanicLatch(bool wasPanic, float hpFraction, float danger, float panicHp, float panicDanger,
        float hpRelease, float dangerRelease)
        => wasPanic
            ? hpFraction < panicHp + hpRelease || danger > panicDanger * dangerRelease
            : hpFraction < panicHp || danger > panicDanger;

    // The hunger latch of every body: on below hungerOn, off only above hungerOff.
    public static bool HungerLatch(bool wasHungry, float energyFraction, float hungerOn, float hungerOff)
        => wasHungry ? energyFraction <= math.max(hungerOff, hungerOn) : energyFraction < hungerOn;
}

public struct InstinctInput
{
    public float HpFraction;
    public byte Forecast;
    public float RestFraction;
    public float MoveFraction;
    public float EnergyFraction;
    public float Stomach;
    public float Carrying;
    public float LocalDanger;
    public float Stress;
    public float StressEffect;
    public float Alarm;
    public float EntityDistance;
    public float FoodDistance;
    public float ParentDistance;
    public float Age;
    public float NestDistance;
    public float Now;
    public float HungerBias;
    public float PanicBias;
    public float FoodToxicity;
    public float Dt;
    public float PackDistance;
    public byte  Colonial;
    public byte  Sick;
    public byte  HungryKin;
    public byte  Recruited;
    public byte  Caste;
    public byte  AtNest;
    public byte  NestFood;
    public byte  Night;
    public byte  Warned;
    public byte  HasThreat;
    public byte  Busy;
    public byte  RunningAction;
    public byte  RunningDirection;
    public byte  RunningInstinct;
    public byte  EatFailed;
    public byte  PlanActive;
    public byte  PlanKind;
    // The brain may hold a reflex back: 0 obeys every reflex at once.
    public byte  Will;
    public byte  CanPay;
    public int   PlanSerial;
}

public struct InstinctGenes
{
    public float HungerOn;
    public float HungerOff;
    public float SatedFill;
    public float PanicHp;
    public float PanicDanger;
    public float Tether;
    public float Nursery;
    public float Home;
    public float PanicHome;
    public float CarryFull;
    public float Reinterrupt;

    public static InstinctGenes From(in GeneticParameters g) => new()
    {
        HungerOn    = g.HungerOn,
        HungerOff   = g.HungerOff,
        SatedFill   = g.SatedFill,
        PanicHp     = g.PanicHp,
        PanicDanger = g.PanicDanger,
        Tether      = g.TetherDrive,
        Nursery     = g.NurseryDrive,
        Home        = g.HomeDrive,
        PanicHome   = g.PanicHome,
        CarryFull   = g.CarryFullMul,
        Reinterrupt = g.ReinterruptMul,
    };
}

public struct InstinctState
{
    public uint  Latches;
    public float NextHungerInterrupt;
    public float NextStartle;
    // Reflexes held back, the will that holds them and the plan it was given for (PlanRunner.Serial).
    public uint  Held;
    public float Will;
    public int   HeldPlan;
    // Until when the last answer about a reflex stands, by InstinctBits.Slot.
    public float4x4 NextContest;
}

// The brain's answer about one contested reflex.
public struct InstinctAnswer
{
    public uint  Bit;
    public bool  Held;
    public float Will;
    public int   PlanSerial;
    public float Until;
}

public struct InstinctOutput
{
    public uint Mask;
    public uint Latches;
    public byte Reflex;
    public byte Direction;
    public byte Interrupt;
    public byte NeedsDecision;
    public float StartleStress;
    // The reflex is not started yet: the brain is asked about it first.
    public byte  Contest;
    public float Force;
    // The strongest of the reflexes held back this tick, which is what holding costs.
    public uint  Held;
    public float HeldForce;
    // Force of the reflexes that press this tick, by InstinctBits.GroupOf.
    public float4 Demand;
}

public struct InstinctRules
{
    public float EatRange;
    public float CarryFull;
    public float JuvenileTime;
    public float TetherRadius;
    public float PanicHpRelease;
    public float PanicDangerRelease;
    public float PanicStressWeight;
    public float NurseLeash;
    public float HungerReinterrupt;
    public float TrophallaxisMinFill;
    public float NurseLeashRate;
    public float NurseryRadius;
    public float NurseryRate;
    public float TetherRate;
    public float NightHomeRate;
    public float StartleStress;
    public float StartleCooldown;
    public float PackRadius;
    public float PackRate;
    public float StressHabitMul;
    public float WillStressForce;
    public float4x4 WillForce;

    public static InstinctRules Capture()
    {
        ref readonly var r = ref SimulationRules.Frame;
        return new InstinctRules
        {
            EatRange           = r.EatRange,
            CarryFull          = r.CarryFullFraction,
            JuvenileTime       = r.JuvenileTime,
            TetherRadius       = r.TetherRadius,
            PanicHpRelease     = r.PanicHpRelease,
            PanicDangerRelease = r.PanicDangerRelease,
            PanicStressWeight  = r.PanicStressWeight,
            NurseLeash         = r.NurseLeash,
            HungerReinterrupt  = r.HungerReinterruptSeconds,
            TrophallaxisMinFill = r.TrophallaxisMinFill,
            NurseLeashRate     = r.NurseLeashRate,
            NurseryRadius      = r.NurseryRadius,
            NurseryRate        = r.NurseryRate,
            TetherRate         = r.TetherRate,
            NightHomeRate      = r.NightHomeRate,
            StartleStress      = r.StartleStress,
            StartleCooldown    = r.StartleCooldown,
            PackRadius         = r.PackRadius,
            PackRate           = r.PackRate,
            StressHabitMul     = r.StressHabitMul,
            WillStressForce    = r.WillStressForce,
            WillForce          = r.WillForce,
        };
    }
}

[BurstCompile(FloatPrecision.Low, FloatMode.Fast)]
public struct InstinctJob : IJobFor
{
    // Dense: row = Offset + index. Indirect: row = Rows[index], Rows unique and below the array length (ActiveRowList).
    public int Offset;
    public byte Indirect;
    [ReadOnly] public NativeArray<int> Rows;
    public InstinctRules R;
    [ReadOnly] public NativeArray<InstinctInput> Inputs;
    [ReadOnly] public NativeArray<InstinctGenes> Genes;
    [NativeDisableParallelForRestriction] public NativeArray<InstinctState>  States;
    [NativeDisableParallelForRestriction] public NativeArray<InstinctOutput> Outputs;

    public void Execute(int index)
    {
        int i  = Indirect != 0 ? Rows[index] : Offset + index;
        var x  = Inputs[i];
        var g  = Genes[i];
        var  state   = States[i];
        uint latches = state.Latches;

        bool wasHungry = (latches & InstinctBits.Hungry) != 0;
        bool wasPanic  = (latches & InstinctBits.Panic) != 0;
        bool wasFeeding = (latches & InstinctBits.Feeding) != 0;

        bool hungry = InstinctBits.HungerLatch(wasHungry, x.EnergyFraction, g.HungerOn + x.HungerBias, g.HungerOff + x.HungerBias);

        float panicDanger = g.PanicDanger * math.max(0.1f, 1f + x.PanicBias);
        float threat = math.max(x.LocalDanger, x.Stress * R.PanicStressWeight);
        bool panic = InstinctBits.PanicLatch(wasPanic, x.HpFraction, threat, g.PanicHp, panicDanger, R.PanicHpRelease, R.PanicDangerRelease);

        latches = (hungry ? InstinctBits.Hungry : 0u) | (panic ? InstinctBits.Panic : 0u);

        bool canRecover = x.Forecast != 0 && x.Stomach > 0f && x.RestFraction > math.max(x.EnergyFraction, x.MoveFraction)
                       && x.RestFraction > g.HungerOff + x.HungerBias;
        bool sated      = x.Stomach >= g.SatedFill || canRecover;
        bool edible     = x.FoodDistance >= 0f && x.FoodToxicity <= 0f;
        bool foodNear   = edible && x.FoodDistance <= R.EatRange;
        bool foodFar    = edible && x.FoodDistance > R.EatRange;
        bool atNest     = x.AtNest != 0;
        bool nestFood   = atNest && x.NestFood != 0;
        bool hasThreat  = x.HasThreat != 0;
        bool startle    = hasThreat && (state.Latches & InstinctBits.Threat) == 0 && x.Now >= state.NextStartle;
        latches        |= hasThreat ? InstinctBits.Threat : 0u;
        bool young      = x.Age < R.JuvenileTime;
        bool juvenile   = young && x.ParentDistance >= 0f;
        bool grazing    = x.PlanActive != 0 && (x.PlanKind == (byte)PlanKind.Graze || x.PlanKind == (byte)PlanKind.Harvest
                                                || x.PlanKind == (byte)PlanKind.Seek);
        bool sick       = x.Sick != 0;
        bool forage     = hungry && edible && !hasThreat;
        // A blow under way is not dropped for food.
        bool attacking  = x.Busy != 0 && x.RunningAction == Attack;
        uint seed       = math.hash(new uint2((uint)i, math.asuint(x.Now))) | 1u;
        float habit     = CreatureCore.StressHabitMul(x.StressEffect, R.StressHabitMul);

        bool  willing   = x.Will != 0 && x.CanPay != 0;
        bool  planHolds = willing && x.PlanActive != 0 && x.PlanSerial == state.HeldPlan;
        float will      = planHolds ? state.Will : 0f;
        uint  held      = !willing ? 0u : planHolds ? state.Held : Standing(state.Held, in state.NextContest, x.Now);

        uint   mask;
        byte   reflex;
        byte   dir;
        int    prio;
        byte   contest   = 0;
        float  force     = 0f;
        float  heldForce = 0f;
        float4 demand    = float4.zero;
        uint   skip      = 0u;

        // One pass picks the reflex of the highest priority. A held one is skipped and the rest are looked at again, with the
        // same draws, so that a reflex under it is not lost. A held urge presses while its condition lasts, without a draw.
        while (true)
        {
            var rng = new Unity.Mathematics.Random(seed);
            mask   = 0u;
            reflex = InstinctBits.NoReflex;
            dir    = NoDirection;
            prio   = 0;

            if (panic && hasThreat && Free(skip, InstinctBits.Panic))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Escape, 7, InstinctBits.Panic);
            else if (x.Carrying >= math.min(R.CarryFull * g.CarryFull, 1f) && !atNest && Free(skip, InstinctBits.Carry))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Nest, 6, InstinctBits.Carry);
            else if (x.Carrying > 0f && atNest && Free(skip, InstinctBits.Carry))
                Pick(ref reflex, ref prio, ref mask, ref dir, Put, NoDirection, 6, InstinctBits.Carry);
            else if (sick && atNest && Free(skip, InstinctBits.Sick))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, NoDirection, 5, InstinctBits.Sick);
            else if (panic && !atNest && !sick && x.NestDistance >= 0f
                     && (Presses(held, InstinctBits.Panic) || (!wasPanic && rng.NextFloat() < g.PanicHome)) && Free(skip, InstinctBits.Panic))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Nest, 5, InstinctBits.Panic);
            else if (x.Night != 0 && !atNest && !sick && !forage && x.NestDistance >= 0f
                     && (Presses(held, InstinctBits.Night) || Urge(ref rng, R.NightHomeRate * g.Home * habit, x.Dt)) && Free(skip, InstinctBits.Night))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Nest, 5, InstinctBits.Night);
            else if (x.Caste == (byte)global::Caste.Nurse && !juvenile && !sick && x.NestDistance > R.NurseLeash
                     && (Presses(held, InstinctBits.Leash) || Urge(ref rng, R.NurseLeashRate * g.Home * habit, x.Dt)) && Free(skip, InstinctBits.Leash))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Nest, 5, InstinctBits.Leash);
            else if (young && x.Colonial != 0 && !forage && !sick && x.NestDistance > R.NurseryRadius
                     && (Presses(held, InstinctBits.Nursery) || Urge(ref rng, R.NurseryRate * g.Nursery * habit, x.Dt)) && Free(skip, InstinctBits.Nursery))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Nest, 4, InstinctBits.Nursery);
            else if (juvenile && !forage && x.ParentDistance > R.TetherRadius
                     && (Presses(held, InstinctBits.Tether) || Urge(ref rng, R.TetherRate * g.Tether * habit, x.Dt)) && Free(skip, InstinctBits.Tether))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Kin, 4, InstinctBits.Tether);
            else if (x.PackDistance > R.PackRadius && !forage && !hasThreat && !sick
                     && (Presses(held, InstinctBits.Pack) || Urge(ref rng, R.PackRate * g.Tether * habit, x.Dt)) && Free(skip, InstinctBits.Pack))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Kin, 4, InstinctBits.Pack);
            else if (atNest && !hungry && !sick && x.HungryKin != 0 && x.Stomach >= R.TrophallaxisMinFill
                     && x.PlanActive == 0 && x.Busy == 0 && Free(skip, InstinctBits.Troph))
                Pick(ref reflex, ref prio, ref mask, ref dir, Give, NoDirection, 3, InstinctBits.Troph);
            else if (x.Recruited != 0 && !hungry && !hasThreat && x.PlanActive == 0 && Free(skip, InstinctBits.Recruit))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, OwnPoi, 3, InstinctBits.Recruit);
            else if (hungry && !sated && foodFar && !nestFood && !hasThreat && !grazing && !attacking && Free(skip, InstinctBits.Seek))
                Pick(ref reflex, ref prio, ref mask, ref dir, Move, Food, 2, InstinctBits.Seek);
            else if ((hungry || (x.Forecast == 0 && wasFeeding && x.EatFailed == 0)) && !sated && (foodNear || nestFood) && !attacking && Free(skip, InstinctBits.Eat))
                Pick(ref reflex, ref prio, ref mask, ref dir, Eat, NoDirection, 1, InstinctBits.Eat);

            if (reflex == InstinctBits.NoReflex) break;

            bool same      = x.Busy != 0 && x.RunningAction == reflex && (reflex != Move || x.RunningDirection == dir);
            bool dominated = x.Busy != 0 && x.RunningInstinct != 0 && Priority(x.RunningAction, x.RunningDirection) >= prio;
            if (same || dominated)
            {
                reflex = InstinctBits.NoReflex;
                dir    = NoDirection;
                mask   = 0u;
                break;
            }
            if (x.Will == 0) break;

            uint bit   = mask;
            int  group = InstinctBits.GroupOf(bit);
            force = CreatureCore.WillForce(InstinctBits.Slot(in R.WillForce, bit), x.StressEffect, R.WillStressForce);
            demand[group] = math.max(demand[group], force);
            bool answered = x.Now < InstinctBits.Slot(in state.NextContest, bit);

            if (willing && ((planHolds && will > force) || (Presses(held, bit) && answered)))
            {
                held     |= bit;
                skip     |= bit;
                heldForce = math.max(heldForce, force);
                continue;
            }

            if (willing && !answered) contest = 1;
            else held &= ~bit;
            break;
        }

        bool feeding = (x.Forecast == 0 || hungry) && x.EatFailed == 0 && !sated && (foodNear || nestFood) && ((reflex == Eat && contest == 0) || wasFeeding);
        if (feeding) latches |= InstinctBits.Feeding;

        bool heldFood  = Presses(held, InstinctBits.Seek | InstinctBits.Eat);
        bool heldPanic = Presses(held, InstinctBits.Panic);
        byte  interrupt  = 0;
        bool  front      = hungry && !wasHungry;
        float reinterrupt = R.HungerReinterrupt * g.Reinterrupt;
        float nextHunger = !hungry ? 0f : front ? x.Now + reinterrupt : state.NextHungerInterrupt;
        if (reflex == InstinctBits.NoReflex && x.PlanActive != 0)
        {
            bool again = hungry && !front && x.Now >= nextHunger
                      && (x.PlanKind != (byte)PlanKind.Patrol || edible || nestFood);
            if (!grazing && !attacking && !heldFood && (front || again))
            {
                interrupt  = 1;
                mask      |= InstinctBits.Hungry;
                nextHunger = x.Now + reinterrupt;
            }
            if (panic && !wasPanic && !heldPanic && x.PlanKind != (byte)PlanKind.Rest && x.PlanKind != (byte)PlanKind.Flee)
            {
                interrupt = 1;
                mask |= InstinctBits.Panic;
            }
            if (startle && !heldPanic && x.PlanKind != (byte)PlanKind.Flee)
            {
                interrupt = 1;
                mask |= InstinctBits.Startle;
            }
        }

        States[i] = new InstinctState
        {
            Latches = latches,
            NextHungerInterrupt = nextHunger,
            NextStartle = startle ? x.Now + R.StartleCooldown : state.NextStartle,
            Held        = held,
            Will        = will,
            HeldPlan    = state.HeldPlan,
            NextContest = state.NextContest,
        };

        bool idle = x.Busy == 0 && x.PlanActive == 0;
        Outputs[i] = new InstinctOutput
        {
            Mask          = mask,
            Latches       = latches,
            Reflex        = reflex,
            Direction     = dir,
            Interrupt     = interrupt,
            NeedsDecision = (byte)(contest != 0 || (reflex == InstinctBits.NoReflex && (interrupt != 0 || idle)) ? 1 : 0),
            StartleStress = startle ? R.StartleStress : 0f,
            Contest       = contest,
            Force         = x.Will != 0 && reflex != InstinctBits.NoReflex ? force : 0f,
            Held          = skip,
            HeldForce     = heldForce,
            Demand        = demand,
        };
    }

    private static bool Free(uint skip, uint bit) => (skip & bit) == 0u;

    private static bool Presses(uint held, uint bits) => (held & bits) != 0u;

    // Without the plan they were held for, reflexes stay held only until their answer runs out.
    private static uint Standing(uint held, in float4x4 until, float now)
    {
        for (uint rest = held; rest != 0u; rest &= rest - 1u)
        {
            uint bit = rest & (~rest + 1u);
            if (now >= InstinctBits.Slot(in until, bit)) held &= ~bit;
        }
        return held;
    }

    private static bool Urge(ref Unity.Mathematics.Random rng, float rate, float dt)
        => rate > 0f && rng.NextFloat() < 1f - math.exp(-rate * math.max(dt, 0f));

    private const byte Move        = (byte)EntityAction.MoveTo;
    private const byte Attack      = (byte)EntityAction.Attack;
    private const byte Put         = (byte)EntityAction.Put;
    private const byte Give        = (byte)EntityAction.Give;
    private const byte Eat         = (byte)EntityAction.Eat;
    private const byte NoDirection = (byte)DirectionKind.None;
    private const byte Escape      = (byte)DirectionKind.Escape;
    private const byte Nest        = (byte)DirectionKind.Nest;
    private const byte Kin         = (byte)DirectionKind.Kin;
    private const byte OwnPoi      = (byte)DirectionKind.OwnPoi;
    private const byte Food        = (byte)DirectionKind.Food;

    private static void Pick(ref byte reflex, ref int prio, ref uint mask, ref byte direction,
        byte action, byte actionDirection, int priority, uint bit)
    {
        reflex    = action;
        direction = actionDirection;
        prio      = priority;
        mask     |= bit;
    }

    private static int Priority(byte action, byte direction)
    {
        if (action == Put) return 6;
        if (action == Give) return 3;
        if (action == Eat) return 1;
        if (action != Move) return 0;
        switch (direction)
        {
            case Escape:      return 7;
            case Nest:        return 5;
            case NoDirection: return 5;
            case Kin:         return 4;
            case OwnPoi:
            case (byte)DirectionKind.ColonyPoi: return 3;
            case Food:        return 2;
            default:          return 0;
        }
    }
}

public sealed class InstinctSystem : IAgentSoaTable, IDisposable
{
    private readonly NativeColumn<InstinctInput>  _inputs;
    private readonly NativeColumn<InstinctGenes>  _genes;
    private readonly NativeColumn<InstinctState>  _states;
    private readonly NativeColumn<InstinctOutput> _outputs;
    private NativeArray<int> _noRows;

    private static readonly InstinctOutput NoDecisionYet = new InstinctOutput { Reflex = InstinctBits.NoReflex, NeedsDecision = 1 };

    public int Capacity => _inputs.IsCreated ? _inputs.Rows : 0;

    public InstinctSystem(int capacity)
    {
        capacity = Math.Max(capacity, 1);
        _inputs  = new NativeColumn<InstinctInput>(capacity);
        _genes   = new NativeColumn<InstinctGenes>(capacity);
        _states  = new NativeColumn<InstinctState>(capacity);
        _outputs = new NativeColumn<InstinctOutput>(capacity, 1, NoDecisionYet);
        _noRows  = new NativeArray<int>(1, Allocator.Persistent);
    }

    public void Reset(int index, in InstinctGenes genes)
    {
        if ((uint)index >= (uint)Capacity) return;
        _inputs[index]  = default;
        _genes[index]   = genes;
        _states[index]  = default;
        _outputs[index] = NoDecisionYet;
    }

    public void SetGenes(int index, in InstinctGenes genes)
    {
        if ((uint)index < (uint)Capacity) _genes[index] = genes;
    }

    public void Write(int index, in InstinctInput input)
    {
        if ((uint)index < (uint)Capacity) _inputs[index] = input;
    }

    public void Write(AgentIdx agent, in InstinctInput input) => Write(agent.Value, in input);

    // The persistent latches and timers of one row.
    public InstinctState StateOf(int index) => (uint)index < (uint)Capacity ? _states[index] : default;

    public void SetState(int index, in InstinctState state)
    {
        if ((uint)index < (uint)Capacity) _states[index] = state;
    }

    public void Answer(int index, in InstinctAnswer answer)
    {
        if ((uint)index >= (uint)Capacity) return;
        var state = _states[index];
        Answer(ref state, in answer);
        _states[index] = state;
    }

    public static void Answer(ref InstinctState state, in InstinctAnswer answer)
    {
        InstinctBits.SetSlot(ref state.NextContest, answer.Bit, answer.Until);
        if (answer.Held)
        {
            state.Held    |= answer.Bit;
            state.Will     = answer.Will;
            state.HeldPlan = answer.PlanSerial;
            return;
        }
        state.Held &= ~answer.Bit;
        state.Will  = 0f;
        if (answer.Bit == InstinctBits.Eat) state.Latches |= InstinctBits.Feeding;
    }

    public InstinctOutput Output(int index)
        => (uint)index < (uint)Capacity
            ? _outputs[index]
            : NoDecisionYet;

    public InstinctOutput Output(AgentIdx agent) => Output(agent.Value);

    // Every row of start..end, inactive ones too: their stale inputs are evaluated and their persistent state is
    // rewritten. The tick does not use it; the rows overload below is the tick path.
    public JobHandle Schedule(int start, int end)
    {
        if (start < 0) start = 0;
        if (end > Capacity) end = Capacity;
        if (end <= start) return default;

        return Schedule(start, 0, _noRows, end - start);
    }

    // Exactly the listed rows: a contiguous list as the plain range from its first row, any other as an indirect job
    // over Rows. Work is Count rows in both cases.
    public JobHandle Schedule(ActiveRowList rows)
    {
        int count = rows.Count;
        if (count == 0 || rows.Max >= Capacity) return default;

        return rows.IsContiguous ? Schedule(rows.Min, 0, rows.Rows, count) : Schedule(0, 1, rows.Rows, count);
    }

    private JobHandle Schedule(int offset, byte indirect, NativeArray<int> rows, int count)
    {
        return new InstinctJob
        {
            Offset   = offset,
            Indirect = indirect,
            Rows     = rows,
            R        = InstinctRules.Capture(),
            Inputs   = _inputs.Array,
            Genes    = _genes.Array,
            States   = _states.Array,
            Outputs  = _outputs.Array,
        }.ScheduleParallel(count, 64, default);
    }

    public void RemoveSwapBack(int index, int last)
    {
        _inputs.RemoveSwapBack(index, last);
        _genes.RemoveSwapBack(index, last);
        _states.RemoveSwapBack(index, last);
        _outputs.RemoveSwapBack(index, last);
    }

    public void Dispose()
    {
        _inputs.Dispose();
        _genes.Dispose();
        _states.Dispose();
        _outputs.Dispose();
        if (_noRows.IsCreated)  _noRows.Dispose();
    }
}
