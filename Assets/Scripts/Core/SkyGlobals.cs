using UnityEngine;

namespace TheRavine.Base
{
    // The look of the skybox material for shaders that compute the sky themselves (SkyColor.hlsl, unpacked in SkyGlobals.hlsl).
    public static class SkyGlobals
    {
        private static readonly int SkyId = Shader.PropertyToID("_RavineSky");
        private static readonly int SkyTintId = Shader.PropertyToID("_SkyTint");
        private static readonly int SkyTintUpwardId = Shader.PropertyToID("_SkyTintUpward");
        private static readonly int SkyNightColorId = Shader.PropertyToID("_SkyNightColor");
        private static readonly int NightTintColorId = Shader.PropertyToID("_NightTintColor");
        private static readonly int SunColorId = Shader.PropertyToID("_SunColor");
        private static readonly int FogColorId = Shader.PropertyToID("_FogColor");
        private static readonly int AtmosphereDensityId = Shader.PropertyToID("_AtmosphereDensity");
        private static readonly int ExposureId = Shader.PropertyToID("_Exposure");
        private static readonly int MieStrengthId = Shader.PropertyToID("_MieStrength");
        private static readonly int MieAnisotropyId = Shader.PropertyToID("_MieAnisotropy");
        private static readonly int FogDaylightInfluenceId = Shader.PropertyToID("_FogDaylightInfluence");
        private static readonly int LightningSkyId = Shader.PropertyToID("_LightningSky");
        private static readonly int FogPowerId = Shader.PropertyToID("_FogPower");
        private static readonly int FogHeightId = Shader.PropertyToID("_FogHeight");
        private static readonly int FogBaseHeightId = Shader.PropertyToID("_FogBaseHeight");
        private static readonly int FogAmountId = Shader.PropertyToID("_FogAmount");
        private static readonly int FogMinAmountId = Shader.PropertyToID("_FogMinAmount");
        private static readonly int FogAlphaId = Shader.PropertyToID("_FogAlpha");

        private static readonly Vector4[] values = new Vector4[8];

        public static void Publish(Material sky)
        {
            values[0] = Pack(sky, SkyTintId, AtmosphereDensityId);
            values[1] = Pack(sky, SkyTintUpwardId, ExposureId);
            values[2] = Pack(sky, SkyNightColorId, MieStrengthId);
            values[3] = Pack(sky, NightTintColorId, MieAnisotropyId);
            values[4] = Pack(sky, FogColorId, FogDaylightInfluenceId);
            values[5] = Pack(sky, SunColorId, LightningSkyId);
            values[6] = new Vector4(sky.GetFloat(FogPowerId), sky.GetFloat(FogHeightId), sky.GetFloat(FogBaseHeightId), sky.GetFloat(FogAmountId));
            values[7] = new Vector4(sky.GetFloat(FogMinAmountId), sky.GetFloat(FogAlphaId), 0f, 0f);
            Shader.SetGlobalVectorArray(SkyId, values);
        }

        // A material converts its colours to linear by itself, a global array does not.
        private static Vector4 Pack(Material sky, int color, int scalar)
        {
            Color linear = sky.GetColor(color).linear;
            return new Vector4(linear.r, linear.g, linear.b, sky.GetFloat(scalar));
        }
    }
}
