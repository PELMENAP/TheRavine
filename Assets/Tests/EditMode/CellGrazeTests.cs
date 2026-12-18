using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

// Grazing on a real chunk: what leaves the cell is the fraction the rules name, the toxin is the substances that went with it.
public class CellGrazeTests
{
    private const float Toxicity = 2f;
    private SimulationRules _rules;
    private BiosphereParams _p;
    private ChemistryTable _table;
    private ChemistryView _view;
    private NativeArray<CellGene> _founder;
    private ChunkBiosphere _chunk;
    private uint _seed;

    private static void SetField(object target, string name, object value)
        => target.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);

    [SetUp]
    public void SetUp()
    {
        _rules = ScriptableObject.CreateInstance<SimulationRules>();
        var substances = _rules.BiosphereSubstances;
        for (int i = 0; i < substances.Length; i++)
        {
            substances[i].exchange = 0f;
            substances[i].reference = 0f;
        }
        substances[0].toxicity = Toxicity;
        SetField(_rules, "biosphereSubstances", substances);
        SetField(_rules, "biosphereMaxCellsPerChunk", 32);
        _seed = 1;

        _p = _rules.BuildBiosphereParams();
        _table = ChemistryTable.Build(_rules);
        _view = _table.View;
        var genes = _rules.BiosphereSpecies[0].genome;
        _founder = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Persistent);
        for (int g = 0; g < math.min(genes.Length, CellProgram.GenomeSize); g++) _founder[g] = genes[g];
        _chunk = new ChunkBiosphere(0, in _p, in _view);
        _chunk.FillLand(1);
    }

    [TearDown]
    public void TearDown()
    {
        _chunk?.Dispose();
        if (_founder.IsCreated) _founder.Dispose();
        _table?.Dispose();
        Object.DestroyImmediate(_rules);
    }

    private void Run(float dt) => _chunk.Schedule(in _view, in _p, _founder, dt, 0f, _seed++, default).Complete();

    private float EnergyTotal()
    {
        float sum = 0f;
        for (int i = 0; i < _chunk.CellCount; i++) sum += _chunk.Energy[i];
        return sum;
    }

    private float4 MassTotal()
    {
        float4 mass = _chunk.Field.ElementMass(in _view);
        for (int i = 0; i < _chunk.CellCount; i++) mass += ChemistryMath.ElementMass(in _view, _chunk.Content, i * _view.Substances);
        return mass;
    }

    [Test]
    public void AGrazeTakesTheFractionAndConservesEnergyAndElementMass()
    {
        _chunk.QueueSeed(777, 50f);
        Run(0.1f);
        Assert.AreEqual(1, _chunk.CellCount);

        int S = _view.Substances;
        _chunk.Content[0 * S + 0] = 4f;
        float energyBefore = EnergyTotal();
        float cellEnergy = _chunk.Energy[0];
        float4 massBefore = MassTotal();

        Assert.IsTrue(_chunk.QueueGraze(777, 42L));
        Run(0.1f);

        var result = _chunk.GrazeResults[0];
        Assert.AreEqual(42L, result.Critter);
        Assert.AreEqual(cellEnergy * _p.GrazeFraction, result.Energy, 1e-4f);
        Assert.AreEqual(4f * _p.GrazeFraction * Toxicity, result.Dose, 1e-4f, "the dose is the toxic substance that went with the bite");

        var s = _chunk.Sums;
        Assert.AreEqual(result.Energy, s[CellTally.Grazed], 1e-4f);
        float expected = energyBefore + s[CellTally.Seed] + s[CellTally.Soil] + s[CellTally.Yield]
                       - s[CellTally.Basal] - s[CellTally.Division] - s[CellTally.FruitCost] - s[CellTally.Death] - s[CellTally.Grazed];
        Assert.AreEqual(expected, EnergyTotal(), 1e-3f * math.max(1f, expected));

        float4 massAfter = MassTotal();
        for (int e = 0; e < 4; e++) Assert.AreEqual(massBefore[e], massAfter[e], 1e-3f * math.max(massBefore[e], 1f), $"element {e}");
    }

    [Test]
    public void AGrazeOfAnEmptyCellTakesNothing()
    {
        Assert.IsTrue(_chunk.QueueGraze(100, 7L));
        Run(0.1f);

        var result = _chunk.GrazeResults[0];
        Assert.AreEqual(7L, result.Critter);
        Assert.AreEqual(0f, result.Energy);
        Assert.AreEqual(0f, result.Dose);
    }
}
