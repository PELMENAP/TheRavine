using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Base;
using TheRavine.Generator;
using UnityEngine;

public partial class EntityManager
{
    public bool PopulationReady => _simulationStarted;
    private WorldRegistry _checkpointRegistry;

    private PopulationSnapshot CapturePopulation()
    {
        if (!_simulationStarted || !WorldAuthority.IsAuthority) return null;
        _brainPool?.CompletePending();
        foreach (var entity in _entities)
            if ((entity.IsDeathPending || entity.IsDisposed) && !entity.SettleFuel())
                throw new InvalidOperationException($"Cannot settle fuel for agent {entity.EntityId}");
        int live = 0;
        foreach (var entity in _entities)
            if (!entity.IsDeathPending && !entity.IsDisposed) live++;
        if (live > PopulationSnapshot.MaxAgents || _colonies.Count > PopulationSnapshot.MaxColonies)
            throw new InvalidDataException("Population exceeds checkpoint limits");
        double now = SimulationClock.TimeD;
        var snapshot = new PopulationSnapshot
        {
            CellChunks = _food?.CaptureCells(),
            WildFounded = SimulationRules.Frame.WildBirths && _population.WildFounded,
            FuelSites = _warmth?.CaptureFuel(),
            Explore = _regionsEnabled, Settlements = new Dictionary<long, int>(_regions),
            Captured = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            LastEntityId = _population.LastId, LastColonyId = _colonies.LastId,
            Colonies = new PopulationSnapshot.Colony[_colonies.Count], Agents = new PopulationSnapshot.Agent[live]
        };
        for (int i = 0; i < _colonies.Count; i++)
        {
            var c = _colonies[i];
            snapshot.Colonies[i] = new PopulationSnapshot.Colony
            {
                Id = c.ColonyId, Wild = c.IsWild, Arm = (byte)c.Arm, Crossover = (byte)c.Crossover,
                Persistent = c.PersistentSite, Far = c.IsFar, ParentColony = c.ParentColony,
                PatternCode = c.ParentColony > 0 ? c.PatternCode : (byte)0,
                Fuel = c.Fuel, Harvest = c.Harvest, Cold = c.Cold, BuildCredit = c.FarBuildCredit,
                PendingSeconds = double.IsNaN(c.LastFarStep) ? 0 : (float)Math.Max(0, now - c.LastFarStep),
                PressureAge = double.IsNaN(c.PressureSince) ? -1 : (float)Math.Max(0, now - c.PressureSince),
                BudAge = double.IsInfinity(c.LastBudTime) ? -1 : (float)Math.Max(0, now - c.LastBudTime),
                BrainSlot = (short)c.BrainSlot, Stage = (byte)c.Stage,
                Leader = c.Leader?.EntityId ?? 0, X = c.Nest.Position.x, Z = c.Nest.Position.y,
                Hunger = c.Nest.Hunger, Storage = c.Nest.Storage, LearningRate = c.Genome.BaseLearningRate,
                GradientNorm = c.Genome.MaxGradientNorm, Entropy = c.Genome.EntropyRegularization,
                ElectionRemaining = Math.Max(0, c.NextElection - now), Recipes = c.Recipes.Bits, CraftBest = c.CraftBest.ToArray()
            };
            c.Sites?.Capture(now, out snapshot.Colonies[i].Sites);
        }
        int slot = 0;
        foreach (var e in _entities)
        {
            if (e.IsDeathPending || e.IsDisposed) continue;
            snapshot.Agents[slot++] = new PopulationSnapshot.Agent
            {
                Id = e.EntityId, Parent = e.Parent.EntityId, Mate = e.MateId < e.EntityId ? e.MateId : 0, MateLoci = e.MateLoci, ColonyId = e.ColonyId,
                Position = _motion.PositionOf(e.ManagerIndex), Age = e.TimeAlive, Caste = (byte)e.Caste, Fixed = e.CasteFixed,
                Stress = e.Stress, LonelySeconds = e.LonelySeconds, StressLevel = (byte)e.StressLevel,
                Help = CaptureHelp(e),
                Health = e.Stats.Hp, Energy = e.Stats.En, Stomach = e.Digestion.Stomach, Carrying = e.Carrying,
                HeldPrefabId = e.HasHeldObject ? e.HeldObject : 0, HeldAmount = e.HeldAmount, HeldOrigin = e.HeldOrigin,
                HeldFlaw = e.HeldQuality.Flaw, HeldDefect = e.HeldQuality.Defect,
                HeldEnergy = e.HeldEnergy, HeldMaturity = e.HeldFood.Maturity, HeldInfected = e.HeldFood.Infected, HeldFruit = e.HeldFood.Fruit,
                HeldStrainId = e.HeldFood.Payload.StrainId, HeldLineageId = e.HeldFood.Payload.LineageId, HeldCodons = CaptureCodons(in e.HeldFood.Payload),
                AttackRemaining = Math.Max(0, e.AttackReadyTime - now),
                ReviewRemaining = Math.Max(0, e.NextCasteReview - now),
                Genes = GeneticParameters.AsReadOnlySpan(in e.Brain.Context.CoordMLP.Params).ToArray()
            };
            e.Memory?.Capture(ref snapshot.Agents[slot - 1]);
            if (_knowledge == null) continue;
            ref var record = ref snapshot.Agents[slot - 1];
            if (_knowledge.TryCopyBest(e.ManagerIndex, out record.BeliefOps, out record.BeliefArgs))
                record.BeliefDepth = (ushort)_knowledge.Depth(e.ManagerIndex);
        }
        return snapshot;
    }

