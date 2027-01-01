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
            if (Publishing && _store.StagingDirectory == null)
                _pendingSaves[profile.Id] = profile;
            else _store.Save(profile);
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

        private WorldRegistry checkpoint;

        internal void StagePending(WorldRegistry registry)
        {
            checkpoint = registry;
            if (_pendingSaves.Count == 0) return;
            var staged = new List<Guid>(_pendingSaves.Keys);
            StagePending();
            registry.AfterCheckpoint(() =>
            {
                foreach (var id in staged) _pendingSaves.Remove(id);
            });
        }

        private bool Publishing => checkpoint != null &&
            (checkpoint.CheckpointStage != null || checkpoint.RecoveryPending);

        private void StagePending()
        {
            foreach (var pending in _pendingSaves) _store.Save(pending.Value);
        }

        public void FlushPendingSaves()
        {
            StagePending();
            _pendingSaves.Clear();
        }

        private bool FlushPending(Guid id)
        {
            if (!_pendingSaves.TryGetValue(id, out PlayerProfileData profile)) return true;
            if (Publishing) return false;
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
}
