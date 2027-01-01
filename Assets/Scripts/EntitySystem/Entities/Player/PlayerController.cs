using UnityEngine;
using UnityEngine.InputSystem;
using Unity.Mathematics;
using Unity.Collections;
using System.Buffers.Binary;
using Unity.Netcode;
using Cysharp.Threading.Tasks;

using System;

using TheRavine.Extensions;
using TheRavine.Base;
using TheRavine.Events;
using TheRavine.Generator;
using TheRavine.ObjectControl;
using TheRavine.ViewControl;
using TheRavine.Inventory;
using TMPro;

namespace TheRavine.EntityControl
{
    [RequireComponent(typeof(Rigidbody))]
    public partial class PlayerController : NetworkBehaviour, IBodyRequests
    {
        private const float SpawnHeightY = 200f;
        private const float FallingVelocityThreshold = -0.05f;
        private const float JumpMaxChargeTime = 1f;

        [SerializeField] private int placeObjectDelay;
        [SerializeField] private float reachTolerance = 2f;
        [SerializeField] private float maxLatencyCompensation = 0.5f;
        [SerializeField] private float aimHysteresis = 0.15f;
        [SerializeField] private Color previewFreeColor = new(0.45f, 0.72f, 0.5f, 1f);
        [SerializeField] private Color previewBlockedColor = new(1f, 0.32f, 0.28f, 1f);
        [SerializeField, Min(0.01f)] private float previewLineWidth = 0.08f;
        [SerializeField] private float movementMinimum, sendInterval = 0.1f, maxStepHeight = 0.6f;
        [SerializeField] private float intentTimeout = 0.6f;
        [SerializeField] private float editRate = 20f, editBurst = 16f, refuseLogInterval = 5f;
        [SerializeField, Min(1f)] private float profileAuthTimeout = 15f;
        [SerializeField] private float moveRateMargin = 2f, moveBurst = 8f;
        [SerializeField] private float craftRate = 5f, craftBurst = 5f;
        [SerializeField] private float craftTimeTolerance = 0.9f;
        [SerializeField, Min(0.05f)] private float surroundingsInterval = 0.25f;
        [SerializeField] private float skillCommandRate = 4f, skillCommandBurst = 6f;
        [SerializeField] private float jumpChargeSlack = 0.2f;
        [SerializeField] private InputActionReference Movement, Raise, RightClick, Jump;
        [SerializeField] private Joystick joystick;
        [SerializeField] private Transform crosshair;
        [SerializeField] private PlayerAnimator playerAnimator;

        [Header("Jump")]
        [SerializeField] private float baseJumpForce = 7f;
        [SerializeField, Min(0f)] private float coyoteTime = 0.1f;
        [SerializeField] private AnimationCurve jumpForceCurve;
        [SerializeField] private Transform jumpIndicator;

        [Header("Sprint")]
        [SerializeField] private float sprintMultiplier = 1.6f;
        [SerializeField, Min(0.1f)] private float strideLength = 1.6f;
        [SerializeField, Min(0f)] private float minStepInterval = 0.28f;
        [SerializeField, Min(0f)] private float landMinAirTime = 0.15f;
        [SerializeField, Min(0.1f)] private float fullVolumeFallHeight = 3.5f;
        [SerializeField, Min(0f)] private float groundProbeTolerance = 0.3f;
        [SerializeField, Min(0f)] private float damageFlashEpsilon = 0.5f, damageFlashCooldown = 0.6f;
        [SerializeField] private float staminaPerMaxEnergy = 0.5f, capAtZeroEnergy = 0.3f;
        [SerializeField] private float staminaDrainFraction = 0.2f, staminaRegenFraction = 0.15f;
        [SerializeField] private float staminaRecoveryDelay = 1f, energyPerStamina = 0.2f;
        [SerializeField] private Transform staminaFill;

        [SerializeField] private float characterHalfHeight = 1f;
        [SerializeField] private float bodyRadius = 0.4f;
        private TerrainPhysicsResolver terrainResolver;

        private bool IsOnTerrain => terrainResolver.IsGrounded;
        private Rigidbody playerRigidbody;
        private Vector2 movementDirection;
        public float CurrentSpeed { get; private set; }
        private bool isAimMode;
        private bool canPlace = true;
        private double speechReadyTime;
        private bool isAccurance;
        private bool isHolding;
        private bool CanControl => IsSpawned && IsOwner && PlayerUiInput.CanPlay(playerEntity as PlayerEntity);
        private long aimCell = AimSnap.NoCell;
        private int aimLevel;
        private int aimRaise;
        private bool aimManual;
        private object aimPlaceable;
        private ObjectInfo aimInfo;
        private ObjectSystem aimObjects;
        private PlacementOutline placementOutline;
        private StrideCycle strideCycle;
        private DamageTrigger damageTrigger;
        private Vector3 strideLastPosition;
        private bool strideHasLast;
        private CameraInputController cameraInput;

