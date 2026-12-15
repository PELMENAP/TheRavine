using System;
using Cysharp.Threading.Tasks;
using R3;
using UnityEngine;

namespace TheRavine.Base
{
    public class GlobalSettingsController : IDisposable
    {
        private readonly GlobalSettingsRepository _repository;
        private readonly RavineLogger _logger;
        private readonly ReactiveProperty<GlobalSettings> _settings;
        private readonly CompositeDisposable _disposables = new();
        private readonly IClientGraphics _graphics;
        private readonly SettingsLedger _ledger;
        private readonly bool _applyDisplay;
        private readonly UniTaskCompletionSource _ready = new();

        private bool _loaded;
        private bool _unsaved;
        private bool _disposed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetLedger() => SettingsLedger.ResetProcess();

        public ReadOnlyReactiveProperty<GlobalSettings> Settings { get; }

        public GlobalSettings GetCurrent() => _settings.Value;

        public IClientGraphics Graphics => _graphics;

        public GlobalSettingsController(IAsyncPersistentStorage persistenceStorage, RavineLogger logger, IClientGraphics graphics,
            SettingsLedger ledger = null, bool applyDisplay = true)
        {
            _repository = new(persistenceStorage);
            _logger = logger;
            _graphics = graphics;
            _ledger = ledger ?? SettingsLedger.Process;
            _applyDisplay = applyDisplay;

            GlobalSettings baseline = _ledger.Latest();
            _loaded = baseline != null;
            _settings = new ReactiveProperty<GlobalSettings>(baseline ?? Defaults());
            Settings = _settings.ToReadOnlyReactiveProperty();

            _settings.Subscribe(ApplyDisplayAndGraphics).AddTo(_disposables);

            if (_loaded)
            {
                _ready.TrySetResult();
                // The previous owner may have been disposed with its last edit unwritten, or its write may have failed.
                if (_ledger.HasUnstored) SaveAsync().Forget();
            }
            else LoadAsync().Forget();
        }

        private static GlobalSettings Defaults() => new() { graphicsVersion = GraphicsOptions.Version };

        private void ApplyDisplayAndGraphics(GlobalSettings s)
        {
            if (!_applyDisplay || Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice) return;
            _graphics?.Apply(s);
            QualitySettings.vSyncCount = s.vSync ? 1 : 0;
            Application.targetFrameRate = s.vSync || s.targetFps <= 0 ? -1 : s.targetFps;

            FullScreenMode mode = s.fullscreen ? FullScreenMode.FullScreenWindow : FullScreenMode.Windowed;
            if (s.resolutionWidth > 0 && s.resolutionHeight > 0 &&
                (Screen.width != s.resolutionWidth || Screen.height != s.resolutionHeight))
            {
                Screen.SetResolution(s.resolutionWidth, s.resolutionHeight, mode);
            }
            else if (Screen.fullScreenMode != mode)
                Screen.fullScreenMode = mode;
        }

        private async UniTask LoadAsync()
        {
            var stored = await _ledger.ReadOnceAsync(_repository, _logger);
            if (_disposed) return;
            var settings = _ledger.Latest() ?? stored?.Clone() ?? Defaults();
            settings.NormalizeGraphics();
            _unsaved = _ledger.ApplyPending(settings, _logger);
            _loaded = true;
            _settings.Value = settings;
            _ready.TrySetResult();
            if (_ledger.FlushOnLoad)
            {
                _ledger.FlushOnLoad = false;
                if (_unsaved) SaveAsync().Forget();
            }
        }

        public void Update(Action<GlobalSettings> modifier, bool persist = true)
        {
            if (modifier == null)
            {
                _logger.LogWarning("[GlobalSettings] Null модификатор");
                return;
            }

            Accept(modifier, persist).Forget();
        }

        private async UniTask<bool> Accept(Action<GlobalSettings> modifier, bool persist)
        {
            if (_disposed) return false;
            if (!_loaded)
            {
                _unsaved = true;
                _ledger.Enqueue(modifier);
                if (!await WhenReady()) return false;
                return !persist || await SaveAsync();
            }

            var settings = _ledger.Latest() ?? _settings.Value.Clone();
            modifier(settings);
            settings.NormalizeGraphics();
            _ledger.Record(settings);
            _unsaved = true;
            _settings.Value = settings;
            return !persist || await SaveAsync();
        }

        private async UniTask<bool> WhenReady()
        {
            try
            {
                await _ready.Task;
                return true;
            }
            catch (OperationCanceledException)
            {
                return false;
            }
        }

        // Writes the latest accepted selection, whichever owner accepted it: a delayed flush of this controller can store a newer
        // edit but never an older one, and it keeps the ticket the edit was accepted with.
        public async UniTask<bool> SaveAsync()
        {
            if (!await WhenReady()) return false;
            if (!_ledger.HasAccepted) _ledger.Record(_settings.Value);
            GlobalSettings snapshot = _ledger.AcceptedSnapshot;
            long ticket = _ledger.AcceptedTicket;
            _unsaved = false;
            try
            {
                return await _ledger.Writes.WriteStampedAsync(ticket, async () =>
                {
                    if (ticket != _ledger.AcceptedTicket) return false;
                    await _repository.SaveAsync(snapshot);
                    _logger.LogInfo("[GlobalSettings] Настройки сохранены");
                    return true;
                });
            }
            catch (Exception ex)
            {
                _unsaved = true;
                _logger.LogError($"[GlobalSettings] Ошибка сохранения: {ex.Message}");
                return false;
            }
        }

        public async UniTask<bool> FlushAsync()
        {
            if (!await WhenReady()) return false;
            await _ledger.Writes.WhenIdleAsync(System.Threading.CancellationToken.None);
            if (_ledger.HasUnstored) await SaveAsync();
            await _ledger.Writes.WhenIdleAsync(System.Threading.CancellationToken.None);
            return !_ledger.HasUnstored;
        }

        public async UniTask ResetToDefaultAsync()
        {
            await Accept(s => s.CopyFrom(Defaults()), true);
            _logger.LogInfo("[GlobalSettings] Сброшены к умолчанию");
        }

        public void Dispose()
        {
            if (_disposed) return;
            // An edit accepted without a write (a slider waiting for its debounce) is written now, so closing the owner never drops it.
            if (_unsaved && _loaded) SaveAsync().Forget();
            _disposed = true;
            if (!_loaded)
            {
                if (_unsaved) _ledger.FlushOnLoad = true;
                _ready.TrySetCanceled();
            }
            _disposables.Dispose();
            _settings?.Dispose();
            _graphics?.Dispose();
        }
    }
}
