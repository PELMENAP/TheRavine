using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using Unity.Mathematics;
using Unity.Collections;
using System.Buffers.Binary;
using Unity.Netcode;
using Cysharp.Threading.Tasks;
using R3;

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
    public class PlayerController : NetworkBehaviour, IWorldEditObserver
    {
        private const float SpawnHeightY = 200f;
        private const float JumpMaxChargeTime = 1f;

        [SerializeField] private int placeObjectDelay;
        [SerializeField] private float reachTolerance = 2f;
        [SerializeField] private float maxLatencyCompensation = 0.5f;
        [SerializeField] private float aimHysteresis = 0.15f;
        [SerializeField] private float movementMinimum, sendInterval = 0.1f, maxStepHeight = 0.6f;
        [SerializeField] private float intentTimeout = 0.6f;
        [SerializeField] private float editRate = 20f, editBurst = 16f, refuseLogInterval = 5f;
        [SerializeField, Min(1f)] private float profileAuthTimeout = 15f;
        [SerializeField] private float moveRateMargin = 2f, moveBurst = 8f;
        [SerializeField] private float craftRate = 5f, craftBurst = 5f;
        [SerializeField] private float craftTimeTolerance = 0.9f;
        [SerializeField] private float skillCommandRate = 4f, skillCommandBurst = 6f;
        [SerializeField] private float skillMoveXpDistance = 10f;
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
        [SerializeField] private float jumpIndicatorHeight = 1.5f, jumpIndicatorWidth = 0.15f;
        [SerializeField] private float jumpIndicatorXOffset = 2f, jumpIndicatorYOffset = 2f;

        [Header("Sprint")]
        [SerializeField] private float sprintMultiplier = 1.6f;
        [SerializeField] private float staminaPerMaxEnergy = 0.5f, capAtZeroEnergy = 0.3f;
        [SerializeField] private float staminaDrainFraction = 0.2f, staminaRegenFraction = 0.15f;
        [SerializeField] private float staminaRecoveryDelay = 1f, energyPerStamina = 0.2f;
        [SerializeField] private Transform staminaFill;
        [SerializeField] private float staminaIndicatorXOffset = 2f, staminaIndicatorYOffset = 2f;

        [SerializeField] private float characterHalfHeight = 1f;
        [SerializeField] private float bodyRadius = 0.4f;
        private TerrainPhysicsResolver terrainResolver;

        private bool IsOnTerrain => terrainResolver.IsGrounded;
        private Rigidbody playerRigidbody;
        private Vector2 movementDirection;
        private float timeSinceLastSend;
        public float CurrentSpeed { get; private set; }
        private bool isAimMode;
        private bool canPlace = true;
        private double speechReadyTime;
        private bool isAccurance;
        private bool isHolding;
        private bool inputSuspended;
        private long aimCell = AimSnap.NoCell;
        private int aimLevel;
        private object aimPlaceable;
        private ObjectInfo aimInfo;
        private CameraInputController cameraInput;

        private IController currentController;
        private MapGenerator map;
        private RavineLogger logger;
        private MovementComponent movementComponent;
        private EventBus entityEventBus;
        private AimComponent aimComponent;
        private ControlType controlType;
        private bool controllerViewEnabled;
        private Camera playerCamera;
        private AEntity playerEntity;

        private readonly DoubleTapDetector forwardTap = new();
        private readonly JumpChargeDetector jumpCharge = new(maxChargeTime: JumpMaxChargeTime);
        private PlayerStamina stamina;
        private NetworkVariable<float> staminaRatio = new(1f);
        private IDisposable unsubscribe;
        private readonly ulong[] ownerTarget = new ulong[1];
        private readonly CompositeDisposable settingsSubscriptions = new();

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
        private PlayerSkillGraph skillGraph;
        private float moveXpDistance;
        private double lastJumpTime;
        private double refuseLogTime;
        private int refusedEdits;
        private float vitalsTimer;
        private double craftReadyTime;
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

        public ulong RequestInventoryLayout(SerializableInventorySlot[] slots)
        {
            if (!IsOwner || IsServer || !IsSpawned || slots == null || slots.Length > PlayerProfileStore.MaxSlots) return 0;
            for (int i = 0; i < slots.Length; i++)
                if (slots[i] == null || System.Text.Encoding.UTF8.GetByteCount(slots[i].title ?? string.Empty) > PlayerProfileStore.MaxIdBytes) return 0;
            ulong sequence = ++nextLayoutSequence;
            if (sequence == 0) sequence = ++nextLayoutSequence;
            InventoryLayoutBeginServerRpc(sequence, slots.Length);
            for (int i = 0; i < slots.Length; i++)
                InventoryLayoutSlotServerRpc(sequence, i, slots[i].isEmpty, slots[i].amount, new FixedString512Bytes(slots[i].title ?? string.Empty));
            InventoryLayoutCommitServerRpc(sequence);
            return sequence;
        }

        public bool IsInventoryLayoutAcknowledged(ulong sequence) => sequence != 0 && acknowledgedLayoutSequence >= sequence;

        [ServerRpc]
        private void InventoryLayoutBeginServerRpc(ulong sequence, int count)
        {
            pendingLayout = null;
            pendingLayoutReceived = null;
            if (!ProfileAuthorityReady || !UsesLedger || sequence == 0 || count < 0 || count > PlayerProfileStore.MaxSlots ||
                !layoutBudget.TryConsume(Time.unscaledTimeAsDouble, layoutRate, layoutBurst) ||
                !ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules) || rules.SlotKinds.Length != count) return;
            pendingLayoutSequence = sequence;
            pendingLayout = new SerializableInventorySlot[count];
            pendingLayoutReceived = new bool[count];
            pendingLayoutRemaining = count;
        }

        [ServerRpc]
        private void InventoryLayoutSlotServerRpc(ulong sequence, int index, bool empty, int amount, FixedString512Bytes title)
        {
            if (!ProfileAuthorityReady || pendingLayout == null || sequence != pendingLayoutSequence ||
                (uint)index >= (uint)pendingLayout.Length || pendingLayoutReceived[index] || title.Length > PlayerProfileStore.MaxIdBytes ||
                amount < 0 || (empty ? amount != 0 : amount == 0 || title.Length == 0)) return;
            pendingLayoutReceived[index] = true;
            pendingLayout[index] = new SerializableInventorySlot { isEmpty = empty, title = title.ToString(), amount = amount };
            pendingLayoutRemaining--;
        }

        [ServerRpc]
        private void InventoryLayoutCommitServerRpc(ulong sequence)
        {
            if (!ProfileAuthorityReady || pendingLayout == null || sequence != pendingLayoutSequence || pendingLayoutRemaining != 0) return;
            if (ServiceLocator.Services.TryGet(out IInventoryLayoutRules rules) &&
                ledger.TryUpdateLayout(pendingLayout, rules.SlotKinds, rules.FindItem, allowedCraftResult, allowedCraftAmount))
            {
                bool resultPresent = false;
                for (int i = 0; i < pendingLayout.Length; i++)
                    if (rules.SlotKinds[i] == SlotKind.CraftResult && !pendingLayout[i].isEmpty) resultPresent = true;
                if (!resultPresent) { allowedCraftResult = null; allowedCraftAmount = 0; }
                InventoryLayoutAcceptedClientRpc(sequence, OwnerTarget());
            }
            pendingLayout = null;
            pendingLayoutReceived = null;
        }

        [ClientRpc]
        private void InventoryLayoutAcceptedClientRpc(ulong sequence, ClientRpcParams rpcParams = default)
        {
            if (IsOwner && !IsServer && sequence > acknowledgedLayoutSequence) acknowledgedLayoutSequence = sequence;
        }

        public override void OnNetworkSpawn()
        {
            base.OnNetworkSpawn();
            if (!IsOwner || IsServer) return;
            profileClientWorldId = PlayerAdmissionReservations.ClientWorldId;
            profileClientLegacyWorldId = PlayerAdmissionReservations.ClientLegacyWorldId;
        }

        public void SetInitialValues(AEntity entity, RavineLogger logger)
        {
            playerEntity = entity;
            this.logger = logger;
            lastJumpTime = Time.timeAsDouble;

            playerAnimator.SetUpAsync().Forget();
            GetPlayerComponents();
            ApplyProfilePosition();
            AttachViewOrientation();
            stamina = new PlayerStamina(
                playerEntity.GetEntityComponent<EnergyComponent>(),
                staminaPerMaxEnergy, capAtZeroEnergy, staminaDrainFraction,
                staminaRegenFraction, staminaRecoveryDelay, energyPerStamina);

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

                ServiceLocator.GetService<GlobalSettingsController>().Settings
                    .Select(s => s.controlType)
                    .DistinctUntilChanged()
                    .Subscribe(ApplyControlType)
                    .AddTo(settingsSubscriptions);

                unsubscribe = ServiceLocator.GetService<AutosaveCoordinator>().SubscribeBeforeSave(() =>
                {
                    SavePlayerPosition(worldRegistry);
                    if (IsServer) (playerEntity as PlayerEntity)?.CaptureSkills(worldRegistry);
                });
            }
            if (IsServer)
            {
                profileWorldId = worldRegistry.GetCurrentState().worldIdentity;
                profileSessions = worldRegistry.ProfilesForCurrentWorld();
                if (profileSessions == null)
                {
                    if (!IsOwner) NetworkManager.DisconnectClient(OwnerClientId);
                    return;
                }
                profileSaveSubscription = ServiceLocator.GetService<AutosaveCoordinator>().SubscribeBeforeSave(SaveProfile);
                if (IsOwner)
                {
                    if (!AuthenticateLocalProfile(worldRegistry)) return;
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

        private void ApplyControlType(ControlType type)
        {
            controlType = type;

            if (currentController != null)
            {
                currentController.DisableView();
                currentController.MeetEnds();
                (currentController as IDisposable)?.Dispose();
            }

            currentController = type switch
            {
                ControlType.Personal => new PCController(Movement, playerCamera, transform, aimComponent.CrosshairDistance),
                ControlType.Mobile => new JoistickController(joystick),
                _ => null
            };

            if (controllerViewEnabled) currentController?.EnableView();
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
            playerRigidbody.useGravity = false;
            terrainResolver.SetActive(false);

            if (IsServer)
            {
                WorldState worldState = IsOwner ? worldRegistry.GetCurrentState() : null;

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

            await UniTask.Delay(5000);
            playerRigidbody.useGravity = true;
            terrainResolver.SetActive(true);
        }

        private void GetPlayerComponents()
        {
            playerRigidbody = GetComponent<Rigidbody>();

            entityEventBus = playerEntity.GetEntityComponent<EventBusComponent>().EventBus;
            entityEventBus.Subscribe<ViewClick>(OnViewClick);
            movementComponent = playerEntity.GetEntityComponent<MovementComponent>();
            aimComponent = playerEntity.GetEntityComponent<AimComponent>();
            stats = playerEntity.GetEntityComponent<StatsComponent>();
            skillGraph = playerEntity.GetEntityComponent<PlayerSkillGraph>();
            skillGraph?.BindCommandSender(RequestSkillCommand);
            mortalityComponent = playerEntity.GetEntityComponent<MortalityComponent>();
            energyComponent = playerEntity.GetEntityComponent<EnergyComponent>();
            InitStatePattern(playerEntity.GetEntityComponent<StatePatternComponent>());
        }

        private void AttachViewOrientation()
        {
            SpriteRenderer[] sprites = GetComponentsInChildren<SpriteRenderer>(true);
            for (int i = 0; i < sprites.Length; i++)
                ViewOrientedTransform.Attach(sprites[i].gameObject, ViewOrientMode.Yaw);

            TMP_Text[] texts = GetComponentsInChildren<TMP_Text>(true);
            for (int i = 0; i < texts.Length; i++)
                ViewOrientedTransform.Attach(texts[i].gameObject, ViewOrientMode.Yaw);

            if (jumpIndicator != null) ViewOrientedTransform.Attach(jumpIndicator.gameObject, ViewOrientMode.Yaw);
            if (staminaFill != null) ViewOrientedTransform.Attach(staminaFill.gameObject, ViewOrientMode.Yaw);
        }

        private void InitStatePattern(StatePatternComponent component)
        {
            Action actions = Move;
            actions += Aim;
            actions += TryJump;
            component.AddBehaviour(typeof(PlayerBehaviourIdle), new PlayerBehaviourIdle(this, actions, logger));

            component.AddBehaviour(typeof(PlayerBehaviourSit), new PlayerBehaviourSit(this, null));
        }

        public void SetZeroValues()
        {
            playerAnimator.Animate(movementDirection, 0);
            movementDirection = Vector2.zero;
        }

        public void Suspend()
        {
            inputSuspended = true;
            isHolding = false;
            jumpCharge.Cancel();
            ResetAim();
            SetZeroValues();
            timeSinceLastSend = 0f;
            if (IsSpawned && IsOwner) StopMoveServerRpc();
        }

        public void Resume()
        {
            inputSuspended = false;
        }

        private void ResetAim()
        {
            if (crosshair != null) crosshair.gameObject.SetActive(false);
            isAccurance = false;
            aimCell = AimSnap.NoCell;
            aimLevel = 0;
            aimPlaceable = null;
            if (cameraInput != null) cameraInput.WheelCaptured = false;
        }

        public void EnableComponents()
        {
            controllerViewEnabled = true;
            currentController?.EnableView();
        }

        public void DisableComponents()
        {
            controllerViewEnabled = false;
            currentController?.DisableView();
        }


        private void FixedUpdate()
        {
            if (!IsServer || !ProfileAuthorityReady) return;
            terrainResolver?.Resolve(Time.timeAsDouble);
            StepServerMovement(Time.fixedDeltaTime);
            PublishVitals(Time.fixedDeltaTime);
            PublishSkills();
        }

        private void PublishSkills()
        {
            if (skillGraph == null || IsOwner) return;

            if (skillGraph.TryTakeTopology(out SkillTopologyPacket topology))
                SkillTopologyClientRpc(topology, OwnerTarget());
            if (skillGraph.TryTakeLevels(SimulationClock.Time, out SkillLevelsPacket levels))
                SkillLevelsClientRpc(levels, OwnerTarget());
        }

        private void PublishVitals(float dt)
        {
            vitalsTimer += dt;
            if (vitalsTimer < sendInterval || stats == null || stats.IsDisposed) return;
            vitalsTimer = 0f;

            netHealth.Value = stats.Hp;
            netEnergy.Value = stats.En;
        }

        private void MirrorVitals()
        {
            float health = netHealth.Value, energyValue = netEnergy.Value;
            if (!math.isfinite(health) || !math.isfinite(energyValue)) return;
            if (health == mirroredHealth && energyValue == mirroredEnergy) return;
            if (playerEntity is not PlayerEntity player) return;

            mirroredHealth = health;
            mirroredEnergy = energyValue;
            player.ApplyServerVitals(health, energyValue);
        }

        private void StampTrample()
        {
            if (playerRigidbody == null || !ServiceLocator.Services.TryGet(out GrassTrampleField field) || field.IsDisposed) return;

            Vector3 position = transform.position;
            Vector3 velocity = playerRigidbody.linearVelocity;
            float maxEnergy = stats != null && !stats.IsDisposed ? stats.MaxEnergy : 0f;
            field.StampCreature(new float2(position.x, position.z), new float2(velocity.x, velocity.z), maxEnergy, Time.deltaTime);
        }

        private void Update()
        {
            if (IsServer && profileHandshakeStarted && !profileAuthenticated && Time.unscaledTimeAsDouble >= profileAuthDeadline)
            {
                profileHandshakeStarted = false;
                NetworkManager.DisconnectClient(OwnerClientId);
            }
            if (IsServer && IsSpawned && profileHandshakeStarted && profileAuthPending) ProcessProfileAuthentication();
            if (IsServer && IsSpawned && profileHandshakeStarted && profileReceiptPending)
            {
                profileReceiptPending = false;
                FinishProfileAuthentication();
            }
            StampTrample();
            if (IsSpawned && !IsServer) MirrorVitals();
            if (!IsOwner) return;

            UpdateJumpIndicator();
            if (staminaFill != null)
            {
                staminaFill.localScale = new Vector3(staminaRatio.Value, jumpIndicatorWidth, jumpIndicatorWidth);
                staminaFill.localPosition = ViewOrientation.YawRotation * new Vector3(staminaIndicatorXOffset - staminaRatio.Value * 0.5f, staminaIndicatorYOffset, 0f);
            }
        }

        private void UpdateJumpIndicator()
        {
            if (!jumpCharge.IsCharging)
            {
                if (jumpIndicator != null) jumpIndicator.gameObject.SetActive(false);
                return;
            }

            float height = jumpForceCurve.Evaluate(jumpCharge.LiveChargeNormalized) * jumpIndicatorHeight;
            jumpIndicator.gameObject.SetActive(true);
            jumpIndicator.localScale = new Vector3(jumpIndicatorWidth, height, jumpIndicatorWidth);
            jumpIndicator.localPosition = ViewOrientation.YawRotation * new Vector3(jumpIndicatorXOffset, jumpIndicatorYOffset + height * 0.5f, 0f);
        }

        private static bool IsSprintHeld() => Keyboard.current != null && Keyboard.current.rightCtrlKey.isPressed;

        public void Move()
        {
            if (isAimMode || !IsOwner || inputSuspended) return;

            Vector2 screenInput = currentController.GetMove();
            float2 world = ViewOrientation.ToWorld(screenInput);
            movementDirection = new Vector2(world.x, world.y);
            float movementMagnitude = movementDirection.magnitude;

            CheckBust(movementMagnitude);

            float movementSpeed = Mathf.Clamp(movementMagnitude, 0f, 1f);

            if (movementSpeed < movementMinimum)
            {
                movementDirection = Vector2.zero;
                screenInput = Vector2.zero;
            }

            timeSinceLastSend += Time.deltaTime;
            if (timeSinceLastSend >= sendInterval)
            {
                MoveServerRpc(movementDirection.normalized, movementSpeed, IsSprintHeld());
                timeSinceLastSend = 0f;
            }

            playerAnimator.Animate(screenInput, movementSpeed);
        }

        private void CheckBust(float movementMagnitude)
        {
            forwardTap.Update(movementMagnitude > 0.9f);
            if (forwardTap.IsBoostActive && CurrentSpeed < 1f)
                CurrentSpeed = movementComponent.BaseSpeed / 2;
        }


        [ServerRpc]
        private void MoveServerRpc(Vector2 direction, float inputSpeed, bool sprint)
        {
            if (!ProfileAuthorityReady || !TryConsumeMove()) return;
            if (!math.isfinite(direction.x) || !math.isfinite(direction.y) || !math.isfinite(inputSpeed)) return;

            float directionSq = direction.sqrMagnitude;
            if (directionSq > 1f) direction *= math.rsqrt(directionSq);

            intentDirection = direction;
            intentSpeed = math.saturate(inputSpeed);
            intentSprint = sprint;
            intentTime = Time.timeAsDouble;
        }

        private void StepServerMovement(float dt)
        {
            if (stamina == null || map == null || terrainResolver == null || movementComponent == null || playerRigidbody == null) return;

            if (Time.timeAsDouble - intentTime > intentTimeout)
            {
                intentDirection = Vector2.zero;
                intentSpeed = 0f;
                intentSprint = false;
            }

            Vector2 direction = intentDirection;
            float inputSpeed = intentSpeed;
            if (direction.sqrMagnitude > 0f) brakeDirection = Vector2.zero;

            ref readonly var rules = ref SimulationRules.Frame;
            float ground = map.SampleHeightBilinear(playerRigidbody.position.x, playerRigidbody.position.z);
            float aboveWater = MapGenerator.AboveWater(map.Ravine, ground, playerRigidbody.position.z, rules.WaterLevel);
            bool sprinting = stamina.Step(dt, intentSprint, direction.sqrMagnitude > 0f,
                MapGenerator.WaterModifier(aboveWater, rules.WaterDrainMul));

            float skillSpeed = 1f, skillRun = 1f;
            if (skillGraph != null)
            {
                ref readonly var skillMods = ref skillGraph.Modifiers;
                skillSpeed = skillMods.Speed;
                skillRun = skillMods.RunSpeed;
            }

            float targetSpeed = inputSpeed * movementComponent.BaseSpeed * skillSpeed * (sprinting ? sprintMultiplier * skillRun : 1f)
                * MapGenerator.WaterModifier(aboveWater, rules.WaterSpeedMul);
            float terrainModifier = 1f;

            if (IsOnTerrain)
            {
                terrainModifier = map.GetSpeedModifier(
                    playerRigidbody.position.x,
                    playerRigidbody.position.z,
                    direction);

                targetSpeed *= terrainModifier;
            }

            if (terrainModifier <= 0f)
            {
                CurrentSpeed = 0f;
            }
            else
            {
                float rate = inputSpeed <= 0.01f ? movementComponent.Deceleration : movementComponent.Acceleration;
                float step = rate * dt;
                float delta = targetSpeed - CurrentSpeed;
                CurrentSpeed = math.abs(delta) <= step ? targetSpeed : CurrentSpeed + math.sign(delta) * step;
            }

            if (skillGraph != null && direction.sqrMagnitude > 0f)
            {
                moveXpDistance += CurrentSpeed * dt;
                float unit = math.max(skillMoveXpDistance, 0.01f);
                if (moveXpDistance >= unit)
                {
                    moveXpDistance = math.min(moveXpDistance - unit, unit);
                    skillGraph.Award(EntityAction.MoveTo, SimulationClock.Time);
                }
            }

            Vector2 travel = direction.sqrMagnitude > 0f ? direction : brakeDirection;
            float velocityX = travel.x * CurrentSpeed;
            float velocityZ = travel.y * CurrentSpeed;
            terrainResolver.ClipVelocity(ref velocityX, ref velocityZ);
            playerRigidbody.linearVelocity = new Vector3(
                velocityX,
                playerRigidbody.linearVelocity.y,
                velocityZ
            );

            broadcastTimer += dt;
            if (broadcastTimer < sendInterval) return;
            broadcastTimer = 0f;

            staminaRatio.Value = stamina.Ratio;
            BroadcastState();
        }

        private void BroadcastState()
        {
            Vector3 position = playerRigidbody.position;
            Vector3 velocity = playerRigidbody.linearVelocity;
            if ((position - lastBroadcastPosition).sqrMagnitude < 1e-6f && (velocity - lastBroadcastVelocity).sqrMagnitude < 1e-6f) return;

            lastBroadcastPosition = position;
            lastBroadcastVelocity = velocity;
            UpdateClientPositionClientRpc(position, velocity);
        }

        [ServerRpc]
        private void StopMoveServerRpc()
        {
            if (!ProfileAuthorityReady || !TryConsumeMove()) return;

            if (intentDirection.sqrMagnitude > 0f) brakeDirection = intentDirection;
            intentDirection = Vector2.zero;
            intentSpeed = 0f;
            intentSprint = false;
        }

        [ClientRpc]
        private void UpdateClientPositionClientRpc(Vector3 position, Vector3 velocity)
        {
            if (IsOwner) return;

            playerRigidbody.position = position;
            playerRigidbody.linearVelocity = velocity;
        }
        private void OnJumpStarted(InputAction.CallbackContext ctx)
        {
            if (!IsOwner || inputSuspended) return;
            jumpCharge.StartCharge();
        }

        private void OnJumpCanceled(InputAction.CallbackContext ctx)
        {
            if (!IsOwner) return;
            jumpCharge.Release();
        }

        public void TryJump()
        {
            if (!IsOwner || !jumpCharge.JumpRequested) return;
            jumpCharge.ConsumeJump();
            JumpServerRpc(jumpCharge.ChargeNormalized);
        }


        [ServerRpc]
        private void JumpServerRpc(float charge)
        {
            if (!ProfileAuthorityReady || !TryConsumeMove()) return;
            if (!math.isfinite(charge)) return;
            double now = Time.timeAsDouble;
            if (terrainResolver == null || !terrainResolver.TryConsumeJumpSupport(now, coyoteTime)) return;
            charge = JumpChargeLimit.Clamp(charge, now - lastJumpTime, JumpMaxChargeTime, jumpChargeSlack);
            lastJumpTime = now;

            Vector3 vel = playerRigidbody.linearVelocity;
            vel.y = baseJumpForce * jumpForceCurve.Evaluate(charge);
            playerRigidbody.linearVelocity = vel;

            BroadcastState();
        }

        private void OnActionStarted(InputAction.CallbackContext ctx) => isHolding = !inputSuspended;
        private void OnActionCanceled(InputAction.CallbackContext ctx) => isHolding = false;

        public void Aim()
        {
            if (!isHolding || inputSuspended)
            {
                ResetAim();
                return;
            }

            if (map == null) return;
            UpdateAimLevel();

            Vector2 aim = currentController.GetAim();
            Vector2 aimNorm = aim.normalized;
            float magnitude = aim.magnitude;

            SetAimAddition(magnitude, aimNorm);

            Vector3 self = transform.position;
            float2 target = magnitude < aimComponent.CrosshairDistance
                ? new float2(aim.x + self.x, aim.y + self.z)
                : new float2(aimNorm.x * aimComponent.CrosshairDistance + self.x, aimNorm.y * aimComponent.CrosshairDistance + self.z);

            aimCell = AimSnap.Resolve(target, aimCell, aimHysteresis);
            Vector3 aimPosition = map.GetRealPosition(aimCell);
            if (aimPlaceable == null && map.TryGetObject(aimCell, aimLevel, out ObjectInstInfo aimObject))
                aimPosition = aimObject.Position;
            else
                aimPosition.y = map.PlacementY(aimCell, aimInfo, aimLevel);
            crosshair.position = aimPosition;

            crosshair.gameObject.SetActive(true);
            isAccurance = true;
        }

        private void UpdateAimLevel()
        {
            if (cameraInput == null && !ServiceLocator.Services.TryGet(out cameraInput)) return;
            cameraInput.WheelCaptured = true;

            int placeableLevels = 1;
            object placeable = null;
            IPlacementSource placement = null;
            if (ServiceLocator.Services.TryGet(out placement))
            {
                placeable = placement.ActivePlaceable;
                if (placeable != null) placeableLevels = placement.ActivePlaceableLevels;
            }

            if (!ReferenceEquals(placeable, aimPlaceable))
            {
                aimPlaceable = placeable;
                aimInfo = null;
                int aimObjectId = placeable != null ? placement.ActivePlaceableObjectId : -1;
                if (aimObjectId >= 0 && ServiceLocator.Services.TryGet(out ObjectSystem aimObjects))
                    aimInfo = aimObjects.GetInfo(aimObjectId);
                aimLevel = 0;
                cameraInput.ConsumeWheelStep();
            }

            int maxAimLevel = math.max(0, ObjectInfo.MaxLevels - placeableLevels);
            aimLevel = math.clamp(aimLevel + cameraInput.ConsumeWheelStep(), 0, maxAimLevel);
        }

        private void SetAimAddition(float magnitude, Vector2 aimNorm)
        {
            float factMouseFactor = controlType == ControlType.Mobile && isAimMode ? 0.2f : 1f;

            if (magnitude > aimComponent.MaxCrosshairDistance * factMouseFactor)
                aimNorm *= aimComponent.MaxCrosshairDistance;
            else if (magnitude < aimComponent.CrosshairDistance * factMouseFactor + 1)
                aimNorm = Vector2.zero;

            entityEventBus.Invoke(playerEntity, new AimAddition { Position = aimNorm });
        }

        public void ChangeAimMode() => isAimMode = !isAimMode;

        public void AimRaiseMobile() => AimRaise(new InputAction.CallbackContext());
        public void AimPlaceMobile() => AimPlace(new InputAction.CallbackContext());

        private void AimRaise(InputAction.CallbackContext obj)
        {
            if (inputSuspended) return;
            if (!isAccurance)
            {
                int currentX = Mathf.RoundToInt(transform.position.x);
                int currentZ = Mathf.RoundToInt(transform.position.z);
                for (int xOffset = -aimComponent.PickDistance; xOffset <= aimComponent.PickDistance; xOffset++)
                    for (int zOffset = -aimComponent.PickDistance; zOffset <= aimComponent.PickDistance; zOffset++)
                        entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = Position2Int.Pack(currentX + xOffset, currentZ + zOffset) });
            }
            else if (aimCell != AimSnap.NoCell)
            {
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = aimCell, Level = (byte)aimLevel });
            }
        }

        private void OnViewClick(AEntity sender, ViewClick e) => AimPlace(new InputAction.CallbackContext());

        private void AimPlace(InputAction.CallbackContext obj)
        {
            if (inputSuspended) return;
            if (crosshair.gameObject.activeSelf && canPlace && aimCell != AimSnap.NoCell)
                Placing().Forget();
        }

        private async UniTaskVoid Placing()
        {
            canPlace = false;

            long position = aimCell;
            byte level = (byte)aimLevel;
            if (ServiceLocator.Services.TryGet(out IPlacementSource placement) && placement.HasPlaceableInActiveCell())
                entityEventBus.Invoke(playerEntity, new PlaceEvent { Position = position, Level = level });
            else
                entityEventBus.Invoke(playerEntity, new PickUpEvent { Position = position, Level = level });

            await UniTask.Delay(placeObjectDelay);
            canPlace = true;
        }

        public bool RequestPlace(long position, int objectId, byte level = 0)
        {
            if (!IsSpawned || !IsOwner) return false;
            PlaceRequestServerRpc(position, objectId, level);
            return true;
        }

        public bool RequestSpeak(ushort tokens, byte len)
        {
            if (!IsSpawned || !IsOwner) return false;
            SpeakServerRpc(tokens, len);
            return true;
        }

        [ServerRpc]
        private void SpeakServerRpc(ushort tokens, byte len)
        {
            if (!ProfileAuthorityReady || len == 0 || len > SimulationRules.SpeechLen) return;
            if ((tokens >> (len * SimulationRules.SpeechTokenBits)) != 0) return;
            if (!SpeechBus.TryStartCooldown(ref speechReadyTime)) return;

            if (playerEntity == null || playerEntity.IsDisposed || !playerEntity.IsActive.Value) return;

            MortalityComponent mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
            if (mortality != null && mortality.IsDead) return;

            EnergyComponent energy = energyComponent ??= playerEntity.GetEntityComponent<EnergyComponent>();
            if (energy == null || !ServiceLocator.Services.TryGet(out SpeechBus bus)) return;
            if (!energy.TryConsume(SimulationRules.Active.SpeechEnergyCost)) return;

            Vector3 p = transform.position;
            var utterance = new Utterance
            {
                Tokens   = tokens,
                Len      = len,
                Loudness = (byte)SimulationRules.Frame.SpeechLoudness,
                Speaker  = Utterance.External,
                Pos      = new float2(p.x, p.z),
                Time     = SimulationClock.Time,
            };
            bus.Emit(in utterance);
            skillGraph?.Award(EntityAction.Signal, SimulationClock.Time);
        }

        public bool RequestPickUp(long position, byte level = 0)
        {
            if (!IsSpawned || !IsOwner) return false;
            PickUpRequestServerRpc(position, level);
            return true;
        }

        public bool RequestCraft(int recipeIndex)
        {
            if (!IsSpawned || !IsOwner || IsServer || recipeIndex < 0) return false;
            CraftRequestServerRpc(recipeIndex);
            return true;
        }

        public bool RequestSkillCommand(SkillCommandOp op, int u, int v)
        {
            if (!IsSpawned || !IsOwner || (uint)op >= (uint)SkillCommandOp.Count || (uint)u > byte.MaxValue || (uint)v > byte.MaxValue) return false;
            if (IsServer) return TryConsumeSkill() && ApplySkillCommand((byte)op, (byte)u, (byte)v);

            SkillGraphCommandServerRpc((byte)op, (byte)u, (byte)v);
            return true;
        }

        [ServerRpc]
        private void SkillGraphCommandServerRpc(byte op, byte u, byte v)
        {
            if (!ProfileAuthorityReady || !TryConsumeSkill()) return;
            ApplySkillCommand(op, u, v);
        }

        private bool ApplySkillCommand(byte op, byte u, byte v)
        {
            if (op >= (byte)SkillCommandOp.Count || skillGraph == null) return false;
            if (playerEntity == null || playerEntity.IsDisposed || !playerEntity.IsActive.Value) return false;

            MortalityComponent mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
            if (mortality != null && mortality.IsDead) return false;

            return skillGraph.TryExecute((SkillCommandOp)op, u, v, SimulationClock.Time);
        }

        [ClientRpc]
        private void SkillTopologyClientRpc(SkillTopologyPacket packet, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || skillGraph == null) return;
            skillGraph.ApplyTopology(in packet);
        }

        [ClientRpc]
        private void SkillLevelsClientRpc(SkillLevelsPacket packet, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || skillGraph == null) return;
            if (skillGraph.IsStale(in packet)) RequestSkillCommand(SkillCommandOp.Sync, 0, 0);
            else skillGraph.ApplyLevels(in packet, SimulationClock.Time);
        }

        private bool UsesLedger => IsServer && !IsOwner;

        [ServerRpc]
        private void CraftRequestServerRpc(int recipeIndex)
        {
            if (!ProfileAuthorityReady || !UsesLedger || !TryConsumeCraft()) return;
            if (!CraftModel.Shared.TryGet(recipeIndex, out CraftRecipe recipe)) return;

            double now = Time.unscaledTimeAsDouble;
            if (now < craftReadyTime) return;
            if (!ledger.TryCraft(recipe)) return;
            allowedCraftResult = recipe.Result.id;
            allowedCraftAmount = recipe.ResultCount;

            craftReadyTime = now + math.max(0f, recipe.TimeToComplete) * craftTimeTolerance;
        }

        [ServerRpc]
        private void PlaceRequestServerRpc(long position, int objectId, byte level)
        {
            WorldEditResult result = WorldEditResult.Refused;
            PlacementResult placement = PlacementResult.Ok;
            if (aimComponent != null && TryResolveEditor(position, aimComponent.CrosshairDistance, out MapGenerator generator, out ObjectSystem objects))
            {
                IInventoryItemInfo item = UsesLedger ? objects.GetInfo(objectId)?.InventoryItemInfo : null;
                if (UsesLedger && ledger.Count(item) < 1)
                    result = WorldEditResult.NotOwned;
                else
                    result = WorldEdits.TryPlace(generator, objects, position, level, objectId, out placement);

                if (result == WorldEditResult.Ok)
                    generator.NotifyWorldEdit(position);
                if (result == WorldEditResult.Ok && UsesLedger) ledger.TryDebit(item, 1);
                if (result == WorldEditResult.Ok) skillGraph?.Award(EntityAction.Put, SimulationClock.Time);
                if (result != WorldEditResult.Ok) Refuse(position, EditRefusal.Place, result, placement);
            }
            PlaceResultClientRpc(position, level, objectId, (byte)result, (byte)placement, OwnerTarget());
        }

        [ServerRpc]
        private void PickUpRequestServerRpc(long position, byte level)
        {
            bool ok = false;
            int prefabId = ObjectInstInfo.PlaceholderId, amount = 0;
            if (aimComponent != null && TryResolveEditor(position,
                    math.max(aimComponent.PickDistance * math.SQRT2, aimComponent.CrosshairDistance),
                    out MapGenerator generator, out ObjectSystem objects))
            {
                WorldEditResult result;
                if (UsesLedger && generator.TryGetObject(position, level, out ObjectInstInfo target) &&
                    objects.GetInfo(target.PrefabID)?.InventoryItemInfo is IInventoryItemInfo item && !ledger.CanCredit(item, target.Amount))
                    result = WorldEditResult.Refused;
                else
                    result = WorldEdits.TryPickUp(generator, objects, position, level, out prefabId, out amount, this);
                ok = result == WorldEditResult.Ok;
                if (ok && UsesLedger) ledger.Credit(objects.GetInfo(prefabId)?.InventoryItemInfo, amount);
                if (ok) skillGraph?.Award(EntityAction.Take, SimulationClock.Time);
                if (!ok) Refuse(position, EditRefusal.PickUp, result);
            }
            PickUpResultClientRpc(position, level, prefabId, amount, ok, OwnerTarget());
        }

        [ClientRpc]
        private void PlaceResultClientRpc(long position, byte level, int objectId, byte result, byte placement, ClientRpcParams rpcParams = default)
        {
            bool ok = result == (byte)WorldEditResult.Ok;
            entityEventBus?.Invoke(playerEntity, new PlaceResultEvent { Position = position, Level = level, Ok = ok, Edit = result, Placement = placement });
        }

        [ClientRpc]
        private void PickUpResultClientRpc(long position, byte level, int prefabId, int amount, bool ok, ClientRpcParams rpcParams = default)
        {
            entityEventBus?.Invoke(playerEntity, new PickUpResultEvent { Position = position, Level = level, PrefabId = prefabId, Amount = amount, Ok = ok });
        }

        void IWorldEditObserver.OnWorldEdit(in WorldCommand command)
        {
            if (ServiceLocator.Services.TryGet(out MapGenerator generator)) generator.NotifyWorldEdit(command.Pos);
        }

        private bool AuthenticateLocalProfile(WorldRegistry registry)
        {
            byte[] token = null;
            try
            {
                LocalProfileStatus status = LocalPlayerProfile.LoadForWorld(profileWorldId, registry.GetCurrentState().legacyProfileWorldId, out Guid id, out token);
                if (status == LocalProfileStatus.Invalid)
                {
                    RavineLog.Warning("[PlayerController] The local player profile is invalid and requires a backup");
                    return false;
                }
                if (status == LocalProfileStatus.Missing)
                {
                    if (profileSessions.HasProfiles)
                    {
                        RavineLog.Warning("[PlayerController] The local player profile is missing and requires a backup");
                        return false;
                    }
                    if (!profileSessions.TryIssue(OwnerClientId, out profile, out token)) return false;
                    WorldState state = registry.GetCurrentState();
                    profile.Inventory = state.inventory ?? Array.Empty<SerializableInventorySlot>();
                    profile.Skills = state.playerSkills?.Clone();
                    if (!state.playerPosition.IsNull())
                    {
                        profile.Position = state.playerPosition;
                        profile.Health = math.max(0f, stats.Hp);
                        profile.Energy = math.max(0f, stats.En);
                        profile.HasBody = true;
                    }
                    if (!profileSessions.Save(OwnerClientId)) return false;
                    LocalPlayerProfile.Save(profileWorldId, profile.Id, token);
                }
                else if (!profileSessions.TryAttach(OwnerClientId, id, token, out profile)) return false;

                LocalPlayerProfile.CompleteMigration(profileWorldId, registry.GetCurrentState().legacyProfileWorldId);
                if (playerEntity is PlayerEntity player)
                {
                    if (!player.RestoreProfileSkills(profile.Skills)) return false;
                    if (profile.HasBody) player.RestoreProfileVitals(profile.Health, profile.Energy);
                }
                ProfileInventory = profile.Inventory;
                ProfileInventoryReady = true;
                profileAuthenticated = true;
                return true;
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
            {
                RavineLog.Warning($"[PlayerController] Player profile could not be opened: {e.Message}");
                return false;
            }
            finally
            {
                if (token != null) Array.Clear(token, 0, token.Length);
            }
        }

        [ClientRpc]
        private void ProfileHelloClientRpc(FixedString512Bytes world, FixedString512Bytes legacyWorld, ulong c0, ulong c1, ulong c2, ulong c3, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            string worldId = world.ToString();
            if (!Guid.TryParseExact(worldId, "N", out Guid worldIdentity) || worldIdentity == Guid.Empty)
            {
                NetworkManager.Shutdown();
                return;
            }
            profileClientWorldId = worldId;
            string legacyWorldId = legacyWorld.Length == 0 ? null : legacyWorld.ToString();
            profileClientLegacyWorldId = legacyWorldId;
            LocalProfileStatus status;
            Guid id;
            byte[] token;
            try { status = LocalPlayerProfile.LoadForWorld(worldId, legacyWorldId, out id, out token); }
            catch (Exception) { NetworkManager.Shutdown(); return; }
            if (status == LocalProfileStatus.Invalid)
            {
                NetworkManager.Shutdown();
                return;
            }
            byte[] challenge = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(0, 8), c0);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(8, 8), c1);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(16, 8), c2);
            BinaryPrimitives.WriteUInt64LittleEndian(challenge.AsSpan(24, 8), c3);
            byte[] proof = null;
            try
            {
                proof = status == LocalProfileStatus.Valid
                    ? PlayerProfileStore.CreateProof(token, challenge)
                    : new byte[PlayerProfileStore.TokenBytes];
                byte[] idBytes = id.ToByteArray();
                ProfileAuthServerRpc(BinaryPrimitives.ReadUInt64LittleEndian(idBytes.AsSpan(0, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(idBytes.AsSpan(8, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(0, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(8, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(16, 8)),
                    BinaryPrimitives.ReadUInt64LittleEndian(proof.AsSpan(24, 8)));
            }
            finally
            {
                if (token != null) Array.Clear(token, 0, token.Length);
                if (proof != null) Array.Clear(proof, 0, proof.Length);
                Array.Clear(challenge, 0, challenge.Length);
            }
        }

        [ServerRpc]
        private void ProfileAuthServerRpc(ulong id0, ulong id1, ulong t0, ulong t1, ulong t2, ulong t3)
        {
            if (!IsServer || IsOwner || profileAuthAttempted || profileSessions == null) return;
            profileAuthAttempted = true;
            profileId0 = id0;
            profileId1 = id1;
            profileToken0 = t0;
            profileToken1 = t1;
            profileToken2 = t2;
            profileToken3 = t3;
            profileAuthPending = true;
        }

        private void ProcessProfileAuthentication()
        {
            profileAuthPending = false;
            ulong id0 = profileId0, id1 = profileId1;
            ulong t0 = profileToken0, t1 = profileToken1, t2 = profileToken2, t3 = profileToken3;
            profileId0 = profileId1 = profileToken0 = profileToken1 = profileToken2 = profileToken3 = 0;
            byte[] idBytes = new byte[16];
            byte[] token = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(0, 8), id0);
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(8, 8), id1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(0, 8), t0);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(8, 8), t1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(16, 8), t2);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(24, 8), t3);
            Guid id = new(idBytes);
            try
            {
                if (!profileSessions.ConsumeChallenge(profileChallenge, Time.unscaledTimeAsDouble))
                {
                    NetworkManager.DisconnectClient(OwnerClientId);
                    return;
                }
                if (id == Guid.Empty && (t0 | t1 | t2 | t3) == 0UL)
                {
                    if (!ServiceLocator.GetService<EntitySystem>().TryConsumeProfileIssue()) { NetworkManager.DisconnectClient(OwnerClientId); return; }
                    if (!profileSessions.TryIssue(OwnerClientId, out profile, out byte[] issued)) { NetworkManager.DisconnectClient(OwnerClientId); return; }
                    profileAwaitingReceipt = true;
                    byte[] issuedId = profile.Id.ToByteArray();
                    ProfileIssuedClientRpc(new FixedString512Bytes(profileWorldId),
                        BinaryPrimitives.ReadUInt64LittleEndian(issuedId.AsSpan(0, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issuedId.AsSpan(8, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(0, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(8, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(16, 8)),
                        BinaryPrimitives.ReadUInt64LittleEndian(issued.AsSpan(24, 8)), OwnerTarget());
                    Array.Clear(issued, 0, issued.Length);
                }
                else NetworkManager.DisconnectClient(OwnerClientId);
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException)
            {
                NetworkManager.DisconnectClient(OwnerClientId);
            }
            finally
            {
                Array.Clear(token, 0, token.Length);
                if (profileChallenge != null) Array.Clear(profileChallenge, 0, profileChallenge.Length);
                profileChallenge = null;
            }
        }

        [ClientRpc]
        private void ProfileIssuedClientRpc(FixedString512Bytes world, ulong id0, ulong id1, ulong t0, ulong t1, ulong t2, ulong t3,
            ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer) return;
            if (world.ToString() != profileClientWorldId) { NetworkManager.Shutdown(); return; }
            byte[] idBytes = new byte[16];
            byte[] token = new byte[PlayerProfileStore.TokenBytes];
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(0, 8), id0);
            BinaryPrimitives.WriteUInt64LittleEndian(idBytes.AsSpan(8, 8), id1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(0, 8), t0);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(8, 8), t1);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(16, 8), t2);
            BinaryPrimitives.WriteUInt64LittleEndian(token.AsSpan(24, 8), t3);
            try
            {
                LocalPlayerProfile.Save(world.ToString(), new Guid(idBytes), token);
                ProfileReceiptServerRpc();
            }
            catch (Exception)
            {
                NetworkManager.Shutdown();
            }
            finally
            {
                Array.Clear(token, 0, token.Length);
            }
        }

        [ServerRpc]
        private void ProfileReceiptServerRpc()
        {
            if (!IsServer || !profileAwaitingReceipt || profile == null) return;
            profileAwaitingReceipt = false;
            profileReceiptPending = true;
        }

        private void FinishProfileAuthentication()
        {
            if (!ledger.Restore(profile.Inventory, profile.HasInventoryLayout))
            {
                NetworkManager.DisconnectClient(OwnerClientId);
                return;
            }
            if (ServiceLocator.Services.TryGet(out IInventoryLayoutRules layoutRules))
            {
                ledger.SetLayoutKinds(layoutRules.SlotKinds);
                ledger.RefreshStackLimits(layoutRules.FindItem);
                if (profile.HasInventoryLayout && layoutRules.SlotKinds.Length == profile.Inventory.Length)
                    for (int i = 0; i < profile.Inventory.Length; i++)
                        if (layoutRules.SlotKinds[i] == SlotKind.CraftResult && !profile.Inventory[i].isEmpty)
                        {
                            allowedCraftResult = profile.Inventory[i].title;
                            allowedCraftAmount = profile.Inventory[i].amount;
                        }
            }
            if (playerEntity is PlayerEntity player && !player.RestoreProfileSkills(profile.Skills))
            {
                NetworkManager.DisconnectClient(OwnerClientId);
                return;
            }
            if (profile.HasBody)
            {
                transform.position = profile.Position.ToVector3();
                playerRigidbody.position = transform.position;
                if (playerEntity is PlayerEntity restoredPlayer) restoredPlayer.RestoreProfileVitals(profile.Health, profile.Energy);
            }
            profileAuthenticated = true;
            profileHandshakeStarted = false;
            playerRigidbody.isKinematic = false;
            ProfilePositionClientRpc(playerRigidbody.position, OwnerTarget());
            ProfileInventoryBeginClientRpc(profile.Inventory.Length, profile.HasInventoryLayout, OwnerTarget());
            for (int i = 0; i < profile.Inventory.Length; i++)
            {
                var slot = profile.Inventory[i];
                ProfileInventorySlotClientRpc(i, slot.isEmpty, slot.amount, new FixedString512Bytes(slot.title), OwnerTarget());
            }
        }

        [ClientRpc]
        private void ProfilePositionClientRpc(Vector3 position, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || !math.all(math.isfinite((float3)position))) return;
            try { LocalPlayerProfile.CompleteMigration(profileClientWorldId, profileClientLegacyWorldId); }
            catch (Exception) { NetworkManager.Shutdown(); return; }
            profileRestorePosition = position;
            profilePositionPending = true;
            ApplyProfilePosition();
        }

        private void ApplyProfilePosition()
        {
            if (!profilePositionPending || playerRigidbody == null) return;
            transform.position = profileRestorePosition;
            playerRigidbody.position = profileRestorePosition;
            playerRigidbody.linearVelocity = Vector3.zero;
            profilePositionPending = false;
        }

        [ClientRpc]
        private void ProfileInventoryBeginClientRpc(int count, bool hasLayout, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || count < 0 || count > PlayerProfileStore.MaxSlots) return;
            ProfileInventoryReady = false;
            ProfileHasInventoryLayout = hasLayout;
            ProfileInventory = new SerializableInventorySlot[count];
            profileSlotsReceived = new bool[count];
            profileSlotsRemaining = count;
            if (count == 0) ProfileInventoryReady = true;
        }

        [ClientRpc]
        private void ProfileInventorySlotClientRpc(int index, bool empty, int amount, FixedString512Bytes title, ClientRpcParams rpcParams = default)
        {
            if (!IsOwner || IsServer || ProfileInventory == null || (uint)index >= (uint)ProfileInventory.Length ||
                profileSlotsReceived[index] || amount < 0 || title.Length > PlayerProfileStore.MaxIdBytes ||
                (empty ? amount != 0 : amount == 0 || title.Length == 0)) return;
            profileSlotsReceived[index] = true;
            ProfileInventory[index] = new SerializableInventorySlot { isEmpty = empty, amount = amount, title = title.ToString() };
            if (--profileSlotsRemaining == 0) ProfileInventoryReady = true;
        }

        public void BindProfileSkillGraph(PlayerSkillGraph graph)
        {
            skillGraph?.BindCommandSender(null);
            skillGraph = graph;
            skillGraph?.BindCommandSender(RequestSkillCommand);
        }

        private void SaveProfile()
        {
            if (!IsServer || !profileAuthenticated || profile == null) return;
            if (stats != null && !stats.IsDisposed)
            {
                profile.Position = transform.position;
                profile.Health = math.max(0f, stats.Hp);
                profile.Energy = math.max(0f, stats.En);
                profile.HasBody = true;
                profile.Skills = (playerEntity as PlayerEntity)?.CaptureProfileSkills();
            }
            if (!IsOwner)
            {
                profile.Inventory = ledger.Capture();
                profile.HasInventoryLayout = ledger.HasLayout;
            }
            else if (ServiceLocator.Services.TryGet(out WorldRegistry registry) && registry.HasLoadedWorld)
                profile.Inventory = registry.GetCurrentState().inventory ?? Array.Empty<SerializableInventorySlot>();
            if (!profileSessions.Save(OwnerClientId)) throw new InvalidOperationException("Player profile session is missing");
        }

        public override void OnNetworkDespawn()
        {
            if (IsServer && profileSessions != null)
            {
                try
                {
                    SaveProfile();
                    profileSessions.Detach(OwnerClientId);
                }
                catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException || e is ArgumentException || e is InvalidOperationException)
                {
                    profileSessions.DeferSaveAndDetach(OwnerClientId);
                    RavineLog.Warning($"[PlayerController] Player profile save failed: {e.Message}");
                }
            }
            profileSaveSubscription?.Dispose();
            profileSaveSubscription = null;
            profileAuthenticated = false;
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
            base.OnNetworkDespawn();
        }

        private bool TryResolveEditor(long position, float reach, out MapGenerator generator, out ObjectSystem objects)
        {
            generator = null;
            objects = null;

            if (!ProfileAuthorityReady) return false;
            if (!TryConsumeEdit())
                return Refuse(position, EditRefusal.Rate);

            if (playerEntity == null || playerEntity.IsDisposed || !playerEntity.IsActive.Value)
                return Refuse(position, EditRefusal.Inactive);

            MortalityComponent mortality = mortalityComponent ??= playerEntity.GetEntityComponent<MortalityComponent>();
            if (mortality != null && mortality.IsDead)
                return Refuse(position, EditRefusal.Dead);

            Vector3 self = transform.position;
            float2 delta = new(Position2Int.GetX(position) - self.x, Position2Int.GetY(position) - self.z);
            float limit = reach + reachTolerance + LatencyCompensation();
            if (math.lengthsq(delta) > limit * limit)
                return Refuse(position, EditRefusal.OutOfReach);

            if (!ServiceLocator.Services.TryGet(out generator) || !ServiceLocator.Services.TryGet(out objects))
                return Refuse(position, EditRefusal.NotReady);

            return true;
        }

        private bool TryConsumeEdit() => editBudget.TryConsume(Time.unscaledTimeAsDouble, editRate, editBurst);

        private bool TryConsumeMove()
        {
            if (moveBudget.TryConsume(Time.unscaledTimeAsDouble, moveRateMargin / math.max(sendInterval, 0.001f), moveBurst)) return true;

            refusedEdits++;
            return false;
        }

        private bool TryConsumeSkill()
        {
            if (skillBudget.TryConsume(Time.unscaledTimeAsDouble, skillCommandRate, skillCommandBurst)) return true;

            refusedEdits++;
            return false;
        }

        private bool TryConsumeCraft()
        {
            if (craftBudget.TryConsume(Time.unscaledTimeAsDouble, craftRate, craftBurst)) return true;

            refusedEdits++;
            return false;
        }

        private float LatencyCompensation()
        {
            if (movementComponent == null || playerRigidbody == null) return 0f;

            Vector3 velocity = playerRigidbody.linearVelocity;
            float skillScale = skillGraph != null ? skillGraph.Modifiers.Speed * math.max(skillGraph.Modifiers.RunSpeed, 1f) : 1f;
            float maxSpeed = math.max(0f, movementComponent.BaseSpeed * sprintMultiplier * skillScale);
            float speedXZ = math.clamp(math.length(new float2(velocity.x, velocity.z)), 0f, maxSpeed);
            if (speedXZ <= 0f) return 0f;

            NetworkManager network = NetworkManager;
            NetworkTransport transport = network != null ? network.NetworkConfig?.NetworkTransport : null;
            float rtt = transport != null ? transport.GetCurrentRtt(OwnerClientId) * 0.001f : 0f;
            return speedXZ * (math.min(rtt, math.max(0f, maxLatencyCompensation)) * 0.5f + sendInterval);
        }

        private enum EditRefusal : byte
        {
            Rate,
            Inactive,
            Dead,
            OutOfReach,
            NotReady,
            Place,
            PickUp
        }

        private bool Refuse(long position, EditRefusal reason, WorldEditResult edit = WorldEditResult.Refused, PlacementResult placement = PlacementResult.Ok)
        {
            refusedEdits++;
            double now = Time.unscaledTimeAsDouble;
            if (now < refuseLogTime) return false;

            refuseLogTime = now + refuseLogInterval;
            RavineLog.Warning($"[PlayerController] Client {OwnerClientId}: {refusedEdits} edits refused, last at {Position2Int.UnpackToVector(position)}: {reason} {edit}/{placement}");
            refusedEdits = 0;
            return false;
        }

        private ClientRpcParams OwnerTarget()
        {
            ownerTarget[0] = OwnerClientId;
            return new ClientRpcParams { Send = new ClientRpcSendParams { TargetClientIds = ownerTarget } };
        }

        public void OnDisable()
        {
            skillGraph?.BindCommandSender(null);
            Raise.action.performed -= AimRaise;
            entityEventBus?.Unsubscribe<ViewClick>(OnViewClick);

            RightClick.action.started -= OnActionStarted;
            RightClick.action.canceled -= OnActionCanceled;

            Jump.action.started -= OnJumpStarted;
            Jump.action.canceled -= OnJumpCanceled;

            if (cameraInput != null) cameraInput.WheelCaptured = false;
            settingsSubscriptions.Dispose();
            currentController?.MeetEnds();
            unsubscribe?.Dispose();
            profileSaveSubscription?.Dispose();
        }
    }
}
