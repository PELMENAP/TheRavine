public class EntityBrainContext : System.IDisposable
{
    public readonly LSTMContext          Reservoir;
    public readonly PerceptronContext    CoordMLP;
    public readonly float[]              CoordCombined;

    public readonly PerceptronContext[]  ExecMLPs;
    public readonly float[][]            ExecCombined;

    public SharedHierarchicalBrain.Goal CurrentGoal = SharedHierarchicalBrain.Goal.Survive;
    public PlanKind CurrentPlan = PlanKind.Count;
    public PlanHint PlanHints;
    public int   ExecMask;
    public int   ExecAgainst;
    public bool  ExecForced;
    public bool  ExecFrontier;
    public bool  SkipExec;
    public float GoalBonus;
    public float ColonyStorage;
    public float EndedPlanShare;
    public int   CasteMask = -1;
    public int   NoveltyIndex = -1;
    public bool  TrainOff;
    public Unity.Mathematics.float2 CoordAux;
    // The decision of this tick answers a reflex, and the will it was given with.
    public bool  ReflexAsked;
    public float Will;
    public readonly float[] PlanProbs = new float[SharedHierarchicalBrain.PlanCount];

    public void SetTemperatureScale(float scale)
    {
        CoordMLP.TemperatureScale = scale;
        for (int i = 0; i < ExecMLPs.Length; i++) ExecMLPs[i].TemperatureScale = scale;
    }

    public void SetGroup(int group)
    {
        for (int i = 0; i < ExecMLPs.Length; i++) ExecMLPs[i].Group = group;
    }

    public float DiscountPower = 1f;

    public void SetStressScales(float learningScale, float discountPower)
    {
        CoordMLP.LearningScale = learningScale;
        for (int i = 0; i < ExecMLPs.Length; i++) ExecMLPs[i].LearningScale = learningScale;
        DiscountPower = discountPower;
    }

    public float Gamma(float gammaPerSecond)
        => DiscountPower == 1f ? gammaPerSecond : Unity.Mathematics.math.pow(gammaPerSecond, DiscountPower);

    public void SetPositiveAdvantageScale(float scale)
    {
        CoordMLP.PositiveAdvantageScale = scale;
        for (int i = 0; i < ExecMLPs.Length; i++) ExecMLPs[i].PositiveAdvantageScale = scale;
    }
    public DecisionWindow ExecWindow;
    public float GoalEndTime;
    public int   CoordDecisionId;
    public float GoalTotalReward;
    public int   GoalRewardCount;

    public float GoalDiscountedReturn;
    public float GoalStartTime;
    public float GoalStartEnergy;
    public int   GoalFoodEaten;
    public float GoalDigested;
    public float GoalRestScore;
    public float GoalNovelty;
    public float NoveltySum;
    public int   NoveltyCount;
    public float EnergyNorm;
    public float IntrinsicReward;
    public ushort DirectionMask;
    public float Surprise;
    public int   DecodeTarget;
    public float DecodeTime;
    public float DecodeDoneTime;
    // The bias over plans: CoordBias = CoordOwn + HintWeight * CoordAdvice (PlanBias).
    public readonly float[] CoordOwn;
    public readonly float[] CoordAdvice;
    public readonly float[] CoordBias;
    // The gene Obedience of the agent; 1 while the rule obedienceGeneEnabled is off.
    public float HintMul = 1f;

    public float HintWeight(in SimulationRules.RulesFrame r) => r.HintWeight * HintMul;

    public void ExpressObedience(in SimulationRules.RulesFrame r)
        => HintMul = r.ObedienceGeneEnabled ? CoordMLP.Params.Obedience : GeneticParameters.NeutralObedience;

    public EntityBrainContext(
        int inputSize,
        int lstmHidden,
        PerceptronLayout coordLayout,
        PerceptronLayout[] execLayouts,
        GeneticParameters geneParams)
    {
        int goalCount = SharedHierarchicalBrain.GoalCount;
        int combined  = inputSize + lstmHidden;

        Reservoir     = new LSTMContext(inputSize, lstmHidden);
        CoordMLP      = new PerceptronContext(coordLayout, geneParams);
        CoordCombined = new float[combined];

        ExecMLPs     = new PerceptronContext[goalCount];
        ExecCombined = new float[goalCount][];

        for (int i = 0; i < goalCount; i++)
        {
            ExecMLPs[i]     = new PerceptronContext(execLayouts[i], geneParams);
            ExecCombined[i] = new float[combined];
        }

        CoordOwn    = new float[SharedHierarchicalBrain.PlanCount];
        CoordAdvice = new float[SharedHierarchicalBrain.PlanCount];
        CoordBias   = new float[SharedHierarchicalBrain.PlanCount];
    }

    public void ResetMemory() => Reservoir.Reset();

    public void BeginGoal(float time)
    {
        GoalStartTime        = time;
        GoalStartEnergy      = EnergyNorm;
        GoalNovelty          = 0f;
        NoveltySum           = 0f;
        NoveltyCount         = 0;
        GoalFoodEaten        = 0;
        GoalDigested         = 0f;
        GoalRestScore        = 0f;
        GoalBonus            = 0f;
        GoalTotalReward      = 0f;
        GoalDiscountedReturn = 0f;
        GoalRewardCount      = 0;
    }

    public void Dispose()
    {
        Reservoir.Dispose();
        CoordMLP.Dispose();
        for (int i = 0; i < ExecMLPs.Length; i++)
            ExecMLPs[i].Dispose();
    }
}
