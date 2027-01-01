using System;
using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

using TheRavine.EntityControl.Virology;

public sealed class EvolutionService
{
    private readonly List<EntityModel> _entities;
    private readonly ColonyRegistry    _colonies;
    private readonly SkillGraphStore   _skills;

    private float[] _fitnessScratch = new float[64];
    private float   _fitnessMedian;
    private float   _fitnessSpread = 1f;
    private bool    _fitnessStatsReady;

    private int[]   _evolveIndices = new int[64];
    private float[] _evolveKeys    = new float[64];

    private float[] _colonyFitness = Array.Empty<float>();
    private int[]   _colonyAlive   = Array.Empty<int>();

    private XorShift32 _tournamentRng;
    private readonly EntityModel[] _mateCandidates = new EntityModel[InfectionService.MaxNeighbors];
    private readonly IBreeder[] _matePool = new IBreeder[InfectionService.MaxNeighbors + PlayerPresence.MaxBreeders];

    private const int PredispositionSample = 64;
    private readonly float[] _predispositionScratch = new float[PredispositionSample * SimulationRules.PredispositionSize];
    private readonly uint[] _lociA = new uint[PredispositionSample];
    private readonly uint[] _lociB = new uint[PredispositionSample];

    public float AvgEntropy { get; private set; }
    public float AvgFitness { get; private set; }
    public float FitnessP10 { get; private set; }
    public float FitnessP50 { get; private set; }
    public float FitnessP90 { get; private set; }
    public float FitnessMax { get; private set; }
    public int   FitnessOutliers { get; private set; }

    public EvolutionService(List<EntityModel> entities, ColonyRegistry colonies, uint seed, SkillGraphStore skills = null)
    {
        _skills        = skills;
        _entities      = entities;
        _colonies      = colonies;
        _tournamentRng = new XorShift32(seed);
        // Indexed by colony index; a colony founded at runtime (budding) takes the next one.
        _colonyFitness = new float[ColonyRegistry.MaxColonies];
        _colonyAlive   = new int[ColonyRegistry.MaxColonies];
    }

    public void UpdateFitnessStats()
    {
        int n = _entities.Count;
        if (n > 0)
        {
            if (n > _fitnessScratch.Length)
            {
                int cap = _fitnessScratch.Length;
                while (cap < n) cap <<= 1;
                _fitnessScratch = new float[cap];
            }

            float entropySum = 0f;
            float fitnessSum = 0f;
            Array.Clear(_colonyFitness, 0, _colonyFitness.Length);
            Array.Clear(_colonyAlive, 0, _colonyAlive.Length);

            int counted = 0;
            for (int i = 0; i < n; i++)
            {
                var e = _entities[i];
                if (e.IsWild) continue;
                float f = e.GetFitness();
                _fitnessScratch[counted++] = f;
                fitnessSum += f;
                entropySum += e.Colony.Brain.GetCoordinatorEntropy(e.Brain.Context);

                int c = e.ColonyIndex;
                _colonyFitness[c] += f;
                _colonyAlive[c]++;
            }

            AvgEntropy = entropySum / math.max(counted, 1);
            AvgFitness = fitnessSum / math.max(counted, 1);

            int m = math.max(counted, 1);
            if (counted == 0) _fitnessScratch[0] = 0f;
            Array.Sort(_fitnessScratch, 0, m);

            _fitnessMedian = _fitnessScratch[m >> 1];
            float iqr = _fitnessScratch[(3 * m) >> 2] - _fitnessScratch[m >> 2];
            _fitnessSpread = iqr > 1e-3f
                ? iqr
                : math.max(1e-3f, math.abs(_fitnessMedian) * SimulationRules.Active.FitnessSpreadMedianFraction);
            _fitnessStatsReady = true;

            FitnessP10 = _fitnessScratch[m / 10];
            FitnessP50 = _fitnessMedian;
            FitnessP90 = _fitnessScratch[9 * m / 10];
            FitnessMax = _fitnessScratch[m - 1];
            float outlierCut = _fitnessMedian + SimulationRules.Active.OutlierSigma * _fitnessSpread;
            int outliers = 0;
            for (int i = m - 1; i >= 0 && _fitnessScratch[i] > outlierCut; i--) outliers++;
            FitnessOutliers = outliers;
            for (int c = 0; c < _colonies.Count; c++)
                if (_colonyAlive[c] > 0)
                    _colonies[c].Brain?.ReportMeanFitness(_colonyFitness[c] / _colonyAlive[c]);
        }
        else
        {
            _fitnessStatsReady = false;
        }
    }

