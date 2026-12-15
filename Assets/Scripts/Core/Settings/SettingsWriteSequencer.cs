using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    // One profile per process. Scene services can disappear during the first read or during encryption.
    public sealed class SettingsWriteSequencer
    {
        private readonly SemaphoreSlim _gate = new(1, 1);
        private readonly UniTaskCompletionSource _ready = new();
        private readonly List<Action<GlobalSettings>> _early = new();
        private GlobalSettings _current;
        private bool _loadStarted;
        private long _revision;
        private long _stored = -1;

        internal static SettingsWriteSequencer Process { get; private set; } = new();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() => Process = new SettingsWriteSequencer();

        internal GlobalSettings Latest() => _current?.Clone();
        internal bool HasUnsaved => _revision > 0 && _revision > _stored;
        internal UniTask Ready => _ready.Task;

        internal async UniTask LoadAsync(GlobalSettingsRepository repository, RavineLogger logger)
        {
            if (_loadStarted) return;
            _loadStarted = true;
            GlobalSettings stored = null;
            try
            {
                if (await repository.ExistsAsync())
                {
                    stored = await repository.LoadAsync();
                    if (stored == null) logger.LogWarning("[GlobalSettings] Сохранённые настройки не прочитаны");
                }
            }
            catch (Exception ex)
            {
                logger.LogError($"[GlobalSettings] Ошибка загрузки: {ex.Message}");
            }

            _current = stored ?? GlobalSettingsController.Defaults();
            _current.NormalizeGraphics();
            // Run modifiers once, in acceptance order, against the saved profile. A reset is an ordinary full replacement.
            foreach (var modifier in _early)
            {
                try { Edit(modifier); }
                catch (Exception ex) { logger.LogError($"[GlobalSettings] Ошибка изменения: {ex.Message}"); }
            }
            _early.Clear();
            _ready.TrySetResult();
        }

        internal void Edit(Action<GlobalSettings> modifier)
        {
            if (_current == null)
            {
                _early.Add(modifier);
                return;
            }
            var next = _current.Clone();
            modifier(next);
            next.NormalizeGraphics();
            _current = next;
            _revision++;
        }

        internal async UniTask SaveAsync(GlobalSettingsRepository repository)
        {
            await Ready;
            await _gate.WaitAsync();
            try
            {
                // Pick the latest immutable snapshot inside the gate, including for a delayed flush by a former owner.
                long revision = _revision;
                if (revision == _stored) return;
                await repository.SaveAsync(_current);
                _stored = revision;
            }
            finally
            {
                _gate.Release();
            }
        }
    }
}
