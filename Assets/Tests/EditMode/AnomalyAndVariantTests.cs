using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Generator;

[Category("Core")]
public class AnomalyAndVariantTests
{
    private SimulationRules _rules;

    [SetUp]
    public void SetUp() => _rules = ScriptableObject.CreateInstance<SimulationRules>();

    [TearDown]
    public void TearDown() => Object.DestroyImmediate(_rules);

    [Test]
    public void AnomalyPresetsBakeTheirMetadataWithinLimits()
    {
        var vent = ScriptableObject.CreateInstance<ObjectInfo>();
        var tile = ScriptableObject.CreateInstance<TileRuleSO>();
        var preset = ScriptableObject.CreateInstance<GenerationSettingsSO>();
        try
        {
            tile.objectInfo = vent;
            tile.weight = 1;
            preset.gridSize = new Vector2Int(8, 8);
            preset._availableTiles = new System.Collections.Generic.List<TileRuleSO> { tile };
            preset.initialTile = tile;
            preset.anomalyKind = AnomalyKind.SporeRift;
            preset.anomalyStrength = 2.5f;
            preset.anomalyRadius = 26f;
            preset.anomalySecondary = 1.5f;

            using var table = StructureTable.Bake(new[] { preset }, Allocator.Temp);
            Assert.AreEqual(1, table.Count);
            Assert.AreEqual(AnomalyKind.SporeRift, table.Presets[0].AnomalyKind);
            Assert.AreEqual(2.5f, table.Presets[0].AnomalyStrength, 1e-5f);
            Assert.AreEqual(26f, table.Presets[0].AnomalyRadius, 1e-5f);
            Assert.AreEqual(1.5f, table.Presets[0].AnomalySecondary, 1e-5f);
        }
        finally
        {
            Object.DestroyImmediate(preset);
            Object.DestroyImmediate(tile);
            Object.DestroyImmediate(vent);
        }
    }

    [Test]
    public void SporeRiftElevatesMutationAndMorphogenWithoutChangingElementMass()
    {
        var p = _rules.BuildBiosphereParams();
        using var table = ChemistryTable.Build(_rules);
        var view = table.View;
        using var chunk = new ChunkBiosphere(0L, in p, in view);
        float4 massBefore = chunk.Field.ElementMass(in view);

        var anomaly = new ChunkAnomaly
        {
            Kind = AnomalyKind.SporeRift,
            WorldPos = new float2(16f, 16f),
            Radius = 26f,
            Strength = 2.5f,
            Secondary = 1.5f
        };
        BiosphereSystem.ApplySporeRift(chunk, in anomaly, in view);

        Assert.AreEqual(2.5f, chunk.MutationMul, 1e-5f);
        float4 massAfter = chunk.Field.ElementMass(in view);
        for (int e = 0; e < 4; e++) Assert.AreEqual(massBefore[e], massAfter[e], 1e-5f);
    }

    [Test]
    public void StormBaldRaisesChargeBiasOnlyInsideItsRadius()
    {
        var weather = new WeatherEvent(null, null, new WeatherRules { mapSide = 16, texelSize = 16f, airSide = 8 });
        try
        {
            Assert.IsTrue(weather.AddChargeAnomaly(new float2(100f, 100f), 40f, 0.5f));
            Assert.Greater(weather.ChargeBiasAt(new float2(100f, 100f)), 0.4f);
            Assert.AreEqual(0f, weather.ChargeBiasAt(new float2(200f, 200f)), 1e-5f);
            for (int i = 1; i < 32; i++)
                Assert.IsTrue(weather.AddChargeAnomaly(new float2(100f + i, 100f), 40f, 0.5f));
            Assert.IsFalse(weather.AddChargeAnomaly(new float2(140f, 100f), 40f, 0.5f));
            weather.ClearChargeAnomalies();
            Assert.AreEqual(0f, weather.ChargeBiasAt(new float2(100f, 100f)), 1e-5f);
            Assert.IsTrue(weather.AddChargeAnomaly(new float2(100f, 100f), 40f, 0.5f));
        }
        finally
        {
            weather.Dispose();
        }
    }

