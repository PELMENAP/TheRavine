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
    public class WorldStateRepository : IFileManager<string, WorldState>
    {
        private readonly IAsyncPersistentStorage _storage;
        private const string WorldsListKey = "worlds_list";
        private const string WorldKeyPrefix  = "world_data_";

        public WorldStateRepository(IAsyncPersistentStorage storage)
        {
            _storage = storage;
        }

        public async UniTask SaveAsync(string worldId, WorldState data)
        {
            string key = WorldKeyPrefix + worldId;
            await _storage.SaveAsync(key, data);

            var list = await ListIdsAsync() as List<string>;
            if (!list.Contains(worldId))
            {
                list.Add(worldId);
                await _storage.SaveAsync(WorldsListKey, list);
            }
        }

        public async UniTask<WorldState> LoadAsync(string worldId)
        {
            string key = WorldKeyPrefix + worldId;
            WorldState state = await _storage.LoadAsync<WorldState>(key);
            state?.MigrateStarterKit();
            return state;
        }

        public UniTask<bool> ExistsAsync(string worldId) => ExistsAsync(worldId, default);

        public async UniTask<bool> ExistsAsync(string worldId, CancellationToken ct)
        {
            string key = WorldKeyPrefix + worldId;
            return await _storage.ExistsAsync(key, ct);
        }

        public async UniTask DeleteAsync(string worldId)
        {
            string key = WorldKeyPrefix + worldId;
            await _storage.DeleteAsync(key);

            var list = await ListIdsAsync() as List<string>;
            if (list.Remove(worldId))
                await _storage.SaveAsync(WorldsListKey, list);
        }

        public UniTask<IReadOnlyList<string>> ListIdsAsync() => ListIdsAsync(default);

        public async UniTask<IReadOnlyList<string>> ListIdsAsync(CancellationToken ct)
        {
            var list = await _storage.LoadAsync<List<string>>(WorldsListKey, ct);
            return list ?? new List<string>();
        }
    }
    public sealed class PlayerProfileData
    {
        public Guid Id;
        public byte[] TokenHash;
        public bool HasBody;
        public WorldState.Vec3 Position;
        public float Health;
        public float Energy;
        public PlayerSkillSave Skills;
        public SerializableInventorySlot[] Inventory = Array.Empty<SerializableInventorySlot>();
        public bool HasInventoryLayout;
    }

    public sealed class PlayerProfileStore
    {
        public const int TokenBytes = 32;
        private const int Magic = 0x46505256;
        private const int Version = 4;
        private const int MaxSkills = 64;
        private const int SkillGenes = 6;
        private const int SkillForest = 4;
        private const int MaxSkillBridges = 15;
        public const int MaxSlots = 256;
        public const int MaxIdBytes = 256;
        private const long MaxFileBytes = 2048L + MaxSlots * (MaxIdBytes + 13L);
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

        public void Save(PlayerProfileData profile)
        {
            if (!Valid(profile)) throw new ArgumentException("Invalid player profile", nameof(profile));
            AtomicFile.Write(PathOf(profile.Id), stream =>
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
                }
                WriteSkills(writer, profile.Skills);
                writer.Write(profile.HasInventoryLayout);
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
                    loaded.Inventory[i] = new SerializableInventorySlot { isEmpty = empty, title = title, amount = amount, maxStack = maxStack };
                }
                if (version >= 2 && !TryReadSkills(reader, out loaded.Skills)) return false;
                if (version >= 4) loaded.HasInventoryLayout = reader.ReadBoolean();
                if (reader.BaseStream.Position != reader.BaseStream.Length || !Valid(loaded)) return false;
                profile = loaded;
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is DecoderFallbackException)
            {
                return false;
            }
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
        }

        private static bool TryReadSkills(BinaryReader reader, out PlayerSkillSave skills)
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
            if (bridges < 0 || bridges > MaxSkillBridges || reader.BaseStream.Length - reader.BaseStream.Position < bridges * 2L + 6L) return false;
            value.bridges = new ushort[bridges];
            for (int i = 0; i < bridges; i++) value.bridges[i] = reader.ReadUInt16();
            value.phiPeak = reader.ReadSingle();
            value.spentEdgePoints = reader.ReadByte();
            value.autoMode = reader.ReadBoolean();
            if (!ValidSkills(value)) return false;
            skills = value;
            return true;
        }

        private static bool ValidSkills(PlayerSkillSave skills)
        {
            if (skills == null) return true;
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
                !ValidSkills(profile.Skills)) return false;
            try
            {
                foreach (SerializableInventorySlot slot in profile.Inventory)
                {
                    if (slot == null || slot.title == null || slot.amount < 0 || slot.maxStack < 0 ||
                        (slot.maxStack > 0 && slot.amount > slot.maxStack) || TextEncoding.GetByteCount(slot.title) > MaxIdBytes ||
                        (slot.isEmpty ? slot.amount != 0 : slot.amount == 0 || slot.title.Length == 0)) return false;
                }
                return true;
            }
            catch (EncoderFallbackException)
            {
                return false;
            }
        }
    }
    public static class PlayerAdmissionProtocol
    {
        public const int RequestBytes = 1 + PlayerProfileStore.TokenBytes + 16 + PlayerProfileStore.TokenBytes;
        private const string Prefix = "ravine-profile-v1";
        private const int MaxReasonLength = 512;
        private static readonly UTF8Encoding TextEncoding = new(false, true);

        public static string CreateChallengeReason(string worldId, string legacyWorldId, byte[] challenge)
        {
            if (!Guid.TryParseExact(worldId, "N", out Guid world) || world == Guid.Empty ||
                (legacyWorldId != null && !WorldRegistry.TryGetSafeWorldDirectory(legacyWorldId, out _)) ||
                challenge == null || challenge.Length != PlayerProfileStore.TokenBytes)
                throw new ArgumentException("Invalid profile admission challenge");
            string legacy = legacyWorldId == null ? "" : Convert.ToBase64String(TextEncoding.GetBytes(legacyWorldId));
            string reason = Prefix + ":" + worldId + ":" + legacy + ":" + Convert.ToBase64String(challenge);
            if (reason.Length > MaxReasonLength) throw new ArgumentException("Profile admission challenge is too long");
            return reason;
        }

        public static bool TryReadChallengeReason(string reason, out string worldId, out string legacyWorldId, out byte[] challenge)
        {
            worldId = null;
            legacyWorldId = null;
            challenge = null;
            if (string.IsNullOrEmpty(reason) || reason.Length > MaxReasonLength) return false;
            string[] parts = reason.Split(':');
            if (parts.Length != 4 || parts[0] != Prefix || !Guid.TryParseExact(parts[1], "N", out Guid world) || world == Guid.Empty) return false;
            try
            {
                string legacy = parts[2].Length == 0 ? null : TextEncoding.GetString(Convert.FromBase64String(parts[2]));
                byte[] nonce = Convert.FromBase64String(parts[3]);
                if ((legacy != null && !WorldRegistry.TryGetSafeWorldDirectory(legacy, out _)) || nonce.Length != PlayerProfileStore.TokenBytes) return false;
                worldId = parts[1];
                legacyWorldId = legacy;
                challenge = nonce;
                return true;
            }
            catch (Exception e) when (e is FormatException || e is DecoderFallbackException || e is ArgumentException)
            {
                return false;
            }
        }

        public static byte[] CreateRequest(byte[] challenge, Guid profileId, byte[] proof)
        {
            if (challenge == null || challenge.Length != PlayerProfileStore.TokenBytes || proof == null || proof.Length != PlayerProfileStore.TokenBytes)
                throw new ArgumentException("Invalid profile admission request");
            byte[] request = new byte[RequestBytes];
            request[0] = 1;
            Buffer.BlockCopy(challenge, 0, request, 1, challenge.Length);
            Buffer.BlockCopy(profileId.ToByteArray(), 0, request, 1 + challenge.Length, 16);
            Buffer.BlockCopy(proof, 0, request, 1 + challenge.Length + 16, proof.Length);
            return request;
        }

        public static bool TryReadRequest(byte[] request, out byte[] challenge, out Guid profileId, out byte[] proof)
        {
            challenge = null;
            profileId = Guid.Empty;
            proof = null;
            if (request == null || request.Length != RequestBytes || request[0] != 1) return false;
            challenge = new byte[PlayerProfileStore.TokenBytes];
            byte[] id = new byte[16];
            proof = new byte[PlayerProfileStore.TokenBytes];
            Buffer.BlockCopy(request, 1, challenge, 0, challenge.Length);
            Buffer.BlockCopy(request, 1 + challenge.Length, id, 0, id.Length);
            Buffer.BlockCopy(request, 1 + challenge.Length + id.Length, proof, 0, proof.Length);
            profileId = new Guid(id);
            return true;
        }
    }

    public static class PlayerAdmissionReservations
    {
        private static readonly Dictionary<ulong, PlayerProfileSessions> Pending = new();

        public static string ClientWorldId { get; set; }
        public static string ClientLegacyWorldId { get; set; }

        public static bool TryReserve(ulong client, PlayerProfileSessions sessions, Guid id, byte[] challenge, byte[] proof, double now)
        {
            if (sessions == null || Pending.ContainsKey(client) || !sessions.ConsumeChallenge(challenge, now) ||
                !sessions.TryAttachProof(client, id, challenge, proof, out _)) return false;
            Pending.Add(client, sessions);
            return true;
        }

        public static bool TryClaim(ulong client, PlayerProfileSessions sessions, out PlayerProfileData profile)
        {
            profile = null;
            if (!Pending.TryGetValue(client, out PlayerProfileSessions owner) || !ReferenceEquals(owner, sessions) ||
                !owner.TryGet(client, out profile)) return false;
            Pending.Remove(client);
            return true;
        }

        public static void Release(ulong client)
        {
            if (!Pending.TryGetValue(client, out PlayerProfileSessions owner)) return;
            Pending.Remove(client);
            owner.Detach(client);
        }

        public static void Clear()
        {
            foreach (var entry in Pending) entry.Value.Detach(entry.Key);
            Pending.Clear();
            ClientWorldId = null;
            ClientLegacyWorldId = null;
        }
    }

    public sealed class PlayerProfileSessions
    {
        private readonly PlayerProfileStore _store;
        private readonly Dictionary<ulong, PlayerProfileData> _sessions = new();
        private readonly HashSet<Guid> _activeProfiles = new();
        private readonly Dictionary<Guid, PlayerProfileData> _pendingSaves = new();
        private readonly Dictionary<string, double> _challenges = new();
        private readonly List<string> _expiredChallenges = new();

        public PlayerProfileSessions(PlayerProfileStore store) => _store = store ?? throw new ArgumentNullException(nameof(store));

        public bool HasProfiles => _store.HasProfiles;
        public bool HasActiveSessions => _sessions.Count != 0;

        public bool TryCreateChallenge(double now, double lifetime, int capacity, out byte[] challenge)
        {
            challenge = null;
            if (double.IsNaN(now) || double.IsInfinity(now) || double.IsNaN(lifetime) ||
                double.IsInfinity(lifetime) || lifetime <= 0 || capacity <= 0 || double.IsInfinity(now + lifetime)) return false;
            if (_challenges.Count >= capacity)
            {
                _expiredChallenges.Clear();
                foreach (var entry in _challenges)
                    if (entry.Value <= now) _expiredChallenges.Add(entry.Key);
                foreach (string key in _expiredChallenges) _challenges.Remove(key);
                if (_challenges.Count >= capacity) return false;
            }
            challenge = new byte[PlayerProfileStore.TokenBytes];
            string encoded;
            using (var random = RandomNumberGenerator.Create())
            {
                do
                {
                    random.GetBytes(challenge);
                    encoded = Convert.ToBase64String(challenge);
                } while (_challenges.ContainsKey(encoded));
            }
            _challenges.Add(encoded, now + lifetime);
            return true;
        }

        public bool ConsumeChallenge(byte[] challenge, double now)
        {
            if (challenge == null || challenge.Length != PlayerProfileStore.TokenBytes || double.IsNaN(now) || double.IsInfinity(now)) return false;
            string key = Convert.ToBase64String(challenge);
            if (!_challenges.TryGetValue(key, out double deadline)) return false;
            _challenges.Remove(key);
            return now < deadline;
        }

        public void CancelChallenge(byte[] challenge)
        {
            if (challenge != null && challenge.Length == PlayerProfileStore.TokenBytes)
                _challenges.Remove(Convert.ToBase64String(challenge));
        }

        public bool TryAttach(ulong client, Guid id, byte[] token, out PlayerProfileData profile)
        {
            profile = null;
            if (_sessions.ContainsKey(client) || _activeProfiles.Contains(id) ||
                !_store.Authenticate(id, token, out PlayerProfileData found) || !FlushPending(id) ||
                !_store.Authenticate(id, token, out found)) return false;
            _sessions.Add(client, found);
            _activeProfiles.Add(id);
            profile = found;
            return true;
        }

        public bool TryAttachProof(ulong client, Guid id, byte[] challenge, byte[] proof, out PlayerProfileData profile)
        {
            profile = null;
            if (_sessions.ContainsKey(client) || _activeProfiles.Contains(id) ||
                !_store.AuthenticateProof(id, challenge, proof, out PlayerProfileData found) || !FlushPending(id) ||
                !_store.AuthenticateProof(id, challenge, proof, out found)) return false;
            _sessions.Add(client, found);
            _activeProfiles.Add(id);
            profile = found;
            return true;
        }

        public bool TryIssue(ulong client, out PlayerProfileData profile, out byte[] token)
        {
            profile = null;
            token = null;
            if (_sessions.ContainsKey(client)) return false;
            profile = _store.Issue(out token);
            _sessions.Add(client, profile);
            _activeProfiles.Add(profile.Id);
            return true;
        }

        public bool TryGet(ulong client, out PlayerProfileData profile) => _sessions.TryGetValue(client, out profile);

        public bool Save(ulong client)
        {
            if (!_sessions.TryGetValue(client, out PlayerProfileData profile)) return false;
            _store.Save(profile);
            return true;
        }

        public bool SaveAndDetach(ulong client)
        {
            if (!Save(client)) return false;
            return Detach(client);
        }

        public bool DeferSaveAndDetach(ulong client)
        {
            if (!_sessions.TryGetValue(client, out PlayerProfileData profile)) return false;
            _pendingSaves[profile.Id] = profile;
            return Detach(client);
        }

        public void FlushPendingSaves()
        {
            foreach (var pending in _pendingSaves) _store.Save(pending.Value);
            _pendingSaves.Clear();
        }

        private bool FlushPending(Guid id)
        {
            if (!_pendingSaves.TryGetValue(id, out PlayerProfileData profile)) return true;
            try
            {
                _store.Save(profile);
                _pendingSaves.Remove(id);
                return true;
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                return false;
            }
        }

        public bool Detach(ulong client)
        {
            if (!_sessions.TryGetValue(client, out PlayerProfileData profile)) return false;
            _sessions.Remove(client);
            _activeProfiles.Remove(profile.Id);
            return true;
        }
    }

    public enum LocalProfileStatus { Missing, Valid, Invalid }

    public static class LocalPlayerProfile
    {
        private const int MaxEncodedLength = 256;

        public static LocalProfileStatus Load(string worldId, out Guid id, out byte[] token)
        {
            id = Guid.Empty;
            token = null;
            if (!WorldRegistry.TryGetSafeWorldDirectory(worldId, out _)) return LocalProfileStatus.Invalid;
            string key = Key(worldId);
            if (!PlayerPrefs.HasKey(key)) return LocalProfileStatus.Missing;
            string encoded = PlayerPrefs.GetString(key, "");
            if (encoded.Length == 0 || encoded.Length > MaxEncodedLength) return LocalProfileStatus.Invalid;
            byte[] plain = null;
            try
            {
                byte[] cipher = Convert.FromBase64String(encoded);
                plain = EncryptionUtility.DecryptBytes(cipher);
                if (plain.Length != 16 + PlayerProfileStore.TokenBytes) return LocalProfileStatus.Invalid;
                var idBytes = new byte[16];
                Buffer.BlockCopy(plain, 0, idBytes, 0, idBytes.Length);
                Guid loadedId = new(idBytes);
                if (loadedId == Guid.Empty) return LocalProfileStatus.Invalid;
                token = new byte[PlayerProfileStore.TokenBytes];
                Buffer.BlockCopy(plain, idBytes.Length, token, 0, token.Length);
                id = loadedId;
                return LocalProfileStatus.Valid;
            }
            catch (Exception e) when (e is FormatException || e is CryptographicException || e is ArgumentException)
            {
                return LocalProfileStatus.Invalid;
            }
            finally
            {
                if (plain != null) Array.Clear(plain, 0, plain.Length);
            }
        }

        public static LocalProfileStatus LoadForWorld(string worldId, string legacyWorldId, out Guid id, out byte[] token)
        {
            LocalProfileStatus status = Load(worldId, out id, out token);
            if (status != LocalProfileStatus.Missing || legacyWorldId == null) return status;
            return Load(legacyWorldId, out id, out token);
        }

        public static void CompleteMigration(string worldId, string legacyWorldId)
        {
            byte[] token = null;
            try
            {
                LocalProfileStatus status = Load(worldId, out _, out token);
                if (status == LocalProfileStatus.Invalid) throw new InvalidOperationException("Invalid local player profile");
                if (status == LocalProfileStatus.Valid || legacyWorldId == null) return;
                status = Load(legacyWorldId, out Guid id, out token);
                if (status == LocalProfileStatus.Invalid) throw new InvalidOperationException("Invalid legacy player profile");
                if (status == LocalProfileStatus.Valid) Save(worldId, id, token);
            }
            finally
            {
                if (token != null) Array.Clear(token, 0, token.Length);
            }
        }

        public static void Save(string worldId, Guid id, byte[] token)
        {
            if (!WorldRegistry.TryGetSafeWorldDirectory(worldId, out _) || id == Guid.Empty || token == null || token.Length != PlayerProfileStore.TokenBytes)
                throw new ArgumentException("Invalid local player profile");
            var plain = new byte[16 + PlayerProfileStore.TokenBytes];
            Buffer.BlockCopy(id.ToByteArray(), 0, plain, 0, 16);
            Buffer.BlockCopy(token, 0, plain, 16, token.Length);
            try
            {
                byte[] cipher = EncryptionUtility.EncryptBytes(plain);
                PlayerPrefs.SetString(Key(worldId), Convert.ToBase64String(cipher));
                PlayerPrefs.Save();
            }
            finally
            {
                Array.Clear(plain, 0, plain.Length);
            }
        }

        private static string Key(string worldId) => "player_profile_" + worldId;
    }
}
