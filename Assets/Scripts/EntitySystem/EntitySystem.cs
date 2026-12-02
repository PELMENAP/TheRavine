using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using UnityEngine;
using R3;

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
        public void AddToGlobal(AEntity entity)
        {
            global.Add(entity);
            // logger.LogInfo(entity.GetEntityComponent<MainComponent>().GetEntityName() + " added to EntitySystem!");
        }
        [SerializeField] private EntityInfo[] _mobInfo;
        [SerializeField] private BoidsBehaviour boidsBehaviour;
        [SerializeField] private float profileIssueRate = 1f, profileIssueBurst = 4f;
        private RateBudget profileIssueBudget;
        private Dictionary<int, EntityInfo> mobInfo;
        public EntityInfo GetMobInfo(int id) => mobInfo[id];
        public bool TryGetMobInfo(int id, out EntityInfo info)
        {
            info = null;
            return mobInfo != null && mobInfo.TryGetValue(id, out info);
        }
        private RavineLogger logger;
        private System.IDisposable playersSubscription;
        private ChunkFoodIndex foodIndex;
        private FireSnapshotStream fireSnapshots;
        private TheRavine.Base.WorldRegistry profileWorld;
        private TheRavine.Base.PlayerProfileStore profileStore;
        private TheRavine.Base.PlayerProfileSessions profileSessions;
        private string profileWorldId;
        private System.IDisposable profileFlushSubscription;
        private CameraInputController cameraInput;
        private bool brokenUp;
        public void SetUp(ISetAble.Callback callback)
        {
            ServiceLocator.Register(this);
            brokenUp = false;
            RegisterFoodIndex().Forget();

            logger = ServiceLocator.GetService<RavineLogger>();
            logger.LogInfo("EntitySystem service is available now");
            global  = new List<AEntity>();
            mobInfo = new Dictionary<int, EntityInfo>(4);

            playersSubscription?.Dispose();
            playersSubscription = ServiceLocator.WhenPlayersNonEmpty()
                .Subscribe(_ =>
                {
                    SetUpBoids(ServiceLocator.Players.GetAllPlayersTransform());
                    SetUpCameraInput();
                    logger.LogInfo("EntitySystem get all players list");
                });

            for (int i = 0; i < _mobInfo.Length; i++) mobInfo[_mobInfo[i].Prefab.GetInstanceID()] = _mobInfo[i];

            callback?.Invoke();
        }
        private async UniTaskVoid RegisterFoodIndex()
        {
            var map     = await ServiceLocator.WaitUntilServiceReady<MapGenerator>();
            var objects = await ServiceLocator.WaitUntilServiceReady<ObjectSystem>();
            if (brokenUp) return;

            map.BindWaterLevel(SimulationRules.Frame.WaterLevel);
            foodIndex = new ChunkFoodIndex(map, objects.infoRegistry);
            fireSnapshots = new FireSnapshotStream(map);
            map.BindChunkEcology(foodIndex.CaptureChunk, foodIndex.RestoreLoadedChunk);
            ServiceLocator.Register(foodIndex);
        }

        public bool TryConsumeProfileIssue() =>
            profileIssueBudget.TryConsume(Time.unscaledTimeAsDouble, profileIssueRate, profileIssueBurst);

        public TheRavine.Base.PlayerProfileSessions ProfilesFor(TheRavine.Base.WorldRegistry registry)
        {
            if (registry == null || !registry.HasLoadedWorld) return null;
            string worldId = registry.GetCurrentWorldId();
            if (profileSessions != null)
                return ReferenceEquals(profileWorld, registry) && profileWorldId == worldId ? profileSessions : null;
            profileStore = new TheRavine.Base.PlayerProfileStore(worldId);
            profileSessions = new TheRavine.Base.PlayerProfileSessions(profileStore);
            profileWorld = registry;
            profileWorldId = worldId;
            registry.WorldRenamed += RebindProfiles;
            if (ServiceLocator.Services.TryGet(out TheRavine.Base.AutosaveCoordinator autosave))
                profileFlushSubscription = autosave.SubscribeBeforeSave(profileSessions.FlushPendingSaves);
            return profileSessions;
        }

        private void RebindProfiles(string oldId, string newId)
        {
            if (profileWorldId != oldId) return;
            profileStore.Rebind(newId);
            profileWorldId = newId;
        }

        private void SetUpBoids(IReadOnlyList<Transform> players)
        {
            Transform playerTransform = players[0];
            if(boidsBehaviour != null) boidsBehaviour.StartBoids(playerTransform);
        }

        private void SetUpCameraInput()
        {
            if (cameraInput != null) return;
            if (!ServiceLocator.Services.TryGet(out ActionMapController actions)) return;

            var player = ServiceLocator.Players.GetAllPlayers()[0];
            ServiceLocator.Services.TryGet(out TheRavine.Base.GlobalSettingsController settings);
            cameraInput = new CameraInputController(
                actions.GetActionFrom("Gameplay", "Camera Scroll"),
                player.GetEntityComponent<EventBusComponent>().EventBus,
                settings);
            ServiceLocator.Register(cameraInput);
            cameraInput.Start();
        }
        private void Update() => fireSnapshots?.Tick();

        private void FixedUpdate()
        {
            if(global == null) return;
            for (int i = 0; i < global.Count; i++)
                if (!global[i].IsDisposed) global[i].UpdateEntityCycle();
        }

        public void BreakUp(ISetAble.Callback callback)
        {
            try
            {
                for (int i = 0; i < global.Count; i++) global[i].Dispose();
            }
            finally
            {
                global.Clear();
            }
            if(boidsBehaviour != null) boidsBehaviour.DisableBoids();
            brokenUp = true;
            fireSnapshots?.Dispose();
            fireSnapshots = null;
            if (foodIndex != null) ServiceLocator.Services.Unregister(foodIndex);
            foodIndex = null;
            cameraInput?.Stop();
            if (cameraInput != null) ServiceLocator.Services.Unregister(cameraInput);
            cameraInput = null;
            OnDestroy();
            callback?.Invoke();
        }

        public void OnDestroy()
        {
            fireSnapshots?.Dispose();
            fireSnapshots = null;
            profileFlushSubscription?.Dispose();
            profileFlushSubscription = null;
            if (profileWorld != null) profileWorld.WorldRenamed -= RebindProfiles;
            profileWorld = null;
            profileStore = null;
            profileSessions = null;
            profileWorldId = null;
            playersSubscription?.Dispose();
            playersSubscription = null;
            global?.Clear();
        }
    }
}