using UnityEngine;

namespace TheRavine.SFX.Audio
{
    public struct SoundRequest
    {
        public const byte FlagCell = 1;
        public const byte FlagSize = 2;
        public const byte FlagSpeed = 4;
        public const byte FlagProtected = 8;
        public const byte FlagHalfVolume = 16;
        public int BreathSource;
        public float BreathGain;
        public float VolumeScale => ((Flags & FlagHalfVolume) != 0 ? 0.5f : 1f) * (BreathSource != 0 ? BreathGain : 1f);

        public const float NeutralBody = 0.5f;

        public SoundCue Cue;
        public SoundSurface Surface;
        public byte Level;
        public byte Flags;
        public Vector3 Position;
        public float Intensity;
        public float Size;
        public float Speed;
        public long Cell;

        public bool HasCell => (Flags & FlagCell) != 0;
        public bool IsProtected => (Flags & FlagProtected) != 0;
        public float SizeOrNeutral => (Flags & FlagSize) != 0 ? Size : NeutralBody;
        public float SpeedOrNeutral => (Flags & FlagSpeed) != 0 ? Speed : NeutralBody;

        public static SoundRequest Create(SoundCue cue, Vector3 position, float intensity = 1f)
            => new SoundRequest { Cue = cue, Position = position, Intensity = intensity };

        public SoundRequest WithSurface(SoundSurface surface, byte level)
        {
            Surface = surface;
            Level = level;
            return this;
        }

        public SoundRequest WithCell(long cell)
        {
            Cell = cell;
            Flags |= FlagCell;
            return this;
        }

        public SoundRequest WithBody(float size, float speed)
        {
            Size = size;
            Speed = speed;
            Flags |= FlagSize | FlagSpeed;
            return this;
        }

        public SoundRequest WithSize(float size)
        {
            Size = size;
            Flags |= FlagSize;
            return this;
        }

        public SoundRequest WithSpeed(float speed)
        {
            Speed = speed;
            Flags |= FlagSpeed;
            return this;
        }

        public SoundRequest AsProtected()
        {
            Flags |= FlagProtected;
            return this;
        }
    }
}