    private static ushort[] CaptureCodons(in ViralPayload payload)
    {
        if (payload.Codons == null || payload.Count <= 0) return null;
        var codons = new ushort[payload.Count];
        Array.Copy(payload.Codons, codons, codons.Length);
        return codons;
    }

    private PopulationSnapshot.HelpRecord[] CaptureHelp(EntityModel e)
    {
        var log = _helpLog;
        if (log == null) return null;
        int count = log.Count(e.ManagerIndex);
        if (count == 0) return null;
        float now = SimulationClock.Time;
        var records = new PopulationSnapshot.HelpRecord[count];
        int n = 0;
        for (int i = 0; i < log.Size && n < count; i++)
        {
            var h = log.Read(e.ManagerIndex, i);
            if (h.Partner == 0) continue;
            records[n++] = new PopulationSnapshot.HelpRecord
            {
                Partner = h.Partner, Balance = h.Balance, ComfortAccum = h.ComfortAccum,
                BalanceAge = HelpAge(now, h.BalanceTime), ComfortAge = HelpAge(now, h.ComfortTime), GaveAge = HelpAge(now, h.GaveTime),
                ReceivedAge = HelpAge(now, h.ReceivedTime), MetAge = HelpAge(now, h.MetTime),
            };
        }
        return records;
    }

    private static float HelpAge(float now, float time) => float.IsNegativeInfinity(time) ? -1f : Math.Max(0f, now - time);

    private void RestoreColonies(PopulationSnapshot snapshot)
    {
        ValidateRuntimePopulation(snapshot, maxPopulation, SimulationRules.Active.PredatorCount);
        bool forceChunks = !SimulationRules.Active.FarColonySimEnabled;
        _regionsEnabled = snapshot.Explore && scenario == null;
        if (snapshot.Settlements != null)
            foreach (var pair in snapshot.Settlements) _regions.Add(pair.Key, pair.Value);
        double now = SimulationClock.TimeD;
        foreach (var c in snapshot.Colonies)
        {
            bool near = forceChunks || IsNearViewer(new Unity.Mathematics.float2(c.X, c.Z), c.Far);
            if (near) _map.GetMapData(MapGenerator.WorldToChunk(SiteKey(new Unity.Mathematics.float2(c.X, c.Z))));
            var colony = AddColony(new Vector3(c.X, 0, c.Z), c.Wild, c);
            colony.PersistentSite = c.Persistent;
            colony.ParentColony = c.ParentColony;
            colony.Harvest = c.Harvest;
            colony.Cold = c.Cold;
            colony.Fuel = c.Fuel;
            colony.FarBuildCredit = c.BuildCredit;
            if (snapshot.Settlements != null && c.PressureAge >= 0) colony.PressureSince = now - c.PressureAge;
            if (snapshot.Settlements != null && c.BudAge >= 0) colony.NoteBud(now - c.BudAge);
            colony.IsFar = !colony.IsWild && (!near || c.Far);
            if (colony.IsFar) colony.LastFarStep = now - c.PendingSeconds;
            if (c.Wild) _wild = colony;
        }
        _colonies.RestoreLastId(snapshot.LastColonyId);
    }

