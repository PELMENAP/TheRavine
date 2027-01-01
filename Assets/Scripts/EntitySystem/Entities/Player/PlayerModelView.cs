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
        private System.Threading.CancellationTokenSource spawn;

        public override async void OnNetworkSpawn()
        {
            var player = new PlayerEntity();
            Initialize(player);
            spawn = System.Threading.CancellationTokenSource.CreateLinkedTokenSource(destroyCancellationToken);
            var token = spawn.Token;
            try
            {
                player.AddComponentsToEntity(playerInfo, this, OwnerClientId);
                player.Init();
                if (!ServiceLocator.Players.RegisterPlayer(player))
                    throw new InvalidOperationException("Duplicate player registration");
                if (IsClient && IsOwner && GraphicsDeviceAvailability.HasDevice) RequestCameraServerRpc();
                var entities = await ServiceLocator.WaitUntilServiceReady<EntitySystem>(token);
                if (token.IsCancellationRequested || !IsSpawned || player.IsDisposed) return;
                if (IsOwner || IsServer) entities.AddToGlobal(player);
                player.SetUp();
                var registry = ServiceLocator.GetService<WorldRegistry>();
                if (registry.HasLoadedWorld && !WorldAuthority.IsRemoteClient) player.AddWorldComponents(registry);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested) { }
            catch (Exception ex)
            {
                player.ProfileFailed = true;
                RavineLog.Error($"Player {OwnerClientId} setup failed: {ex}");
            }
        }

        [ServerRpc]
        private void RequestCameraServerRpc()
        {
            if (spawnedCamera != null && spawnedCamera.IsSpawned) return;

            spawnedCamera = Instantiate(cameraPrefab);
            ulong owner = OwnerClientId;
            spawnedCamera.CheckObjectVisibility = client => client == owner;
            spawnedCamera.SpawnWithOwnership(owner);
            if (!IsOwner) SetCameraEnabled(spawnedCamera, false);
            NotifyCameraCreatedClientRpc(spawnedCamera.NetworkObjectId, OwnerClientId);
        }

        [ClientRpc]
        private void NotifyCameraCreatedClientRpc(ulong cameraObjectId, ulong clientId)
        {
            if (!NetworkManager.Singleton.SpawnManager.SpawnedObjects.TryGetValue(cameraObjectId, out NetworkObject cameraObject)) return;
            if (cameraObject.OwnerClientId != clientId || clientId != OwnerClientId) return;
            bool local = NetworkManager.Singleton.LocalClientId == clientId;
            SetCameraEnabled(cameraObject, local);
            Camera camera = cameraObject.GetComponent<Camera>();
            if (!local || camera == null || PlayerEntity == null || PlayerEntity.IsDisposed) return;

            cameraObject.tag = "MainCamera";
            cameraComponent = new CameraComponent();
            cameraComponent.SetUp(PlayerEntity, camera, cameraObject.transform);
            PlayerEntity.AddComponentToEntity(cameraComponent);
            GetComponent<PlayerController>().BindCamera(camera);
            DisableOtherCameras(clientId, camera);
        }

        private static void SetCameraEnabled(NetworkObject target, bool active)
        {
            if (target.TryGetComponent(out Camera camera)) camera.enabled = active;
            if (target.TryGetComponent(out AudioListener listener)) listener.enabled = active;
        }

        private void DisableOtherCameras(ulong ownerId, Camera mainCamera)
        {
            foreach (var cam in Camera.allCameras)
            {
                if (cam == mainCamera) continue;

                var netObj = cam.GetComponent<NetworkObject>();
                if (netObj != null && netObj.OwnerClientId == ownerId)
                {
                    SetCameraEnabled(netObj, false);
                }
            }
        }

#if UNITY_EDITOR
        public bool HoldCapturePose
        {
            get => cameraComponent != null && cameraComponent.HoldCapturePose;
            set { if (cameraComponent != null) cameraComponent.HoldCapturePose = value; }
        }
#endif
        protected override void OnViewUpdate()
        {
#if UNITY_EDITOR
            if (HoldCapturePose) return;
#endif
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
            spawn?.Cancel();
            spawn?.Dispose();
            spawn = null;
            if (Entity is AEntity entity) ServiceLocator.Players.UnregisterPlayer(entity);
            if (IsServer && spawnedCamera != null && spawnedCamera.IsSpawned && NetworkManager != null && !NetworkManager.ShutdownInProgress)
                spawnedCamera.Despawn();
            spawnedCamera = null;
            cameraComponent = null;
            base.OnNetworkDespawn();
        }

        public override void OnDestroy() 
        {
            Unbind();
            spawn?.Cancel();
            spawn?.Dispose();
            spawn = null;
            PlayerEntity?.Dispose();
            base.OnDestroy();
        }
    }
}
