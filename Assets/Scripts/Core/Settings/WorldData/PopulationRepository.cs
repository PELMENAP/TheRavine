using System.IO;
using UnityEngine;
using static TheRavine.Base.PopulationSnapshot;

namespace TheRavine.Base
{
    public static class PopulationRepository
    {
        private const uint Magic = 0x31504F50;
        private const int SettlementBytes = 2 + sizeof(int) + 7 * sizeof(float);
        private const int RegionBytesMax = 1 + sizeof(int) + MaxRegions * (sizeof(long) + sizeof(int));
        private const int HeaderBytes = 44;
        private const int ColonyBytesV10 = 48;
        private const int ColonyBytesV11 = ColonyBytesV10 + sizeof(ulong);
        private const int ColonyBytesV13 = ColonyBytesV11 + MaxRecipes;
        private const int ColonyBytes = ColonyBytesV13 + sizeof(short) + sizeof(byte);
        private const int SiteBytesV12 = sizeof(long) + 6 + sizeof(ushort) + sizeof(float) + 1;
        private const int SiteBytes = sizeof(long) + sizeof(ushort) + 5 + sizeof(ushort) + sizeof(float) + sizeof(ushort);
        private const int SiteCellBytes = 2 + 1 + sizeof(ushort) + sizeof(float);
        private const int SiteBytesMax = SiteBytes + MaxSiteCells * SiteCellBytes;
        private const int ColonyBytesMax = ColonyBytes + MaxSitesPerColony * SiteBytesMax;
        private const int AgentBytesV1 = 62 + sizeof(float) * GeneCount;
        private const int StressBytes = 2 * sizeof(float) + sizeof(byte);
        private const int AgentBytesV2 = AgentBytesV1 + StressBytes;
        private const int HelpEntryBytes = sizeof(int) + 7 * sizeof(float);
        private const int AgentBytesV3Min = AgentBytesV2 + sizeof(byte);
        private const int LineageBytes = sizeof(int) + sizeof(uint);
        private const int AgentBytesV4Min = AgentBytesV3Min + LineageBytes;
        private const int HeldBytes = 2 * sizeof(int) + sizeof(long);
        private const int AgentBytesV5Min = AgentBytesV4Min + HeldBytes;
        private const int HeldFoodBytes = sizeof(float) + 3 + 2 * sizeof(ulong) + 1;
        private const int AgentBytesV8Min = AgentBytesV5Min + HeldFoodBytes;
        private const int AgentBytesV10Min = AgentBytesV8Min + sizeof(byte);
        private const int AgentBytesV12Min = AgentBytesV10Min + 2;
        private const int BeliefNodeBytes = sizeof(byte) + sizeof(float);
        private const int AgentExtraBytes = MaxHelpEntries * HelpEntryBytes + MaxHeldCodons * sizeof(ushort) + sizeof(ushort) + MaxBeliefNodes * BeliefNodeBytes;
        private const int RegionBytes = 10 * sizeof(float) + 3;
        private const int LandmarkBytes = 6 * sizeof(float) + 2;
        private const int BlockageBytes = 2 * sizeof(int) + sizeof(float) + 3;
        private const int SpatialHeader = sizeof(float) + sizeof(ushort) + 2;
        private const int SpatialBytes = MaxRegions * RegionBytes + MaxLandmarks * (LandmarkBytes + BlockageBytes);
        private const int ConnectionBytes = 12;
        private const int EdgeBytes = MaxRegions * 8 * ConnectionBytes;
        private const int AgentBytes = sizeof(ushort) + EdgeBytes + AgentBytesV12Min + AgentExtraBytes + SpatialHeader + SpatialBytes;

        private static string FilePath(string world)
        {
            if (!WorldRegistry.TryGetSafeWorldDirectory(world, out var directory))
                throw new InvalidDataException("Invalid population directory");
            return Path.Combine(directory, "population.bin");
        }

