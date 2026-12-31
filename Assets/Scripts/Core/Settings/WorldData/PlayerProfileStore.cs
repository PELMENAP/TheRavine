using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Security;
using System.Threading;


namespace TheRavine.Base
{
    public sealed class PlayerProfileStore
    {
        public const int TokenBytes = 32;
        private const int Magic = 0x46505256;
        private const int Version = 10;
        public const int MaxGenes = 256;
        private const float MaxGeneMagnitude = 1e6f;
        private const int MaxSkills = 64;
        private const int SkillGenes = 6;
        private const int SkillForest = 4;
        private const int MaxSkillBridges = 15;
        public const int MaxSlots = 256;
        public const int MaxReturns = 64;
        public const int MaxIdBytes = 256;
        private const long MaxFileBytes = 2048L + MaxSlots * (MaxIdBytes + 15L) + MaxGenes * 4L + MaxReturns * 8L + 72L;
        private static readonly UTF8Encoding TextEncoding = new(false, true);
        private string _directory;

        public PlayerProfileStore(string worldId) => Rebind(worldId);

        public void Rebind(string worldId)
        {
            if (!WorldRegistry.TryGetSafeWorldDirectory(worldId, out string root))
                throw new ArgumentException("Invalid world id", nameof(worldId));
            _directory = Path.Combine(root, "players");
            Directory.CreateDirectory(_directory);
        }

        public bool HasProfiles
        {
            get
            {
                using var files = Directory.EnumerateFiles(_directory, "*.player").GetEnumerator();
                return files.MoveNext();
            }
        }

        public PlayerProfileData Issue(out byte[] token)
        {
            token = new byte[TokenBytes];
            using (var random = RandomNumberGenerator.Create()) random.GetBytes(token);
            Guid id;
            do id = Guid.NewGuid(); while (File.Exists(PathOf(id)));
            var profile = new PlayerProfileData { Id = id, TokenHash = Hash(token) };
            Save(profile);
            return profile;
        }

        public bool Authenticate(Guid id, byte[] token, out PlayerProfileData profile)
        {
            profile = null;
            if (id == Guid.Empty || token == null || token.Length != TokenBytes || !TryLoad(id, out PlayerProfileData found)) return false;
            byte[] candidate = Hash(token);
            bool valid = CryptographicOperations.FixedTimeEquals(candidate, found.TokenHash);
            Array.Clear(candidate, 0, candidate.Length);
            if (!valid) return false;
            profile = found;
            return true;
        }

        public bool AuthenticateProof(Guid id, byte[] challenge, byte[] proof, out PlayerProfileData profile)
        {
            profile = null;
            if (id == Guid.Empty || challenge == null || challenge.Length != TokenBytes || proof == null || proof.Length != TokenBytes ||
                !TryLoad(id, out PlayerProfileData found)) return false;
            byte[] expected = ProofFromHash(found.TokenHash, challenge);
            bool valid = CryptographicOperations.FixedTimeEquals(proof, expected);
            Array.Clear(expected, 0, expected.Length);
            if (!valid) return false;
            profile = found;
            return true;
        }

        public static byte[] CreateProof(byte[] token, byte[] challenge)
        {
            if (token == null || token.Length != TokenBytes || challenge == null || challenge.Length != TokenBytes)
                throw new ArgumentException("Invalid profile challenge");
            byte[] hash = Hash(token);
            try { return ProofFromHash(hash, challenge); }
            finally { Array.Clear(hash, 0, hash.Length); }
        }

        private static byte[] ProofFromHash(byte[] hash, byte[] challenge)
        {
            using var hmac = new HMACSHA256(hash);
            return hmac.ComputeHash(challenge);
        }

        internal string StagingDirectory { get; set; }

