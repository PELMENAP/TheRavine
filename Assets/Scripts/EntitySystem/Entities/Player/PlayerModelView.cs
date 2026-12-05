using Unity.Netcode;
using UnityEngine;
using System;

using Cysharp.Threading.Tasks;
using TheRavine.Base;

namespace TheRavine.EntityControl
{
    [RequireComponent(typeof(PlayerController))]
    public class PlayerModelView : AEntityViewModel
    {
        public PlayerEntity PlayerEntity => (PlayerEntity)Entity;
        [SerializeField] private NetworkObject cameraPrefab;
        [SerializeField] private EntityInfo playerInfo;

        private CameraComponent cameraComponent;
        private NetworkObject spawnedCamera;
        private RavineLogger logger;
        public override async void OnNetworkSpawn()
        {
            logger = ServiceLocator.GetService<RavineLogger>();

            await CreatePlayerEntity();
            if (!IsSpawned || PlayerEntity.IsDisposed) return;
            SetupLocator();
            await SetupNetworking();

            if (!IsSpawned || PlayerEntity.IsDisposed) return;

            PlayerEntity.SetUp();
            PlayerEntity.AddWorldComponents(ServiceLocator.GetService<WorldRegistry>());
        }

        private void SetupLocator()
        {
            try
            {
                if(ServiceLocator.Players.RegisterPlayer(PlayerEntity))
                {
                    logger.LogInfo($"Player entity {OwnerClientId} is registered in service locator");
                }
            }
            catch (Exception ex)
            {
                logger.LogError($"Player entity {NetworkManager.Singleton.LocalClientId} cannot setup locator: {ex.Message}");
            }
        }

        private async UniTask CreatePlayerEntity()
        {
            base.Initialize(new PlayerEntity(logger));
            PlayerEntity.AddComponentsToEntity(playerInfo, this, OwnerClientId);

            PlayerEntity.Init();

            await UniTask.CompletedTask;
        }

        private async UniTask SetupNetworking()
        {
            try
            {
                if (IsClient && IsOwner) RequestCameraServerRpc();
                if (!IsOwner && !IsServer) return;

                EntitySystem entitySystem = await ServiceLocator.WaitUntilServiceReady<EntitySystem>();
                if (!IsSpawned || PlayerEntity.IsDisposed) return;
                entitySystem.AddToGlobal(PlayerEntity);

                await UniTask.CompletedTask;
            }
            catch (Exception ex)
            {
                logger.LogError($"Player entity {NetworkManager.Singleton.LocalClientId} cannot setup networking: {ex.Message}");
            }
        }
        [ServerRpc]
        private void RequestCameraServerRpc()
        {
            if (spawnedCamera != null && spawnedCamera.IsSpawned) return;

            spawnedCamera = Instantiate(cameraPrefab);
            spawnedCamera.SpawnWithOwnership(OwnerClientId);
            NotifyCameraCreatedClientRpc(spawnedCamera.NetworkObjectId, OwnerClientId);
        }

        [ClientRpc]
        private void NotifyCameraCreatedClientRpc(ulong cameraObjectId, ulong clientId)
        {
            if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(cameraObjectId, out NetworkObject cameraObject)) return;
            Camera camera = cameraObject.GetComponent<Camera>();

            if (NetworkManager.Singleton.LocalClientId == clientId)
            {
                cameraComponent = new CameraComponent();
                cameraComponent.SetUp(PlayerEntity, camera, cameraObject.transform);
                PlayerEntity.AddComponentToEntity(cameraComponent);
            }
            DisableOtherCameras(clientId, camera);
        }

        private void DisableOtherCameras(ulong ownerId, Camera mainCamera)
        {
            foreach (var cam in Camera.allCameras)
            {
                if (cam == mainCamera) continue;

                var netObj = cam.GetComponent<NetworkObject>();
                if (netObj != null && netObj.OwnerClientId == ownerId)
                {
                    cam.gameObject.SetActive(false);
                }
            }
        }

        protected override void OnViewUpdate()
        {
            cameraComponent?.CameraUpdate();
        }
        protected override void OnViewEnable()
        {
            
        }
        protected override void OnViewDisable()
        {
            
        } 
        public override void OnNetworkDespawn()
        {
            if (Entity is AEntity entity) ServiceLocator.Players.UnregisterPlayer(entity);
            base.OnNetworkDespawn();
        }

        public override void OnDestroy() 
        {
            Subscriptions.Dispose();
            cameraComponent?.Dispose();
            PlayerEntity.Dispose();
            base.OnDestroy();
        }
    }
}
