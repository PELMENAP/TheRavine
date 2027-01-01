using UnityEngine;

namespace TheRavine.Generator
{
    public unsafe struct ObjectInstInfo
    {
        public const int PlaceholderId = -1;
        public const int NoSpawnConfig = -1;
        public const int MaxSecondary = 8;

        public int     PrefabID;
        public Vector3 Position;
        public int     Amount;
        public int     PrimaryIdx;
        public int     SpawnConfig;
        public ushort  AppearanceId;
        public byte    BaseLevel;
        public byte    Levels;
        public byte    SecondaryCount;
        public fixed ushort SecondaryIdxs[MaxSecondary];

        public ObjectInstInfo(Vector3 pos, int prefab, int amount)
        {
            Position       = pos;
            PrefabID       = prefab;
            Amount         = amount;
            PrimaryIdx     = -1;
            SecondaryCount = 0;
            SpawnConfig    = NoSpawnConfig;
            AppearanceId   = 0;
            BaseLevel      = 0;
            Levels         = 1;
        }
    }
}