    public float TerminalPenaltyFor(EntityModel model, DeathCause cause)
    {
        float z = _fitnessStatsReady ? (model.FinalFitness - _fitnessMedian) / _fitnessSpread : 0f;
        return TerminalPenaltyMath.For(SimulationRules.Active, cause, _fitnessStatsReady, z);
    }

    public float MeanGene(ColonyState colony, int gene)
    {
        var members = colony.Members;
        double sum = 0d;
        int got = 0;
        for (int i = 0; i < members.Length; i++)
        {
            var model = _entities[members[i]];
            if (model == null || model.IsDisposed) continue;
            var genes = model.Brain.Context.CoordMLP.Params;
            sum += GeneticParameters.AsReadOnlySpan(in genes)[gene];
            got++;
        }
        return got > 0 ? (float)(sum / got) : 0f;
    }

    public float MeanPredispositionDistance(ColonyState colony)
    {
        const int size = SimulationRules.PredispositionSize;
        var members = colony.Members;
        int n = members.Length;
        int take = Math.Min(n, PredispositionSample);
        if (take < 2) return 0f;

        int got = 0;
        for (int i = 0; i < take; i++)
        {
            var model = _entities[members[(int)((long)i * n / take)]];
            if (model == null || model.IsDisposed) continue;
            var genes = model.Brain.Context.CoordMLP.Params;
            var span = GeneticParameters.AsReadOnlySpan(in genes);
            for (int k = 0; k < size; k++) _predispositionScratch[got * size + k] = span[GeneticParameters.IdxPredisposition0 + k];
            got++;
        }
        if (got < 2) return 0f;

        double sum = 0d;
        int pairs = 0;
        for (int a = 0; a < got; a++)
            for (int b = a + 1; b < got; b++)
            {
                float sq = 0f;
                for (int k = 0; k < size; k++)
                {
                    float d = _predispositionScratch[a * size + k] - _predispositionScratch[b * size + k];
                    sq += d * d;
                }
                sum += math.sqrt(sq);
                pairs++;
            }
        return (float)(sum / pairs);
    }

    public float LociDivergence(ColonyState a, ColonyState b)
    {
        if (a == null || b == null) return 0f;
        int na = SampleLoci(a, _lociA);
        int nb = SampleLoci(b, _lociB);
        return MateLoci.Divergence(_lociA, na, _lociB, nb);
    }

    private int SampleLoci(ColonyState colony, uint[] target)
    {
        var members = colony.Members;
        int n = members.Length;
        int take = Math.Min(n, target.Length);
        int got = 0;
        for (int i = 0; i < take; i++)
        {
            var model = _entities[members[(int)((long)i * n / take)]];
            if (model == null || model.IsDisposed) continue;
            target[got++] = model.MateLoci;
        }
        return got;
    }

    public EntitySpatialGrid Grid { get; set; }
    public PlayerPresence Players { get; set; }

    public IBreeder SelectMate(IBreeder self, out bool declined)
    {
        declined = false;
        Vector3 origin = self.Position;
        float radius = self.DetectionRadius;
        int found = Grid != null ? Grid.FindInRadius(origin, self as EntityModel, radius, _mateCandidates) : 0;
        for (int i = 0; i < found; i++)
        {
            _matePool[i] = _mateCandidates[i];
            _mateCandidates[i] = null;
        }
        if (Players != null) found = Players.FindBreeders(new float2(origin.x, origin.z), radius, self, _matePool, found);
        if (found == 0) return null;

        var best = TournamentPick(self, _matePool, found, in SimulationRules.Frame, ref _tournamentRng, out declined);
        Array.Clear(_matePool, 0, found);
        return best;
    }

