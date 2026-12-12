using System;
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
        private readonly SemaphoreSlim _saveGate = new(1, 1);
        private int _saveRevision;
        private bool _disposed;
        private bool _edited;

        public ReadOnlyReactiveProperty<GlobalSettings> Settings { get; }

        public GlobalSettings GetCurrent() => _settings.Value;

        public IClientGraphics Graphics => _graphics;

        public GlobalSettingsController(IAsyncPersistentStorage persistenceStorage, RavineLogger logger, IClientGraphics graphics)
        {
            _repository = new(persistenceStorage);
            _logger = logger;
            _graphics = graphics;
            
            _settings = new ReactiveProperty<GlobalSettings>(Defaults());
            Settings = _settings.ToReadOnlyReactiveProperty();

            _settings.Subscribe(ApplyDisplayAndGraphics).AddTo(_disposables);

            LoadAsync(_lifetime.Token).Forget();
        }

        private static GlobalSettings Defaults() => new() { graphicsVersion = GraphicsOptions.Version };

        private void ApplyDisplayAndGraphics(GlobalSettings s)
        {
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null) return;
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
            try
            {
                bool exists = await _repository.ExistsAsync(ct);
                ct.ThrowIfCancellationRequested();
                if (exists)
                {
                    var settings = await _repository.LoadAsync(ct);
                    ct.ThrowIfCancellationRequested();
                    if (_edited) return;
                    if (settings != null)
                    {
                        settings.NormalizeGraphics();
                        _settings.Value = settings;
                        if (!ct.IsCancellationRequested) _logger.LogInfo("[GlobalSettings] Настройки загружены");
                    }
                    else
                    {
                        _logger.LogWarning("[GlobalSettings] Сохранённые настройки не прочитаны, используются настройки по умолчанию");
                    }
                }
                else
                {
                    _logger.LogInfo("[GlobalSettings] Используются настройки по умолчанию");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                _logger.LogError($"[GlobalSettings] Ошибка загрузки: {ex.Message}");
            }
        }

        public void Update(Action<GlobalSettings> modifier, bool persist = true)
        {
            if (modifier == null)
            {
                _logger.LogWarning("[GlobalSettings] Null модификатор");
                return;
            }

            var settings = _settings.Value.Clone();
            modifier(settings);
            settings.NormalizeGraphics();
            _edited = true;
            _settings.Value = settings;

            if (persist) SaveAsync().Forget();
        }

        public async UniTask<bool> SaveAsync()
        {
            // Encryption runs on worker threads. Keep an older write from replacing the last selection.
            var snapshot = _settings.Value;
            int revision = ++_saveRevision;
            await _saveGate.WaitAsync();
            try
            {
                if (revision != _saveRevision) return false;
                await _repository.SaveAsync(snapshot);
                _logger.LogInfo("[GlobalSettings] Настройки сохранены");
                return true;
            }
            catch (Exception ex)
            {
                _logger.LogError($"[GlobalSettings] Ошибка сохранения: {ex.Message}");
                return false;
            }
            finally
            {
                _saveGate.Release();
            }
        }

        public async UniTask ResetToDefaultAsync()
        {
            _edited = true;
            _settings.Value = Defaults();
            await SaveAsync();
            _logger.LogInfo("[GlobalSettings] Сброшены к умолчанию");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _lifetime.Cancel();
            _lifetime.Dispose();
            _disposables.Dispose();
            _settings?.Dispose();
            _graphics?.Dispose();
        }
    }
}