        public static PopulationSnapshot Load(string world, int seed, long created, string digest = null)
        {
            string path = FilePath(world);
            try
            {
                using var stream = File.OpenRead(path);
                var snapshot = Read(stream, seed, created);
                if (digest != null && Digest(path) != digest) throw new InvalidDataException("Population generation mismatch");
                return snapshot;
            }
            catch (FileNotFoundException) when (digest == null) { return null; }
            catch (DirectoryNotFoundException) when (digest == null) { return null; }
        }

        internal static string Digest(string path)
        {
            using var stream = File.OpenRead(path);
            using var hash = System.Security.Cryptography.SHA256.Create();
            return System.Convert.ToBase64String(hash.ComputeHash(stream));
        }

        public static string PathOf(string world) => FilePath(world);

        public static void Save(string world, PopulationSnapshot snapshot, int seed, long created) =>
            SaveTo(FilePath(world), snapshot, seed, created);

        public static void SaveTo(string path, PopulationSnapshot snapshot, int seed, long created)
        {
            snapshot.Validate(seed, created);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            AtomicFile.Write(path, stream => Write(stream, snapshot));
        }

        public static PopulationSnapshot Read(Stream stream, int seed, long created)
        {
            try
            {
                return ReadRecords(stream, seed, created);
            }
            catch (EndOfStreamException)
            {
                throw new InvalidDataException("truncated data");
            }
        }