        public void Save(PlayerProfileData profile)
        {
            if (!Valid(profile)) throw new ArgumentException("Invalid player profile", nameof(profile));
            string path = PathOf(profile.Id);
            if (StagingDirectory != null)
            {
                Directory.CreateDirectory(StagingDirectory);
                path = Path.Combine(StagingDirectory, Path.GetFileName(path));
            }
            AtomicFile.Write(path, stream =>
            {
                using var writer = new BinaryWriter(stream, TextEncoding, true);
                writer.Write(Magic);
                writer.Write(Version);
                writer.Write(profile.Id.ToByteArray());
                writer.Write(profile.TokenHash);
                writer.Write(profile.HasBody);
                writer.Write(profile.Position.x);
                writer.Write(profile.Position.y);
                writer.Write(profile.Position.z);
                writer.Write(profile.Health);
                writer.Write(profile.Energy);
                writer.Write(profile.Inventory.Length);
                foreach (SerializableInventorySlot slot in profile.Inventory)
                {
                    writer.Write(slot.isEmpty);
                    writer.Write(slot.amount);
                    byte[] title = TextEncoding.GetBytes(slot.title);
                    writer.Write(title.Length);
                    writer.Write(title);
                    writer.Write(slot.maxStack);
                    writer.Write(slot.flaw);
                    writer.Write(slot.defect);
                }
                WriteSkills(writer, profile.Skills);
                writer.Write(profile.HasInventoryLayout);
                WriteBody(writer, profile.Body);
                writer.Write(profile.Money);
                writer.Write(profile.MoneyRound);
                int returns = profile.ReturnGoods?.Length ?? 0;
                writer.Write(returns);
                for (int i = 0; i < returns; i++)
                {
                    writer.Write(profile.ReturnGoods[i]);
                    writer.Write(profile.ReturnCounts[i]);
                }
                writer.Write(profile.Deeds);
                writer.Write(profile.Generation);
                writer.Write(profile.Recipes);
            });
        }

        public bool TryLoad(Guid id, out PlayerProfileData profile)
        {
            profile = null;
            if (id == Guid.Empty) return false;
            string path = PathOf(id);
            try
            {
                if (!AtomicFile.TryReadAllBytes(path, MaxFileBytes, out byte[] bytes)) return false;
                using var reader = new BinaryReader(new MemoryStream(bytes), TextEncoding);
                if (reader.ReadInt32() != Magic) return false;
                int version = reader.ReadInt32();
                if (version < 1 || version > Version) return false;
                byte[] idBytes = reader.ReadBytes(16);
                byte[] hash = reader.ReadBytes(TokenBytes);
                if (idBytes.Length != 16 || hash.Length != TokenBytes || new Guid(idBytes) != id) return false;
                var loaded = new PlayerProfileData
                {
                    Id = id,
                    TokenHash = hash,
                    HasBody = reader.ReadBoolean(),
                    Position = new WorldState.Vec3 { x = reader.ReadSingle(), y = reader.ReadSingle(), z = reader.ReadSingle() },
                    Health = reader.ReadSingle(),
                    Energy = reader.ReadSingle()
                };
                int count = reader.ReadInt32();
                if (count < 0 || count > MaxSlots || reader.BaseStream.Length - reader.BaseStream.Position < count * 9L) return false;
                loaded.Inventory = new SerializableInventorySlot[count];
                for (int i = 0; i < count; i++)
                {
                    bool empty = reader.ReadBoolean();
                    int amount = reader.ReadInt32();
                    int length = reader.ReadInt32();
                    if (length < 0 || length > MaxIdBytes || length > reader.BaseStream.Length - reader.BaseStream.Position) return false;
                    string title = TextEncoding.GetString(reader.ReadBytes(length));
                    int maxStack = version >= 3 ? reader.ReadInt32() : 0;
                    byte flaw = version >= 8 ? reader.ReadByte() : (byte)0;
                    byte defect = version >= 8 ? reader.ReadByte() : (byte)0;
                    loaded.Inventory[i] = new SerializableInventorySlot
                    {
                        isEmpty = empty, title = title, amount = amount, maxStack = maxStack, flaw = flaw, defect = defect
                    };
                }
                if (version >= 2 && !TryReadSkills(reader, version, out loaded.Skills)) return false;
                if (version >= 4) loaded.HasInventoryLayout = reader.ReadBoolean();
                if (version >= 5 && !TryReadBody(reader, out loaded.Body)) return false;
                loaded.MoneyRound = 0;
                if (version >= 6)
                {
                    loaded.Money = reader.ReadInt64();
                    loaded.MoneyRound = reader.ReadInt64();
                    int returns = reader.ReadInt32();
                    if (returns < 0 || returns > MaxReturns || reader.BaseStream.Length - reader.BaseStream.Position < returns * 8L) return false;
                    if (returns > 0)
                    {
                        loaded.ReturnGoods = new int[returns];
                        loaded.ReturnCounts = new int[returns];
                        for (int i = 0; i < returns; i++)
                        {
                            loaded.ReturnGoods[i] = reader.ReadInt32();
                            loaded.ReturnCounts[i] = reader.ReadInt32();
                        }
                    }
                }
                if (version >= 7)
                {
                    loaded.Deeds = reader.ReadUInt32();
                    loaded.Generation = reader.ReadInt32();
                }
                if (version >= 9) loaded.Recipes = reader.ReadUInt64();
                if (reader.BaseStream.Position != reader.BaseStream.Length || !Valid(loaded)) return false;
                profile = loaded;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is DecoderFallbackException)
            {
                return false;
            }
        }

