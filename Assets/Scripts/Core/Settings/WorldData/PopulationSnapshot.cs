using System;
using System.Collections.Generic;
using System.IO;
using TheRavine.Extensions;
using UnityEngine;

namespace TheRavine.Base
{
    public sealed class PopulationSnapshot
    {
        public const int Version = 19;
        public Dictionary<long, float> FuelSites;
        public bool WildFounded;
        public Dictionary<long, byte[]> CellChunks;
        public const int CellBytesMax = 64 * 1024 * 1024;
        public const int FuelBytesMax = sizeof(int) + MaxAgents * (sizeof(long) + sizeof(float));
        public const int MaxRegions = 1024;
        public const int MaxLandmarks = 128;

        public struct Region
        {
            public float X, Z, SeenAge, TraversalAge, Height, Difficulty, Cost, Strength, Danger, AlarmAge;
            public byte Links, Visits, Failures;
        }

        public struct Connection
        {
            public ushort Origin;
            public byte Direction, Strength;
            public float Age, Cost;
        }

        public struct Landmark
        {
            public float X, Z, Age, Amount, Yield, MissAge;
            public byte Kind, Failures;
        }

        public struct Blockage
        {
            public int X, Z;
            public sbyte Dx, Dz;
            public float Age;
            public bool Obstacle;
        }

        public const int MaxHelpEntries = 32;
        public const int MinVersion = 7;
        public const int GeneCount = 66;
        // Versions 7 and 8 hold the genes before Obedience and HandleBias.
        public const int GeneCountV8 = 64;
        // Obedience, HandleBias: the values with which a body saved without them stays as it was.
        private static readonly float[] NeutralNewGenes = { 1f, 0f };
        public const int MaxHeldCodons = 96;
        public const int MaxBeliefNodes = 16;
        public const int MaxRecipes = 64;
        public const int MaxSitesPerColony = 8;
        public const int MaxSiteCells = 512;
        public const int MaxSiteOffset = 12;
        public const int MaxSiteLevels = 16;
        public const int MaxAgents = 65536;
        public const int MaxColonies = 256;

        public struct Colony
        {
            public bool Persistent, Far;
            public int ParentColony;
            public byte PatternCode;
            public float Fuel, Harvest, Cold, BuildCredit, PendingSeconds, PressureAge, BudAge;
            public int Id, Leader;
            public bool Wild;
            public byte Arm;
            public byte Crossover;
            // Assigned slot in SharedBrainPool (-1 when not pooled / loaded from v7-v13).
            public short BrainSlot;
            // Development stage (0 = fledgling, higher = more developed; progress only).
            public byte Stage;
            public float X, Z, Storage, Hunger, LearningRate, GradientNorm, Entropy;
            public double ElectionRemaining;
            // What the colony knows how to make: bits of RecipeMemory.
            public ulong Recipes;
            // The best match by the number of the recipe, MaxRecipes bytes, since version 12. Null for none.
            public byte[] CraftBest;
            public Site[] Sites;
        }

        public struct SiteCell
        {
            public sbyte X, Y;
            public byte Level;
            public ushort ObjectId;
            public float RepairAge;
        }

        public struct Site
        {
            public long Anchor;
            public ushort Next;
            public byte HalfX, HalfY, Height, Ring, Walls;
            public ushort Footprint;
            public float StorageShare;
            public SiteCell[] Cells;
        }

        public struct HelpRecord
        {
            public int Partner;
            public float Balance, ComfortAccum;
            public float BalanceAge, ComfortAge, GaveAge, ReceivedAge, MetAge;
        }

        public struct Agent
        {
            public int Id, ColonyId, Parent, Mate;
            public int HeldPrefabId, HeldAmount;
            public long HeldOrigin;
            // State of a held food item, since version 8.
            public float HeldEnergy;
            public byte HeldMaturity;
            public bool HeldInfected, HeldFruit;
            public ulong HeldStrainId, HeldLineageId;
            public ushort[] HeldCodons;
            // ItemQuality of the held thing, since version 12.
            public byte HeldFlaw, HeldDefect;
            public uint MateLoci;
            public Vector3 Position;
            public float Age, Health, Energy, Stomach, Carrying;
            public double AttackRemaining, ReviewRemaining;
            public byte Caste;
            public bool Fixed;
            public float Stress, LonelySeconds;
            public byte StressLevel;
            public HelpRecord[] Help;
            public float[] Genes;
            // The creature's formula and its hand-overs since it was found, since version 10. Null without one.
            // What the nodes mean is judged by KnowledgeMath.IsValid when the agent is restored.
            public byte[] BeliefOps;
            public float[] BeliefArgs;
            public ushort BeliefDepth;
            public float RegionSize;
            public Region[] Regions;
            public Connection[] Connections;
            public Landmark[] Landmarks;
            public Blockage[] Blockages;
        }

        public Dictionary<long, int> Settlements;
        public bool Explore;
        public int Seed, LastEntityId, LastColonyId;
        public long WorldCreated, Captured;
        public Colony[] Colonies;
        public Agent[] Agents;

