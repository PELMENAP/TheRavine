using System;

namespace TheRavine.Base
{
    public readonly struct ProbeDaylight : IEquatable<ProbeDaylight>
    {
        public readonly float SkyR, SkyG, SkyB;
        public readonly float GroundR, GroundG, GroundB;
        public readonly float SunR, SunG, SunB;
        public readonly float SunDirX, SunDirY, SunDirZ;

        public ProbeDaylight(float skyR, float skyG, float skyB, float groundR, float groundG, float groundB,
            float sunR, float sunG, float sunB, float sunDirX, float sunDirY, float sunDirZ)
        {
            SkyR = skyR; SkyG = skyG; SkyB = skyB;
            GroundR = groundR; GroundG = groundG; GroundB = groundB;
            SunR = sunR; SunG = sunG; SunB = sunB;
            SunDirX = sunDirX; SunDirY = sunDirY; SunDirZ = sunDirZ;
        }

        // sunDir is the direction the light travels, not the direction towards the sun.
        public static ProbeDaylight From(float sunR, float sunG, float sunB, float sunDirX, float sunDirY, float sunDirZ,
            float tintR, float tintG, float tintB, float skyFraction, float groundFraction)
        {
            float len = MathF.Sqrt(sunDirX * sunDirX + sunDirY * sunDirY + sunDirZ * sunDirZ);
            if (len < 1e-4f) { sunDirX = 0f; sunDirY = -1f; sunDirZ = 0f; len = 1f; }
            sunDirX /= len; sunDirY /= len; sunDirZ /= len;
            float up = Math.Clamp(-sunDirY, 0f, 1f);
            float sky = Math.Max(0f, skyFraction) * up;
            float ground = Math.Max(0f, groundFraction) * up;
            return new ProbeDaylight(
                sunR * sky, sunG * sky, sunB * sky,
                sunR * ground * tintR, sunG * ground * tintG, sunB * ground * tintB,
                sunR * up, sunG * up, sunB * up,
                sunDirX, sunDirY, sunDirZ);
        }

        public bool SameAs(in ProbeDaylight other, float step) =>
            Close(SkyR, other.SkyR, step) && Close(SkyG, other.SkyG, step) && Close(SkyB, other.SkyB, step) &&
            Close(GroundR, other.GroundR, step) && Close(GroundG, other.GroundG, step) && Close(GroundB, other.GroundB, step) &&
            Close(SunR, other.SunR, step) && Close(SunG, other.SunG, step) && Close(SunB, other.SunB, step) &&
            Close(SunDirX, other.SunDirX, step) && Close(SunDirY, other.SunDirY, step) && Close(SunDirZ, other.SunDirZ, step);

        public bool Equals(ProbeDaylight other) => SameAs(other, 0f);
        public override bool Equals(object obj) => obj is ProbeDaylight other && Equals(other);
        public override int GetHashCode() => HashCode.Combine(SkyR, SkyG, SkyB, GroundR, SunR, SunDirY);

        private static bool Close(float a, float b, float step) => MathF.Abs(a - b) <= step;
    }
}