        private static void WriteBody(BinaryWriter writer, PlayerBodySave body)
        {
            writer.Write(body != null);
            if (body == null) return;
            writer.Write(body.Genes.Length);
            foreach (float gene in body.Genes) writer.Write(gene);
            writer.Write(body.Age);
            writer.Write(body.MateLoci);
            writer.Write(body.BodyId);
            writer.Write(body.ParentId);
            writer.Write(body.MateId);
            writer.Write(body.ColonyId);
        }

        private static bool TryReadBody(BinaryReader reader, out PlayerBodySave body)
        {
            body = null;
            if (!reader.ReadBoolean()) return true;
            int count = reader.ReadInt32();
            if (count <= 0 || count > MaxGenes || reader.BaseStream.Length - reader.BaseStream.Position < count * 4L + 24L) return false;
            var value = new PlayerBodySave { Genes = new float[count] };
            for (int i = 0; i < count; i++) value.Genes[i] = reader.ReadSingle();
            value.Age = reader.ReadSingle();
            value.MateLoci = reader.ReadUInt32();
            value.BodyId = reader.ReadInt32();
            value.ParentId = reader.ReadInt32();
            value.MateId = reader.ReadInt32();
            value.ColonyId = reader.ReadInt32();
            if (!ValidBody(value)) return false;
            body = value;
            return true;
        }

        private static bool ValidBody(PlayerBodySave body)
        {
            if (body == null) return true;
            if (body.Genes == null || body.Genes.Length == 0 || body.Genes.Length > MaxGenes || !math.isfinite(body.Age) || body.Age < 0f ||
                body.BodyId < 0 || body.ParentId < 0 || body.MateId < 0 || body.ColonyId < 0) return false;
            foreach (float gene in body.Genes)
                if (!math.isfinite(gene) || math.abs(gene) > MaxGeneMagnitude) return false;
            return true;
        }

        private static void WriteSkills(BinaryWriter writer, PlayerSkillSave skills)
        {
            writer.Write(skills != null);
            if (skills == null) return;
            writer.Write(skills.skillCount);
            foreach (float value in skills.genes) writer.Write(value);
            foreach (float value in skills.forest) writer.Write(value);
            for (int i = 0; i < skills.skillCount; i++)
            {
                writer.Write(skills.levels[i]);
                writer.Write(skills.peaks[i]);
                writer.Write(skills.active[i]);
            }
            writer.Write(skills.islandMask);
            writer.Write(skills.prunedMask);
            writer.Write(skills.bridges.Length);
            foreach (ushort bridge in skills.bridges) writer.Write(bridge);
            writer.Write(skills.phiPeak);
            writer.Write(skills.spentEdgePoints);
            writer.Write(skills.autoMode);
            writer.Write(skills.xpPool);
        }

