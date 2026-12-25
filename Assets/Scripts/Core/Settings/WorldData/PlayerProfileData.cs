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
        public long Money;
        // The money decay round the balance is up to date with; -1 until the owner first holds an account in the world.
        public long MoneyRound = -1;
        // Goods the owner is owed: what its sell lots held when saved and what did not fit its inventory.
        public int[] ReturnGoods;
        public int[] ReturnCounts;
        // The chronicle of the player's line: bits of the Deed enum and which body of the line this is.
        public uint Deeds;
        public int Generation = 1;
        // What the line knows how to make: bits of RecipeMemory.
        public ulong Recipes;
    }
}
