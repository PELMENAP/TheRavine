using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;

public class CellReseedTests
{
    private SimulationRules _rules;
    private BiosphereParams _p;
    private ChemistryTable _table;
    private ChemistryView _view;
    private NativeArray<CellGene> _founder;
    private ChunkBiosphere _chunk;
    private readonly float[] _weights = { 1f, 1f, 1f, 1f, 0f, 0f, 0f, 0f };
    private readonly float[] _energies = { 3f, 3f, 3f, 3f, 3f, 3f, 3f, 3f };
    private uint _seed = 1;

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
        SetField(_rules, "biosphereSubstances", substances);
        SetField(_rules, "biosphereMaxCellsPerChunk", 64);
        SetField(_rules, "biosphereReseedRate", 1f);
        _p = _rules.BuildBiosphereParams();
        _table = ChemistryTable.Build(_rules);
        _view = _table.View;
        _founder = new NativeArray<CellGene>(4 * CellProgram.GenomeSize, Allocator.Persistent);
        for (int k = 0; k < 4; k++) _founder[k * CellProgram.GenomeSize] = new CellGene { sensor = GeneSensor.Always, compare = GeneCompare.Below, action = GeneAction.None };
        _chunk = new ChunkBiosphere(Position2Int.Pack(1, 2), in _p, in _view);
        _chunk.FillLand(1);
    }

    [TearDown]
    public void TearDown()
    {
        _chunk.Dispose();
        _founder.Dispose();
        _table.Dispose();
        Object.DestroyImmediate(_rules);
    }

    private void Run(float dt = 0.01f)
        => _chunk.Schedule(in _view, in _p, _founder, dt, 0f, _seed++, default).Complete();

    [Test]
    public void RareSpeciesWeighMoreThanCommonOnes()
    {
        var output = new float[8];
        CellReseeder.EffectiveWeights(_weights, new[] { 1000, 0, 5, 0, 0, 0, 0, 0 }, 4, 0.05f, output);

        Assert.AreEqual(1f, output[1], 1e-6f);
        Assert.AreEqual(1f, output[3], 1e-6f);
        Assert.Less(output[0], 0.05f);
        Assert.Less(output[2], output[1]);
        Assert.AreEqual(0f, output[4]);
    }

    [Test]
    public void ReseedSpendsTheBudgetAndDoesNotBurst()
    {
        float[] w = _weights;
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 0.4f, false, w, _energies, 4));
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 0.4f, false, w, _energies, 4));
        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 0.4f, false, w, _energies, 4));
        Assert.AreEqual(1, _chunk.SeedCount);

        _chunk.SeedCount = 0;
        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 600f, false, w, _energies, 4));
        Assert.AreEqual(1, _chunk.SeedCount);
        Assert.LessOrEqual(_chunk.ReseedBudget, 1f);
    }

    [Test]
    public void ReseedStaysInsideTheDataLimits()
    {
        _chunk.FillLand(0);
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 5f, false, _weights, _energies, 4));

        _chunk.FillLand(1);
        var zero = new float[8];
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 5f, false, zero, _energies, 4));

        var counters = _chunk.Counters;
        counters[CellTally.Count] = _p.ReseedMaxCells;
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 5f, false, _weights, _energies, 4));
        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 0f, true, _weights, _energies, 4));
    }

    [Test]
    public void AbsentSpeciesComeBackThroughReseeding()
    {
        var picked = new HashSet<int>();
        var effective = new float[8];
        var totals = new[] { 500, 0, 0, 0, 0, 0, 0, 0 };
        int fromCommon = 0, all = 0;

        for (int round = 0; round < 80; round++)
        {
            CellReseeder.EffectiveWeights(_weights, totals, 4, _p.ReseedRareBias, effective);
            CellReseeder.Reseed(_chunk, in _p, 3f, false, effective, _energies, 4);
            for (int i = 0; i < _chunk.SeedCount; i++)
            {
                int s = _chunk.Seeds[i].Species;
                picked.Add(s);
                all++;
                if (s == 0) fromCommon++;
            }
            _chunk.SeedCount = 0;
        }

        Assert.IsTrue(picked.Contains(1) && picked.Contains(2) && picked.Contains(3));
        Assert.Less(fromCommon, all / 5);
    }

    [Test]
    public void ReseededCellsAppearAfterTheJobAndKeepTheirSpecies()
    {
        _chunk.QueueSeed(10, 3f, 2);
        _chunk.QueueSeed(500, 3f, 3);
        Run();

        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(1, _chunk.SpeciesCells(2));
        Assert.AreEqual(1, _chunk.SpeciesCells(3));
    }

    [Test]
    public void KillMaskRemovesOnlyThoseSpeciesAndKeepsTheAccountsClosed()
    {
        for (int k = 0; k < 4; k++)
        {
            _chunk.QueueSeed(100 + k * 10, 4f, k);
            _chunk.QueueSeed(101 + k * 10, 4f, k);
        }
        Run();
        Assert.AreEqual(8, _chunk.CellCount);

        var content = _chunk.Content;
        for (int i = 0; i < 8 * _view.Substances; i++) content[i] = 0.5f;
        float4 massBefore = _chunk.Field.ElementMass(in _view);
        for (int i = 0; i < 8; i++) massBefore += ChemistryMath.ElementMass(in _view, content, i * _view.Substances);
        float energyOfKilled = 0f;
        for (int i = 0; i < 8; i++) if (_chunk.Species[i] == 1) energyOfKilled += _chunk.Energy[i];

        _chunk.KillMask = 1u << 1;
        Run(0.001f);

        Assert.AreEqual(6, _chunk.CellCount);
        Assert.AreEqual(0, _chunk.SpeciesCells(1));
        Assert.AreEqual(2, _chunk.SpeciesCells(0));
        Assert.AreEqual(2, _chunk.SpeciesCells(2));
        Assert.AreEqual(2, _chunk.SpeciesCells(3));
        Assert.AreEqual(2, _chunk.Deaths);
        Assert.AreEqual(energyOfKilled, _chunk.Sums[CellTally.Death], 0.05f);
        Assert.AreEqual(0u, _chunk.KillMask);

        float4 massAfter = _chunk.Field.ElementMass(in _view);
        for (int i = 0; i < _chunk.CellCount; i++) massAfter += ChemistryMath.ElementMass(in _view, content, i * _view.Substances);
        for (int e = 0; e < 4; e++) Assert.AreEqual(massBefore[e], massAfter[e], 1e-3f * math.max(massBefore[e], 1f));

        var pos = _chunk.Pos;
        var occupancy = _chunk.Occupancy;
        for (int i = 0; i < _chunk.CellCount; i++) Assert.AreEqual(i + 1, occupancy[pos[i]]);
    }

    [Test]
    public void KillingEverythingEmptiesTheChunk()
    {
        for (int k = 0; k < 4; k++) _chunk.QueueSeed(100 + k * 10, 4f, k);
        Run();

        _chunk.KillMask = 0xFFu;
        Run(0.001f);

        Assert.AreEqual(0, _chunk.CellCount);
        for (int c = 0; c < CellTickJob.ChunkCells; c++) Assert.AreEqual(0, _chunk.Occupancy[c]);
    }

    [Test]
    public void WorldSeedingLandsInTheOwnChunkOnLandOnly()
    {
        float bx = 1 * 128f, bz = 2 * 128f;
        Assert.IsTrue(_chunk.TryQueueWorld(bx + 10f, bz + 10f, 1, 3f));
        Assert.AreEqual(1, _chunk.SeedCount);
        Assert.AreEqual((5) * CellTickJob.ChunkSide + 5, _chunk.Seeds[0].Pos);
        Assert.AreEqual(1, _chunk.Seeds[0].Species);

        Assert.IsFalse(_chunk.TryQueueWorld(bx - 1f, bz + 10f, 1, 3f));
        Assert.IsFalse(_chunk.TryQueueWorld(bx + 129f, bz + 10f, 1, 3f));
        Assert.IsFalse(_chunk.TryQueueWorld(bx + 10f, bz + 200f, 1, 3f));

        _chunk.FillLand(0);
        Assert.IsFalse(_chunk.TryQueueWorld(bx + 20f, bz + 20f, 1, 3f));
    }
}
