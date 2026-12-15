using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    // The settings the player has accepted, shared by every controller of the process. The controller is recreated when the scene
    // services are rebuilt; the replacement starts from the latest accepted selection and not from the defaults, and every write
    // is ordered by the ticket of the edit it carries, so a delayed write or a late flush of an old owner cannot replace a newer one.
    public sealed class SettingsLedger
    {
        private readonly UniTaskCompletionSource<GlobalSettings> _initial = new();
        private readonly List<Action<GlobalSettings>> _early = new();
        private bool _readStarted;
        internal bool FlushOnLoad { get; set; }
        private GlobalSettings _accepted;
        private long _ticket;

        public SettingsWriteSequencer Writes { get; } = new();

        public static SettingsLedger Process { get; private set; } = new();

        public static void ResetProcess() => Process = new SettingsLedger();

        public bool HasAccepted => _accepted != null;
        public long AcceptedTicket => _ticket;
        public bool HasUnstored => _accepted != null && _ticket > Writes.StoredTicket;

        public GlobalSettings Latest() => _accepted?.Clone();

        // A scene change can replace the controller while storage is still decrypting the profile.
        // Keep the read and pending edits here. Only a live controller consumes them and starts a write.
        internal UniTask<GlobalSettings> ReadOnceAsync(GlobalSettingsRepository repository, RavineLogger logger)
        {
            if (!_readStarted)
            {
                _readStarted = true;
                ReadAsync(repository, logger).Forget();
            }
            return _initial.Task;
        }

        private async UniTask ReadAsync(GlobalSettingsRepository repository, RavineLogger logger)
        {
            GlobalSettings stored = null;
            try
            {
                await Writes.WhenIdleAsync(CancellationToken.None);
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
            finally
            {
                _initial.TrySetResult(stored);
            }
        }

        internal void Enqueue(Action<GlobalSettings> modifier) => _early.Add(modifier);

        internal bool ApplyPending(GlobalSettings settings, RavineLogger logger)
        {
            if (_early.Count == 0) return false;
            foreach (var modifier in _early)
            {
                try
                {
                    var next = settings.Clone();
                    modifier(next);
                    next.NormalizeGraphics();
                    settings.CopyFrom(next);
                }
                catch (Exception ex)
                {
                    logger.LogError($"[GlobalSettings] Ошибка изменения: {ex.Message}");
                }
            }
            _early.Clear();
            Record(settings);
            return true;
        }

        // The snapshot is never modified after it is recorded, so a write that runs later reads what was accepted.
        public GlobalSettings AcceptedSnapshot => _accepted;

        public long Record(GlobalSettings settings)
        {
            _accepted = settings.Clone();
            _ticket = Writes.Stamp();
            return _ticket;
        }
    }
}