        private static PopulationSnapshot ReadRecords(Stream stream, int seed, long created)
        {
            Require(stream.Length >= HeaderBytes && stream.Length <= HeaderBytes + FuelBytesMax + CellBytesMax + 5 + RegionBytesMax + (long)(ColonyBytesMax + SettlementBytes + 1) * MaxColonies + (long)AgentBytes * MaxAgents, "invalid file size");
            using var r = new BinaryReader(stream, System.Text.Encoding.UTF8, true);
            Require(r.ReadUInt32() == Magic, "unknown format or version");
            int version = r.ReadInt32();
            Require(version >= MinVersion && version <= Version, "unknown format or version");
            int genes = version >= 9 ? GeneCount : GeneCountV8;
            int agentBytes = version >= 12 ? AgentBytesV12Min : version >= 10 ? AgentBytesV10Min : version >= 8 ? AgentBytesV8Min : version >= 5 ? AgentBytesV5Min : version >= 4 ? AgentBytesV4Min : version >= 3 ? AgentBytesV3Min : version >= 2 ? AgentBytesV2 : AgentBytesV1;
            agentBytes -= sizeof(float) * (GeneCount - genes);
            int colonyBytes = version >= 14 ? ColonyBytes : version >= 12 ? ColonyBytesV13 : version >= 11 ? ColonyBytesV11 : ColonyBytesV10;
            var s = new PopulationSnapshot
            {
                Seed = r.ReadInt32(), WorldCreated = r.ReadInt64(), Captured = r.ReadInt64(),
                LastEntityId = r.ReadInt32(), LastColonyId = r.ReadInt32()
            };
            int nc = r.ReadInt32(), na = r.ReadInt32();
            Require((uint)nc <= MaxColonies && (uint)na <= MaxAgents, "invalid record counts or length");
            if (version >= 15) agentBytes += SpatialHeader;
            if (version >= 16) agentBytes += sizeof(ushort);
            if (version >= 17) colonyBytes += SettlementBytes;
            if (version >= 19) colonyBytes++;
            long fixedLength = HeaderBytes + (long)nc * colonyBytes + (long)na * agentBytes;
            Require(version >= 3
                ? stream.Length >= fixedLength && stream.Length <= fixedLength + (version >= 18 ? FuelBytesMax + CellBytesMax + 5 : 0) + (version >= 17 ? RegionBytesMax : 0) + (long)na * (AgentExtraBytes + (version >= 16 ? EdgeBytes : 0) + (version >= 15 ? SpatialBytes : 0)) + (long)nc * MaxSitesPerColony * SiteBytesMax
                : stream.Length == fixedLength, "invalid record counts or length");
            Require(s.Seed == seed && s.WorldCreated == created, "world binding mismatch");
            s.Colonies = new Colony[nc];
            s.Agents = new Agent[na];
            for (int i = 0; i < nc; i++)
            {
                s.Colonies[i] = new Colony
                {
                    Id = r.ReadInt32(), Leader = r.ReadInt32(), Wild = ReadFlag(r), Arm = r.ReadByte(), Crossover = r.ReadByte(), BrainSlot = -1,
                    X = r.ReadSingle(), Z = r.ReadSingle(), Storage = r.ReadSingle(), Hunger = r.ReadSingle(),
                    LearningRate = r.ReadSingle(), GradientNorm = r.ReadSingle(), Entropy = r.ReadSingle(), ElectionRemaining = r.ReadDouble()
                };
                if (version >= 11) s.Colonies[i].Recipes = r.ReadUInt64();
                if (version >= 12)
                {
                    byte[] best = r.ReadBytes(MaxRecipes);
                    Require(best.Length == MaxRecipes, "invalid craft record");
                    s.Colonies[i].CraftBest = System.Array.TrueForAll(best, match => match == 0) ? null : best;
                }
                if (version >= 14)
                {
                    s.Colonies[i].BrainSlot = r.ReadInt16();
                    s.Colonies[i].Stage = r.ReadByte();
                }
                s.Colonies[i].Sites = ReadSites(r, stream, version);
            }
            for (int i = 0; i < na; i++)
            {
                ref var a = ref s.Agents[i];
                a.Id = r.ReadInt32();
                a.ColonyId = r.ReadInt32();
                a.Parent = r.ReadInt32();
                a.Position = new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
                a.Age = r.ReadSingle();
                a.Health = r.ReadSingle();
                a.Energy = r.ReadSingle();
                a.Stomach = r.ReadSingle();
                a.Carrying = r.ReadSingle();
                a.AttackRemaining = r.ReadDouble();
                a.ReviewRemaining = r.ReadDouble();
                a.Caste = r.ReadByte();
                a.Fixed = ReadFlag(r);
                if (version >= 2)
                {
                    a.Stress = r.ReadSingle();
                    a.LonelySeconds = r.ReadSingle();
                    a.StressLevel = r.ReadByte();
                }
                if (version >= 3)
                {
                    int helpCount = r.ReadByte();
                    Require(helpCount <= MaxHelpEntries && stream.Length - stream.Position >= (long)helpCount * HelpEntryBytes, "invalid help entry count");
                    a.Help = new HelpRecord[helpCount];
                    for (int h = 0; h < helpCount; h++)
                        a.Help[h] = new HelpRecord
                        {
                            Partner = r.ReadInt32(), Balance = r.ReadSingle(), ComfortAccum = r.ReadSingle(),
                            BalanceAge = r.ReadSingle(), ComfortAge = r.ReadSingle(), GaveAge = r.ReadSingle(),
                            ReceivedAge = r.ReadSingle(), MetAge = r.ReadSingle()
                        };
                }
                if (version >= 4)
                {
                    a.Mate = r.ReadInt32();
                    a.MateLoci = r.ReadUInt32();
                }
                if (version >= 5)
                {
                    a.HeldPrefabId = r.ReadInt32();
                    a.HeldAmount = r.ReadInt32();
                    a.HeldOrigin = r.ReadInt64();
                }
                if (version >= 8)
                {
                    a.HeldEnergy = r.ReadSingle();
                    a.HeldMaturity = r.ReadByte();
                    a.HeldInfected = ReadFlag(r);
                    a.HeldFruit = ReadFlag(r);
                    a.HeldStrainId = r.ReadUInt64();
                    a.HeldLineageId = r.ReadUInt64();
                    int codons = r.ReadByte();
                    Require(codons <= MaxHeldCodons && stream.Length - stream.Position >= (long)codons * sizeof(ushort), "invalid held codon count");
                    if (codons > 0) a.HeldCodons = new ushort[codons];
                    for (int c = 0; c < codons; c++) a.HeldCodons[c] = r.ReadUInt16();
                }
                if (version >= 12)
                {
                    a.HeldFlaw = r.ReadByte();
                    a.HeldDefect = r.ReadByte();
                }
                a.Genes = new float[GeneCount];
                for (int g = 0; g < genes; g++) a.Genes[g] = r.ReadSingle();
                FillMissingGenes(a.Genes, genes);
                if (version >= 10) ReadBelief(r, stream, ref a);
                if (version >= 15) ReadSpatial(r, stream, ref a);
                if (version >= 16)
                {
                    int count = r.ReadUInt16();
                    Require(count <= (a.Regions?.Length ?? 0) * 8 && stream.Length - stream.Position >= count * ConnectionBytes,
                        "invalid spatial connections");
                    if (count > 0) a.Connections = new Connection[count];
                    for (int j = 0; j < count; j++)
                        a.Connections[j] = new Connection
                        {
                            Origin = r.ReadUInt16(), Direction = r.ReadByte(), Strength = r.ReadByte(),
                            Age = r.ReadSingle(), Cost = r.ReadSingle()
                        };
                }
            }
            if (version >= 17)
            {
                s.Explore = ReadFlag(r);
                int count = r.ReadInt32();
                Require((uint)count <= MaxRegions, "invalid settlement count");
                s.Settlements = new System.Collections.Generic.Dictionary<long, int>(count);
                for (int i = 0; i < count; i++)
                {
                    long key = r.ReadInt64();
                    int id = r.ReadInt32();
                    Require(id >= -2 && id <= s.LastColonyId && s.Settlements.TryAdd(key, id), "invalid settlement region");
                }
                for (int i = 0; i < nc; i++)
                {
                    ref var c = ref s.Colonies[i];
                    c.Persistent = ReadFlag(r); c.Far = ReadFlag(r); c.ParentColony = r.ReadInt32();
                    c.Fuel = r.ReadSingle(); c.Harvest = r.ReadSingle(); c.Cold = r.ReadSingle();
                    c.BuildCredit = r.ReadSingle(); c.PendingSeconds = r.ReadSingle();
                    c.PressureAge = r.ReadSingle(); c.BudAge = r.ReadSingle();
                    if (version >= 19) c.PatternCode = r.ReadByte();
                }
            }
            if (version >= 18)
            {
                int sites = r.ReadInt32();
                Require((uint)sites <= MaxAgents && stream.Length - stream.Position >= sites * 12L + 5, "invalid fuel sites");
                s.FuelSites = new System.Collections.Generic.Dictionary<long, float>(sites);
                for (int i = 0; i < sites; i++)
                    Require(s.FuelSites.TryAdd(r.ReadInt64(), r.ReadSingle()), "duplicate fuel site");
                s.WildFounded = ReadFlag(r);
                int chunks = r.ReadInt32();
                Require((uint)chunks <= MaxAgents && stream.Length - stream.Position >= chunks * 12L
                    && stream.Length - stream.Position <= CellBytesMax, "invalid biosphere length");
                s.CellChunks = new System.Collections.Generic.Dictionary<long, byte[]>(chunks);
                for (int i = 0; i < chunks; i++)
                {
                    long key = r.ReadInt64();
                    int bytes = r.ReadInt32();
                    Require(bytes >= 0 && bytes <= stream.Length - stream.Position, "invalid biosphere record");
                    Require(s.CellChunks.TryAdd(key, r.ReadBytes(bytes)), "duplicate biosphere chunk");
                }
            }
            Require(stream.Position == stream.Length, "trailing data");
            s.Validate(seed, created);
            return s;
        }