        public static void FillMissingGenes(Span<float> genes, int saved)
        {
            for (int i = saved; i < genes.Length; i++) genes[i] = NeutralNewGenes[i - GeneCountV8];
        }

        internal static void Require(bool valid, string reason)
        {
            if (!valid) throw new InvalidDataException("Population: " + reason);
        }

        private static bool Finite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);
        private static bool WorldCoordinate(float value) => value > int.MinValue && value < int.MaxValue;

        private static bool Duration(double value) => value >= 0 && !double.IsInfinity(value);

        private static bool PositiveOrZero(float value) => value >= 0 && Finite(value);

        private static bool AgeOrNever(float value) => (value >= 0 || value == -1) && Finite(value);

        private static void ValidateSite(in Site site)
        {
            Require(site.Cells != null && site.Cells.Length > 0 && site.Cells.Length <= MaxSiteCells && site.Next <= site.Cells.Length, "invalid build site");
            Require(WorldCoordinate(Position2Int.GetX(site.Anchor)) && WorldCoordinate(Position2Int.GetY(site.Anchor)), "invalid build site anchor");
            Require(site.HalfX <= MaxSiteOffset && site.HalfY <= MaxSiteOffset && site.Height >= 1 && site.Height <= MaxSiteLevels &&
                site.Walls <= site.Ring && Finite(site.StorageShare) && site.StorageShare >= 0 && site.StorageShare <= 1, "invalid build site shape");
            foreach (var cell in site.Cells)
                Require(cell.X >= -MaxSiteOffset && cell.X <= MaxSiteOffset && cell.Y >= -MaxSiteOffset && cell.Y <= MaxSiteOffset &&
                    cell.Level < MaxSiteLevels && cell.ObjectId > 0 && cell.ObjectId < 0xF000 && AgeOrNever(cell.RepairAge), "invalid build site cell");
        }

