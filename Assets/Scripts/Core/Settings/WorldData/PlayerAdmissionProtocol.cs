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
}
