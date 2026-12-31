using System;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public class WorldSettingsController : IDisposable
    {
        private readonly WorldRegistry _worldRegistry;
        private readonly AutosaveCoordinator _autosave;
        private readonly RavineLogger _logger;
        private readonly ObservableValue<WorldConfiguration> _config;

        public IReadOnlyValue<WorldConfiguration> Config { get; }

        public WorldSettingsController(
            WorldRegistry worldRegistry,
            AutosaveCoordinator autosave,
            RavineLogger logger)
        {
            _worldRegistry = worldRegistry;
            _autosave = autosave;
            _logger = logger;

            _config = new ObservableValue<WorldConfiguration>(new WorldConfiguration());
            Config = _config;

            SubscribeToWorldChanges();
        }

        private void SubscribeToWorldChanges()
        {
            _worldRegistry.CurrentWorldId.Changed += WorldChanged;
            WorldChanged(_worldRegistry.CurrentWorldId.CurrentValue);
        }

        private void WorldChanged(string worldId)
        {
            if (string.IsNullOrEmpty(worldId)) Publish(new WorldConfiguration());
            else LoadCurrentWorldConfig();
        }

        private void LoadCurrentWorldConfig()
        {
            try
            {
                Publish(_worldRegistry.GetCurrentConfig());
                
                _logger.LogInfo("[WorldSettings] Настройки мира загружены");
            }
            catch (Exception ex)
            {
                _logger.LogError($"[WorldSettings] Ошибка загрузки: {ex.Message}");
            }

        }

        public async UniTask<bool> UpdateAsync(Action<WorldConfiguration> modifier)
        {
            if (modifier == null)
            {
                _logger.LogWarning("[WorldSettings] Null модификатор");
                return false;
            }

            if (!_worldRegistry.HasLoadedWorld)
            {
                _logger.LogWarning("[WorldSettings] Нет загруженного мира");
                return false;
            }

            _worldRegistry.UpdateConfig(modifier);
            
            Publish(_worldRegistry.GetCurrentConfig());

            return await SaveAsync();
        }

        private void Publish(WorldConfiguration config)
        {
            _config.Value = config;
            SimulationClock.TimeScale = config.timeScale;

            if (_autosave.IntervalSeconds != config.autosaveInterval)
            {
                _autosave.SetInterval(config.autosaveInterval);
            }
        }

        public async UniTask<bool> SaveAsync()
        {
            try
            {
                return await _worldRegistry.SaveCurrentWorldAsync();
            }
            catch (Exception ex)
            {
                _logger.LogError($"[WorldSettings] Ошибка сохранения: {ex.Message}");
                return false;
            }
        }

        public async UniTask<bool> RenameWorldAsync(string newName)
        {
            if (!WorldRegistry.IsValidWorldName(newName))
            {
                _logger.LogWarning($"[WorldSettings] Недопустимое имя мира: '{newName}'");
                return false;
            }

            if (!_worldRegistry.HasLoadedWorld)
            {
                _logger.LogWarning("[WorldSettings] Нет загруженного мира");
                return false;
            }

            var currentId = _worldRegistry.CurrentWorldId.CurrentValue;
            var success = await _worldRegistry.RenameWorldAsync(currentId, newName);

            if (success)
            {
                Publish(_worldRegistry.GetCurrentConfig());
            }

            return success;
        }

        public void Dispose()
        {
            _worldRegistry.CurrentWorldId.Changed -= WorldChanged;
            _config?.Dispose();
        }
    }
}