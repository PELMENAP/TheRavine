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
    public partial class PlayerController
    {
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

        private bool TryConsumeCourt()
        {
            if (courtBudget.TryConsume(Time.unscaledTimeAsDouble, courtRate, courtBurst)) return true;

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
            float maxSpeed = math.max(0f, movementComponent.BaseSpeed * sprintMultiplier * skillScale * AgeSpeedMul());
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
            PickUp,
            Blueprint,
            Build,
            Mine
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

    }
}