        private IController currentController;
        private MapGenerator map;
        private MovementComponent movementComponent;
        private EventBus entityEventBus;
        private AimComponent aimComponent;
        private ControlType controlType;
        private Camera playerCamera;
        private AEntity playerEntity;

        private readonly DoubleTapDetector forwardTap = new();
        private readonly JumpChargeDetector jumpCharge = new(maxChargeTime: JumpMaxChargeTime);
        private PlayerStamina stamina;
        private NetworkVariable<float> staminaRatio = new(1f);
        internal float StaminaRatio => staminaRatio.Value;
        private IDisposable unsubscribe;
        private readonly ulong[] ownerTarget = new ulong[1];

        private Vector2 intentDirection;
        private Vector2 brakeDirection;
        private float intentSpeed;
        private bool intentSprint;
        private double intentTime;
        private float broadcastTimer;
        private Vector3 lastBroadcastPosition;
        private Vector3 lastBroadcastVelocity;
        private RateBudget editBudget;
        private RateBudget moveBudget;
        private RateBudget craftBudget;
        private RateBudget skillBudget;
        private RateBudget courtBudget;
        private HumanMind humanMind;
        private readonly DecisionExecutor bodyExecutor = new();
        private Vector3 spawnOrigin;
        [SerializeField] private float courtRate = 0.5f, courtBurst = 2f;
        private PlayerSkillGraph skillGraph;
        private Vector2 lastPracticePosition;
        private bool hasPracticePosition;
        private double lastJumpTime;
        private double refuseLogTime;
        private int refusedEdits;
        private float vitalsTimer;
        private double craftReadyTime;
        private double nextSurroundings;
        private MortalityComponent mortalityComponent;
        private EnergyComponent energyComponent;
        private float mirroredHealth = float.NaN, mirroredEnergy = float.NaN;
        private StatsComponent stats;
        private readonly PlayerItemLedger ledger = new();
        private readonly NetworkVariable<float> netHealth = new(float.NaN);
        private readonly NetworkVariable<float> netEnergy = new(float.NaN);

        private PlayerProfileSessions profileSessions;
        private PlayerProfileData profile;
        private string profileWorldId;
        private string profileClientWorldId;
        private string profileClientLegacyWorldId;
        private byte[] profileChallenge;
        private IDisposable profileSaveSubscription;
        private bool profileAuthAttempted;
        private bool profileAuthPending;
        private bool profileReceiptPending;
        private ulong profileId0, profileId1, profileToken0, profileToken1, profileToken2, profileToken3;
        private bool profileAwaitingReceipt;
        private bool profileAuthenticated;
        private bool profileHandshakeStarted;
        private double profileAuthDeadline;
        private bool[] profileSlotsReceived;
        private int profileSlotsRemaining;
        private ulong nextLayoutSequence, pendingLayoutSequence;
        private ulong acknowledgedLayoutSequence;
        private SerializableInventorySlot[] pendingLayout;
        private bool[] pendingLayoutReceived;
        private int pendingLayoutRemaining;
        private RateBudget layoutBudget;
        private string allowedCraftResult;
        private int allowedCraftAmount;
        [SerializeField] private float layoutRate = 20f, layoutBurst = 20f;
        private Vector3 profileRestorePosition;
        private bool profilePositionPending;
        public bool ProfileAuthorityReady => !IsServer || profileAuthenticated;
        public bool ProfileInventoryReady { get; private set; }
        public SerializableInventorySlot[] ProfileInventory { get; private set; }
        public bool ProfileHasInventoryLayout { get; private set; }
        private bool spawnHoldReleased;
        public bool HasStartedFallingOrLanded =>
            spawnHoldReleased &&
            ((playerRigidbody != null && playerRigidbody.linearVelocity.y < FallingVelocityThreshold) ||
             (terrainResolver != null && terrainResolver.IsGrounded));

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            SubscribeHeld();
            if (!IsOwner || IsServer) return;
            profileClientWorldId = PlayerAdmissionReservations.ClientWorldId;
            profileClientLegacyWorldId = PlayerAdmissionReservations.ClientLegacyWorldId;
        }

