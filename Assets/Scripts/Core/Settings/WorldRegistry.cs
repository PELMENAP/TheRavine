using System;
using System.Threading;
using System.Collections.Generic;
using System.IO;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace TheRavine.Base
{
    public partial class WorldRegistry : IDisposable
    {
        public const int MaxWorldNameLength = 32;

        private static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();

        private readonly WorldStorage storage;
        private readonly Action<PopulationSnapshot> checkPopulation;
        private readonly RavineLogger logger;
        
        private readonly ObservableValue<string> currentWorldId;
        private readonly ObservableValue<bool> isLoading;
        private readonly CancellationTokenSource lifetime = new();
        private bool disposed;

        public PopulationSnapshot LoadedPopulation { get; private set; }
        private WorldState currentState;
        private WorldConfiguration currentConfig;
        private PlayerProfileStore profileStore;
        private PlayerProfileSessions profileSessions;
        private bool hasUnsavedChanges;
        private long revision;
        public object WorldSession { get; private set; }
        public bool OwnsSession(object session) => !disposed && HasLoadedWorld && ReferenceEquals(session, WorldSession);

        public List<string> AvailableWorlds { get; }
        public event Action AvailableWorldsChanged;
        public IReadOnlyValue<string> CurrentWorldId { get; }
        public IReadOnlyValue<bool> IsLoading { get; }

        public bool HasLoadedWorld => !string.IsNullOrEmpty(currentWorldId.Value);
        public string CurrentWorldName => currentConfig?.worldName ?? currentWorldId.Value;

        public string LastLoadError { get; private set; }

        public void ReportLoadError(string cause)
        {
            LastLoadError = cause;
            logger.LogError($"[WorldRegistry] World load failed: {cause}");
        }

        public WorldRegistry(
            IAsyncPersistentStorage persistenceStorage,
            RavineLogger logger, Action<PopulationSnapshot> checkPopulation = null)
        {
            WorldStateRepository worldStateRepo = new(persistenceStorage);
            WorldConfigRepository worldConfigRepo = new(persistenceStorage);
            storage = new WorldStorage(worldStateRepo, worldConfigRepo);
            this.logger = logger;
            this.checkPopulation = checkPopulation;
            
            currentWorldId = new ObservableValue<string>();
            isLoading = new ObservableValue<bool>(false);
            AvailableWorlds = new List<string>();

            CurrentWorldId = currentWorldId;
            IsLoading = isLoading;

            RefreshWorldListAsync().Forget();
        }

        public static bool IsValidWorldName(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;

            string trimmed = name.Trim();
            if (trimmed.Length > MaxWorldNameLength) return false;
            if (trimmed == "." || trimmed == "..") return false;
            if (trimmed.IndexOfAny(InvalidNameChars) >= 0) return false;

            return trimmed.IndexOf('/') < 0 && trimmed.IndexOf('\\') < 0;
        }

        public async UniTask<bool> CreateWorldAsync(string worldName, WorldConfiguration customConfig = null)
        {
            if (disposed || InScene || isLoading.Value || !IsValidWorldName(worldName))
            {
                logger.LogWarning($"[WorldRegistry] Недопустимое имя мира: '{worldName}'");
                return false;
            }

            worldName = worldName.Trim();

            if (!NewNameAllowed(worldName))
            {
                logger.LogWarning($"[WorldRegistry] Мир '{worldName}' уже существует");
                return false;
            }

            isLoading.Value = true;

            try
            {
                await checkpointGate.WaitAsync();
                if (disposed || !await DestinationFreeAsync(worldName)) return false;
                var state = new WorldState
                {
                    seed = UnityEngine.Random.Range(0, int.MaxValue),
                    starterKitIssued = false,
                    worldIdentity = Guid.NewGuid().ToString("N"),
                    lastSaveTime = DateTimeOffset.Now.ToUnixTimeSeconds()
                };

                var config = customConfig?.Clone() ?? new WorldConfiguration();
                config.worldName = worldName;
                config.createdTime = DateTimeOffset.Now.ToUnixTimeSeconds();
                config.lastModifiedTime = config.createdTime;
                config.Validate();

                await ChangeCatalogueAsync("", worldName, state, config);
                AvailableWorlds.Add(worldName);
                NotifyWorlds();

                logger.LogInfo($"[WorldRegistry] Мир '{worldName}' создан");
                return true;
            }
            catch (Exception ex)
            {
                logger.LogError($"[WorldRegistry] Ошибка создания мира '{worldName}': {ex.Message}");
                return false;
            }
            finally
            {
                checkpointGate.Release();
                if (!disposed) isLoading.Value = false;
            }
        }

        public async UniTask<bool> LoadWorldAsync(string worldId)
        {
            if (disposed || InScene || isLoading.Value || !TryGetSafeWorldDirectory(worldId, out _))
            {
                logger.LogWarning("[WorldRegistry] Попытка загрузки с пустым worldId");
                return false;
            }

            if (!AvailableWorlds.Contains(worldId))
            {
                logger.LogWarning($"[WorldRegistry] Мир '{worldId}' не найден");
                return false;
            }

            if (profileSessions?.HasActiveSessions == true)
            {
                logger.LogWarning("[WorldRegistry] Cannot change worlds while player profiles are attached");
                return false;
            }

            var session = WorldSession;
            if (HasLoadedWorld && (hasUnsavedChanges || populationProvider != null || profileSessions != null || checkpointGate.CurrentCount == 0)
                && !await SaveCurrentWorldAsync()) return false;

            await checkpointGate.WaitAsync();
            try
            {
                if (disposed || InScene || hasUnsavedChanges || !ReferenceEquals(session, WorldSession) || !AvailableWorlds.Contains(worldId) || profileSessions?.HasActiveSessions == true) return false;
                isLoading.Value = true;
                await RecoverCatalogueAsync();
                await storage.RecoverAsync(worldId);
                var (state, config) = await storage.LoadFullAsync(worldId);
                if (disposed) return false;
                var population = PopulationRepository.Load(worldId, state.seed, config.createdTime, state.populationDigest);
                if (population != null) checkPopulation?.Invoke(population);
                if (state.EnsureWorldIdentity(worldId)) { await storage.SaveDataAsync(worldId, state); storage.Flush(); }
                if (disposed || InScene || hasUnsavedChanges || profileSessions?.HasActiveSessions == true) return false;
                LastLoadError = null;
                StarterSavePending = RecoveryPending = false;
                LoadedPopulation = population;
                populationProvider = null;
                bool sameWorld = currentState != null && currentWorldId.Value == worldId;
                currentState = state.Clone();
                WorldSession = new object();
                currentConfig = config.Clone();
                if (!sameWorld)
                {
                    profileStore = null;
                    profileSessions = null;
                }
                hasUnsavedChanges = false;

                currentWorldId.Value = worldId;

                logger.LogInfo($"[WorldRegistry] Мир '{worldId}' загружен");
                return true;
            }
            catch (Exception ex)
            {
                ReportLoadError(ex.Message);
                return false;
            }
            finally
            {
                checkpointGate.Release();
                if (!disposed) isLoading.Value = false;
            }
        }

        public async UniTask<bool> UnloadWorldAsync()
        {
            if (disposed || InScene || isLoading.Value) return false;
            if (!HasLoadedWorld) return true;

            if (profileSessions?.HasActiveSessions == true)
            {
                logger.LogWarning("[WorldRegistry] Cannot change worlds while player profiles are attached");
                return false;
            }

            var session = WorldSession;
            if (HasLoadedWorld && (hasUnsavedChanges || populationProvider != null || profileSessions != null || checkpointGate.CurrentCount == 0)
                && !await SaveCurrentWorldAsync()) return false;

            var unloading = currentState;
            await checkpointGate.WaitAsync();
            try
            {
                if (disposed || InScene || hasUnsavedChanges || !ReferenceEquals(session, WorldSession) || !ReferenceEquals(currentState, unloading) || profileSessions?.HasActiveSessions == true) return false;
                ClearLoadedWorld();
                logger.LogInfo("[WorldRegistry] Мир выгружен");
                return true;
            }
            finally
            {
                checkpointGate.Release();
            }
        }

        // Bootstrap has checkpointed the active world or abandoned startup; never publish a partial world here.
        public async UniTask ReleaseSessionAsync()
        {
            var owner = currentState;
            await checkpointGate.WaitAsync();
            try
            {
                if (disposed || !ReferenceEquals(owner, currentState)) return;
                if (profileSessions?.HasActiveSessions == true)
                    throw new InvalidOperationException("Network players still own this world");
                if (!InScene) profileSessions?.FlushPendingSaves();
                ClearLoadedWorld();
            }
            finally { checkpointGate.Release(); }
        }

        private void ClearLoadedWorld()
        {
            InScene = SceneReady = Finalized = StarterSavePending = Exiting = RecoveryPending = false;
            populationProvider = null;
            LoadedPopulation = null;
            currentState = null;
            WorldSession = null;
            currentConfig = null;
            profileStore = null;
            profileSessions = null;
            hasUnsavedChanges = false;
            currentWorldId.Value = null;
        }

        public event Action<string, string> WorldRenamed;

        public static string GetWorldDirectory(string worldId) => Path.Combine(Application.persistentDataPath, "worlds", worldId);

        public static bool TryGetSafeWorldDirectory(string worldId, out string path)
        {
            path = null;
            if (!IsValidWorldName(worldId) || worldId != worldId.Trim()) return false;

            string root = Path.GetFullPath(Path.Combine(Application.persistentDataPath, "worlds"));
            string prefix = root.EndsWith(Path.DirectorySeparatorChar) ? root : root + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, worldId));

            if (full.Length <= prefix.Length || !full.StartsWith(prefix, StringComparison.Ordinal)) return false;
            if (full.IndexOf(Path.DirectorySeparatorChar, prefix.Length) >= 0 || full.IndexOf(Path.AltDirectorySeparatorChar, prefix.Length) >= 0) return false;

            path = full;
            return true;
        }

        public string GetCurrentWorldId() => currentWorldId.Value;

        public PlayerProfileSessions ProfilesForCurrentWorld()
        {
            if (!HasLoadedWorld || disposed || isLoading.Value || Exiting || RecoveryPending || Finalized) return null;
            if (profileSessions != null) return profileSessions;
            profileStore = new PlayerProfileStore(currentWorldId.Value);
            profileSessions = new PlayerProfileSessions(profileStore);
            return profileSessions;
        }

        public WorldState GetCurrentState()
        {
            if (!HasLoadedWorld)
                throw new InvalidOperationException("Нет загруженного мира");

            return currentState.Clone();
        }

        public WorldConfiguration GetCurrentConfig()
        {
            if (!HasLoadedWorld)
                throw new InvalidOperationException("Нет загруженного мира");

            return currentConfig.Clone();
        }

        public void UpdateState(Action<WorldState> modifier)
        {
            if (!HasLoadedWorld)
            {
                logger.LogWarning("[WorldRegistry] Попытка обновления без загруженного мира");
                return;
            }

            modifier(currentState);
            revision++;
            hasUnsavedChanges = true;
        }

        public void UpdateConfig(Action<WorldConfiguration> modifier)
        {
            if (!HasLoadedWorld)
            {
                logger.LogWarning("[WorldRegistry] Попытка обновления без загруженного мира");
                return;
            }

            modifier(currentConfig);
            currentConfig.lastModifiedTime = DateTimeOffset.Now.ToUnixTimeSeconds();
            currentConfig.Validate();
            revision++;
            hasUnsavedChanges = true;
        }

        public async UniTask<(WorldState state, WorldConfiguration config)> LoadWorldDataAsync(string worldId)
        {
            await checkpointGate.WaitAsync();
            try
            {
                if (!AvailableWorlds.Contains(worldId)) throw new InvalidDataException("World unavailable");
                await storage.RecoverAsync(worldId);
                return await storage.LoadFullAsync(worldId);
            }
            finally { checkpointGate.Release(); }
        }

        public async UniTask<bool> ExistsAsync(string worldId)
        {
            return await storage.ExistsAsync(worldId);
        }

        public async UniTask RefreshWorldListAsync()
        {
            if (disposed || isLoading.Value) return;
            var ct = lifetime.Token;
            isLoading.Value = true;
            await checkpointGate.WaitAsync();

            try
            {
                ct.ThrowIfCancellationRequested();
                await RecoverCatalogueAsync();
                var worldIds = await storage.GetAllWorldIdsAsync(ct);
                ct.ThrowIfCancellationRequested();
                var validWorlds = new List<string>();

                foreach (var worldId in worldIds)
                {
                    if (!IsValidWorldName(worldId) || worldId != worldId.Trim())
                    {
                        logger.LogWarning($"[WorldRegistry] Запись мира с недопустимым именем пропущена: '{worldId}'");
                        continue;
                    }

                    bool exists = await storage.ExistsAsync(worldId, ct);
                    ct.ThrowIfCancellationRequested();
                    if (exists)
                    {
                        validWorlds.Add(worldId);
                    }
                }

                AvailableWorlds.Clear();
                validWorlds.Sort();
                for (int i = 0; i < validWorlds.Count; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    AvailableWorlds.Add(validWorlds[i]);
                }
                NotifyWorlds();

                if (!ct.IsCancellationRequested) logger.LogInfo($"[WorldRegistry] Найдено миров: {validWorlds.Count}");
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
            catch (Exception ex) { ReportLoadError(ex.Message); }
            finally
            {
                checkpointGate.Release();
                if (!disposed) isLoading.Value = false;
            }
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            lifetime.Cancel();
            lifetime.Dispose();
            currentWorldId?.Dispose();
            isLoading?.Dispose();
            AvailableWorlds?.Clear();
            AvailableWorldsChanged = null;
        }
    }
}