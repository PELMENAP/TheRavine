using Cysharp.Threading.Tasks;
using System;
using System.Threading;
using UnityEngine;

using TheRavine.Security;


namespace TheRavine.Base
{
    public class EncryptedPlayerPrefsStorage : IAsyncPersistentStorage
    {
        // A failed read must never become a write of defaults over the only copy.
        private readonly System.Collections.Generic.HashSet<string> _unreadable = new();
        private const int FlushDelayMs = 1500;

        private static bool _dirty;
        private static bool _flushScheduled;

        static EncryptedPlayerPrefsStorage()
        {
            Application.quitting += FlushNow;
            Application.focusChanged += OnFocusChanged;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetState()
        {
            _dirty          = false;
            _flushScheduled = false;
        }

        private static void OnFocusChanged(bool focus)
        {
            if (!focus) FlushNow();
        }

        public static void FlushNow()
        {
            if (!_dirty) return;
            PlayerPrefs.Save();
            _dirty = false;
        }

        private static void MarkDirty()
        {
            _dirty = true;
            if (_flushScheduled) return;
            _flushScheduled = true;
            FlushLaterAsync().Forget();
        }

        private static async UniTaskVoid FlushLaterAsync()
        {
            await UniTask.Delay(FlushDelayMs, DelayType.UnscaledDeltaTime);
            _flushScheduled = false;
            FlushNow();
        }

        public async UniTask SaveAsync<T>(string key, T data, CancellationToken ct = default)
        {
            var encrypted = await UniTask.RunOnThreadPool(() =>
            {
                byte[] raw = SaveCodec.Serialize(data);
                byte[] cipher = EncryptionUtility.EncryptBytes(raw);

                return Convert.ToBase64String(cipher);
            }, cancellationToken: ct);

            await UniTask.SwitchToMainThread(ct);

            if (_unreadable.Contains(key)) throw new System.IO.InvalidDataException($"Refusing to overwrite unreadable save '{key}'");
            PlayerPrefs.SetString(key, encrypted);
            MarkDirty();
        }

        public async UniTask<T> LoadAsync<T>(string key, CancellationToken ct = default)
        {
            await UniTask.SwitchToMainThread(ct);
            string base64 = PlayerPrefs.GetString(key, null);

            if (string.IsNullOrEmpty(base64))
            {
                if (PlayerPrefs.HasKey(key)) _unreadable.Add(key);
                return default;
            }

            try
            {
                if (base64.Length > (SaveArchive.MaxBytes + 128) / 3 * 4)
                    throw new System.IO.InvalidDataException("Save exceeds size limit");
                var result = await UniTask.RunOnThreadPool(() =>
                {
                    byte[] cipher = Convert.FromBase64String(base64);
                    byte[] raw = EncryptionUtility.DecryptBytes(cipher);

                    return SaveCodec.Deserialize<T>(raw);
                }, cancellationToken: ct);
                await UniTask.SwitchToMainThread(ct);
                _unreadable.Remove(key);
                return result;
            }
            catch (Exception ex)
            {
                ct.ThrowIfCancellationRequested();
                await UniTask.SwitchToMainThread(ct);
                _unreadable.Add(key);
                ServiceLocator.GetService<RavineLogger>()
                    .LogError($"Decrypt/Deserialize error for '{key}': {ex.Message}");
                return default;
            }
        }

        public async UniTask<bool> ExistsAsync(string key, CancellationToken ct = default)
        {
            await UniTask.SwitchToMainThread(ct);
            return PlayerPrefs.HasKey(key);
        }

        public async UniTask DeleteAsync(string key, CancellationToken ct = default)
        {
            await UniTask.SwitchToMainThread(ct);
            _unreadable.Remove(key);
            if (PlayerPrefs.HasKey(key))
            {
                PlayerPrefs.DeleteKey(key);
                MarkDirty();
            }
        }
    }
}