        public void SetInitialValues(AEntity entity)
        {
            playerEntity = entity;
            lastJumpTime = Time.timeAsDouble;

            playerAnimator.SetUpAsync().Forget();
            GetPlayerComponents();
            ApplyProfilePosition();
            AttachViewOrientation();
            stamina = new PlayerStamina(
                playerEntity.GetEntityComponent<EnergyComponent>(),
                staminaPerMaxEnergy, capAtZeroEnergy, staminaDrainFraction,
                staminaRegenFraction, staminaRecoveryDelay, energyPerStamina);

            if (!IsOwner) return;
            Raise.action.performed += AimRaise;

            RightClick.action.started += OnActionStarted;
            RightClick.action.canceled += OnActionCanceled;

            Jump.action.started += OnJumpStarted;
            Jump.action.canceled += OnJumpCanceled;

        }

        public void SetUp()
        {
            map = ServiceLocator.GetService<MapGenerator>();
            terrainResolver = new TerrainPhysicsResolver(map, playerRigidbody, characterHalfHeight, maxStepHeight, bodyRadius);
            WorldRegistry worldRegistry = ServiceLocator.GetService<WorldRegistry>();

            if (IsOwner)
            {
                playerCamera = playerEntity.GetEntityComponent<CameraComponent>()?.GetCamera();
                BindWorldAudio();

                if (_settingsSource != null) _settingsSource.Settings.Changed -= SettingsChanged;
                _settingsSource = ServiceLocator.GetService<GlobalSettingsController>();
                _settingsSource.Settings.Changed += SettingsChanged;
                ApplyControlType(_settingsSource.Settings.CurrentValue.controlType);

                unsubscribe = ServiceLocator.GetService<AutosaveCoordinator>().SubscribeBeforeSave(() =>
                {
                    SavePlayerPosition(worldRegistry);
                    if (IsServer) (playerEntity as PlayerEntity)?.CaptureSkills(worldRegistry);
                    if (IsServer && profileAuthenticated && Chronicle != null) worldRegistry.UpdateState(s =>
                    {
                        s.lineGeneration = Chronicle.Generation;
                        s.lineRecipes = ((PlayerEntity)playerEntity).LineRecipes.Bits;
                    });
                });
            }
            if (IsServer)
            {
                if (!worldRegistry.HasLoadedWorld)
                {
                    if (!IsOwner) NetworkManager.DisconnectClient(OwnerClientId);
                    else
                    {
                        profileAuthenticated = true;
                        ProfileInventoryReady = true;
                        DelayedInit(worldRegistry).Forget();
                    }
                    return;
                }
                profileWorldId = worldRegistry.GetCurrentState().worldIdentity;
                profileSessions = worldRegistry.ProfilesForCurrentWorld();
                if (profileSessions == null)
                {
                    if (!IsOwner) NetworkManager.DisconnectClient(OwnerClientId);
                    else ((PlayerEntity)playerEntity).ProfileFailed = true;
                    return;
                }
                profileSaveSubscription = ServiceLocator.GetService<AutosaveCoordinator>().SubscribeBeforeSave(SaveProfile);
                if (IsOwner)
                {
                    if (!AuthenticateLocalProfile(worldRegistry))
                    {
                        ((PlayerEntity)playerEntity).ProfileFailed = true;
                        return;
                    }
                }
                else if (PlayerAdmissionReservations.TryClaim(OwnerClientId, profileSessions, out profile))
                {
                    FinishProfileAuthentication();
                }
                else
                {
                    playerRigidbody.isKinematic = true;
                    profileHandshakeStarted = true;
                    double now = Time.unscaledTimeAsDouble;
                    float lifetime = math.max(1f, profileAuthTimeout);
                    profileAuthDeadline = now + lifetime;
                    if (!profileSessions.TryCreateChallenge(now, lifetime, ServiceLocator.GetService<EntitySystem>().ProfileChallengeCapacity, out profileChallenge))
                    {
                        profileHandshakeStarted = false;
                        NetworkManager.DisconnectClient(OwnerClientId);
                        return;
                    }
                    ProfileHelloClientRpc(new FixedString512Bytes(profileWorldId),
                        new FixedString512Bytes(worldRegistry.GetCurrentState().legacyProfileWorldId ?? ""),
                        BinaryPrimitives.ReadUInt64LittleEndian(profileChallenge.AsSpan(0, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(profileChallenge.AsSpan(8, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(profileChallenge.AsSpan(16, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(profileChallenge.AsSpan(24, 8)), OwnerTarget());
                }
            }
            DelayedInit(worldRegistry).Forget();
        }

        internal void BindCamera(Camera camera)
        {
            playerCamera = camera;
            if (currentController is PCController) ApplyControlType(controlType);
        }

        private GlobalSettingsController _settingsSource;

        private void SettingsChanged(TheRavine.Base.GlobalSettings settings)
        {
            if (settings.controlType != controlType) ApplyControlType(settings.controlType);
        }

        private void ApplyControlType(ControlType type)
        {
            controlType = type;

            if (currentController != null)
            {
                currentController.DisableView();
                currentController.MeetEnds();
                (currentController as IDisposable)?.Dispose();
            }

            if (type == ControlType.Mobile && joystick == null)
            {
                joystick = FindAnyObjectByType<Joystick>(FindObjectsInactive.Include);
                if (joystick == null)
                {
                    var host = new GameObject("Mobile controls");
                    host.transform.SetParent(transform, false);
                    joystick = host.AddComponent<Joystick>();
                }
            }

            currentController = type switch
            {
                ControlType.Personal => new PCController(Movement, playerCamera, transform, aimComponent.CrosshairDistance),
                ControlType.Mobile => new JoistickController(joystick),
                _ => null
            };

            // The loading curtain can still own focus when the controller is bound.
            if (IsSpawned && IsOwner && playerEntity is PlayerEntity player && !player.IsDisposed &&
                player.ControlMode == PlayerControlMode.Active) currentController?.EnableView();
            else currentController?.DisableView();
        }

        private void SavePlayerPosition(WorldRegistry worldRegistry)
        {
            worldRegistry.UpdateState(s =>
            {
                s.playerPosition = transform.position;
            });
        }

        private async UniTaskVoid DelayedInit(WorldRegistry worldRegistry)
        {
            var spawningPlayer = playerEntity;
            spawnHoldReleased = false;
            playerRigidbody.useGravity = false;
            terrainResolver.SetActive(false);

            if (IsServer)
            {
                spawnOrigin = transform.position;
                WorldState worldState = IsOwner && worldRegistry.HasLoadedWorld ? worldRegistry.GetCurrentState() : null;

                if (profileAuthenticated && profile != null && profile.HasBody)
                {
                    transform.position = profile.Position.ToVector3();
                    playerRigidbody.position = transform.position;
                }
                else if (worldState != null && !worldState.playerPosition.IsNull())
                {
                    transform.position = worldState.playerPosition.ToSpawnPoint();
                }
                else
                {
                    Vector2 spawnPoint = Extension.GetRandomPointAround(transform.position, 10);
                    transform.position = new Vector3(spawnPoint.x, SpawnHeightY, spawnPoint.y);
                }
            }

            if (await UniTask.Delay(5000, cancellationToken: destroyCancellationToken).SuppressCancellationThrow()) return;
            if (!IsSpawned || !ReferenceEquals(playerEntity, spawningPlayer) || spawningPlayer.IsDisposed) return;
            playerRigidbody.useGravity = true;
            terrainResolver.SetActive(true);
            spawnHoldReleased = true;
        }

        private void GetPlayerComponents()
        {
            playerRigidbody = GetComponent<Rigidbody>();

            entityEventBus = playerEntity.GetEntityComponent<EventBusComponent>().EventBus;
            entityEventBus.Subscribe<ViewClick>(OnViewClick);
            entityEventBus.Subscribe<ViewPress>(OnViewPress);
            entityEventBus.Subscribe<ViewPressLost>(OnViewPressLost);
            movementComponent = playerEntity.GetEntityComponent<MovementComponent>();
            aimComponent = playerEntity.GetEntityComponent<AimComponent>();
            stats = playerEntity.GetEntityComponent<StatsComponent>();
            skillGraph = playerEntity.GetEntityComponent<PlayerSkillGraph>();
            skillGraph?.BindCommandSender(RequestSkillCommand);
            mortalityComponent = playerEntity.GetEntityComponent<MortalityComponent>();
            energyComponent = playerEntity.GetEntityComponent<EnergyComponent>();
        }

        private void AttachViewOrientation()
        {
            SpriteRenderer[] sprites = GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < sprites.Length; i++)
                ViewOrientedTransform.Attach(sprites[i].gameObject, ViewOrientMode.Yaw);

            TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
                ViewOrientedTransform.Attach(texts[i].gameObject, ViewOrientMode.Yaw);

            if (jumpIndicator != null) jumpIndicator.gameObject.SetActive(false);
            if (staminaFill != null) staminaFill.gameObject.SetActive(false);
        }

        internal void ProcessInput()
        {
            if (!CanControl || currentController == null) return;
            Move();
            Aim();
            ConstructionPaintInput();
            TryJump();
        }

        internal void ApplyControlMode(PlayerControlMode mode)
        {
            if (!IsOwner) return;
            if (mode == PlayerControlMode.Active)
            {
                currentController?.EnableView();
                return;
            }

            CancelInput();
            currentController?.DisableView();
            if (IsSpawned && NetworkManager != null && NetworkManager.IsListening && !NetworkManager.ShutdownInProgress) StopMoveServerRpc();
        }

        private void CancelInput()
        {
            isHolding = false;
            isAimMode = false;
            strikeClicks.Cancel();
            waitingBlow.Clear();
            EndCharge(-1f);
            EndJumpCharge(-1f);
            forwardTap.Reset();
            ResetAim();
            entityEventBus?.Invoke(playerEntity, new AimAddition { Position = Vector2.zero });
            if (playerAnimator != null) playerAnimator.Animate(movementDirection, 0);
            movementDirection = Vector2.zero;
            bodyExecutor.Restart();
        }

        private void ResetAim()
        {
            StopMining();
            if (crosshair != null) crosshair.gameObject.SetActive(false);
            isAccurance = false;
            aimCell = AimSnap.NoCell;
            aimLevel = 0;
            aimRaise = 0;
            aimManual = false;
            if (currentController is PCController pc) pc.ClearAimPlaneY();
            aimPlaceable = null;
            aimInfo = null;
            aimObjects = null;
            placementOutline?.Hide();
            if (cameraInput != null) cameraInput.WheelCaptured = false;
        }

        public override void OnNetworkDespawn()
        {
            ClearCodexSession();
            StopBreathing();
            if (playerEntity is PlayerEntity player) player.SetControlMode(PlayerControlMode.Suspended);
            UnsubscribeHeld();
            if (IsServer)
            {
                Vector3 despawnAt = transform.position;
                ServiceLocator.Services.TryGet(out ChunkFoodIndex foodIndex);
                ServiceLocator.Services.TryGet(out EnergyLedger energyLedger);
                carriedFood.DiscardAll(new float2(despawnAt.x, despawnAt.z), foodIndex, energyLedger, false);
                CloseMarket();
            }
            if (IsServer && profileSessions != null)
            {
                try
                {
                    if (!ServiceLocator.Services.TryGet(out WorldRegistry world) || world.CanWriteSession)
                        SaveProfile();
                    profileSessions.Detach(OwnerClientId);
                }
                catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
                {
                    profileSessions.DeferSaveAndDetach(OwnerClientId);
                    RavineLog.Warning($"[PlayerController] Player profile save failed: {e.Message}");
                }
            }
            if (IsServer) LeaveEconomy();
            profileSaveSubscription?.Dispose();
            profileSaveSubscription = null;
            profileAuthenticated = false;
            UnbindWorldAudio();
            pendingLayout = null;
            pendingLayoutReceived = null;
            allowedCraftResult = null;
            allowedCraftAmount = 0;
            ProfileInventoryReady = false;
            ProfileHasInventoryLayout = false;
            ProfileInventory = null;
            profileHandshakeStarted = false;
            profileAuthPending = false;
            profileReceiptPending = false;
            profileAwaitingReceipt = false;
            profileAuthAttempted = false;
            profileClientWorldId = null;
            profileClientLegacyWorldId = null;
            profileId0 = profileId1 = profileToken0 = profileToken1 = profileToken2 = profileToken3 = 0;
            profileSessions?.CancelChallenge(profileChallenge);
            if (profileChallenge != null) Array.Clear(profileChallenge, 0, profileChallenge.Length);
            profileChallenge = null;
            ReleaseBindings();
            base.OnNetworkDespawn();
        }

        public void OnDisable() => ReleaseBindings();

        private void ReleaseBindings()
        {
            StopBreathing();
            skillGraph?.BindCommandSender(null);
            Raise.action.performed -= AimRaise;
            entityEventBus?.Unsubscribe<ViewClick>(OnViewClick);
            entityEventBus?.Unsubscribe<ViewPress>(OnViewPress);
            entityEventBus?.Unsubscribe<ViewPressLost>(OnViewPressLost);

            RightClick.action.started -= OnActionStarted;
            RightClick.action.canceled -= OnActionCanceled;

            Jump.action.started -= OnJumpStarted;
            Jump.action.canceled -= OnJumpCanceled;

            if (cameraInput != null) cameraInput.WheelCaptured = false;
            placementOutline?.Dispose();
            placementOutline = null;
            if (_settingsSource != null) _settingsSource.Settings.Changed -= SettingsChanged;
            _settingsSource = null;
            currentController?.MeetEnds();
            currentController = null;
            unsubscribe?.Dispose();
            unsubscribe = null;
            profileSaveSubscription?.Dispose();
            profileSaveSubscription = null;
        }

    }
}
