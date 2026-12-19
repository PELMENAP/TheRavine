using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

public class CellTests
{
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
        SetField(_rules, "biosphereSubstances", substances);
        SetField(_rules, "biosphereMaxCellsPerChunk", 32);
        SetField(_rules, "biosphereFoundersPerChunk", 16);
        _seed = 1;
    }

    [TearDown]
    public void TearDown()
    {
        _chunk?.Dispose();
        if (_founder.IsCreated) _founder.Dispose();
        _table?.Dispose();
        Object.DestroyImmediate(_rules);
    }

    private void Build(params CellGene[] genes)
    {
        if (genes.Length > 0) BuildSingle(genes);
        else
        {
            var species = _rules.BiosphereSpecies;
            var genomes = new CellGene[species.Length][];
            for (int k = 0; k < species.Length; k++) genomes[k] = species[k].genome;
            BuildSpecies(genomes);
        }
    }

    private void BuildSpecies(params CellGene[][] genomes)
    {
        _p = _rules.BuildBiosphereParams();
        _table = ChemistryTable.Build(_rules);
        _view = _table.View;
        _founder = new NativeArray<CellGene>(genomes.Length * CellProgram.GenomeSize, Allocator.Persistent);
        for (int k = 0; k < genomes.Length; k++)
            for (int g = 0; g < math.min(genomes[k].Length, CellProgram.GenomeSize); g++)
                _founder[k * CellProgram.GenomeSize + g] = genomes[k][g];
        _chunk = new ChunkBiosphere(0, in _p, in _view);
        _chunk.FillLand(1);
    }

    private void BuildSingle(CellGene[] single) => BuildSpecies(new[] { single });

    private void Run(float dt, float soil = 0f)
    {
        _chunk.Schedule(in _view, in _p, _founder, dt, soil, _seed++, default).Complete();
    }

    private float EnergyTotal()
    {
        float sum = 0f;
        var energy = _chunk.Energy;
        for (int i = 0; i < _chunk.CellCount; i++) sum += energy[i];
        return sum;
    }

    private float4 MassTotal()
    {
        float4 mass = _chunk.Field.ElementMass(in _view);
        var content = _chunk.Content;
        for (int i = 0; i < _chunk.CellCount; i++)
            mass += ChemistryMath.ElementMass(in _view, content, i * _view.Substances);
        return mass;
    }

    private void AssertEnergyBalanced(float before)
    {
        var s = _chunk.Sums;
        float expected = before + s[CellTally.Seed] + s[CellTally.Soil] + s[CellTally.Yield]
                       - s[CellTally.Basal] - s[CellTally.Division] - s[CellTally.FruitCost] - s[CellTally.Death];
        Assert.AreEqual(expected, EnergyTotal(), 1e-3f * math.max(1f, expected));
    }

    private void AssertMassConserved(float4 before)
    {
        float4 after = MassTotal();
        for (int e = 0; e < 4; e++) Assert.AreEqual(before[e], after[e], 1e-3f * math.max(before[e], 1f), $"element {e}");
    }

    private void AssertOccupancyConsistent()
    {
        int count = _chunk.CellCount;
        var pos = _chunk.Pos;
        var occupancy = _chunk.Occupancy;
        int occupied = 0;
        for (int c = 0; c < occupancy.Length; c++) if (occupancy[c] != 0) occupied++;
        Assert.AreEqual(count, occupied);
        for (int i = 0; i < count; i++) Assert.AreEqual(i + 1, occupancy[pos[i]]);
    }

    private static NativeArray<CellGene> Genes(params CellGene[] genes)
    {
        var a = new NativeArray<CellGene>(CellProgram.GenomeSize, Allocator.Temp);
        for (int i = 0; i < genes.Length; i++) a[i] = genes[i];
        return a;
    }

    private static CellGene Gene(GeneSensor sensor, GeneCompare compare, float threshold, GeneAction action, int arg = 0, float rate = 0f)
        => new CellGene { sensor = sensor, compare = compare, threshold = threshold, action = action, arg = arg, rate = rate };

    [Test]
    public void GenomeStepIsDeterministicForTheSameInputState()
    {
        var genes = Genes(
            Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Produce, 0, 0.3f),
            Gene(GeneSensor.Morphogen0, GeneCompare.Below, 0.8f, GeneAction.SetType, 1),
            Gene(GeneSensor.Morphogen0, GeneCompare.Above, 2f, GeneAction.SetType, 2),
            Gene(GeneSensor.Timer, GeneCompare.Above, 30f, GeneAction.Divide));
        var sense = new CellSense { Morphogen = new float4(3f, 0f, 0f, 0f), Energy = 0.5f, Timer = 40f };

        CellDecision a = CellProgram.Step(genes, 0, in sense, 2, 3);
        CellDecision b = CellProgram.Step(genes, 0, in sense, 2, 3);

        Assert.AreEqual(a.Type, b.Type);
        Assert.AreEqual(a.Divide, b.Divide);
        Assert.AreEqual(a.Apoptosis, b.Apoptosis);
        Assert.IsTrue(math.all(a.Produce == b.Produce));
        Assert.AreEqual(2, a.Type);
        Assert.IsTrue(a.Divide);
        Assert.IsFalse(a.Apoptosis);
        Assert.AreEqual(0.3f, a.Produce.x, 1e-6f);
        genes.Dispose();
    }

    [Test]
    public void CellTypeIsAFunctionOfTheMorphogenStateAndIsNotLatched()
    {
        var genes = Genes(
            Gene(GeneSensor.Morphogen0, GeneCompare.Below, 0.8f, GeneAction.SetType, 1),
            Gene(GeneSensor.Morphogen0, GeneCompare.Above, 2f, GeneAction.SetType, 2));

        var low  = new CellSense { Morphogen = new float4(0.1f, 0f, 0f, 0f) };
        var mid  = new CellSense { Morphogen = new float4(1.2f, 0f, 0f, 0f) };
        var high = new CellSense { Morphogen = new float4(3f, 0f, 0f, 0f) };

        Assert.AreEqual(1, CellProgram.Step(genes, 0, in low, 2, 3).Type);
        Assert.AreEqual(0, CellProgram.Step(genes, 0, in mid, 2, 3).Type);
        Assert.AreEqual(2, CellProgram.Step(genes, 0, in high, 2, 3).Type);
        Assert.AreEqual(1, CellProgram.Step(genes, 0, in low, 2, 3).Type);
        genes.Dispose();
    }

    [Test]
    public void ActionsWithOutOfRangeArgumentsAreIgnored()
    {
        var genes = Genes(
            Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Produce, 3, 1f),
            Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.SetType, 7));
        var sense = default(CellSense);

        CellDecision d = CellProgram.Step(genes, 0, in sense, 2, 3);

        Assert.AreEqual(0, d.Type);
        Assert.IsTrue(math.all(d.Produce == float4.zero));
        genes.Dispose();
    }

    [Test]
    public void CellWithZeroEnergyIsRemovedAndItsSubstancesReturnToTheField()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        _chunk.QueueSeed(100, 5f);
        Run(0.01f);
        Assert.AreEqual(1, _chunk.CellCount);

        int substances = _view.Substances;
        var energy = _chunk.Energy;
        var content = _chunk.Content;
        energy[0] = 0f;
        content[0] = 1f;
        content[1] = 1f;
        content[4] = 1f;
        float4 before = MassTotal();
        Assert.Greater(before.x + before.y + before.z + before.w, 0f);

        Run(0.01f);

        Assert.AreEqual(0, _chunk.CellCount);
        Assert.AreEqual(1, _chunk.Deaths);
        Assert.AreEqual(0, _chunk.Occupancy[100]);
        AssertMassConserved(before);
        var field = _chunk.Field.Current;
        float inField = 0f;
        for (int c = 0; c < _chunk.Field.CellCount; c++) for (int s = 0; s < substances; s++) inField += field[c * _chunk.Field.Channels + s];
        Assert.Greater(inField, 0f);
    }

    [Test]
    public void RemovalKeepsThePopulationDenseAndOccupancyConsistent()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        for (int k = 0; k < 5; k++) _chunk.QueueSeed(200 + k * 7, 5f);
        Run(0.01f);
        Assert.AreEqual(5, _chunk.CellCount);

        var energy = _chunk.Energy;
        energy[1] = 0f;
        energy[3] = 0f;
        Run(0.01f);

        Assert.AreEqual(3, _chunk.CellCount);
        AssertOccupancyConsistent();
    }

    [Test]
    public void DivisionSplitsContentAndEnergyAndBooksTheCost()
    {
        Build(Gene(GeneSensor.Timer, GeneCompare.Above, 30f, GeneAction.Divide));
        _chunk.QueueSeed(500, 6f);
        Run(0.01f);
        Assert.AreEqual(1, _chunk.CellCount);

        var content = _chunk.Content;
        content[3] = 1f;
        content[2] = 0.5f;
        float4 massBefore = MassTotal();
        float energyBefore = EnergyTotal();

        Run(40f);

        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(1, _chunk.Births);
        Assert.AreEqual(_p.DivideCost, _chunk.Sums[CellTally.Division], 1e-5f);
        AssertEnergyBalanced(energyBefore);
        AssertMassConserved(massBefore);
        AssertOccupancyConsistent();
    }

    [Test]
    public void ARunWithSeveralCellsConservesElementsAndBalancesTheEnergyAccounts()
    {
        Build();
        var rng = new System.Random(5);
        int substances = _view.Substances;

        var field = _chunk.Field.Current;
        for (int i = 0; i < field.Length; i++) field[i] = (float)rng.NextDouble() * 2f;

        for (int k = 0; k < 16; k++) _chunk.QueueSeed(k * 129 % CellTickJob.ChunkCells, 1f + (float)rng.NextDouble() * 6f);
        Run(0.01f, 0f);
        var content = _chunk.Content;
        for (int i = 0; i < _chunk.CellCount * substances; i++) content[i] = (float)rng.NextDouble();

        for (int step = 0; step < 80; step++)
        {
            float4 massBefore = MassTotal();
            float energyBefore = EnergyTotal();
            Run(0.5f, 2f);

            Assert.LessOrEqual(_chunk.CellCount, 32);
            AssertEnergyBalanced(energyBefore);
            AssertMassConserved(massBefore);
            AssertOccupancyConsistent();
            var all = _chunk.Field.Current;
            for (int i = 0; i < all.Length; i++) Assert.GreaterOrEqual(all[i], 0f);
        }
    }

    [Test]
    public void FruitTypeCellPaysEnergyAndEmitsAFruitRequest()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.SetType, 2));
        _chunk.QueueSeed(777, 9f);
        Run(25f);

        var type = _rules.BiosphereCellTypes[2];
        Assert.AreEqual(1, _chunk.FruitCount);
        Assert.AreEqual(777, _chunk.Fruit[0].Pos);
        Assert.AreEqual(type.fruitEnergy, _chunk.Fruit[0].Energy, 1e-5f);
        Assert.AreEqual(type.fruitEnergy, _chunk.Sums[CellTally.FruitCost], 1e-5f);
        Assert.AreEqual(2, _chunk.Type[0]);
    }

    [Test]
    public void ACellWithoutEnoughEnergyDoesNotFruit()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.SetType, 2));
        _chunk.QueueSeed(777, 3f);
        Run(25f);

        Assert.AreEqual(1, _chunk.CellCount);
        Assert.AreEqual(0, _chunk.FruitCount);
    }

    [Test]
    public void DefaultSpeciesAreDistinctWeightedAndFitTheGenomeSize()
    {
        var species = _rules.BiosphereSpecies;
        Assert.GreaterOrEqual(species.Length, 3);
        Assert.LessOrEqual(species.Length, CellProgram.MaxSpecies);

        for (int a = 0; a < species.Length; a++)
        {
            Assert.Greater(species[a].weight, 0f, species[a].name);
            Assert.Greater(species[a].founderEnergy, 0f, species[a].name);
            Assert.LessOrEqual(species[a].genome.Length, CellProgram.GenomeSize, species[a].name);
            for (int b = a + 1; b < species.Length; b++) Assert.AreNotEqual(species[a].name, species[b].name);
        }

        bool differ = false;
        var g0 = species[0].genome;
        var g1 = species[1].genome;
        differ |= g0.Length != g1.Length;
        for (int i = 0; !differ && i < g0.Length; i++)
            differ |= g0[i].action != g1[i].action || g0[i].sensor != g1[i].sensor || g0[i].threshold != g1[i].threshold || g0[i].rate != g1[i].rate;
        Assert.IsTrue(differ);
    }

    [Test]
    public void SpeciesPickFollowsTheWeights()
    {
        var weights = new[] { 1f, 0f, 3f, 0f, 0f, 0f, 0f, 0f };
        Assert.AreEqual(0, BiosphereSystem.PickSpecies(weights, 4, 0f));
        Assert.AreEqual(0, BiosphereSystem.PickSpecies(weights, 4, 0.2f));
        Assert.AreEqual(2, BiosphereSystem.PickSpecies(weights, 4, 0.3f));
        Assert.AreEqual(2, BiosphereSystem.PickSpecies(weights, 4, 1f));
        Assert.AreEqual(0, BiosphereSystem.PickSpecies(new float[8], 4, 0.5f));

        var counts = new int[4];
        var rng = new System.Random(3);
        for (int i = 0; i < 4000; i++) counts[BiosphereSystem.PickSpecies(weights, 4, (float)rng.NextDouble())]++;
        Assert.AreEqual(0, counts[1]);
        Assert.AreEqual(0, counts[3]);
        Assert.Greater(counts[2], counts[0] * 2);
    }

    [Test]
    public void SeededSpeciesCarryTheirOwnGenome()
    {
        var a = new[] { Gene(GeneSensor.Timer, GeneCompare.Above, 30f, GeneAction.Divide) };
        var b = new[] { Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Produce, 1, 0.4f) };
        BuildSpecies(a, b);
        _chunk.QueueSeed(10, 5f, 0);
        _chunk.QueueSeed(20, 5f, 1);
        Run(0.01f);

        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(GeneAction.Divide, _chunk.GeneAt(0, 0).action);
        Assert.AreEqual(GeneAction.Produce, _chunk.GeneAt(1, 0).action);
        Assert.AreNotEqual(_chunk.ProgramOffsets[0], _chunk.ProgramOffsets[1]);
        Assert.AreEqual(0, _chunk.Species[0]);
        Assert.AreEqual(1, _chunk.Species[1]);
        Assert.AreEqual(1, _chunk.SpeciesCells(0));
        Assert.AreEqual(1, _chunk.SpeciesCells(1));
        _chunk.KillMask = 1u;
        Run(0.01f);
        Assert.AreEqual(b[0], _chunk.GeneAt(0, 0));
        Assert.AreEqual(1, _chunk.Species[0]);
    }

    [Test]
    public void SpeciesTagIsInheritedByDivision()
    {
        var idle = new[] { Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None) };
        var divider = new[] { Gene(GeneSensor.Timer, GeneCompare.Above, 30f, GeneAction.Divide) };
        BuildSpecies(idle, divider);
        _chunk.QueueSeed(500, 6f, 1);
        Run(0.01f);
        Run(40f);

        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(1, _chunk.Species[0]);
        Assert.AreEqual(1, _chunk.Species[1]);
        Assert.AreEqual(2, _chunk.SpeciesCells(1));
        Assert.AreEqual(0, _chunk.SpeciesCells(0));
    }

    [Test]
    public void SpeciesTagFollowsItsCellThroughSwapBackRemoval()
    {
        var idle = new[] { Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None) };
        BuildSpecies(idle, idle, idle);
        _chunk.QueueSeed(100, 5f, 0);
        _chunk.QueueSeed(200, 5f, 1);
        _chunk.QueueSeed(300, 5f, 2);
        Run(0.01f);

        Assert.AreEqual(_chunk.ProgramOffsets[0], _chunk.ProgramOffsets[2]);
        var energy = _chunk.Energy;
        energy[0] = 0f;
        Run(0.01f);

        Assert.AreEqual(2, _chunk.CellCount);
        for (int i = 0; i < 2; i++)
        {
            int expected = _chunk.Pos[i] == 200 ? 1 : 2;
            Assert.AreEqual(expected, _chunk.Species[i]);
        }
        Assert.AreEqual(0, _chunk.SpeciesCells(0));
        Assert.AreEqual(1, _chunk.SpeciesCells(1));
        Assert.AreEqual(1, _chunk.SpeciesCells(2));
        AssertOccupancyConsistent();
    }

    [Test]
    public void FoodIndexWithoutAMapRefusesFruit()
    {
        var index = new ChunkFoodIndex(null, null);
        Assert.IsFalse(index.TryAddFruit(0L, 0, 2, 100, out float nutrition));
        Assert.AreEqual(0f, nutrition);
        Assert.AreEqual(0, index.FruitCount);
        Assert.AreEqual(0f, index.DrawSoil(0L, 5f));
    }

    [Test]
    public void SchedulingTheChunkTickAllocatesNothing()
    {
        Build();
        for (int k = 0; k < 8; k++) _chunk.QueueSeed(k * 131, 4f);
        Run(0.5f);

        AllocationAssert.Zero(() => Run(0.5f, 1f), 32, "ChunkBiosphere.Schedule");
    }

    [Test]
    public void FieldSideValidationEnforcesPowerOfTwoInRange()
    {
        foreach (int invalid in new[] { 0, -4, 3, 5, 6, 7, 12, 128 })
        {
            SetField(_rules, "biosphereFieldSide", invalid);
            typeof(SimulationRules).GetMethod("OnValidate", BindingFlags.NonPublic | BindingFlags.Instance)?.Invoke(_rules, null);
            var p = _rules.BuildBiosphereParams();
            Assert.GreaterOrEqual(p.FieldSide, 1);
            Assert.LessOrEqual(p.FieldSide, CellTickJob.ChunkSide);
            Assert.AreEqual(0, p.FieldSide & (p.FieldSide - 1), $"invalid input {invalid} produced {p.FieldSide}");
        }

        using var table = ChemistryTable.Build(_rules);
        ChemistryView view = table.View;
        foreach (int bad in new[] { 0, -1, 3, 6, 12, CellTickJob.ChunkSide * 2 })
        {
            var badParams = _rules.BuildBiosphereParams();
            badParams.FieldSide = bad;
            Assert.Throws<System.ArgumentOutOfRangeException>(() => new ChunkBiosphere(0L, in badParams, in view), $"FieldSide={bad}");
        }
    }

    [Test]
    public void MassAccumulationCanBeSkippedWithoutBreakingCountsOrEnergy()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        _chunk.QueueSeed(100, 4f, 0);
        _chunk.QueueSeed(200, 6f, 0);
        float4 massBefore = MassTotal();

        _chunk.Schedule(in _view, in _p, _founder, 0.2f, 0f, _seed++, default, computeMass: false).Complete();

        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(2, _chunk.SpeciesCells(0));
        Assert.AreEqual(EnergyTotal(), _chunk.Sums[CellTally.Energy], 1e-4f);
        for (int e = 0; e < 4; e++) Assert.AreEqual(0f, _chunk.Sums[CellTally.Mass + e]);

        _chunk.Schedule(in _view, in _p, _founder, 0.2f, 0f, _seed++, default, computeMass: true).Complete();
        AssertMassConserved(massBefore);
        float4 reported = new float4(_chunk.Sums[CellTally.Mass], _chunk.Sums[CellTally.Mass + 1], _chunk.Sums[CellTally.Mass + 2], _chunk.Sums[CellTally.Mass + 3]);
        float4 actual = MassTotal();
        for (int e = 0; e < 4; e++) Assert.AreEqual(actual[e], reported[e], 1e-3f * math.max(1f, actual[e]), $"element {e}");
    }
}
