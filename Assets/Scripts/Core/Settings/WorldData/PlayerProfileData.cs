using Cysharp.Threading.Tasks;
using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Unity.Mathematics;
using UnityEngine;
using TheRavine.Security;
using System.Threading;


namespace TheRavine.Base
{
    public sealed class PlayerProfileData
    {
        public Guid Id;
        public byte[] TokenHash;
        public bool HasBody;
        public WorldState.Vec3 Position;
        public float Health;
        public float Energy;
        public PlayerSkillSave Skills;
        public SerializableInventorySlot[] Inventory = Array.Empty<SerializableInventorySlot>();
        public bool HasInventoryLayout;
        public PlayerBodySave Body;
    }
}