        public void Validate(int seed, long created)
        {
            if (CellChunks != null)
            {
                Require(CellChunks.Count <= MaxAgents && Settlements != null, "invalid biosphere count");
                long bytes = 0;
                foreach (var record in CellChunks.Values)
                {
                    Require(record != null, "missing biosphere chunk");
                    bytes += record.Length + sizeof(long) + sizeof(int);
                }
                Require(bytes <= CellBytesMax, "biosphere size");
            }
            if (FuelSites != null)
            {
                Require(FuelSites.Count <= MaxAgents && Settlements != null, "invalid fuel count");
                foreach (float amount in FuelSites.Values)
                    Require(amount > 0f && !float.IsInfinity(amount), "invalid fuel");
            }
            Require(Seed == seed && WorldCreated == created, "world binding mismatch");
            Require(Captured >= 0 && LastEntityId >= 0 && LastEntityId < 0x3fffffff &&
                LastColonyId >= 0 && LastColonyId < 0x3fffffff, "invalid header");
            Require(Colonies != null && Colonies.Length <= MaxColonies && Agents != null && Agents.Length <= MaxAgents, "invalid counts");
            var colonies = new HashSet<int>();
            var agents = new Dictionary<int, int>();
            bool hasWild = false;
            foreach (var c in Colonies)
            {
                Require(PositiveOrZero(c.Fuel) && PositiveOrZero(c.Harvest) && c.Harvest <= 1 &&
                    PositiveOrZero(c.Cold) && c.Cold <= 1 && PositiveOrZero(c.BuildCredit) && c.BuildCredit < 1 &&
                    PositiveOrZero(c.PendingSeconds) && AgeOrNever(c.PressureAge) && AgeOrNever(c.BudAge) &&
                    c.ParentColony >= 0 && c.ParentColony <= LastColonyId, "invalid settlement");
                Require(c.Id > 0 && c.Id <= LastColonyId && colonies.Add(c.Id), "invalid or duplicate colony ID");
                Require(c.Leader >= 0 && c.Leader <= LastEntityId && c.Arm < (int)ColonyArm.Count && c.Crossover < (int)CrossoverMode.Count && c.BrainSlot >= -1 && c.BrainSlot < MaxColonies && !(hasWild && c.Wild), "invalid colony");
                hasWild |= c.Wild;
                Require(WorldCoordinate(c.X) && WorldCoordinate(c.Z) && PositiveOrZero(c.Storage) && c.Hunger >= 0 && c.Hunger <= 1 && Duration(c.ElectionRemaining), "invalid nest");
                Require(PositiveOrZero(c.LearningRate) && PositiveOrZero(c.GradientNorm) && PositiveOrZero(c.Entropy), "invalid colony genome");
                Require(c.CraftBest == null || c.CraftBest.Length == MaxRecipes, "invalid craft record");
                if (c.CraftBest != null)
                    foreach (byte match in c.CraftBest) Require(match <= 100, "invalid craft match");
                Require(c.Sites == null || c.Sites.Length <= MaxSitesPerColony, "too many build sites");
                if (c.Sites != null)
                    foreach (var site in c.Sites) ValidateSite(in site);
            }
            foreach (var a in Agents)
            {
                Require(a.Id > 0 && a.Id <= LastEntityId && agents.TryAdd(a.Id, a.ColonyId), "invalid or duplicate agent ID");
                Require(colonies.Contains(a.ColonyId) && a.Parent >= 0 && a.Parent < a.Id && a.Mate >= 0 && a.Mate < a.Id, "invalid colony or parent reference");
                Require(a.Caste < 4 && WorldCoordinate(a.Position.x) && WorldCoordinate(a.Position.y) && WorldCoordinate(a.Position.z), "invalid caste or position");
                Require(PositiveOrZero(a.Age) && a.Health > 0 && Finite(a.Health) && PositiveOrZero(a.Energy) &&
                    PositiveOrZero(a.Stomach) && PositiveOrZero(a.Carrying) && Duration(a.AttackRemaining) && Duration(a.ReviewRemaining), "invalid vitals");
                Require(a.HeldPrefabId >= 0 && a.HeldPrefabId < 0xF000 &&
                    (a.HeldPrefabId == 0 ? a.HeldAmount == 0 : a.HeldAmount > 0), "invalid held object");
                Require(PositiveOrZero(a.HeldEnergy) && (a.HeldCodons == null || a.HeldCodons.Length <= MaxHeldCodons) && (a.HeldPrefabId != 0 ||
                    a.HeldEnergy == 0 && a.HeldMaturity == 0 && !a.HeldInfected && !a.HeldFruit && (a.HeldCodons == null || a.HeldCodons.Length == 0)),
                    "invalid held food");
                Require(ItemQuality.IsValid(a.HeldFlaw, a.HeldDefect) && (a.HeldPrefabId != 0 || a.HeldFlaw == 0), "invalid quality of the held thing");
                Require(Finite(a.Stress) && a.Stress >= 0 && a.Stress <= 1 && PositiveOrZero(a.LonelySeconds) && a.StressLevel <= 2, "invalid stress state");
                Require((a.Regions?.Length ?? 0) <= MaxRegions && (a.Landmarks?.Length ?? 0) <= MaxLandmarks &&
                    (a.Blockages?.Length ?? 0) <= MaxLandmarks && PositiveOrZero(a.RegionSize), "invalid spatial counts");
                if (a.Connections != null)
                {
                    int count = a.Regions?.Length ?? 0;
                    Require(a.Connections.Length <= count * 8, "invalid connection count");
                    var mask = new byte[count];
                    foreach (var e in a.Connections)
                    {
                        Require(e.Origin < count && e.Direction < 8 && PositiveOrZero(e.Age) && PositiveOrZero(e.Cost)
                            && (mask[e.Origin] & (1 << e.Direction)) == 0, "invalid connection");
                        mask[e.Origin] |= (byte)(1 << e.Direction);
                    }
                }
                if (a.Regions != null)
                    foreach (var m in a.Regions)
                        Require(WorldCoordinate(m.X) && WorldCoordinate(m.Z) && PositiveOrZero(m.SeenAge) && PositiveOrZero(m.TraversalAge)
                            && WorldCoordinate(m.Height) && PositiveOrZero(m.Difficulty) && PositiveOrZero(m.Cost) && m.Strength >= 0 && m.Strength <= 1
                            && m.Danger >= 0 && m.Danger <= 1 && PositiveOrZero(m.AlarmAge), "invalid remembered region");
                if (a.Landmarks != null)
                    foreach (var m in a.Landmarks)
                        Require(WorldCoordinate(m.X) && WorldCoordinate(m.Z) && PositiveOrZero(m.Age) && PositiveOrZero(m.MissAge)
                            && m.Amount >= 0 && m.Amount <= 1 && m.Yield >= 0 && m.Yield <= 1 && m.Kind <= 5, "invalid landmark");
                if (a.Blockages != null)
                    foreach (var m in a.Blockages)
                        Require(WorldCoordinate(m.X) && WorldCoordinate(m.Z) && m.Dx >= -1 && m.Dx <= 1 && m.Dz >= -1 && m.Dz <= 1
                            && PositiveOrZero(m.Age), "invalid blockage");
                Require(a.Help == null || a.Help.Length <= MaxHelpEntries, "too many help entries");
                if (a.Help != null)
                    foreach (var h in a.Help)
                        Require(h.Partner != 0 && Finite(h.Balance) && PositiveOrZero(h.ComfortAccum) && AgeOrNever(h.BalanceAge) && AgeOrNever(h.ComfortAge) &&
                            AgeOrNever(h.GaveAge) && AgeOrNever(h.ReceivedAge) && AgeOrNever(h.MetAge), "invalid help entry");
                Require(a.Genes != null && a.Genes.Length == GeneCount, "unexpected phenotype shape");
                Require(a.BeliefOps == null ? a.BeliefArgs == null : a.BeliefArgs != null && a.BeliefOps.Length == a.BeliefArgs.Length &&
                    a.BeliefOps.Length > 0 && a.BeliefOps.Length <= MaxBeliefNodes, "invalid formula shape");
                foreach (float gene in a.Genes) Require(Finite(gene), "non-finite phenotype");
            }
            foreach (var c in Colonies)
                Require(!agents.TryGetValue(c.Leader, out int home) || home == c.Id, "leader belongs to another colony");
        }
    }
}
