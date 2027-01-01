using UnityEngine;
using System;

namespace TheRavine.Base
{
    public partial class WorldState : IEquatable<WorldState>
    {
        public int seed;
        public int currency;
        public Vec3 playerPosition;
        public int cycleCount;
        public float startTime;
        public bool gameWon;
        public long lastSaveTime;
        public SerializableInventorySlot[] inventory;
        public float[] rulesMultipliers;
        public PlayerSkillSave playerSkills;
        public CodexSave codex;
        public bool? starterKitIssued;
        public string worldIdentity;
        public string legacyProfileWorldId;
        public EconomySave economy;
        // The generation of the host's line for the world list; 0 before the first save of a player.
        public int lineGeneration;
        // What the host's line knows how to make: bits of RecipeMemory.
        public ulong lineRecipes;
        // Global world entropy driving disasters, weather escalation and winter severity.
        public float entropy;
        // Overhead trolleybus transit contract (editable later via WorldCodexService).
        public TransitSave transit;
        public string populationDigest;

        public WorldState Clone()
        {
            return new WorldState
            {
                seed = this.seed,
                currency = this.currency,
                playerPosition = this.playerPosition,
                cycleCount = this.cycleCount,
                startTime = this.startTime,
                gameWon = this.gameWon,
                lastSaveTime = this.lastSaveTime,
                // InventoryModel reuses slot objects. A shallow array copy changes under the writer.
                inventory = this.inventory == null ? null : Array.ConvertAll(this.inventory, slot => slot == null ? null :
                    new SerializableInventorySlot
                    {
                        title = slot.title, amount = slot.amount, isEmpty = slot.isEmpty,
                        maxStack = slot.maxStack, flaw = slot.flaw, defect = slot.defect
                    }),
                rulesMultipliers = this.rulesMultipliers != null ? (float[])this.rulesMultipliers.Clone() : null,
                playerSkills = this.playerSkills?.Clone(),
                codex = this.codex?.Clone(),
                starterKitIssued = this.starterKitIssued,
                worldIdentity = this.worldIdentity,
                legacyProfileWorldId = this.legacyProfileWorldId,
                economy = this.economy?.Clone(),
                lineGeneration = this.lineGeneration,
                lineRecipes = this.lineRecipes,
                entropy = this.entropy,
                populationDigest = this.populationDigest,
                transit = this.transit?.Clone()
            };
        }

        [Serializable]
        public struct Vec3
        {
            public float x, y, z;

            public Vec3(Vector3 position)
            {
                x = position.x;
                y = position.y;
                z = position.z;
            }

            public readonly Vector3 ToVector3() => new(x, y, z);
            public readonly Vector3 ToSpawnPoint() => new(x, y + 1f, z);

            public override readonly string ToString() => $"({x}, {y}, {z})";
            public readonly bool IsNull() => x == 0f && y == 0f && z == 0f;
            public static implicit operator Vector3(Vec3 vec3) => vec3.ToVector3();
            public static implicit operator Vec3(Vector3 vector3) => new(vector3);
        }

        public bool IsDefault() =>
            seed == 0 &&
            cycleCount == 0 &&
            startTime == 0f &&
            !gameWon &&
            lastSaveTime == 0L &&
            playerPosition.x == 0f &&
            playerPosition.y == 0f &&
            playerPosition.z == 0f &&
            (inventory == null || inventory.Length == 0) &&
            starterKitIssued != true;

        public bool Equals(WorldState other)
        {
            return seed == other.seed &&
                cycleCount == other.cycleCount &&
                starterKitIssued == other.starterKitIssued &&
                worldIdentity == other.worldIdentity &&
                legacyProfileWorldId == other.legacyProfileWorldId &&
                MultipliersEqual(rulesMultipliers, other.rulesMultipliers);
        }

        public void MigrateStarterKit() => starterKitIssued ??= cycleCount >= 1;

        public bool EnsureWorldIdentity(string legacyWorldId)
        {
            if (legacyWorldId != null && !WorldRegistry.TryGetSafeWorldDirectory(legacyWorldId, out _))
                throw new InvalidOperationException("Invalid legacy world identity");
            if (worldIdentity == null)
            {
                worldIdentity = Guid.NewGuid().ToString("N");
                legacyProfileWorldId = legacyWorldId;
                return true;
            }
            if (!Guid.TryParseExact(worldIdentity, "N", out Guid id) || id == Guid.Empty ||
                (legacyProfileWorldId != null && !WorldRegistry.TryGetSafeWorldDirectory(legacyProfileWorldId, out _)))
                throw new InvalidOperationException("Invalid world identity");
            return false;
        }

        private static bool MultipliersEqual(float[] a, float[] b)
        {
            if (ReferenceEquals(a, b)) return true;
            if (a == null || b == null || a.Length != b.Length) return false;

            for (int i = 0; i < a.Length; i++)
            {
                if (a[i] != b[i]) return false;
            }

            return true;
        }
    }
}