        private static void ReadSpatial(BinaryReader r, Stream stream, ref Agent a)
        {
            a.RegionSize = r.ReadSingle();
            int cells = r.ReadUInt16(), places = r.ReadByte(), blocks = r.ReadByte();
            Require(cells <= MaxRegions && places <= MaxLandmarks && blocks <= MaxLandmarks &&
                stream.Length - stream.Position >= cells * RegionBytes + places * LandmarkBytes + blocks * BlockageBytes, "invalid spatial record sizes");
            if (cells > 0) a.Regions = new Region[cells];
            if (places > 0) a.Landmarks = new Landmark[places];
            if (blocks > 0) a.Blockages = new Blockage[blocks];
            for (int i = 0; i < cells; i++)
                a.Regions[i] = new Region
                {
                    X = r.ReadSingle(), Z = r.ReadSingle(), SeenAge = r.ReadSingle(), TraversalAge = r.ReadSingle(), Height = r.ReadSingle(),
                    Difficulty = r.ReadSingle(), Cost = r.ReadSingle(), Strength = r.ReadSingle(), Danger = r.ReadSingle(), AlarmAge = r.ReadSingle(),
                    Links = r.ReadByte(), Visits = r.ReadByte(), Failures = r.ReadByte()
                };
            for (int i = 0; i < places; i++)
                a.Landmarks[i] = new Landmark
                {
                    X = r.ReadSingle(), Z = r.ReadSingle(), Age = r.ReadSingle(), Amount = r.ReadSingle(), Yield = r.ReadSingle(),
                    MissAge = r.ReadSingle(), Kind = r.ReadByte(), Failures = r.ReadByte()
                };
            for (int i = 0; i < blocks; i++)
                a.Blockages[i] = new Blockage
                {
                    X = r.ReadInt32(), Z = r.ReadInt32(), Dx = r.ReadSByte(), Dz = r.ReadSByte(), Age = r.ReadSingle(), Obstacle = r.ReadBoolean()
                };
        }

