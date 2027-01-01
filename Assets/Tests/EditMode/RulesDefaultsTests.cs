using NUnit.Framework;
using UnityEngine;

[Category("Balance")]
public class RulesDefaultsTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = ScriptableObject.CreateInstance<SimulationRules>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_rules);

    [Test]
    public void RecommendedMenuEnablesSystemsAndPreservesCustomSettings()
    {
        using var so = new UnityEditor.SerializedObject(_rules);
        so.FindProperty("soilReturnFraction").floatValue = 0.5f;
        so.FindProperty("biosphereTimeScale").floatValue = 1f;
        so.FindProperty("baseMaxHealth").floatValue = 200f;
        so.FindProperty("cellSpecies").arraySize = 1;
        so.FindProperty("maskTaskSignal").boolValue = true;
        so.FindProperty("predatorCount").intValue = 0;
        so.FindProperty("birdFounders").intValue = 17;
        so.FindProperty("wideSocialExecutor").boolValue = true;
        so.ApplyModifiedPropertiesWithoutUndo();

        var menu = System.Type.GetType("SimulationRulesMenu, Assembly-CSharp-Editor", true);
        var apply = menu.GetMethod("Recommended");
        Assert.IsTrue((bool)apply.Invoke(null, new object[] { so }));
        so.ApplyModifiedPropertiesWithoutUndo();
        so.Update();
        foreach (string field in new[] { "cellSelection", "birdEcology", "birdDispersal", "wildBirths",
                     "economyEnabled", "transitEnabled", "casinoEnabled", "helpLogEnabled", "wideSocialExecutor" })
            Assert.IsTrue(so.FindProperty(field).boolValue, field);
        Assert.IsFalse(so.FindProperty("maskTaskSignal").boolValue);
        Assert.Greater(_rules.PredatorCount, 0);
        Assert.AreEqual(17, so.FindProperty("birdFounders").intValue);
        Assert.AreEqual(300f, so.FindProperty("baseMaxHealth").floatValue);
        Assert.AreEqual(3f, so.FindProperty("starvationDamage").floatValue);
        Assert.AreEqual(4f, so.FindProperty("biosphereTimeScale").floatValue);
        Assert.AreEqual(1, so.FindProperty("cellSpecies").arraySize);
        Assert.AreEqual(1.8f, so.FindProperty("digestRateActive").floatValue);
        Assert.AreEqual(0.0231f, so.FindProperty("warmthDecayPerSecond").floatValue);
        Assert.AreEqual(0f, so.FindProperty("biosphereReseedRate").floatValue);
        Assert.AreEqual(0f, so.FindProperty("soilReturnFraction").floatValue);
    }

    private static void AssertPositiveFinite(float value, string field)
        => Assert.That(value, Is.GreaterThan(0f).And.LessThanOrEqualTo(float.MaxValue), field);

    [Test]
    public void TimingAndMovementHaveUsableRanges()
    {
        var r = _rules;
        Assert.That(r.StartupDelaySeconds, Is.InRange(0f, float.MaxValue), nameof(r.StartupDelaySeconds));
        Assert.That(r.TickLoopWarmupSeconds, Is.InRange(0f, float.MaxValue), nameof(r.TickLoopWarmupSeconds));
        AssertPositiveFinite(r.FitnessStatsInterval, nameof(r.FitnessStatsInterval));
        AssertPositiveFinite(r.AgentTickInterval, nameof(r.AgentTickInterval));
        AssertPositiveFinite(r.NestFarRadiusMul, nameof(r.NestFarRadiusMul));
        Assert.That(r.ChildSpawnOffset, Is.InRange(0f, float.MaxValue), nameof(r.ChildSpawnOffset));
        Assert.That(r.ChildSpawnLift, Is.InRange(0f, float.MaxValue), nameof(r.ChildSpawnLift));
        Assert.That(r.FitnessSpreadMedianFraction, Is.InRange(0f, 1f), nameof(r.FitnessSpreadMedianFraction));
        AssertPositiveFinite(r.CycleFallbackDt, nameof(r.CycleFallbackDt));
        AssertPositiveFinite(r.MinSpeedMul, nameof(r.MinSpeedMul));
        Assert.That(r.BlindMinDetectionFraction, Is.InRange(0f, 1f), nameof(r.BlindMinDetectionFraction));
        AssertPositiveFinite(r.TimingMinSpeed, nameof(r.TimingMinSpeed));
        AssertPositiveFinite(r.DirectionMinDistance, nameof(r.DirectionMinDistance));
        AssertPositiveFinite(r.FlockDirectionRadiusMul, nameof(r.FlockDirectionRadiusMul));
        AssertPositiveFinite(r.FleeMinLegLength, nameof(r.FleeMinLegLength));
        AssertPositiveFinite(r.KinSearchRangeMul, nameof(r.KinSearchRangeMul));
        AssertPositiveFinite(r.ThreatenMinHoldSeconds, nameof(r.ThreatenMinHoldSeconds));
        AssertPositiveFinite(r.PlannerReplanAngleMul, nameof(r.PlannerReplanAngleMul));
    }

    [Test]
    public void LearningParametersHaveUsableRanges()
    {
        var r = _rules;
        AssertPositiveFinite(r.ExplorationEntropyTarget, nameof(r.ExplorationEntropyTarget));
        Assert.That(r.MinTrainAdvantage, Is.InRange(0f, float.MaxValue), nameof(r.MinTrainAdvantage));
        Assert.That(r.CoordExplorationEpsilon, Is.InRange(0f, 1f), nameof(r.CoordExplorationEpsilon));
        Assert.That(r.ExecExplorationEpsilon, Is.InRange(0f, 1f), nameof(r.ExecExplorationEpsilon));
        AssertPositiveFinite(r.OptimizerBaseLearningRate, nameof(r.OptimizerBaseLearningRate));
        Assert.That(r.OptimizerWeightDecay, Is.InRange(0f, float.MaxValue), nameof(r.OptimizerWeightDecay));
        AssertPositiveFinite(r.OptimizerMaxGradNorm, nameof(r.OptimizerMaxGradNorm));
    }

    [Test]
    public void MutationAndSelectionHaveUsableRanges()
    {
        var r = _rules;
        Assert.That(r.SplitIntegrityPenalty, Is.InRange(0f, 1f), nameof(r.SplitIntegrityPenalty));
        Assert.That(r.SuperinfectionBoost, Is.InRange(0f, float.MaxValue), nameof(r.SuperinfectionBoost));
        Assert.Positive(r.TamedThreshold, nameof(r.TamedThreshold));
        Assert.Positive(r.LineageProximityBits, nameof(r.LineageProximityBits));
        AssertPositiveFinite(r.SharpnessStepScale, nameof(r.SharpnessStepScale));
        AssertPositiveFinite(r.SharpnessMin, nameof(r.SharpnessMin));
        Assert.That(r.SharpnessMax, Is.InRange(r.SharpnessMin, float.MaxValue), nameof(r.SharpnessMax));
        Assert.That(r.BaseMutationRate, Is.InRange(0f, 1f), nameof(r.BaseMutationRate));
        Assert.That(r.MutationPointWeight, Is.InRange(0f, 1f), nameof(r.MutationPointWeight));
        Assert.That(r.MutationInsertWeight, Is.InRange(0f, 1f), nameof(r.MutationInsertWeight));
        Assert.That(r.MutationDeleteWeight, Is.InRange(0f, 1f), nameof(r.MutationDeleteWeight));
        Assert.That(r.MutationDoubleFlipChance, Is.InRange(0f, 1f), nameof(r.MutationDoubleFlipChance));
        AssertPositiveFinite(r.MutationAmpGain, nameof(r.MutationAmpGain));
        Assert.That(r.MutationRateMin, Is.InRange(0f, r.BaseMutationRate), nameof(r.MutationRateMin));
        Assert.That(r.MutationRateMax, Is.InRange(r.BaseMutationRate, 1f), nameof(r.MutationRateMax));
        AssertPositiveFinite(r.MutationRateDeltaGain, nameof(r.MutationRateDeltaGain));
        AssertPositiveFinite(r.RibosomeMultiplierMax, nameof(r.RibosomeMultiplierMax));
        AssertPositiveFinite(r.RibosomeMetabolismMin, nameof(r.RibosomeMetabolismMin));
        AssertPositiveFinite(r.RibosomeBiasLimit, nameof(r.RibosomeBiasLimit));
        AssertPositiveFinite(r.RibosomeSharpnessDeltaLimit, nameof(r.RibosomeSharpnessDeltaLimit));
        AssertPositiveFinite(r.RibosomeMutationDeltaLimit, nameof(r.RibosomeMutationDeltaLimit));
        AssertPositiveFinite(r.InfectionAccuracyBias, nameof(r.InfectionAccuracyBias));
        Assert.That(r.RecombinationChance, Is.InRange(0f, 1f), nameof(r.RecombinationChance));
        Assert.That(r.InfectionSelectionFloor, Is.InRange(0f, 1f), nameof(r.InfectionSelectionFloor));
        AssertPositiveFinite(r.InfectionTargetedAmp, nameof(r.InfectionTargetedAmp));
        AssertPositiveFinite(r.VirologyCentroidSpread, nameof(r.VirologyCentroidSpread));
        Assert.That(r.VirologyJitterScale, Is.InRange(0f, float.MaxValue), nameof(r.VirologyJitterScale));
        Assert.That(r.VirologyCentroidMutationScale, Is.InRange(0f, float.MaxValue), nameof(r.VirologyCentroidMutationScale));
        AssertPositiveFinite(r.VirologyCentroidClamp, nameof(r.VirologyCentroidClamp));
    }

    [Test]
    [Category("Core")]
    public void FrameMirrorsHotFields()
    {
        var frame = new SimulationRules.RulesFrame(_rules);
        Assert.AreEqual(_rules.CycleFallbackDt, frame.CycleFallbackDt);
        Assert.AreEqual(_rules.MinTrainAdvantage, frame.MinTrainAdvantage);
        Assert.AreEqual(_rules.BaseMutationRate, frame.BaseMutationRate);
        Assert.AreEqual(_rules.TamedThreshold, frame.TamedThreshold);
        Assert.AreEqual(_rules.InfectionTargetedAmp, frame.InfectionTargetedAmp);
        Assert.AreEqual(_rules.ExecExplorationEpsilon, frame.ExecExplorationEpsilon);
        Assert.AreEqual(_rules.ObjectSenseRadius, frame.ObjectSenseRadius);
        Assert.AreEqual(_rules.ObjectReach, frame.ObjectReach);
        Assert.AreEqual(_rules.AgentEditRate, frame.AgentEditRate);
        Assert.AreEqual(_rules.AgentEditBurst, frame.AgentEditBurst);
        Assert.AreEqual(_rules.AgentEditsPerFrame, frame.AgentEditsPerFrame);
        Assert.AreEqual(_rules.HeldObjectSpeedMul, frame.HeldObjectSpeedMul);
        Assert.AreEqual(_rules.DangerDirectionMinMass, frame.DangerDirectionMinMass);
        CollectionAssert.AreEqual(_rules.ActionMinSeconds, frame.ActionMinSeconds);
        CollectionAssert.AreEqual(_rules.ActionMaxSeconds, frame.ActionMaxSeconds);
    }

    [Test]
    public void VerbRulesHaveDefaults()
    {
        var r = _rules;
        Assert.AreEqual(ActionCatalog.Count, r.ActionMinSeconds.Length);
        Assert.AreEqual(ActionCatalog.Count, r.ActionMaxSeconds.Length);
        CollectionAssert.AreEqual(
            new[] { 0.30f, 0.50f, 0.50f, 0.20f, 0.50f, 0.10f, 1.00f, 0.30f, 0.20f, 0.20f, 0.20f, 0.30f, 0.50f }, r.ActionMinSeconds);
        CollectionAssert.AreEqual(
            new[] { 2.00f, 8.00f, 4.00f, 4.00f, 2.00f, 2.50f, 6.00f, 2.00f, 1.00f, 1.00f, 1.00f, 3.00f, 10.00f }, r.ActionMaxSeconds);
        for (int a = 0; a < ActionCatalog.Count; a++) Assert.LessOrEqual(r.ActionMinSeconds[a], r.ActionMaxSeconds[a]);

        Assert.AreEqual(3, r.ObjectSenseRadius);
        Assert.AreEqual(1.5f, r.ObjectReach);
        Assert.AreEqual(2f, r.AgentEditRate);
        Assert.AreEqual(2f, r.AgentEditBurst);
        Assert.AreEqual(4, r.AgentEditsPerFrame);
        Assert.AreEqual(0.6f, r.HeldObjectSpeedMul);
        Assert.AreEqual(0.25f, r.DangerDirectionMinMass);
    }

    [Test]
    [Category("Core")]
    public void DurationTableReadsTheRules()
    {
        SimulationRules.Bind(_rules);
        try
        {
            Assert.AreEqual(_rules.ActionMinSeconds[(int)EntityAction.MoveTo], ActionDurationTable.Min((int)EntityAction.MoveTo));
            Assert.AreEqual(_rules.ActionMaxSeconds[(int)EntityAction.MoveTo], ActionDurationTable.Max((int)EntityAction.MoveTo));
            Assert.AreEqual(0.3f, ActionDurationTable.Min(ActionCatalog.Count));
            Assert.AreEqual(2f, ActionDurationTable.Max(-1));
        }
        finally
        {
            SimulationRules.Bind(null);
        }
    }

    [Test]
    public void MutationWeightsLeaveRoomForDuplication()
    {
        var r = _rules;
        float used = r.MutationPointWeight + r.MutationInsertWeight + r.MutationDeleteWeight;
        Assert.Positive(used);
        Assert.Positive(1f - used, "duplication probability");
    }

    [Test]
    public void SkillGraphCostsAndLimitsHaveUsableRanges()
    {
        var r = _rules;
        AssertPositiveFinite(r.SkillTalentMin, nameof(r.SkillTalentMin));
        AssertPositiveFinite(r.SkillTalentDecay, nameof(r.SkillTalentDecay));
        Assert.That(r.SkillTalentEuclidShare, Is.InRange(0f, 1f), nameof(r.SkillTalentEuclidShare));
        AssertPositiveFinite(r.SkillPhiRefLevel, nameof(r.SkillPhiRefLevel));
        AssertPositiveFinite(r.SkillEdgeCostScale, nameof(r.SkillEdgeCostScale));
        AssertPositiveFinite(r.SkillEdgeCostExp, nameof(r.SkillEdgeCostExp));
        AssertPositiveFinite(r.SkillClique3Boost, nameof(r.SkillClique3Boost));
        AssertPositiveFinite(r.SkillClique4Boost, nameof(r.SkillClique4Boost));
        Assert.That(r.SkillCycleMinFactor, Is.InRange(0f, 1f), nameof(r.SkillCycleMinFactor));
        AssertPositiveFinite(r.SkillCycleScale, nameof(r.SkillCycleScale));
        AssertPositiveFinite(r.SkillLogicScale, nameof(r.SkillLogicScale));
        AssertPositiveFinite(r.SkillLogicOffset, nameof(r.SkillLogicOffset));
        AssertPositiveFinite(r.SkillPruneFocusScale, nameof(r.SkillPruneFocusScale));
        Assert.That(r.SkillSavingsFloor, Is.InRange(0f, 1f), nameof(r.SkillSavingsFloor));
        AssertPositiveFinite(r.SkillXpLevelOffset, nameof(r.SkillXpLevelOffset));
        AssertPositiveFinite(r.SkillSolverNormLevel, nameof(r.SkillSolverNormLevel));
        AssertPositiveFinite(r.SkillSolverIslandBonus, nameof(r.SkillSolverIslandBonus));
        Assert.Positive(r.SkillPruneMinSize, nameof(r.SkillPruneMinSize));
        Assert.GreaterOrEqual(r.SkillIslandDropMax, 0);
        AssertPositiveFinite(r.SkillForestGeneRange, nameof(r.SkillForestGeneRange));
        AssertPositiveFinite(r.SkillReplicateInterval, nameof(r.SkillReplicateInterval));
        AssertPositiveFinite(r.SkillLevelFixedScale, nameof(r.SkillLevelFixedScale));
        Assert.Greater(r.SkillDecayRate, 0f);
        Assert.Greater(r.SkillSweepInterval, 0f);
        Assert.Greater(r.SkillSolverInterval, 0f);
    }

    [Test]
    public void EarnedPointsFollowConfiguredEdgeCosts()
    {
        var frame = new SimulationRules.RulesFrame(_rules);
        Assert.AreEqual(0, SkillGraphMath.Earned(0f, in frame));
        for (int points = 0; points < 8; points++)
        {
            float lower = _rules.SkillEdgeCostScale * Mathf.Pow(points, _rules.SkillEdgeCostExp);
            float upper = _rules.SkillEdgeCostScale * Mathf.Pow(points + 1, _rules.SkillEdgeCostExp);
            Assert.Greater(upper, lower);
            Assert.AreEqual(points, SkillGraphMath.Earned((lower + upper) * 0.5f, in frame));
        }
    }

    [Test]
    [Category("Core")]
    public void SkillGraphFrameMirrorsTheRules()
    {
        SimulationRules.Bind(_rules);
        try
        {
            ref readonly var f = ref SimulationRules.Frame;
            Assert.AreEqual(_rules.SkillDecayRate, f.SkillDecayRate);
            Assert.AreEqual(_rules.SkillSavingsFloor, f.SkillSavingsFloor);
            Assert.AreEqual(_rules.SkillLogicScale, f.SkillLogicScale);
            Assert.AreEqual(_rules.SkillClique4Boost, f.SkillClique4Boost);
            Assert.AreEqual(_rules.SkillSweepInterval, f.SkillSweepInterval);
        }
        finally
        {
            SimulationRules.Bind(null);
        }
    }

    [Test]
    public void DefaultSystemsAndDiagnosticLabelAgree()
    {
        AssertGameplayDefaults(_rules);
        Assert.IsFalse(_rules.HelpLogEnabled);
        string[] flags = _rules.SystemFlagsLabel().Split(' ');
        CollectionAssert.IsSubsetOf(new[]
        {
            "stress_sources=1", "social_relief=1", "help_log=0", "shelters=1",
            "mask_stress_input=0", "mask_task_signal=0", "stress_contagion=1", "player_stress=1",
            "mate_loci=1", "knowledge=1", "life_levers=1", "perf_columns=0"
        }, flags);
        CollectionAssert.AllItemsAreUnique(System.Array.ConvertAll(flags, flag => flag.Split('=')[0]));
    }

    private static void AssertGameplayDefaults(SimulationRules r)
    {
        Assert.IsTrue(r.StressSourcesEnabled);
        Assert.IsTrue(r.SocialReliefEnabled);
        Assert.IsTrue(r.SheltersEnabled);
        Assert.IsFalse(r.MaskStressInput);
        Assert.IsFalse(r.MaskTaskSignal);
        Assert.IsTrue(r.StressContagionEnabled);
        Assert.IsTrue(r.PlayerStressEnabled);
        Assert.IsTrue(r.MateLociEnabled);
        Assert.IsTrue(r.KnowledgeEnabled);
    }

    [Test]
    [Category("Core")]
    public void WorldFeatureSwitchesOverrideTheRulesCopy()
    {
        var config = new TheRavine.Base.WorldConfiguration { featureKnowledge = false, featureBuildings = false };
        _rules.ApplyWorldFeatures(config);
        Assert.IsFalse(_rules.KnowledgeEnabled);
        Assert.IsFalse(_rules.BuildingsEnabled);
        Assert.IsTrue(_rules.StressSourcesEnabled);

        SimulationRules.Bind(_rules);
        try
        {
            Assert.IsFalse(SimulationRules.Frame.KnowledgeEnabled);
            Assert.IsTrue(SimulationRules.Frame.StressSourcesEnabled);
        }
        finally
        {
            SimulationRules.Bind(null);
        }
    }

    [Test]
    public void TheEconomySwitchOpensAllThatIsDealtInMoneyButTheSlotMachine()
    {
        _rules.ApplyWorldFeatures(new TheRavine.Base.WorldConfiguration { featureEconomy = false });
        Assert.IsFalse(_rules.EconomyEnabled);

        _rules.ApplyWorldFeatures(new TheRavine.Base.WorldConfiguration());
        Assert.IsTrue(_rules.EconomyEnabled && _rules.BountiesEnabled && _rules.CaravansEnabled && _rules.KnowledgeTradeEnabled && _rules.LoansEnabled);
        Assert.IsFalse(_rules.CasinoEnabled);
    }

    [Test]
    [Category("Assets")]
    public void RulesAssetEnablesGameplaySystemsWithMasksAndDiagnosticsOff()
    {
        var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<SimulationRules>("Assets/Scripts/EntitySystem/AI/SimulationRules.asset");
        Assert.IsNotNull(asset);
        AssertGameplayDefaults(asset);
        Assert.IsFalse(ColonyDebugSettings.Active.PerfColumnsEnabled, nameof(ColonyDebugSettings.PerfColumnsEnabled));
        Assert.IsFalse(ColonyDebugSettings.Active.SimulationLogEnabled, nameof(ColonyDebugSettings.SimulationLogEnabled));
        Assert.IsFalse(ColonyDebugSettings.Active.CanvasExportEnabled, nameof(ColonyDebugSettings.CanvasExportEnabled));
    }

    [Test]
    [Category("Core")]
    public void FrameMirrorsTheSignalMasks()
    {
        SimulationRules.Bind(_rules);
        try
        {
            Assert.IsFalse(SimulationRules.Frame.MaskStressInput);
            Assert.IsFalse(SimulationRules.Frame.MaskTaskSignal);
        }
        finally
        {
            SimulationRules.Bind(null);
        }
    }
}
