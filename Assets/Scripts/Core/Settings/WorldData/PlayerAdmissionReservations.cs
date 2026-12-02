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
}