        private static void WriteSpatial(BinaryWriter w, in Agent a)
        {
            w.Write(a.RegionSize);
            w.Write((ushort)(a.Regions?.Length ?? 0));
            w.Write((byte)(a.Landmarks?.Length ?? 0));
            w.Write((byte)(a.Blockages?.Length ?? 0));
            if (a.Regions != null)
                foreach (var m in a.Regions)
                {
                    w.Write(m.X); w.Write(m.Z); w.Write(m.SeenAge); w.Write(m.TraversalAge); w.Write(m.Height);
                    w.Write(m.Difficulty); w.Write(m.Cost); w.Write(m.Strength); w.Write(m.Danger); w.Write(m.AlarmAge);
                    w.Write(m.Links); w.Write(m.Visits); w.Write(m.Failures);
                }
            if (a.Landmarks != null)
                foreach (var m in a.Landmarks)
                {
                    w.Write(m.X); w.Write(m.Z); w.Write(m.Age); w.Write(m.Amount); w.Write(m.Yield);
                    w.Write(m.MissAge); w.Write(m.Kind); w.Write(m.Failures);
                }
            if (a.Blockages != null)
                foreach (var m in a.Blockages)
                {
                    w.Write(m.X); w.Write(m.Z); w.Write(m.Dx); w.Write(m.Dz); w.Write(m.Age); w.Write(m.Obstacle);
                }
        }

        private static void ReadBelief(BinaryReader r, Stream stream, ref Agent a)
        {
            int nodes = r.ReadByte();
            if (nodes == 0) return;
            Require(nodes <= MaxBeliefNodes && stream.Length - stream.Position >= sizeof(ushort) + (long)nodes * BeliefNodeBytes, "invalid formula node count");
            a.BeliefDepth = r.ReadUInt16();
            a.BeliefOps = r.ReadBytes(nodes);
            a.BeliefArgs = new float[nodes];
            for (int k = 0; k < nodes; k++) a.BeliefArgs[k] = r.ReadSingle();
        }

        private static void WriteBelief(BinaryWriter w, in Agent a)
        {
            int nodes = a.BeliefOps != null ? a.BeliefOps.Length : 0;
            Require(nodes <= MaxBeliefNodes, "too many formula nodes");
            w.Write((byte)nodes);
            if (nodes == 0) return;
            w.Write(a.BeliefDepth);
            w.Write(a.BeliefOps);
            for (int k = 0; k < nodes; k++) w.Write(a.BeliefArgs[k]);
        }

