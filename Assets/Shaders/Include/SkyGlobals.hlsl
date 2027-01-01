#ifndef RAVINE_SKY_GLOBALS_INCLUDED
#define RAVINE_SKY_GLOBALS_INCLUDED

#include "Assets/Shaders/Include/SkyColor.hlsl"

// The look of the skybox for shaders that compute the sky themselves, see SkyGlobals.cs.
float4 _RavineSky[8];
float _WorldNightBlend;

SkyParams SkyOfGlobals()
{
    SkyParams sky;
    sky.tint = _RavineSky[0].rgb;
    sky.atmosphereDensity = _RavineSky[0].w;
    sky.tintUpward = _RavineSky[1].rgb;
    sky.exposure = _RavineSky[1].w;
    sky.night = _RavineSky[2].rgb;
    sky.mieStrength = _RavineSky[2].w;
    sky.nightTint = _RavineSky[3].rgb;
    sky.mieAnisotropy = _RavineSky[3].w;
    sky.fogColor = _RavineSky[4].rgb;
    sky.fogDaylightInfluence = _RavineSky[4].w;
    sky.sunColor = _RavineSky[5].rgb;
    sky.lightningSky = _RavineSky[5].w;
    sky.fogPower = _RavineSky[6].x;
    sky.fogHeight = max(_RavineSky[6].y, 0.1);
    sky.fogBaseHeight = _RavineSky[6].z;
    sky.fogAmount = _RavineSky[6].w;
    sky.fogMinAmount = _RavineSky[7].x;
    sky.fogAlpha = _RavineSky[7].y;
    sky.nightBlend = saturate(_WorldNightBlend);
    return sky;
}

#endif
