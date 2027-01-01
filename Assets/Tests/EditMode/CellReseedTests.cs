using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;
using TheRavine.Extensions;

[Category("Core")]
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

        _p.ReseedRareBias = 0.05f;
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
    public void DivisionMutatesOnlyTheChildAndInheritsCurrentValues()
    {
        Assert.AreEqual(64, Unity.Collections.LowLevel.Unsafe.UnsafeUtility.SizeOf<GeneParameters>() * CellProgram.GenomeSize);
        _p.MutationChance = 1f;
        _p.DivideEnergy = 7f;
        _founder[0] = new CellGene { sensor = GeneSensor.Always, action = GeneAction.Divide, threshold = 0.1f, rate = 2f };
        _chunk.QueueSeed(32 * 64 + 32, 9f);
        Run();
        Assert.AreEqual(2, _chunk.CellCount);
        CellGene child = _chunk.GeneAt(1, 0);
        Assert.AreNotEqual(_founder[0].threshold, child.threshold);
        Assert.AreNotEqual(_founder[0].rate, child.rate);
        Assert.AreEqual(_founder[0], _chunk.GeneAt(0, 0));
        Assert.AreEqual(_chunk.ProgramOffsets[0], _chunk.ProgramOffsets[1]);

        _chunk.Energy[0] = 9f;
        Run();
        Assert.AreEqual(3, _chunk.CellCount);
        Assert.AreNotEqual(child.rate, _chunk.GeneAt(2, 0).rate);
        Assert.AreEqual(child, _chunk.GeneAt(1, 0));
        _p.MutationChance = 0f;
        _chunk.Energy[1] = 9f;
        Run();
        Assert.AreEqual(4, _chunk.CellCount);
        for (int g = 0; g < CellProgram.GenomeSize; g++)
            Assert.AreEqual(_chunk.GeneAt(1, g), _chunk.GeneAt(3, g));
    }

    [Test]
    public void ExactExtinctionReusesBothBuffersAcrossReseeds()
    {
        Run();
        Assert.IsFalse(_chunk.Field.HasSpatialBuffers);
        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 1f, false, _weights, _energies, 4));
        Run();
        var first = _chunk.Field.Current;
        var second = _chunk.Field.Spare;
        for (int i = 0; i < 16; i++)
        {
            _chunk.KillMask = 0xffu;
            Run();
            Assert.AreEqual(0, _chunk.CellCount);
            Assert.IsTrue(_chunk.Field.IsUniform);
            Assert.IsTrue(_chunk.Field.HasSpatialBuffers);
            Run();
            Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 1f, false, _weights, _energies, 4));
            Run();
            Assert.AreEqual(1, _chunk.CellCount);
            Assert.IsFalse(_chunk.Field.IsUniform);
            var current = _chunk.Field.Current;
            Assert.IsTrue(first.Equals(current) || second.Equals(current));
        }
    }

    [Test]
    public void ExtinctionKeepsAGradientAndRecolonizationUsesIt()
    {
        _chunk.QueueSeed(0, 3f);
        Run();
        _chunk.Content[0] = 2f;
        _chunk.KillMask = 1u;
        Run();
        Assert.AreEqual(0, _chunk.CellCount);
        Assert.IsFalse(_chunk.Field.IsUniform);
        float atDeath = _chunk.Field.Current[0];
        Run(0.5f);
        Assert.Less(_chunk.Field.Current[0], atDeath);
        Assert.Greater(_chunk.Field.Current[_view.Channels], 0f);
        Assert.AreEqual(2f, _chunk.Field.SubstanceTotal(0), 1e-4f);
        _chunk.QueueSeed(0, 3f);
        Run();
        Assert.Greater(_chunk.Content[0], 0f);
    }

    [Test]
    public void CarriedProgramsGrowBeyondTheSpeciesTableAndStayIndependentOfTags()
    {
        _chunk.QueueSeed(100, 3f, 0);
        Run();
        var genes = new CellGene[CellProgram.GenomeSize];
        for (int i = 0; i < 12; i++)
        {
            genes[7] = new CellGene { sensor = GeneSensor.Timer, action = GeneAction.SetType, arg = i, threshold = 100f };
            Assert.IsTrue(_chunk.QueueCarriedSeed(200 + i, 3f, 0, genes, 0));
        }
        genes[7].rate = 3f;
        _chunk.QueueCarriedSeed(300, 3f, 2, genes, 0);
        Run();
        Assert.AreEqual(14, _chunk.CellCount);
        Assert.AreEqual(_founder[0], _chunk.GeneAt(0, 0));
        for (int i = 0; i < 12; i++) Assert.AreEqual(i, _chunk.GeneAt(i + 1, 7).arg);
        Assert.AreEqual(_chunk.ProgramOffsets[12], _chunk.ProgramOffsets[13]);
        Assert.AreEqual(0f, _chunk.GeneAt(12, 7).rate);
        Assert.AreEqual(3f, _chunk.GeneAt(13, 7).rate);
        Assert.AreEqual(2, _chunk.Species[13]);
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