        private static Site[] ReadSites(BinaryReader r, Stream stream, int version)
        {
            bool wide = version >= 13;
            int siteBytes = wide ? SiteBytes : SiteBytesV12;
            int count = r.ReadByte();
            Require(count <= MaxSitesPerColony && stream.Length - stream.Position >= (long)count * siteBytes, "invalid build site count");
            if (count == 0) return null;
            var sites = new Site[count];
            for (int i = 0; i < count; i++)
            {
                ref var site = ref sites[i];
                site.Anchor = r.ReadInt64();
                site.Next = wide ? r.ReadUInt16() : r.ReadByte();
                site.HalfX = r.ReadByte();
                site.HalfY = r.ReadByte();
                site.Height = r.ReadByte();
                site.Ring = r.ReadByte();
                site.Walls = r.ReadByte();
                site.Footprint = r.ReadUInt16();
                site.StorageShare = r.ReadSingle();
                int cells = wide ? r.ReadUInt16() : r.ReadByte();
                Require(cells <= MaxSiteCells && stream.Length - stream.Position >= (long)cells * SiteCellBytes, "invalid build site cell count");
                site.Cells = new SiteCell[cells];
                for (int c = 0; c < cells; c++)
                    site.Cells[c] = new SiteCell
                    {
                        X = r.ReadSByte(), Y = r.ReadSByte(), Level = r.ReadByte(), ObjectId = r.ReadUInt16(), RepairAge = r.ReadSingle()
                    };
            }
            return sites;
        }

        private static void WriteSites(BinaryWriter w, Site[] sites)
        {
            int count = sites != null ? sites.Length : 0;
            Require(count <= MaxSitesPerColony, "too many build sites");
            w.Write((byte)count);
            for (int i = 0; i < count; i++)
            {
                var site = sites[i];
                int cells = site.Cells != null ? site.Cells.Length : 0;
                Require(cells <= MaxSiteCells, "too many build site cells");
                w.Write(site.Anchor);
                w.Write(site.Next);
                w.Write(site.HalfX);
                w.Write(site.HalfY);
                w.Write(site.Height);
                w.Write(site.Ring);
                w.Write(site.Walls);
                w.Write(site.Footprint);
                w.Write(site.StorageShare);
                w.Write((ushort)cells);
                for (int c = 0; c < cells; c++)
                {
                    var cell = site.Cells[c];
                    w.Write(cell.X);
                    w.Write(cell.Y);
                    w.Write(cell.Level);
                    w.Write(cell.ObjectId);
                    w.Write(cell.RepairAge);
                }
            }
        }

        private static bool ReadFlag(BinaryReader r)
        {
            byte flag = r.ReadByte();
            Require(flag <= 1, "invalid flag");
            return flag == 1;
        }

