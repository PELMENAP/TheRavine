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
using TheRavine.SFX.Audio;

namespace TheRavine.EntityControl
{
    public partial class PlayerController
    {
        private void FixedUpdate()
        {
            if (!IsServer || !ProfileAuthorityReady) return;
            terrainResolver?.Resolve(Time.timeAsDouble);
            StepServerMovement(Time.fixedDeltaTime);
            PublishVitals(Time.fixedDeltaTime);
            PublishSkills();
            PublishNeeds();
            PublishBoards();
            PublishMoney();
            PublishChronicle();
            PublishWeather();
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

        private float groundSpeedMul = 1f;

        private void StampTrample()
        {
            if (playerRigidbody == null || !ServiceLocator.Services.TryGet(out GrassTrampleField field) || field.IsDisposed) return;

            Vector3 position = transform.position;
            Vector3 velocity = playerRigidbody.linearVelocity;
            float maxEnergy = stats != null && !stats.IsDisposed ? stats.MaxEnergy : 0f;
            field.StampCreature(new float2(position.x, position.z), new float2(velocity.x, velocity.z), maxEnergy, Time.deltaTime);
        }

        private void TreadSoil()
        {
            if (playerRigidbody == null || !ServiceLocator.Services.TryGet(out ChunkFoodIndex food)) return;

            Vector3 position = transform.position;
            Vector3 velocity = playerRigidbody.linearVelocity;
            float maxEnergy = stats != null && !stats.IsDisposed ? stats.MaxEnergy : 0f;
            groundSpeedMul = food.Tread(new float2(position.x, position.z), new float2(velocity.x, velocity.z), maxEnergy, Time.deltaTime);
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
            TreadSoil();
            UpdateBodyTint();
            if (IsSpawned && !IsServer) MirrorVitals();
            if (IsSpawned && IsOwner) MirrorMoney();
            if (IsServer && IsSpawned)
            {
                TickHeldServer();
                TickMining();
                PublishRecipes();
                PublishSurroundings();
            }
            UpdateBreathing();
            if (!IsOwner) return;

            UpdateHeldRequest();
            UpdateOwnerFeedback();
        }

        private static int _nextBreathSource;
        private int _breathSource;
        private int BreathSource => _breathSource != 0 ? _breathSource : (_breathSource = System.Threading.Interlocked.Increment(ref _nextBreathSource));

        private void StopBreathing()
        {
            breathing = default;
            if (coldBreathParticles != null && coldBreathParticles.isPlaying)
                coldBreathParticles.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var director = WorldSoundDirector.Instance;
            if (director != null) director.StopBreath(BreathSource);
        }

        // Exactly one local presentation per network body, including a host's own body.
        private void UpdateBreathing()
        {
            var director = WorldSoundDirector.Instance;
            Vector3 p = transform.position;
            if (!IsSpawned || !IsClient || map == null || director == null || !director.HasListener ||
                (p - director.ListenerPosition).sqrMagnitude > director.MaxHearingRadius * director.MaxHearingRadius ||
                stats == null || stats.IsDisposed || !(stats.Hp > 0) || playerEntity is not PlayerEntity player ||
                player.IsDisposed || player.Body == null || player.Body.IsDead)
            {
                StopBreathing();
                return;
            }
            bool submerged = map.TryGetWaterSurface(p.x, p.z, out float water) && p.y + HeadOffset < water;
            if (submerged) director.StopBreath(BreathSource);
            bool cold = player.Body.ColdForBreath(map, new float2(p.x, p.z));
            bool resting = IsOwner ? ownerResting : player.Resting;
            if (!breathing.Step(Time.deltaTime, true, submerged, staminaRatio.Value,
                stats.En / math.max(1, stats.MaxEnergy), cold, stats.Hp <= criticalBreathHealth * stats.MaxHealth,
                resting, immersionForGasp, breathRecovery, out bool gasp)) return;
            director.Breathe(BreathSource, p, breathing.Gain, gasp);
            if (cold && coldBreathParticles != null &&
                (p - director.ListenerPosition).sqrMagnitude <= plumeDistance * plumeDistance)
                coldBreathParticles.Emit(1);
        }

        private void UpdateOwnerFeedback()
        {
            Vector3 position = transform.position;
            float distance = strideHasLast ? math.length(new float2(position.x - strideLastPosition.x, position.z - strideLastPosition.z)) : 0f;
            strideLastPosition = position;
            strideHasLast = true;

            Vector3 feet = position;
            feet.y = TerrainPhysicsResolver.FeetHeight(position.y, characterHalfHeight);
            bool grounded = LocalGrounded(feet, out bool built);
            StrideEvent stride = strideCycle.Advance(distance, grounded, Time.deltaTime, strideLength, landMinAirTime,
                minStepInterval, feet.y);
            if (stride != StrideEvent.None)
            {
                bool landed = stride == StrideEvent.Land;
                float speed = math.saturate(distance / math.max(Time.deltaTime * strideLength * 4f, 0.01f));
                float impact = landed
                    ? math.max(0.05f, math.sqrt(math.saturate(strideCycle.LandingHeight / math.max(0.1f, fullVolumeFallHeight))))
                    : 1f;
                WorldContactAudio.Submit(WorldSoundDirector.Instance, map,
                    landed ? SoundCue.Land : SoundCue.Footstep, feet, built, impact, landed ? SoundRequest.NeutralBody : speed);
            }

            bool sounded = playerEntity is PlayerEntity player && player.TakeHarmSounded();
            if (stats == null || stats.IsDisposed) return;
            if (!damageTrigger.Observe(stats.Hp, Time.unscaledTimeAsDouble, damageFlashEpsilon, damageFlashCooldown)) return;

            if (!sounded) WorldContactAudio.Submit(WorldSoundDirector.Instance, map, WorldContactAudio.HarmCue(map, position), position, false, 1f, 0f);
            entityEventBus?.Invoke(playerEntity, new OwnerDamagedEvent());
        }

        private bool LocalGrounded(Vector3 feet, out bool built)
        {
            if (IsServer && terrainResolver != null)
            {
                built = terrainResolver.IsOnStructure;
                return terrainResolver.IsGrounded;
            }

            built = false;
            if (map == null || !map.TrySampleHeightBilinear(feet.x, feet.z, out float terrain)) return false;
            if (feet.y - terrain <= groundProbeTolerance) return true;
            built = map.SupportObstacles(new float2(feet.x, feet.z), bodyRadius, feet.y, groundProbeTolerance, out float top)
                && math.abs(top - feet.y) <= groundProbeTolerance;
            return built;
        }

        public bool TryReadJumpCharge(out JumpCharge charge)
        {
            charge = default;
            if (!jumpCharge.IsCharging || jumpForceCurve == null) return false;
            charge = new JumpCharge(jumpForceCurve, JumpMaxChargeTime, jumpCharge.LiveChargeNormalized * JumpMaxChargeTime);
            return true;
        }

        private void EndJumpCharge(float held)
        {
            if (!jumpCharge.IsCharging) return;
            if (held < 0f) jumpCharge.Cancel();
            else jumpCharge.Release();
            entityEventBus?.Invoke(playerEntity, new JumpChargeEvent { Held = held });
        }

        private static bool IsSprintHeld() => Keyboard.current != null && Keyboard.current.leftCtrlKey.isPressed;

        internal void QueueGesture(GestureBinding binding)
        {
            if (!CanControl || currentController == null || isAimMode) return;
            humanMind ??= new HumanMind(currentController, ViewOrientation.ToWorld, IsSprintHeld);
            humanMind.QueueGesture(binding);
        }

        private void Move()
        {
            if (isAimMode) return;

            humanMind ??= new HumanMind(currentController, ViewOrientation.ToWorld, IsSprintHeld);
            humanMind.Bind(currentController);
            QueueDueStrike();
            if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame) humanMind.QueueAct(CreatureAct.Court);
            if (Keyboard.current != null && Keyboard.current.hKey.wasPressedThisFrame) QueueDeposit();
            if (Keyboard.current != null && Keyboard.current.gKey.wasPressedThisFrame) QueueEat();
            if (Keyboard.current != null && Keyboard.current.bKey.wasPressedThisFrame) QueueBlueprint();
            if (Keyboard.current != null && Keyboard.current.nKey.wasPressedThisFrame) humanMind.QueueAct(CreatureAct.Build);
            if (Keyboard.current != null && Keyboard.current.zKey.wasPressedThisFrame) humanMind.QueueAct(CreatureAct.Rest);
            if (Keyboard.current != null && Keyboard.current.tKey.wasPressedThisFrame) humanMind.QueueAct(CreatureAct.Mark, kind: (byte)TaskKind.BringFuel);
            if (Keyboard.current != null && Keyboard.current.yKey.wasPressedThisFrame) humanMind.QueueAct(CreatureAct.Mark, kind: (byte)TaskKind.BringFood);

            Vector3 position = transform.position;
            var senses = new CreatureSenses
            {
                Position = position,
                HpFraction = stats != null && !stats.IsDisposed && stats.MaxHealth > 0f ? stats.Hp / stats.MaxHealth : 1f,
                EnergyFraction = stats != null && !stats.IsDisposed && stats.MaxEnergy > 0f ? stats.En / stats.MaxEnergy : 1f,
                Time = SimulationClock.TimeD,
            };
            CreatureDecision decision = humanMind.Decide(in senses);

            movementDirection = new Vector2(decision.Move.x, decision.Move.y);
            float movementMagnitude = movementDirection.magnitude;

            CheckBust(movementMagnitude);

            float movementSpeed = Mathf.Clamp(movementMagnitude, 0f, 1f);
            Vector2 screenInput = movementSpeed < movementMinimum ? Vector2.zero : currentController.GetMove();

            bodyExecutor.Execute(in decision, Time.deltaTime, sendInterval, movementMinimum, this);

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
            EndRestOnMove(intentSpeed);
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
            SkillModifiers practice = skillGraph != null ? skillGraph.Modifiers : SkillModifiers.Neutral;
            float water = MapGenerator.WaterModifier(aboveWater, rules.WaterSpeedMul);
            bool familiar = groundSpeedMul > 1f;
            bool sprinting = stamina.Step(dt, intentSprint, direction.sqrMagnitude > 0f,
                MapGenerator.WaterModifier(aboveWater, rules.WaterDrainMul) * practice.MoveEnergyCost / (familiar ? practice.SpatialMemory : 1f));

            float targetSpeed = inputSpeed * movementComponent.BaseSpeed * practice.Speed * (sprinting ? sprintMultiplier * practice.RunSpeed : 1f)
                * SkillPractice.Ground(water, practice.SlopePenalty) * AgeSpeedMul() * SkillPractice.Ground(groundSpeedMul, practice.SlopePenalty);
            float terrainModifier = 1f;

            if (IsOnTerrain)
            {
                terrainModifier = map.GetSpeedModifier(
                    playerRigidbody.position.x,
                    playerRigidbody.position.z,
                    direction);

                targetSpeed *= SkillPractice.Ground(terrainModifier, practice.SlopePenalty);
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

            Vector2 current = new(playerRigidbody.position.x, playerRigidbody.position.z);
            if (skillGraph != null && hasPracticePosition && current != lastPracticePosition && direction.sqrMagnitude > 0f && CurrentSpeed > 0f)
            {
                bool rough = terrainModifier < 1f || water < 1f || groundSpeedMul < 1f;
                skillGraph.Travel.Move(skillGraph, new float3(dt, sprinting ? dt : 0f, rough ? dt : 0f), familiar);
            }
            lastPracticePosition = current;
            hasPracticePosition = true;

            Vector2 travel = direction.sqrMagnitude > 0f ? direction : brakeDirection;
            float velocityX = travel.x * CurrentSpeed;
            float velocityZ = travel.y * CurrentSpeed;
            if (StepLunge(dt, out float2 dash))
            {
                velocityX = dash.x;
                velocityZ = dash.y;
            }
            if (knockbackLeft > 0f)
            {
                float frac = knockbackLeft / math.max(knockbackDuration, 1e-4f);
                velocityX += knockbackVelocity.x * frac;
                velocityZ += knockbackVelocity.y * frac;
                knockbackLeft = math.max(0f, knockbackLeft - dt);
            }
            terrainResolver.HugsGround = lunging;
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
            if (!CanControl || jumpCharge.IsCharging) return;
            jumpCharge.StartCharge();
            entityEventBus?.Invoke(playerEntity, new JumpChargeEvent { Active = true });
        }

        private void OnJumpCanceled(InputAction.CallbackContext ctx)
        {
            if (!CanControl || !jumpCharge.IsCharging) return;
            EndJumpCharge(jumpCharge.LiveChargeNormalized * JumpMaxChargeTime);
        }

        private void TryJump()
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

    }
}
