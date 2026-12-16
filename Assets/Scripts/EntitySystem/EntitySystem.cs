using System.Threading;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using R3;
using Unity.Netcode;

using TheRavine.Generator;
using TheRavine.ObjectControl;

namespace TheRavine.EntityControl
{
    public class EntitySystem : MonoBehaviour, ISetAble
    {
        public GameObject CreateMob(Vector2 position, GameObject prefab)
        {
            GameObject curMob = Instantiate(prefab, position, Quaternion.identity);
            IEntity entity = curMob.GetComponentInChildren<AEntityViewModel>().Entity;

            if(entity is AEntity aEntity)
            {
                aEntity.Init();
            }

            return curMob;
        }
        private List<AEntity> global;
        internal bool GameplayReady { get; private set; }

        public void BeginGame()
        {
            if (GameplayReady) return;
            GameplayReady = true;
            for (int i = 0; i < global.Count; i++)
                if (global[i] is PlayerEntity player) player.SetControlMode(PlayerControlMode.Active);
        }

        public void AddToGlobal(AEntity entity)
        {
            if (!global.Contains(entity)) global.Add(entity);
        }
        [SerializeField] private EntityInfo[] _mobInfo;
        [SerializeField] private BoidsBehaviour boidsBehaviour;
        [SerializeField] private float profileIssueRate = 1f, profileIssueBurst = 4f;
        [SerializeField, Min(1)] private int profileChallengeCapacity = 128;
        [SerializeField, Min(0.02f)] private float snapshotMinInterval = 0.25f;
        [SerializeField, Min(8192)] private int snapshotBytesPerFrame = 16384;
        public int ProfileChallengeCapacity => profileChallengeCapacity;
        private RateBudget profileIssueBudget;
        private Dictionary<GameObject, EntityInfo> mobInfo;
        public EntityInfo GetMobInfo(GameObject prefab) => mobInfo[prefab];
        public bool TryGetMobInfo(GameObject prefab, out EntityInfo info)
        {
            info = null;
            return prefab != null && mobInfo != null && mobInfo.TryGetValue(prefab, out info);
        }
        private void RebuildMobIndex()
        {
            int count = _mobInfo?.Length ?? 0;
            mobInfo = new Dictionary<GameObject, EntityInfo>(count);
            for (int i = 0; i < count; i++)
            {
                var info = _mobInfo[i];
                if (info != null && info.Prefab != null) mobInfo[info.Prefab] = info;
            }
        }

        private RavineLogger logger;
        private System.IDisposable playersSubscription;
        private ChunkFoodIndex foodIndex;
        private SnapshotSubscriptions snapshotSubscriptions;
        private FireSnapshotStream fireSnapshots;
        private WorldSnapshotStream worldSnapshots;
        private CameraInputController cameraInput;
        private AEntity cameraPlayer;
        public UniTask SetUpAsync(CancellationToken token)
        {
            ServiceLocator.Register(this);
            RegisterFoodIndex();

            logger = ServiceLocator.GetService<RavineLogger>();
            logger.LogInfo("EntitySystem service is available now");
            global  = new List<AEntity>();
            RebuildMobIndex();
            ServiceLocator.Players.PlayerRegistered += OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered += OnPlayerUnregistered;

            playersSubscription?.Dispose();
            playersSubscription = ServiceLocator.WhenPlayersNonEmpty()
                .Subscribe(_ =>
                {
                    SetUpBoids(ServiceLocator.Players.GetAllPlayersTransform());
                    SetUpCameraInput();
                    logger.LogInfo("EntitySystem get all players list");
                });

            return UniTask.CompletedTask;
        }
        private void RegisterFoodIndex()
        {
            var map     = ServiceLocator.GetService<MapGenerator>();
            var objects = ServiceLocator.GetService<ObjectSystem>();

            map.BindWaterLevel(SimulationRules.Frame.WaterLevel);
            foodIndex = new ChunkFoodIndex(map, objects.infoRegistry);
            snapshotSubscriptions = new SnapshotSubscriptions(map);
            fireSnapshots = new FireSnapshotStream(map, snapshotSubscriptions);
            worldSnapshots = new WorldSnapshotStream(map, snapshotSubscriptions, snapshotMinInterval, snapshotBytesPerFrame);
            map.BindChunkEcology(foodIndex.CaptureChunk, foodIndex.RestoreLoadedChunk);
            ServiceLocator.Register(foodIndex);
        }

        public bool TryConsumeProfileIssue() =>
            profileIssueBudget.TryConsume(Time.unscaledTimeAsDouble, profileIssueRate, profileIssueBurst);

        private void SetUpBoids(IReadOnlyList<Transform> players)
        {
            Transform playerTransform = players[0];
            if(boidsBehaviour != null) boidsBehaviour.StartBoids(playerTransform);
        }

        private void SetUpCameraInput()
        {
            if (cameraInput != null) return;
            if (!ServiceLocator.Services.TryGet(out ActionMapController actions)) return;

            var network = NetworkManager.Singleton;
            if (network == null || !network.IsClient ||
                !ServiceLocator.Players.TryGetPlayerById(network.LocalClientId, out var player)) return;
            cameraPlayer = player;
            ServiceLocator.Services.TryGet(out TheRavine.Base.GlobalSettingsController settings);
            cameraInput = new CameraInputController(
                actions.GetActionFrom("Gameplay", "Camera Scroll"),
                player.GetEntityComponent<EventBusComponent>().EventBus,
                settings);
            ServiceLocator.Register(cameraInput);
            cameraInput.Start();
        }

        private void OnPlayerRegistered(AEntity player) => SetUpCameraInput();

        private void OnPlayerUnregistered(AEntity player)
        {
            global?.Remove(player);
            if (player != cameraPlayer) return;
            cameraInput?.Stop();
            if (cameraInput != null) ServiceLocator.Services.Unregister(cameraInput);
            cameraInput = null;
            cameraPlayer = null;
        }
        private void Update()
        {
            snapshotSubscriptions?.Tick();
            fireSnapshots?.Tick();
            worldSnapshots?.Tick();
        }

        private void FixedUpdate()
        {
            if (!GameplayReady || global == null) return;
            for (int i = 0; i < global.Count; i++)
                if (!global[i].IsDisposed) global[i].UpdateEntityCycle();
        }

        private void DisposeSnapshots()
        {
            fireSnapshots?.Dispose();
            fireSnapshots = null;
            worldSnapshots?.Dispose();
            worldSnapshots = null;
            snapshotSubscriptions?.Dispose();
            snapshotSubscriptions = null;
        }

        public void BreakUp()
        {
            GameplayReady = false;
            ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
            try
            {
                if (global != null)
                    for (int i = 0; i < global.Count; i++) global[i].Dispose();
            }
            finally
            {
                global?.Clear();
            }
            if(boidsBehaviour != null) boidsBehaviour.DisableBoids();
            DisposeSnapshots();
            if (foodIndex != null) ServiceLocator.Services.Unregister(foodIndex);
            foodIndex = null;
            cameraInput?.Stop();
            if (cameraInput != null) ServiceLocator.Services.Unregister(cameraInput);
            cameraInput = null;
            cameraPlayer = null;
            OnDestroy();
        }

        public void OnDestroy()
        {
            ServiceLocator.Players.PlayerRegistered -= OnPlayerRegistered;
            ServiceLocator.Players.PlayerUnregistered -= OnPlayerUnregistered;
            DisposeSnapshots();
            playersSubscription?.Dispose();
            playersSubscription = null;
            global?.Clear();
        }
    }
}