        public static void Write(Stream stream, PopulationSnapshot s)
        {
            using var w = new BinaryWriter(stream, System.Text.Encoding.UTF8, true);
            w.Write(Magic);
            int version = 14;
            foreach (var agent in s.Agents)
            {
                if (agent.Connections != null) { version = 16; break; }
                if (agent.Regions != null || agent.Landmarks != null || agent.Blockages != null) version = 15;
            }
            if (s.Settlements != null)
            {
                version = s.FuelSites?.Count > 0 || s.CellChunks?.Count > 0 || s.WildFounded ? 18 : 17;
                foreach (var colony in s.Colonies)
                    if (colony.PatternCode != 0) { version = Version; break; }
            }
            w.Write(version);
            w.Write(s.Seed);
            w.Write(s.WorldCreated);
            w.Write(s.Captured);
            w.Write(s.LastEntityId);
            w.Write(s.LastColonyId);
            w.Write(s.Colonies.Length);
            w.Write(s.Agents.Length);
            foreach (var c in s.Colonies)
            {
                w.Write(c.Id);
                w.Write(c.Leader);
                w.Write(c.Wild);
                w.Write(c.Arm);
                w.Write(c.Crossover);
                w.Write(c.X);
                w.Write(c.Z);
                w.Write(c.Storage);
                w.Write(c.Hunger);
                w.Write(c.LearningRate);
                w.Write(c.GradientNorm);
                w.Write(c.Entropy);
                w.Write(c.ElectionRemaining);
                w.Write(c.Recipes);
                for (int m = 0; m < MaxRecipes; m++) w.Write(c.CraftBest != null ? c.CraftBest[m] : (byte)0);
                w.Write(c.BrainSlot);
                w.Write(c.Stage);
                WriteSites(w, c.Sites);
            }
            foreach (var a in s.Agents)
            {
                w.Write(a.Id);
                w.Write(a.ColonyId);
                w.Write(a.Parent);
                w.Write(a.Position.x);
                w.Write(a.Position.y);
                w.Write(a.Position.z);
                w.Write(a.Age);
                w.Write(a.Health);
                w.Write(a.Energy);
                w.Write(a.Stomach);
                w.Write(a.Carrying);
                w.Write(a.AttackRemaining);
                w.Write(a.ReviewRemaining);
                w.Write(a.Caste);
                w.Write(a.Fixed);
                w.Write(a.Stress);
                w.Write(a.LonelySeconds);
                w.Write(a.StressLevel);
                int helpCount = a.Help != null ? a.Help.Length : 0;
                Require(helpCount <= MaxHelpEntries, "too many help entries");
                w.Write((byte)helpCount);
                for (int h = 0; h < helpCount; h++)
                {
                    var e = a.Help[h];
                    w.Write(e.Partner);
                    w.Write(e.Balance);
                    w.Write(e.ComfortAccum);
                    w.Write(e.BalanceAge);
                    w.Write(e.ComfortAge);
                    w.Write(e.GaveAge);
                    w.Write(e.ReceivedAge);
                    w.Write(e.MetAge);
                }
                w.Write(a.Mate);
                w.Write(a.MateLoci);
                w.Write(a.HeldPrefabId);
                w.Write(a.HeldAmount);
                w.Write(a.HeldOrigin);
                w.Write(a.HeldEnergy);
                w.Write(a.HeldMaturity);
                w.Write(a.HeldInfected);
                w.Write(a.HeldFruit);
                w.Write(a.HeldStrainId);
                w.Write(a.HeldLineageId);
                int codons = a.HeldCodons != null ? a.HeldCodons.Length : 0;
                Require(codons <= MaxHeldCodons, "too many held codons");
                w.Write((byte)codons);
                for (int c = 0; c < codons; c++) w.Write(a.HeldCodons[c]);
                w.Write(a.HeldFlaw);
                w.Write(a.HeldDefect);
                foreach (float gene in a.Genes) w.Write(gene);
                WriteBelief(w, in a);
                if (version >= 15) WriteSpatial(w, in a);
                if (version >= 16)
                {
                    w.Write((ushort)(a.Connections?.Length ?? 0));
                    if (a.Connections != null)
                        foreach (var e in a.Connections)
                        {
                            w.Write(e.Origin); w.Write(e.Direction); w.Write(e.Strength);
                            w.Write(e.Age); w.Write(e.Cost);
                        }
                }
            }
            if (version >= 17)
            {
                w.Write(s.Explore);
                w.Write(s.Settlements.Count);
                foreach (var pair in s.Settlements) { w.Write(pair.Key); w.Write(pair.Value); }
                foreach (var c in s.Colonies)
                {
                    w.Write(c.Persistent); w.Write(c.Far); w.Write(c.ParentColony);
                    w.Write(c.Fuel); w.Write(c.Harvest); w.Write(c.Cold);
                    w.Write(c.BuildCredit); w.Write(c.PendingSeconds);
                    w.Write(c.PressureAge); w.Write(c.BudAge);
                    if (version >= 19) w.Write(c.PatternCode);
                }
            }
            if (version >= 18)
            {
                w.Write(s.FuelSites?.Count ?? 0);
                if (s.FuelSites != null)
                    foreach (var site in s.FuelSites) { w.Write(site.Key); w.Write(site.Value); }
                w.Write(s.WildFounded);
                w.Write(s.CellChunks?.Count ?? 0);
                if (s.CellChunks != null)
                    foreach (var chunk in s.CellChunks)
                    {
                        w.Write(chunk.Key);
                        w.Write(chunk.Value.Length);
                        w.Write(chunk.Value);
                    }
            }
        }
    }
}
