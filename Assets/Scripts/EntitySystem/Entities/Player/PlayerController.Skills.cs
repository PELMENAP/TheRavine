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

    }
}
