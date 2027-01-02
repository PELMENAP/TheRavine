using System.Reflection;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.EntitySystem.Biosphere;

[Category("Core")]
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
                       - s[CellTally.Basal] - s[CellTally.Division] - s[CellTally.FruitCost] - s[CellTally.Death] - s[CellTally.Emigrated];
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
    public void SelectionIgnoresStorageOrderAndRestoresResources()
    {
        BuildSingle(new CellGene[CellProgram.GenomeSize]);
        _p.Selection = true;
        _p.SoilUptake = 10f;
        _p.UptakeRate = 1f;
        _p.BasalDrain = 0f;
        _p.EnergyMax = 50f;
        using var reverse = new ChunkBiosphere(0, in _p, in _view);
        reverse.FillLand(1);
        _chunk.QueueSeed(1, 4f);
        _chunk.QueueSeed(2, 8f);
        reverse.QueueSeed(2, 8f);
        reverse.QueueSeed(1, 4f);
        _chunk.Detritus[0] = reverse.Detritus[0] = 4f;
        reverse.Schedule(in _view, in _p, _founder, 1f, 1f, _seed, default).Complete();
        Run(1f, 1f);
        for (int i = 1; i <= 2; i++)
            Assert.AreEqual(reverse.Energy[reverse.Occupancy[i] - 1], _chunk.Energy[_chunk.Occupancy[i] - 1], 1e-5f);
        _chunk.Detritus[0] += 3f;
        Run(0.01f);
        byte[] record = _chunk.CaptureCells();
        using var restored = new ChunkBiosphere(0, in _p, in _view);
        restored.RestoreCells(record, 1, _view.Types.Length);
        Assert.AreEqual(_chunk.EnergyStock, restored.EnergyStock, 1e-4f);
        Assert.AreEqual(_chunk.Lineage[0], restored.Lineage[0]);
        Assert.AreEqual(_chunk.Detritus[0], restored.Detritus[0]);
        Assert.AreEqual(_chunk.GeneAt(0, 0).rate, restored.GeneAt(0, 0).rate);
    }

    [Test]
    public void StarvedStructureBecomesLocalDetritusOnce()
    {
        BuildSingle(new CellGene[CellProgram.GenomeSize]);
        _p.Selection = true;
        _p.StructureShare = 0.25f;
        _p.BasalDrain = 100f;
        _p.SoilUptake = 0f;
        _chunk.QueueSeed(0, 4f);
        Run(1f);
        Assert.AreEqual(0, _chunk.CellCount);
        Assert.AreEqual(0, _chunk.Occupancy[0]);
        Assert.AreEqual(1f, _chunk.Detritus[0], 1e-5f);
        Run(1f);
        Assert.AreEqual(1f, _chunk.EnergyStock, 1e-5f);
        Assert.AreEqual(0, _chunk.CellCount);
    }

    [Test]
    public void PolarBondedDetritivoreGrowsAlongOneAxis()
    {
        Build(new CellGene { sensor = GeneSensor.Always, action = GeneAction.Adhere, rate = 1f },
              new CellGene { sensor = GeneSensor.Always, action = GeneAction.Orient, rate = 1f, arg = 4 },
              new CellGene { sensor = GeneSensor.Detritus, action = GeneAction.Divide });
        _p.Selection = true;
        _p.MutationChance = 0f;
        _p.DivideEnergy = 4f;
        _p.DivideCost = 1f;
        _p.DivideChildShare = 0.5f;
        _p.UptakeRate = 1f;
        _p.EnergyMax = 30f;
        _chunk.Detritus[0] = 200f;
        _chunk.QueueSeed(0, 10f);
        Run(1f);
        Assert.AreEqual(2, _chunk.CellCount);
        Run(1f);
        Assert.AreEqual(3, _chunk.CellCount);
        Assert.AreEqual(2, _chunk.Pos[2]);
        Assert.AreEqual(2, _chunk.Generation[2]);
        Assert.AreEqual(_chunk.Lineage[0], _chunk.Lineage[2]);
        Assert.Greater(CellBond.Between(_chunk.Bond[0], _chunk.Bond[1]), 0f);
        Assert.Less(_chunk.Detritus[0], 200f);
    }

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

    private static CellGene Adhere(int adhesin = 0, float rate = 1f) => Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Adhere, adhesin, rate);

    // Cells in a full 3x3 block around the centre, all with the energy given.
    private void SeedBlock(int centre, float energy)
    {
        for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++) _chunk.QueueSeed(centre + z * CellTickJob.ChunkSide + x, energy);
    }

    private float EnergyAt(int pos) => _chunk.Energy[_chunk.Occupancy[pos] - 1];

    [Test]
    public void BondedCellsEvenOutEnergyAndSubstancesAndLoseNothing()
    {
        Build(Adhere());
        _chunk.QueueSeed(500, 8f);
        _chunk.QueueSeed(501, 2f);
        _chunk.QueueSeed(700, 5f);
        Run(0.01f);
        var content = _chunk.Content;
        content[3] = 1f;

        for (int step = 0; step < 20; step++)
        {
            float energy = EnergyTotal();
            float4 mass = MassTotal();
            Run(0.5f);
            AssertEnergyBalanced(energy);
            AssertMassConserved(mass);
        }
        Assert.AreEqual(EnergyAt(500), EnergyAt(501), 0.1f);
        Assert.Greater(_chunk.Content[(_chunk.Occupancy[501] - 1) * _view.Substances + 3], 0f, "the neighbour got its part of the substance");
    }

    [Test]
    public void ABondNeedsTheSameAdhesinOnBothSides()
    {
        BuildSpecies(new[] { Adhere(1) }, new[] { Adhere(2) });
        _chunk.QueueSeed(500, 8f, 0);
        _chunk.QueueSeed(501, 2f, 1);
        Run(0.01f);
        for (int step = 0; step < 10; step++) Run(0.5f);
        Assert.Greater(EnergyAt(500) - EnergyAt(501), 5f);

        Assert.AreEqual(0f, CellBond.Between(CellBond.Pack(1f, 1), 0));
        Assert.AreEqual(0f, CellBond.Between(CellBond.Pack(1f, 1), CellBond.Pack(1f, 2)));
        Assert.AreEqual(0.4f, CellBond.Between(CellBond.Pack(1f, 1), CellBond.Pack(0.4f, 1)), 0.01f);
    }

    [Test]
    public void ACellInsideABodyPaysLessAndIsBittenLess()
    {
        Build(Adhere());
        int centre = 20 * CellTickJob.ChunkSide + 20;
        SeedBlock(centre, 5f);
        _chunk.QueueSeed(3000, 5f);
        Run(0.01f);
        Run(0.01f);

        Assert.IsTrue(_chunk.QueueGraze(centre, 1L));
        Assert.IsTrue(_chunk.QueueGraze(3000, 2L));
        Run(0.01f);
        Assert.Greater(_chunk.GrazeResults[0].Energy, 0f);
        Assert.AreEqual(_chunk.GrazeResults[1].Energy * (1f - _p.BondGuard), _chunk.GrazeResults[0].Energy, 0.05f);

        float body = _chunk.Sums[CellTally.Basal];
        _chunk.KillMask = 1u;
        Run(0.01f);
        for (int k = 0; k < 10; k++) _chunk.QueueSeed(100 + k * 3, 5f);
        Run(0.01f);
        Run(0.01f);
        Assert.Less(body, _chunk.Sums[CellTally.Basal], "ten bonded or lone cells: the body pays less");
    }

    [Test]
    public void AFruitCellDrawsEnergyFromTheCellsAroundIt()
    {
        Build(
            Adhere(),
            Gene(GeneSensor.Bonds, GeneCompare.Above, 0.9f, GeneAction.SetType, 2));
        int centre = 20 * CellTickJob.ChunkSide + 20;
        SeedBlock(centre, 4f);
        Run(0.01f);
        for (int step = 0; step < 20; step++) Run(0.5f);

        Assert.AreEqual(9, _chunk.CellCount);
        Assert.AreEqual(2, _chunk.Type[_chunk.Occupancy[centre] - 1]);
        Assert.AreEqual(0, _chunk.Type[_chunk.Occupancy[centre + 1] - 1]);
        Assert.Greater(EnergyAt(centre), EnergyAt(centre + 1) * 1.5f);
    }

    [Test]
    public void TheLargestBodyAndTheLoneCellsAreMeasuredApart()
    {
        Build(Adhere());
        SeedBlock(20 * CellTickJob.ChunkSide + 20, 5f);
        _chunk.QueueSeed(500, 5f);
        _chunk.QueueSeed(501, 5f);
        _chunk.QueueSeed(3000, 5f);
        Run(0.01f);

        Assert.AreEqual(new int3(2, 11, 9), _chunk.MeasureBodies());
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
    [Category("Performance")]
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

    // A cell on the east edge whose inside neighbours are not land: every free neighbour lies across the border.
    private int EdgeCell(int row, params int[] extraLand)
    {
        _chunk.FillLand(0);
        int pos = row * CellTickJob.ChunkSide + CellTickJob.ChunkSide - 1;
        _chunk.Land[pos] = 1;
        foreach (int e in extraLand) _chunk.Land[e] = 1;
        return pos;
    }

    private void UseEmigrants(int perTick, float mutation = 0f)
    {
        SetField(_rules, "biosphereEmigrantsPerChunkTick", perTick);
        SetField(_rules, "cellMutationChance", mutation);
    }

    // The timer keeps the first short run quiet: the cell acts in the run that follows it.
    private static CellGene Divider => Gene(GeneSensor.Timer, GeneCompare.Above, 0.3f, GeneAction.Divide);
    private static CellGene Sporer(float rate) => Gene(GeneSensor.Timer, GeneCompare.Above, 0.3f, GeneAction.Spore, 0, rate);

    [Test]
    public void ADivisionIntoANeighbourChunkLeavesThroughTheOutbox()
    {
        UseEmigrants(8, 1f);
        SetField(_rules, "cellMutationSigma", 0.2f);
        Build(Divider);
        int pos = EdgeCell(10);
        _chunk.QueueSeed(pos, 8f);
        Run(0.01f);
        Assert.AreEqual(1, _chunk.CellCount);
        var content = _chunk.Content;
        content[0] = 1f;
        float4 massBefore = MassTotal();
        float energyBefore = EnergyTotal();

        Run(0.5f);

        Assert.AreEqual(1, _chunk.CellCount, "no local cell is made");
        Assert.AreEqual(0, _chunk.Births);
        Assert.AreEqual(1, _chunk.EmigrantCount);
        EmigrantRequest e = _chunk.Emigrants[0];
        Assert.AreEqual(pos, e.Pos);
        Assert.AreEqual(1, e.Dx, "the child goes east");
        Assert.That(e.Dz, Is.InRange(-1, 1));
        Assert.AreEqual(0f, e.Dist, "a border crossing is not a spore");
        Assert.AreEqual(_chunk.Sums[CellTally.Emigrated], e.Energy, 1e-5f);
        Assert.AreEqual(_p.DivideCost, _chunk.Sums[CellTally.Division], 1e-5f, "the parent pays what a local division costs");
        Assert.AreEqual(_chunk.Energy[0], e.Energy, 1e-3f, "parent and child split the energy by the child share");
        AssertEnergyBalanced(energyBefore);
        AssertMassConserved(massBefore);
        AssertOccupancyConsistent();

        var child = _chunk.EmigrantGenes[0];
        Assert.AreEqual(GeneAction.Divide, child.action);
        Assert.AreNotEqual(_chunk.GeneAt(0, 0).threshold, child.threshold, "the child genome is a mutated copy");
    }

    [Test]
    public void AFullOutboxMeansNoDivisionThatTick()
    {
        UseEmigrants(1);
        Build(Divider);
        int a = EdgeCell(10);
        int b = 30 * CellTickJob.ChunkSide + CellTickJob.ChunkSide - 1;
        _chunk.Land[b] = 1;
        _chunk.QueueSeed(a, 8f);
        _chunk.QueueSeed(b, 8f);
        Run(0.01f);
        Assert.AreEqual(2, _chunk.CellCount);

        Run(0.5f);

        Assert.AreEqual(1, _chunk.EmigrantCount);
        Assert.AreEqual(_p.DivideCost, _chunk.Sums[CellTally.Division], 1e-5f, "only the cell that got a place paid");
    }

    [Test]
    public void WithoutAnOutboxNoNeighbourAcrossTheBorderIsConsidered()
    {
        UseEmigrants(0);
        Build(Divider);
        _chunk.QueueSeed(EdgeCell(10), 8f);
        Run(0.01f);

        Run(0.5f);

        Assert.AreEqual(0, _chunk.EmigrantCount);
        Assert.AreEqual(0f, _chunk.Sums[CellTally.Division]);
    }

    [Test]
    public void ARefusedEmigrantBooksItsEnergyForTheSoilAndNotAsARejectedSeed()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        _chunk.QueueSeed(100, 5f);
        Run(0.01f);
        var genes = new CellGene[CellProgram.GenomeSize];

        Assert.IsTrue(_chunk.QueueCarriedSeed(100, 2f, 0, genes, 0, true));
        Run(0.01f);

        Assert.AreEqual(1, _chunk.CellCount);
        Assert.AreEqual(2f, _chunk.Sums[CellTally.EmigrantReturn], 1e-6f);
        Assert.AreEqual(1, _chunk.Counters[CellTally.EmigrantRefused]);
        Assert.AreEqual(0f, _chunk.Sums[CellTally.Rejected]);
        Assert.AreEqual(0f, _chunk.Sums[CellTally.Seed]);
    }

    [Test]
    public void AnAcceptedEmigrantEntersAsACarriedSeedWithItsGenome()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        var genes = new CellGene[CellProgram.GenomeSize];
        genes[0] = Gene(GeneSensor.Timer, GeneCompare.Above, 0.75f, GeneAction.Divide);
        Assert.IsTrue(_chunk.QueueCarriedSeed(300, 3f, 0, genes, 0, true));

        Run(0.01f);

        Assert.AreEqual(1, _chunk.CellCount);
        Assert.AreEqual(3f, _chunk.Sums[CellTally.Seed], 1e-6f);
        Assert.AreEqual(0, _chunk.Counters[CellTally.EmigrantRefused]);
        Assert.AreEqual(0.75f, _chunk.GeneAt(0, 0).threshold, 1e-6f);
        Assert.AreEqual(GeneAction.Divide, _chunk.GeneAt(0, 0).action);
    }

    [Test]
    public void ASporeGeneDecidesByTheLargestFiringRateAndNeedsItsThreshold()
    {
        var genes = Genes(
            Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Spore, 0, 0.25f),
            Gene(GeneSensor.Always, GeneCompare.Above, 0f, GeneAction.Spore, 0, 0.5f),
            Gene(GeneSensor.Energy, GeneCompare.Above, 5f, GeneAction.Spore, 0, 1f));
        var sense = new CellSense { Energy = 0.5f };

        Assert.AreEqual(0.5f, CellProgram.Step(genes, 0, in sense, 2, 3).Spore, 1e-6f);
        Assert.AreEqual(0f, CellProgram.Step(Genes(Gene(GeneSensor.Energy, GeneCompare.Above, 5f, GeneAction.Spore, 0, 1f)), 0, in sense, 2, 3).Spore);
        genes.Dispose();
    }

    [Test]
    public void AFiringSporePaysItsCostAndTheChildShareAndLeavesAtTheRuleDistance()
    {
        UseEmigrants(8);
        SetField(_rules, "biosphereSporeMaxCells", 100f);
        Build(Sporer(0.5f));
        _chunk.QueueSeed(500, 6f);
        Run(0.01f);
        float energyBefore = EnergyTotal();

        Run(0.5f);

        Assert.AreEqual(1, _chunk.EmigrantCount);
        EmigrantRequest e = _chunk.Emigrants[0];
        Assert.AreEqual(500, e.Pos);
        Assert.AreEqual(50f, e.Dist, 1e-4f, "rate × biosphereSporeMaxCells");
        Assert.AreEqual(1, _chunk.Counters[CellTally.Spores]);
        Assert.AreEqual(_p.SporeCost, _chunk.Sums[CellTally.Division], 1e-5f);
        Assert.AreEqual(_chunk.Energy[0], e.Energy, 1e-3f);
        AssertEnergyBalanced(energyBefore);
    }

    [Test]
    public void ASporeDoesNotTakeThePlaceOfABorderDivision()
    {
        UseEmigrants(1);
        SetField(_rules, "biosphereSporesPerChunkTick", 1);
        SetField(_rules, "cellDivideEnergy", 2f);
        Build(Sporer(1f), Divider);
        _chunk.QueueSeed(EdgeCell(10), 10f);
        Run(0.01f);

        Run(0.5f);

        Assert.AreEqual(2, _chunk.EmigrantCount, "the spore and the border division both leave");
        Assert.AreEqual(1, _chunk.Counters[CellTally.Spores]);
        Assert.AreEqual(0f, _chunk.Emigrants[1].Dist, "the second place went to the border division");
    }

    [Test]
    public void ASporeNeedsItsEnergyThreshold()
    {
        UseEmigrants(8);
        Build(Sporer(1f));
        _chunk.QueueSeed(500, _p.SporeEnergy - 0.5f);
        Run(0.01f);

        Run(0.5f);

        Assert.AreEqual(0, _chunk.EmigrantCount);
    }

    private void UseReseed(bool emptyOnly)
    {
        _p.ReseedEmptyOnly = emptyOnly;
        _p.ReseedRate = 10f;
        _p.ReseedMaxCells = 64;
    }

    [Test]
    public void ReseedingWithTheFlagOnLeavesAChunkThatHasACellAlone()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        _chunk.QueueSeed(100, 5f);
        Run(0.01f);
        UseReseed(true);

        int queued = CellReseeder.Reseed(_chunk, in _p, 1f, false, new[] { 1f }, new[] { 5f }, 1);

        Assert.AreEqual(0, queued);
        Assert.AreEqual(0, _chunk.SeedCount);
    }

    [Test]
    public void ReseedingWithTheFlagOnFoundsAnEmptyChunkButNotOneWithAnIncomingSeed()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        UseReseed(true);
        _chunk.QueueSeed(100, 5f);
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 1f, false, new[] { 1f }, new[] { 5f }, 1), "a seed is already queued");
        Run(0.01f);
        Run(0.01f);
        _chunk.Energy[0] = 0f;
        Run(0.01f);
        Assert.AreEqual(0, _chunk.CellCount);

        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 1f, false, new[] { 1f }, new[] { 5f }, 1));
    }

    [Test]
    public void ReseedingWithTheFlagOffKeepsTheCapRule()
    {
        Build(Gene(GeneSensor.Always, GeneCompare.Below, 0f, GeneAction.None));
        _chunk.QueueSeed(100, 5f);
        Run(0.01f);
        UseReseed(false);

        Assert.AreEqual(1, CellReseeder.Reseed(_chunk, in _p, 1f, false, new[] { 1f }, new[] { 5f }, 1));

        _chunk.ReseedBudget = 0f;
        _p.ReseedMaxCells = 1;
        Assert.AreEqual(0, CellReseeder.Reseed(_chunk, in _p, 1f, false, new[] { 1f }, new[] { 5f }, 1), "at the cap nothing is founded");
    }

    [Test]
    public void TheBiosphereDefaultsAreDenserAndLeaveSelectionAlone()
    {
        var defaults = ScriptableObject.CreateInstance<SimulationRules>();
        try
        {
            var p = defaults.BuildBiosphereParams();
            Assert.AreEqual(1024, p.MaxCellsPerChunk);
            Assert.AreEqual(60000, defaults.BiosphereViewMaxInstances);
            Assert.IsTrue(p.ReseedEmptyOnly);
            Assert.AreEqual(0f, p.ReseedRareBias);
            Assert.AreEqual(1f, p.TimeScale);
            Assert.AreEqual(8, p.EmigrantsPerChunkTick);
            Assert.AreEqual(2, p.SporesPerChunkTick);
            Assert.AreEqual(3f, p.SporeEnergy);
            Assert.AreEqual(1f, p.SporeCost);
            Assert.AreEqual(192f, p.SporeMaxCells);
        }
        finally
        {
            Object.DestroyImmediate(defaults);
        }
    }

    private sealed class StubSeedSite : ISeedSite
    {
        public int Planted;
        public int Freed;
        public float Returned;
        public int LastBlock = -1;
        public float LastEnergy;
        public float Toxin;

        public bool TryPlantSeed(float2 position, int block, float energy)
        {
            Planted++;
            LastBlock = block;
            LastEnergy = energy;
            return true;
        }

        public float ReturnSeedToSoil(float2 position, float amount)
        {
            Returned += amount;
            return amount;
        }

        public void FreeOrigin(int block) => Freed++;

        public float ToxinOf(int block) => Toxin;
    }

    private static int FindDefaultSpeciesIndex(SimulationRules rules, string name)
    {
        var list = rules.BiosphereSpecies;
        for (int i = 0; i < list.Length; i++)
            if (list[i].name == name) return i;
        return -1;
    }

    [Test]
    public void DefaultSpeciesIncludeFiveDistinctMyceliumNetworks()
    {
        var species = _rules.BiosphereSpecies;
        Assert.GreaterOrEqual(species.Length, 9);
        Assert.LessOrEqual(species.Length, CellProgram.MaxSpecies);

        int webCount = 0;
        var adhesins = new System.Collections.Generic.HashSet<int>();
        for (int i = 0; i < species.Length; i++)
        {
            if (!species[i].myceliumWeb) continue;
            webCount++;
            Assert.Greater(species[i].fruitPoolThreshold, 0f, species[i].name);
            Assert.Greater(species[i].minMoisture, 0f, species[i].name);
            Assert.Greater(species[i].minHumus, 0f, species[i].name);
            Assert.Greater(species[i].humusStarveDrain, 0f, species[i].name);
            Assert.Greater(species[i].compactionDrain, 0f, species[i].name);
            Assert.Greater(species[i].fireDrain, 0f, species[i].name);
            Assert.GreaterOrEqual(species[i].minBondsForFruit, 1, species[i].name);

            bool hasAdhere = false, hasDetritus = false;
            foreach (var g in species[i].genome)
            {
                if (g.action == GeneAction.Adhere && g.rate >= 0.8f) { hasAdhere = true; Assert.IsTrue(adhesins.Add(g.arg), "distinct adhesin"); }
                if (g.sensor == GeneSensor.Detritus) hasDetritus = true;
            }
            Assert.IsTrue(hasAdhere, species[i].name + " high Adhere");
            Assert.IsTrue(hasDetritus, species[i].name + " Detritus gene");
        }
        Assert.AreEqual(5, webCount);
    }

    [Test]
    public void MyceliumFeedsOnDetritusAndConservesTotalStock()
    {
        Build();
        int sp = FindDefaultSpeciesIndex(_rules, "PorchiniMycelium");
        Assert.GreaterOrEqual(sp, 0);
        _p.Selection = false;
        _p.SoilUptake = 0f;
        _p.BasalDrain = 0.01f;
        _p.UptakeRate = 0.5f;
        _chunk.Detritus[0] = 8f;
        _chunk.QueueSeed(0, 3f, sp);
        Run(0.5f);

        Assert.Less(_chunk.Detritus[0], 8f, "mycelium eats detritus");
        float total = EnergyTotal() + _chunk.Detritus[0];
        var s = _chunk.Sums;
        float expected = 8f + s[CellTally.Seed] + s[CellTally.Yield] - s[CellTally.Basal] - s[CellTally.FruitCost] - s[CellTally.Division] - s[CellTally.Death] - s[CellTally.Emigrated];
        Assert.AreEqual(expected, total, 1e-3f);
        Assert.AreEqual(expected, _chunk.EnergyStock, 1e-3f);
    }

    [Test]
    public void MyceliumClusterSharesEnergyAndFruitsOnlyAboveThresholdAndMoisture()
    {
        Build();
        int sp = FindDefaultSpeciesIndex(_rules, "AspenBoleteMycelium");
        Assert.GreaterOrEqual(sp, 0);
        _p.SoilUptake = 0f;
        _p.BasalDrain = 0f;
        _p.AdhesionCost = 0f;
        _p.BondShareRate = 2f;
        _p.EnergyMax = 20f;
        _chunk.QueueSeed(0, 2f, sp);
        _chunk.QueueSeed(1, 2f, sp);
        _chunk.Moisture = 1f;
        _chunk.Season = 0.5f;
        Run(1f);
        Assert.AreEqual(2, _chunk.CellCount);
        Assert.Greater(CellBond.Between(_chunk.Bond[0], _chunk.Bond[1]), 0f);

        // Step past fruitInterval with pooled energy below threshold (4 < 10): no fruit.
        Run(25f);
        Assert.AreEqual(0, _chunk.FruitCount);

        // Raise energy above pool threshold, but dry soil blocks fruiting.
        _chunk.Energy[0] = 9f;
        _chunk.Energy[1] = 5f;
        _chunk.Moisture = 0.05f;
        Run(1f);
        Assert.AreEqual(0, _chunk.FruitCount);

        // Cold season blocks fruiting even with wet soil and energy.
        _chunk.Moisture = 1f;
        _chunk.Season = -0.9f;
        Run(1f);
        Assert.AreEqual(0, _chunk.FruitCount);

        // Favourable moisture, season, and pooled energy emit a fruit while keeping both cells alive.
        _chunk.Season = 0.5f;
        float before = EnergyTotal();
        Run(1f);
        Assert.GreaterOrEqual(_chunk.FruitCount, 1);
        Assert.AreEqual(2, _chunk.CellCount);
        Assert.AreEqual(_rules.BiosphereCellTypes[2].fruitEnergy * _chunk.FruitCount, _chunk.Sums[CellTally.FruitCost], 1e-4f);
        Assert.AreEqual(before - _chunk.Sums[CellTally.FruitCost] - _chunk.Sums[CellTally.Basal], EnergyTotal(), 1e-3f);
    }

    [Test]
    public void MyceliumDiesUnderDepletedHumusCompactionOrFire()
    {
        Build();
        int sp = FindDefaultSpeciesIndex(_rules, "SaffronMycelium");
        _p.SoilUptake = 0f;
        _p.BasalDrain = 0f;
        _p.AdhesionCost = 0f;

        // Depleted humus kills cell.
        _chunk.FillHumus(0f);
        _chunk.QueueSeed(0, 1f, sp);
        Run(10f);
        Assert.AreEqual(0, _chunk.CellCount);
        Assert.AreEqual(1, _chunk.Counters[CellTally.Starved]);
        Assert.AreEqual(1f, _chunk.Sums[CellTally.Basal], 1e-3f);

        // Heavy compaction kills cell.
        _chunk.FillHumus(1f);
        _chunk.FillCompaction(1f);
        _chunk.QueueSeed(0, 1f, sp);
        Run(10f);
        Assert.AreEqual(0, _chunk.CellCount);

        // Active fire kills cell rapidly.
        _chunk.FillCompaction(0f);
        _chunk.Burning[0] = 1;
        _chunk.HadFire = true;
        _chunk.QueueSeed(0, 2f, sp);
        Run(2f);
        Assert.AreEqual(0, _chunk.CellCount);
    }

    [Test]
    public void HarvestingFruitingBodyCarriesSporeWithoutDestroyingNetwork()
    {
        Build();
        int sp = FindDefaultSpeciesIndex(_rules, "BirchBoleteMycelium");
        _p.SoilUptake = 0f;
        _p.BasalDrain = 0f;
        _p.AdhesionCost = 0f;
        _chunk.Moisture = 1f;
        _chunk.Season = 0.5f;
        _chunk.QueueSeed(0, 9f, sp);
        _chunk.QueueSeed(1, 3f, sp);
        Run(1f);
        Run(21f);
        Assert.AreEqual(1, _chunk.FruitCount);
        Assert.AreEqual(2, _chunk.CellCount);

        var origins = new FruitOrigin();
        int block = origins.Rent(_chunk.Fruit[0].Species, _chunk.FruitGenes, 0, 0f);
        var site = new StubSeedSite();
        var gut = SeedGut.Empty;
        var flows = default(EnergyFlows);
        float seed = CreatureCore.TakeSeed(ref gut, site, block, 6f, in SimulationRules.Frame, ref flows);
        Assert.Greater(seed, 0f);
        Assert.IsTrue(gut.Held);
        Assert.IsTrue(CreatureCore.SeedDue(ref gut, SimulationRules.Frame.CellSeedGutSeconds + 1f));
        CreatureCore.DropSeed(ref gut, new float2(10f, 10f), site, true, ref flows);
        Assert.AreEqual(1, site.Planted);
        Assert.AreEqual(1, site.Freed);
        Assert.AreEqual(block, site.LastBlock);
        Assert.AreEqual(2, _chunk.CellCount, "bonded network remains intact after fruiting harvest");
    }

    [Test]
    public void MyceliumInstancesFiltersByRadiusBondsAndAllocatesNothing()
    {
        Build();
        int sp = FindDefaultSpeciesIndex(_rules, "ToadstoolMycelium");
        _chunk.QueueSeed(0, 6f, sp);
        _chunk.QueueSeed(1, 6f, sp);
        _chunk.QueueSeed(200, 6f, sp); // isolated, unbonded
        _chunk.QueueSeed(50, 6f, 0);   // non-mycelium species
        Run(1f);

        var look = CellLook.Build(_rules);
        look.Radius = 60f;
        var chunks = new LongDictionary<ChunkBiosphere>(4);
        chunks[0L] = _chunk;

        using var web = new MyceliumInstances();
        web.Rebuild(chunks, 0f, 0f, look);
        Assert.AreEqual(2, web.Total, "only the 2 bonded mycelium cells emit ground web instances");
        Assert.Greater(web.Instances[0].w, 0f);

        // Outside view radius: nothing rendered.
        web.Rebuild(chunks, 500f, 500f, look);
        Assert.AreEqual(0, web.Total);

        // Zero allocation on steady-state rebuild.
        web.Rebuild(chunks, 0f, 0f, look);
        AllocationAssert.Zero(() => web.Rebuild(chunks, 0f, 0f, look), 32, "MyceliumInstances.Rebuild");
    }
}
