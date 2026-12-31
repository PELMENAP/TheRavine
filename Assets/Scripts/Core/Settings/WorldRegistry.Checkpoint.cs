using System;
using System.Threading;
using Cysharp.Threading.Tasks;

namespace TheRavine.Base
{
    public partial class WorldRegistry
    {
        public bool InScene { get; private set; }
        public bool SceneReady { get; private set; }
        public bool HasPopulationProvider => populationProvider != null;
        public bool CanWriteSession => !disposed && HasLoadedWorld && (!InScene || SceneReady);
        public bool StarterSavePending { get; private set; }

        public bool PrepareStarterInventory(SerializableInventorySlot[] slots)
        {
            if (!HasLoadedWorld || WorldAuthority.IsRemoteClient || currentState.starterKitIssued == true) return false;
            if (slots == null) throw new ArgumentNullException(nameof(slots));
            UpdateState(state =>
            {
                state.inventory = slots;
                state.starterKitIssued = true;
            });
            StarterSavePending = true;
            return true;
        }

        public bool Finalized { get; private set; }

        public void BeginScene()
        {
            InScene = true;
            SceneReady = false;
        }

        public void MarkSceneReady() => SceneReady = true;

        public void SealScene()
        {
            Finalized = true;
            SceneReady = false;
        }

        public string CheckpointStage { get; private set; }
        private Action committed;
        public void AfterCheckpoint(Action callback) => committed += callback;
        public bool Exiting { get; set; }
        public bool RecoveryPending { get; private set; }
        private readonly SemaphoreSlim checkpointGate = new(1, 1);
        private Func<PopulationSnapshot> populationProvider;
        internal Func<CancellationToken, UniTask> BeforeSave;

        public void RegisterPopulation(Func<PopulationSnapshot> provider)
        {
            if (!HasLoadedWorld || populationProvider != null) throw new InvalidOperationException("Population owner unavailable");
            populationProvider = provider ?? throw new ArgumentNullException(nameof(provider));
        }

        public bool OwnsPopulation(Func<PopulationSnapshot> provider) => !disposed && populationProvider == provider;

        public void ReleasePopulation(Func<PopulationSnapshot> provider)
        {
            if (populationProvider != provider) return;
            populationProvider = null;
            if (InScene) SceneReady = false;
        }

        public async UniTask WaitForOperationsAsync()
        {
            await checkpointGate.WaitAsync();
            checkpointGate.Release();
        }

        public UniTask<bool> SaveCurrentWorldAsync(CancellationToken cancellationToken = default)
            => SaveCheckpointAsync(false, cancellationToken);

        internal async UniTask<bool> SaveCheckpointAsync(bool final, CancellationToken cancellationToken = default)
        {
            await UniTask.SwitchToMainThread();
            if (!CanWriteSession || Exiting && !final || WorldAuthority.IsRemoteClient) return false;
            var owner = currentState;
            var provider = populationProvider;
            string stage = null;

            string world = currentWorldId.Value;
            try { await checkpointGate.WaitAsync(cancellationToken); }
            catch (OperationCanceledException) { return false; }
            try
            {
                await UniTask.SwitchToMainThread();
                if (!OwnsCheckpoint()) return false;
                await RecoverCatalogueAsync();
                await storage.RecoverAsync(world);
                RecoveryPending = false;
                if (!OwnsCheckpoint()) return false;
                var snapshot = provider?.Invoke();
                if (provider != null && snapshot == null) return false;
                if (snapshot != null)
                {
                    snapshot.Seed = owner.seed;
                    snapshot.WorldCreated = currentConfig.createdTime;
                    snapshot.Validate(owner.seed, currentConfig.createdTime);
                    checkPopulation?.Invoke(snapshot);
                }
                var root = WorldStorage.DirectoryOf(world);
                stage = System.IO.Path.Combine(root, Guid.NewGuid().ToString("N"));
                System.IO.Directory.CreateDirectory(stage);
                CheckpointStage = stage;
                UniTask writes;
                if (profileStore != null) profileStore.StagingDirectory = stage;
                try
                {
                    profileSessions?.StagePending(this);
                    writes = BeforeSave?.Invoke(cancellationToken) ?? UniTask.CompletedTask;
                }
                finally
                {
                    if (profileStore != null) profileStore.StagingDirectory = null;
                }
                long capturedRevision = revision;
                var config = currentConfig.Clone();
                var state = owner.Clone();
                state.lastSaveTime = DateTimeOffset.Now.ToUnixTimeSeconds();
                await writes;
                await UniTask.SwitchToMainThread();
                if (!OwnsCheckpoint()) return false;
                if (snapshot != null)
                {
                    string path = System.IO.Path.Combine(stage, "population.bin");
                    state.populationDigest = await UniTask.RunOnThreadPool(() =>
                    {
                        PopulationRepository.SaveTo(path, snapshot, state.seed, config.createdTime);
                        return PopulationRepository.Digest(path);
                    });
                    await UniTask.SwitchToMainThread();
                    if (!OwnsCheckpoint()) return false;
                }
                if (!await storage.CommitAsync(world, stage, state, config, OwnsCheckpoint, () => RecoveryPending = true))
                    return false;
                RecoveryPending = false;
                stage = null;
                if (!ReferenceEquals(currentState, owner) || disposed) return false;
                if (state.starterKitIssued == true) StarterSavePending = false;
                owner.lastSaveTime = state.lastSaveTime;
                owner.populationDigest = state.populationDigest;
                if (snapshot != null) LoadedPopulation = snapshot;
                hasUnsavedChanges = capturedRevision != revision;
                committed?.Invoke();
                profileSessions?.FlushPendingSaves();
                return OwnsCheckpoint();
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested) { return false; }
            catch (Exception ex)
            {
                logger.LogError($"[WorldRegistry] Checkpoint failed: {ex}");
                return false;
            }
            finally
            {
                try
                {
                    CheckpointStage = null;
                    committed = null;
                    if (stage != null && !RecoveryPending) await storage.DiscardAsync(stage);
                }
                finally { checkpointGate.Release(); }
            }

            bool OwnsCheckpoint() => CanWriteSession && !cancellationToken.IsCancellationRequested && !WorldAuthority.IsRemoteClient &&
                (!Exiting || final) && ReferenceEquals(currentState, owner) && currentWorldId.Value == world && populationProvider == provider;
        }
    }
}