    public static IBreeder TournamentPick(IBreeder self, IBreeder[] pool, int count, in SimulationRules.RulesFrame r,
        ref XorShift32 rng, out bool declined)
    {
        declined = false;
        if (count <= 0) return null;

        int sameColony = 0;
        int willing = 0;
        for (int i = 0; i < count; i++)
        {
            var cand = pool[i];
            if (!IsMateCandidate(self, cand)) continue;
            sameColony++;
            if (Consents(cand, in r)) willing++;
        }

        if (willing == 0)
        {
            declined = sameColony > 0;
            return null;
        }

        int size = r.TournamentSize;
        if (size < 1) size = 1;

        IBreeder best = null;
        float bestFit = float.NegativeInfinity;
        for (int i = 0; i < size; i++)
        {
            var cand = WillingAt(self, pool, count, rng.Range(0, willing), in r);
            float f = cand.SelectionFitness;
            if (f > bestFit) { bestFit = f; best = cand; }
        }
        return best;
    }

    private static bool IsMateCandidate(IBreeder self, IBreeder cand)
        => cand != null && !ReferenceEquals(cand, self) && cand.IsAvailable && cand.Colony == self.Colony;

    private static bool Consents(IBreeder cand, in SimulationRules.RulesFrame r)
        => CreatureCore.AcceptsMate(cand.IsCourting, CreatureCore.EnergyFraction(cand.Stats), in r);

    private static IBreeder WillingAt(IBreeder self, IBreeder[] pool, int count, int index, in SimulationRules.RulesFrame r)
    {
        for (int i = 0; i < count; i++)
        {
            var cand = pool[i];
            if (!IsMateCandidate(self, cand) || !Consents(cand, in r)) continue;
            if (index-- == 0) return cand;
        }
        return null;
    }

    public void Evolve()
    {
        for (int c = 0; c < _colonies.Count; c++)
            if (!_colonies[c].IsWild) EvolveColony(_colonies[c]);
    }

    private void EvolveColony(ColonyState colony)
    {
        var members = colony.Members;
        int n = members.Length;
        if (n < 2) return;

        if (n > _evolveIndices.Length)
        {
            int cap = _evolveIndices.Length;
            while (cap < n) cap <<= 1;
            _evolveIndices = new int[cap];
            _evolveKeys    = new float[cap];
        }

        for (int i = 0; i < n; i++)
        {
            int idx = members[i];
            _evolveIndices[i] = idx;
            _evolveKeys[i]    = _entities[idx].SelectionFitness;
        }

        Array.Sort(_evolveKeys, _evolveIndices, 0, n);

        int eliteCount = math.max(1, (int)(n * SimulationRules.Active.EliteFraction));
        if (eliteCount >= n) eliteCount = n - 1;

        int eliteStart = n - eliteCount;

        for (int r = 0; r < eliteStart; r++)
        {
            var target = _entities[_evolveIndices[r]];
            if (target.IsDisposed || target.IsDeathPending) continue;

            var pa = _entities[_evolveIndices[eliteStart + _tournamentRng.Range(0, eliteCount)]]
                     .Brain.Context.CoordMLP.Params;
            var pb = _entities[_evolveIndices[eliteStart + _tournamentRng.Range(0, eliteCount)]]
                     .Brain.Context.CoordMLP.Params;

            CrossoverModes.Recombine(colony.Crossover, in pa, in pb, out var child);

            var ctx = target.Brain.Context;
            var own = ctx.CoordMLP.Params;
            var before = own;
            GeneticParameters.CopyLearningGenes(in child, ref own);

            ctx.CoordMLP.Params = own;
            for (int g = 0; g < ctx.ExecMLPs.Length; g++)
                ctx.ExecMLPs[g].Params = own;
            if (_skills != null && target.Colony?.SkillTopology != null && SkillGenesChanged(in before, in own))
                _skills.Retarget(target.ManagerIndex, in own, target.Colony.SkillTopology, SkillAtlas.Active);
        }
    }

    private static bool SkillGenesChanged(in GeneticParameters a, in GeneticParameters b)
        => a.SkillOriginX != b.SkillOriginX || a.SkillOriginY != b.SkillOriginY
        || a.PlastHebb != b.PlastHebb || a.PlastStruct != b.PlastStruct
        || a.PlastExplore != b.PlastExplore || a.PlastNeed != b.PlastNeed;
}
