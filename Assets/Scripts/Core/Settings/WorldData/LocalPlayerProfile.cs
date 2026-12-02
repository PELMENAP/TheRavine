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