    [Test]
    public void CritterRuleVariantsParseAndApplyWithoutChangingBaseInstance()
    {
        var baseParams = _rules.BuildCritterParams();
        float baseSeed = _rules.CellSeedShare;

        Assert.IsTrue(SimulationRules.TryParseCritterVariant("Baseline", out var v0));
        Assert.IsTrue(SimulationRules.TryParseCritterVariant("HighCognitionCost", out var v1));
        Assert.IsTrue(SimulationRules.TryParseCritterVariant("SymbioticCoEvolution", out var v2));
        Assert.IsFalse(SimulationRules.TryParseCritterVariant("Unknown", out _));

        var copyHigh = Object.Instantiate(_rules);
        var copySym = Object.Instantiate(_rules);
        try
        {
            copyHigh.ApplyCritterVariant(v0);
            Assert.AreEqual(baseParams.SpeedUpkeep, copyHigh.BuildCritterParams().SpeedUpkeep, 1e-5f);

            copyHigh.ApplyCritterVariant(v1);
            var hp = copyHigh.BuildCritterParams();
            Assert.Greater(hp.SpeedUpkeep, baseParams.SpeedUpkeep);
            Assert.Greater(hp.ImmuneUpkeep, baseParams.ImmuneUpkeep);
            Assert.Greater(hp.LegMaxCells, baseParams.LegMaxCells);

            copySym.ApplyCritterVariant(v2);
            var sp = copySym.BuildCritterParams();
            Assert.Greater(sp.ViralCross, baseParams.ViralCross);
            Assert.Greater(copySym.CellSeedShare, baseSeed);

            Assert.AreEqual(baseParams.SpeedUpkeep, _rules.BuildCritterParams().SpeedUpkeep, 1e-5f);
        }
        finally
        {
            Object.DestroyImmediate(copyHigh);
            Object.DestroyImmediate(copySym);
        }
    }

    [Test]
    public void BiosphereRuleVariantsParseAndApplyWithoutChangingBaseInstance()
    {
        var baseParams = _rules.BuildBiosphereParams();
        float basePull = _rules.BiosphereCellTypes[2].bondPull;

        Assert.IsTrue(SimulationRules.TryParseBiosphereVariant("SolitarySporers", out var b0));
        Assert.IsTrue(SimulationRules.TryParseBiosphereVariant("MycelialWeb", out var b1));
        Assert.IsTrue(SimulationRules.TryParseBiosphereVariant("ChemicalCompetitors", out var b2));
        Assert.IsFalse(SimulationRules.TryParseBiosphereVariant("Unknown", out _));

        var c0 = Object.Instantiate(_rules);
        var c1 = Object.Instantiate(_rules);
        var c2 = Object.Instantiate(_rules);
        try
        {
            c0.ApplyBiosphereVariant(b0);
            Assert.Greater(c0.BuildBiosphereParams().AdhesionCost, baseParams.AdhesionCost);
            Assert.Greater(c0.BuildBiosphereParams().SporeMaxCells, baseParams.SporeMaxCells);

            c1.ApplyBiosphereVariant(b1);
            Assert.Less(c1.BuildBiosphereParams().AdhesionCost, baseParams.AdhesionCost);
            Assert.Greater(c1.BiosphereCellTypes[2].bondPull, basePull);

            c2.ApplyBiosphereVariant(b2);
            Assert.Less(c2.BuildBiosphereParams().MorphogenCost, baseParams.MorphogenCost);
            Assert.Greater(c2.BuildBiosphereParams().ExcretionRate, baseParams.ExcretionRate);

            Assert.AreEqual(baseParams.AdhesionCost, _rules.BuildBiosphereParams().AdhesionCost, 1e-5f);
            Assert.AreEqual(basePull, _rules.BiosphereCellTypes[2].bondPull, 1e-5f);
        }
        finally
        {
            Object.DestroyImmediate(c0);
            Object.DestroyImmediate(c1);
            Object.DestroyImmediate(c2);
        }
    }
}
