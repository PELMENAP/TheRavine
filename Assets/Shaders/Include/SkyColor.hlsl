#ifndef RAVINE_SKY_COLOR_INCLUDED
#define RAVINE_SKY_COLOR_INCLUDED

// The air of the sky, shared by Skybox.shader and by the water that reflects it.
struct SkyParams
{
    float3 tint;
    float3 tintUpward;
    float3 night;
    float3 nightTint;
    float3 sunColor;
    float3 fogColor;
    float atmosphereDensity;
    float exposure;
    float mieStrength;
    float mieAnisotropy;
    float fogDaylightInfluence;
    float lightningSky;
    float fogPower;
    float fogHeight;
    float fogBaseHeight;
    float fogAmount;
    float fogMinAmount;
    float fogAlpha;
    float nightBlend;
};

struct SkyAir
{
    float3 color;
    float3 discColor;
    float3 lowSunColor;
    float low;
    float fog;
};

float3 ACESFilm(float3 x)
{
    float a = 2.51;
    float b = 0.03;
    float c = 2.43;
    float d = 0.59;
    float e = 0.14;
    return saturate((x * (a * x + b)) / (x * (c * x + d) + e));
}

float MiePhase(float mu, float g)
{
    float gg = g * g;
    float rsub = rsqrt(1.0 + gg - 2.0 * g * mu);
    return (0.07957747154 * (1.0 - gg)) * (rsub * rsub * rsub);
}

float4 _SunDirection;
float4 _SunLightColor;

float3 SkySunDirection()
{
    return _SunDirection.w > 0.5 ? normalize(_SunDirection.xyz) : SafeNormalize(_MainLightPosition.xyz);
}

// Keep sky colour tied to the sun light, not to SecondSun when URP swaps _MainLightColor at night.
float3 SkySunLightColor()
{
    return _SunLightColor.w > 0.5 ? _SunLightColor.rgb : _MainLightColor.rgb;
}

// Sky without the disc of the sun, the moon and the stars, before SkyFinish.
SkyAir SkyAirAt(SkyParams sky, float3 ray, float3 sunDir, float3 sunLight)
{
    SkyAir air;
    air.low = saturate((0.25 - sunDir.y) * 4.0);
    // A low sun colours its disc, the Mie glow and the horizon with the light it gives the clouds and the ground.
    air.lowSunColor = sunLight / max(Max3(sunLight.r, sunLight.g, sunLight.b), 1e-4);
    air.discColor = lerp(sky.sunColor, air.lowSunColor, air.low);

    float atmosphereDepth = pow(1.0 - saturate(ray.y), sky.atmosphereDensity);
    float3 color = lerp(sky.tint, sky.tintUpward, saturate(ray.y));
    color += air.discColor * (MiePhase(dot(ray, sunDir), sky.mieAnisotropy) * atmosphereDepth * sky.mieStrength);
    color = lerp(color, air.lowSunColor, air.low * atmosphereDepth);

    float3 ozoneColor = float3(0.45, 0.25, 0.8);
    float twilight = saturate(-sunDir.y * 5.0);
    color += ozoneColor * (twilight * atmosphereDepth * 1.15);
    air.color = lerp(sky.night, color, 1.0 - sky.nightBlend);

    air.fog = saturate(exp(sky.fogPower * (-ray.y / sky.fogHeight + sky.fogBaseHeight)) * sky.fogAmount + sky.fogMinAmount) * sky.fogAlpha;
    return air;
}

float3 SkyFinish(SkyParams sky, SkyAir air, float3 color, float flash)
{
    float3 skyTint = lerp(float3(1.0, 1.0, 1.0), air.lowSunColor, air.low);
    skyTint = lerp(sky.nightTint, skyTint, 1.0 - sky.nightBlend);
    color = lerp(color, sky.fogColor * lerp(float3(1.0, 1.0, 1.0), skyTint, sky.fogDaylightInfluence), air.fog);
    color += float3(0.55, 0.62, 0.9) * (flash * sky.lightningSky);
    return ACESFilm(color * sky.exposure);
}

#endif
