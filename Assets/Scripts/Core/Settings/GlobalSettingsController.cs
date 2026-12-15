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
        private readonly SettingsWriteSequencer _writes;
        private bool _disposed;
        private bool _unsaved;

        public ReadOnlyReactiveProperty<GlobalSettings> Settings { get; }

        public GlobalSettings GetCurrent() => _settings.Value;

        public IClientGraphics Graphics => _graphics;

        public GlobalSettingsController(IAsyncPersistentStorage persistenceStorage, RavineLogger logger, IClientGraphics graphics,
            SettingsWriteSequencer writes = null, bool applyDisplay = true)
        {
            _repository = new(persistenceStorage);
            _logger = logger;
            _graphics = graphics;
            _writes = writes ?? SettingsWriteSequencer.Process;
            _settings = new ReactiveProperty<GlobalSettings>(_writes.Latest() ?? Defaults());
            Settings = _settings.ToReadOnlyReactiveProperty();

            if (applyDisplay) _settings.Subscribe(ApplyDisplayAndGraphics).AddTo(_disposables);
            if (_writes.HasUnsaved) SaveAsync().Forget();
            InitializeAsync().Forget();
        }

        internal static GlobalSettings Defaults() => new() { graphicsVersion = GraphicsOptions.Version };

        private async UniTask InitializeAsync()
        {
            await _writes.LoadAsync(_repository, _logger);
            await _writes.Ready;
            if (!_disposed) _settings.Value = _writes.Latest();
        }

        private void ApplyDisplayAndGraphics(GlobalSettings s)
        {
            if (Application.isBatchMode || !GraphicsDeviceAvailability.HasDevice) return;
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

        public void Update(Action<GlobalSettings> modifier, bool persist = true)
        {
            if (_disposed) return;
            if (modifier == null)
            {
                _logger.LogWarning("[GlobalSettings] Null модификатор");
                return;
            }

            _writes.Edit(modifier);
            _unsaved = true;
            var settings = _writes.Latest();
            if (settings != null) _settings.Value = settings;
            if (persist) SaveAsync().Forget();
        }

        public async UniTask<bool> SaveAsync()
        {
            _unsaved = false;
            try
            {
                await _writes.SaveAsync(_repository);
                return true;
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
            if (_disposed) return;
            Update(s => s.CopyFrom(Defaults()), persist: false);
            await SaveAsync();
            _logger.LogInfo("[GlobalSettings] Сброшены к умолчанию");
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_unsaved) SaveAsync().Forget();
            _disposables.Dispose();
            _settings?.Dispose();
            _graphics?.Dispose();
        }
    }
}