using System;
using System.Collections.Generic;
using System.Threading;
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
        private readonly CancellationTokenSource _lifetime = new();
        private readonly IClientGraphics _graphics;
        private readonly SettingsLedger _ledger;
        private readonly bool _applyDisplay;
        private readonly UniTaskCompletionSource _ready = new();
        private readonly List<Action<GlobalSettings>> _early = new();

        // The first controller of the process reads the stored settings; a replacement starts from the ledger instead. Until the
        // stored settings are read, edits are replayed on top of them and nothing is written, so they never replace what is stored.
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
            else LoadAsync(_lifetime.Token).Forget();
        }

        private static GlobalSettings Defaults() => new() { graphicsVersion = GraphicsOptions.Version };

        private void ApplyDisplayAndGraphics(GlobalSettings s)
        {
            if (!_applyDisplay || Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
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

        private async UniTask LoadAsync(CancellationToken ct)
        {
            GlobalSettings stored = null;
            try
            {
                // A write of a previous owner may still be encrypting or queued: read only after it has been stored.
                await _ledger.Writes.WhenIdleAsync(ct);
                ct.ThrowIfCancellationRequested();
                bool exists = await _repository.ExistsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (exists)
                {
                    stored = await _repository.LoadAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    if (stored == null)
                        _logger.LogWarning("[GlobalSettings] Сохранённые настройки не прочитаны, используются настройки по умолчанию");
                    else if (_early.Count == 0) _logger.LogInfo("[GlobalSettings] Настройки загружены");
                }
                else
                {
                    _logger.LogInfo("[GlobalSettings] Используются настройки по умолчанию");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                _ready.TrySetCanceled();
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError($"[GlobalSettings] Ошибка загрузки: {ex.Message}");
                stored = null;
            }
            FinishLoad(stored);
        }

        // Edits made before the stored settings were read are applied to them in the order they were accepted. A reset among them
        // replaces every field, so it wins over what was read and over the edits before it.
        private void FinishLoad(GlobalSettings stored)
        {
            if (_loaded || _disposed) return;
            GlobalSettings result = stored ?? Defaults();
            result.NormalizeGraphics();
            bool edited = _early.Count > 0;
            for (int i = 0; i < _early.Count; i++)
            {
                _early[i](result);
                result.NormalizeGraphics();
            }
            _early.Clear();
            _loaded = true;
            if (edited || stored != null) _settings.Value = result;
            if (edited)
            {
                _ledger.Record(result);
                _unsaved = true;
            }
            _ready.TrySetResult();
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
            var settings = _settings.Value.Clone();
            modifier(settings);
            settings.NormalizeGraphics();
            _settings.Value = settings;

            if (!_loaded)
            {
                _early.Add(modifier);
                if (!await WhenReady()) return false;
                return !persist || await SaveAsync();
            }

            _ledger.Record(settings);
            _unsaved = true;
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
            _lifetime.Cancel();
            _lifetime.Dispose();
            _disposables.Dispose();
            _settings?.Dispose();
            _graphics?.Dispose();
        }
    }
}