        private static bool TryReadSkills(BinaryReader reader, int version, out PlayerSkillSave skills)
        {
            skills = null;
            if (!reader.ReadBoolean()) return true;
            int count = reader.ReadInt32();
            if (count < 0 || count > MaxSkills || reader.BaseStream.Length - reader.BaseStream.Position <
                (SkillGenes + SkillForest) * 4L + count * 16L + 26L) return false;
            var value = new PlayerSkillSave
            {
                skillCount = count, genes = new float[SkillGenes], forest = new float[SkillForest],
                levels = new float[count], peaks = new float[count], active = new ulong[count]
            };
            for (int i = 0; i < value.genes.Length; i++) value.genes[i] = reader.ReadSingle();
            for (int i = 0; i < value.forest.Length; i++) value.forest[i] = reader.ReadSingle();
            for (int i = 0; i < count; i++)
            {
                value.levels[i] = reader.ReadSingle();
                value.peaks[i] = reader.ReadSingle();
                value.active[i] = reader.ReadUInt64();
            }
            value.islandMask = reader.ReadUInt64();
            value.prunedMask = reader.ReadUInt64();
            int bridges = reader.ReadInt32();
            if (bridges < 0 || bridges > MaxSkillBridges || reader.BaseStream.Length - reader.BaseStream.Position < bridges * 2L + (version >= 10 ? 10L : 6L)) return false;
            value.bridges = new ushort[bridges];
            for (int i = 0; i < bridges; i++) value.bridges[i] = reader.ReadUInt16();
            value.phiPeak = reader.ReadSingle();
            value.spentEdgePoints = reader.ReadByte();
            value.autoMode = reader.ReadBoolean();
            if (version >= 10) value.xpPool = reader.ReadSingle();
            if (!ValidSkills(value)) return false;
            skills = value;
            return true;
        }

        private static bool ValidSkills(PlayerSkillSave skills)
        {
            if (skills == null) return true;
            if (!math.isfinite(skills.xpPool) || skills.xpPool < 0f) return false;
            int count = skills.skillCount;
            if (count < 0 || count > MaxSkills || skills.genes == null || skills.genes.Length != SkillGenes ||
                skills.forest == null || skills.forest.Length != SkillForest || skills.levels == null || skills.levels.Length != count ||
                skills.peaks == null || skills.peaks.Length != count || skills.active == null || skills.active.Length != count ||
                skills.bridges == null || skills.bridges.Length > MaxSkillBridges || !math.isfinite(skills.phiPeak)) return false;
            foreach (float value in skills.genes) if (!math.isfinite(value)) return false;
            foreach (float value in skills.forest) if (!math.isfinite(value)) return false;
            foreach (float value in skills.levels) if (!math.isfinite(value) || value < 0f) return false;
            foreach (float value in skills.peaks) if (!math.isfinite(value) || value < 0f) return false;
            return true;
        }

        private static bool ValidReturns(int[] goods, int[] counts)
        {
            if (goods == null || counts == null) return goods == null && counts == null;
            if (goods.Length != counts.Length || goods.Length > MaxReturns) return false;
            for (int i = 0; i < goods.Length; i++)
                if (goods[i] < 0 || counts[i] <= 0) return false;
            return true;
        }

        private string PathOf(Guid id) => Path.Combine(_directory, id.ToString("N") + ".player");

        private static byte[] Hash(byte[] token)
        {
            using var sha = SHA256.Create();
            return sha.ComputeHash(token);
        }

        private static bool Valid(PlayerProfileData profile)
        {
            if (profile == null || profile.Id == Guid.Empty || profile.TokenHash == null || profile.TokenHash.Length != TokenBytes ||
                profile.Inventory == null || profile.Inventory.Length > MaxSlots ||
                !math.isfinite(profile.Position.x) || !math.isfinite(profile.Position.y) || !math.isfinite(profile.Position.z) ||
                !math.isfinite(profile.Health) || !math.isfinite(profile.Energy) || profile.Health < 0f || profile.Energy < 0f ||
                !ValidSkills(profile.Skills) || !ValidBody(profile.Body) || profile.Money < 0 || profile.MoneyRound < -1 || profile.Generation < 1 ||
                !ValidReturns(profile.ReturnGoods, profile.ReturnCounts)) return false;
            try
            {
                foreach (SerializableInventorySlot slot in profile.Inventory)
                {
                    if (slot == null || slot.title == null || slot.amount < 0 || slot.maxStack < 0 ||
                        (slot.maxStack > 0 && slot.amount > slot.maxStack) || TextEncoding.GetByteCount(slot.title) > MaxIdBytes ||
                        !ItemQuality.IsValid(slot.flaw, slot.defect) ||
                        (slot.isEmpty ? slot.amount != 0 || slot.flaw != 0 : slot.amount == 0 || slot.title.Length == 0)) return false;
                }
                return true;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
        }
    }
}
