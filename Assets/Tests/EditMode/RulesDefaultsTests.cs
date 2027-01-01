using NUnit.Framework;
using UnityEngine;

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
        Assert.AreEqual(1.8f, so.FindProperty("digestRateActive").floatValue);
        Assert.AreEqual(0.0231f, so.FindProperty("warmthDecayPerSecond").floatValue);
        Assert.AreEqual(0f, so.FindProperty("biosphereReseedRate").floatValue);
        Assert.AreEqual(0f, so.FindProperty("soilReturnFraction").floatValue);
    }

    [Test]
    public void MovedConstantsKeepPreviousValues()
    {
        var r = _rules;
        Assert.AreEqual(3f, r.StartupDelaySeconds);
        Assert.AreEqual(3f, r.TickLoopWarmupSeconds);
        Assert.AreEqual(1f, r.FitnessStatsInterval);
        Assert.AreEqual(1f, r.AgentTickInterval);

        Assert.AreEqual(3f, r.NestFarRadiusMul);
        Assert.AreEqual(2f, r.ChildSpawnOffset);
        Assert.AreEqual(5f, r.ChildSpawnLift);
        Assert.AreEqual(0.25f, r.FitnessSpreadMedianFraction);

        Assert.AreEqual(1f / 60f, r.CycleFallbackDt);
        Assert.AreEqual(0.1f, r.MinSpeedMul);
        Assert.AreEqual(0.1f, r.BlindMinDetectionFraction);
        Assert.AreEqual(0.1f, r.TimingMinSpeed);
        Assert.AreEqual(0.5f, r.DirectionMinDistance);
        Assert.AreEqual(2f, r.FlockDirectionRadiusMul);
        Assert.AreEqual(0.5f, r.FleeMinLegLength);
        Assert.AreEqual(2f, r.KinSearchRangeMul);
        Assert.AreEqual(0.05f, r.ThreatenMinHoldSeconds);
        Assert.AreEqual(2f, r.PlannerReplanAngleMul);

        Assert.AreEqual(1.5f, r.ExplorationEntropyTarget);
        Assert.AreEqual(0.05f, r.MinTrainAdvantage);
        Assert.AreEqual(0.05f, r.CoordExplorationEpsilon);
        Assert.AreEqual(0.15f, r.ExecExplorationEpsilon);
        Assert.AreEqual(0.01f, r.OptimizerBaseLearningRate);
        Assert.AreEqual(1e-5f, r.OptimizerWeightDecay);
        Assert.AreEqual(3f, r.OptimizerMaxGradNorm);

        Assert.AreEqual(0.85f, r.SplitIntegrityPenalty);
        Assert.AreEqual(0.25f, r.SuperinfectionBoost);
        Assert.AreEqual(8, r.TamedThreshold);
        Assert.AreEqual(12, r.LineageProximityBits);
        Assert.AreEqual(0.01f, r.SharpnessStepScale);
        Assert.AreEqual(0.05f, r.SharpnessMin);
        Assert.AreEqual(3f, r.SharpnessMax);
        Assert.AreEqual(0.08f, r.BaseMutationRate);
        Assert.AreEqual(0.55f, r.MutationPointWeight);
        Assert.AreEqual(0.15f, r.MutationInsertWeight);
        Assert.AreEqual(0.15f, r.MutationDeleteWeight);
        Assert.AreEqual(0.4f, r.MutationDoubleFlipChance);
        Assert.AreEqual(3f, r.MutationAmpGain);
        Assert.AreEqual(0.001f, r.MutationRateMin);
        Assert.AreEqual(0.5f, r.MutationRateMax);
        Assert.AreEqual(2f, r.MutationRateDeltaGain);
        Assert.AreEqual(4f, r.RibosomeMultiplierMax);
        Assert.AreEqual(0.1f, r.RibosomeMetabolismMin);
        Assert.AreEqual(2f, r.RibosomeBiasLimit);
        Assert.AreEqual(0.5f, r.RibosomeSharpnessDeltaLimit);
        Assert.AreEqual(0.5f, r.RibosomeMutationDeltaLimit);
        Assert.AreEqual(1.35f, r.InfectionAccuracyBias);
        Assert.AreEqual(0.35f, r.RecombinationChance);
        Assert.AreEqual(0.05f, r.InfectionSelectionFloor);
        Assert.AreEqual(0.5f, r.InfectionTargetedAmp);
        Assert.AreEqual(0.5f, r.VirologyCentroidSpread);
        Assert.AreEqual(0.18f, r.VirologyJitterScale);
        Assert.AreEqual(0.12f, r.VirologyCentroidMutationScale);
        Assert.AreEqual(1.5f, r.VirologyCentroidClamp);
    }

    [Test]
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
        Assert.LessOrEqual(used, 1f);
        Assert.AreEqual(0.15f, 1f - used, 1e-6f);
    }

    [Test]
    public void SkillGraphDefaultsMatchTheDesign()
    {
        var r = _rules;
        Assert.AreEqual(0.25f, r.SkillTalentMin);
        Assert.AreEqual(2.5f, r.SkillTalentDecay);
        Assert.AreEqual(0.65f, r.SkillTalentEuclidShare);
        Assert.AreEqual(3f, r.SkillPhiRefLevel);
        Assert.AreEqual(0.6f, r.SkillEdgeCostScale);
        Assert.AreEqual(1.1f, r.SkillEdgeCostExp);
        Assert.AreEqual(1.10f, r.SkillClique3Boost);
        Assert.AreEqual(1.40f, r.SkillClique4Boost);
        Assert.AreEqual(0.25f, r.SkillCycleMinFactor);
        Assert.AreEqual(0.35f, r.SkillCycleScale);
        Assert.AreEqual(0.60f, r.SkillLogicScale);
        Assert.AreEqual(10f, r.SkillLogicOffset);
        Assert.AreEqual(0.45f, r.SkillPruneFocusScale);
        Assert.AreEqual(0.55f, r.SkillSavingsFloor);
        Assert.AreEqual(4f, r.SkillXpLevelOffset);
        Assert.AreEqual(100f, r.SkillSolverNormLevel);
        Assert.AreEqual(0.5f, r.SkillSolverIslandBonus);
        Assert.AreEqual(4, r.SkillPruneMinSize);
        Assert.AreEqual(2, r.SkillIslandDropMax);
        Assert.AreEqual(0.25f, r.SkillForestGeneRange);
        Assert.AreEqual(1f, r.SkillReplicateInterval);
        Assert.AreEqual(100f, r.SkillLevelFixedScale);
        Assert.Greater(r.SkillDecayRate, 0f);
        Assert.Greater(r.SkillSweepInterval, 0f);
        Assert.Greater(r.SkillSolverInterval, 0f);
    }

    [Test]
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
    public void SystemFlagsDefaultToOnExceptMasksAndLogs()
    {
        var r = _rules;
        Assert.IsTrue(r.StressSourcesEnabled);
        Assert.IsTrue(r.SocialReliefEnabled);
        Assert.IsFalse(r.HelpLogEnabled);
        Assert.IsTrue(r.SheltersEnabled);
        Assert.IsFalse(r.MaskStressInput);
        Assert.IsFalse(r.MaskTaskSignal);
        Assert.IsTrue(r.StressContagionEnabled);
        Assert.IsTrue(r.PlayerStressEnabled);
        Assert.IsTrue(r.MateLociEnabled);
        Assert.IsTrue(r.KnowledgeEnabled);
        Assert.AreEqual(
            "stress_sources=1 social_relief=1 help_log=0 shelters=1 mask_stress_input=0 mask_task_signal=0"
            + " stress_contagion=1 player_stress=1 mate_loci=1 knowledge=1 life_levers=1 perf_columns=0",
            r.SystemFlagsLabel());
    }

    [Test]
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
    public void RulesAssetEnablesGameplaySystemsWithMasksAndDiagnosticsOff()
    {
        var asset = UnityEditor.AssetDatabase.LoadAssetAtPath<SimulationRules>("Assets/Scripts/EntitySystem/AI/SimulationRules.asset");
        Assert.IsNotNull(asset);
        Assert.IsFalse(asset.MaskStressInput, nameof(asset.MaskStressInput));
        Assert.IsFalse(asset.MaskTaskSignal, nameof(asset.MaskTaskSignal));
        Assert.IsTrue(asset.StressContagionEnabled, nameof(asset.StressContagionEnabled));
        Assert.IsTrue(asset.PlayerStressEnabled, nameof(asset.PlayerStressEnabled));
        Assert.IsTrue(asset.MateLociEnabled, nameof(asset.MateLociEnabled));
        Assert.IsTrue(asset.KnowledgeEnabled, nameof(asset.KnowledgeEnabled));
        Assert.IsFalse(ColonyDebugSettings.Active.PerfColumnsEnabled, nameof(ColonyDebugSettings.PerfColumnsEnabled));
        Assert.IsFalse(ColonyDebugSettings.Active.SimulationLogEnabled, nameof(ColonyDebugSettings.SimulationLogEnabled));
        Assert.IsFalse(ColonyDebugSettings.Active.CanvasExportEnabled, nameof(ColonyDebugSettings.CanvasExportEnabled));
    }

    [Test]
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