    public static void ValidateRuntimePopulation(PopulationSnapshot snapshot, int maxCivil, int maxWild)
    {
        int wildId = 0, wildCount = 0;
        foreach (var c in snapshot.Colonies)
            if (c.Wild) wildId = c.Id;
        foreach (var agent in snapshot.Agents)
            if (agent.ColonyId == wildId) wildCount++;
        if (wildCount > maxWild || snapshot.Agents.Length - wildCount > maxCivil)
            throw new InvalidDataException("Saved population exceeds the scene capacity");
        ValidatePopulationGenes(snapshot);
    }

    public static void ValidatePopulationGenes(PopulationSnapshot snapshot)
    {
        foreach (var c in snapshot.Colonies)
        {
            CheckGene(GeneticParameters.IdxBaseLearningRate, c.LearningRate);
            CheckGene(GeneticParameters.IdxMaxGradientNorm, c.GradientNorm);
            CheckGene(GeneticParameters.IdxEntropyRegularization, c.Entropy);
        }
        foreach (var agent in snapshot.Agents)
        {
            for (int i = 0; i < agent.Genes.Length; i++) CheckGene(i, agent.Genes[i]);
        }
    }

    private static void CheckGene(int index, float value)
    {
        var range = GeneticParameters.ParameterRanges[index];
        if (!(value >= range.min && value <= range.max)) throw new InvalidDataException($"Gene {index} outside its range");
    }

    private void RestoreAgents(PopulationSnapshot snapshot)
    {
        _food.SavedCells = snapshot.CellChunks;
        _population.WildFounded = snapshot.WildFounded;
        _warmth.RestoreFuel(snapshot.FuelSites);
        _population.RestoreLastId(snapshot.LastEntityId);
        var live = new Dictionary<int, EntityModel>(snapshot.Agents.Length);
        bool forceChunks = !SimulationRules.Active.FarColonySimEnabled;
        foreach (var a in snapshot.Agents)
        {
            _colonies.TryGetById(a.ColonyId, out var colony);
            if (forceChunks || !colony.IsFar)
                _map.GetMapData(MapGenerator.WorldToChunk(SiteKey(new Unity.Mathematics.float2(a.Position.x, a.Position.z))));
            GeneticParameters genes = default;
            a.Genes.AsSpan().CopyTo(GeneticParameters.AsSpan(ref genes));
            var model = _population.SpawnEntity(a.Position, colony, colony.Brain.CreateContext(genes), saved: a);
            if (model == null) throw new InvalidOperationException($"Cannot register agent {a.Id}");
            live.Add(a.Id, model);
        }
        foreach (var a in snapshot.Agents)
        {
            live.TryGetValue(a.Parent, out var parent);
            live[a.Id].RestoreParent(parent, a.Parent);
        }
        foreach (var c in snapshot.Colonies)
        {
            _colonies.TryGetById(c.Id, out var colony);
            live.TryGetValue(c.Leader, out var leader);
            colony.SetLeader(leader);
            colony.NextElection = SimulationClock.TimeD + c.ElectionRemaining;
        }
        if (_entities.Count > 0) RebuildTickSnapshot();
    }
}
