#ifndef RAVINE_SNOW_LINE_INCLUDED
#define RAVINE_SNOW_LINE_INCLUDED

#include "Assets/Shaders/Include/BiomeCommon.hlsl"
#include "Assets/Shaders/Include/RavineProfile.hlsl"

// Snow lies by world height, not by climate. Set by BiomeShaderGlobals.
// xy: start and full height in the valley, zw: on the ravine wall and above it.
float4 _SnowLine;
// xy: up component of the normal where snow starts to hold and where it is full, z: metres of season shift.
float4 _SnowHold;
float _Season;

// The line leaves the valley values within this share of the wall.
#define SNOW_WALL_SHARE 0.1

float SnowAtHeight(float3 positionWS, float shift)
{
    float2 span = lerp(_SnowLine.xy, _SnowLine.zw, saturate(RavineBlend(positionWS.z) / SNOW_WALL_SHARE));
    float width = max(span.y - span.x, 1.0);
    // Patches first: the noise is worth half of the transition, at a scale that follows its width.
    float2 p = positionWS.xz / width;
    float noise = TerrainValueNoise(p * 1.7) * 0.6 + TerrainValueNoise(p * 7.3) * 0.4 - 0.5;
    return smoothstep(0.0, 1.0, (positionWS.y - span.x - shift) / width + noise * 0.5);
}

float SnowCover(float3 positionWS, float3 normalWS)
{
    float height = SnowAtHeight(positionWS, _Season * _SnowHold.z);
    // Deeper snow holds on steeper ground.
    float hold = smoothstep(_SnowHold.x, _SnowHold.y, saturate(normalWS.y) + 0.15 * (height - 0.5));
    return height * hold;
}

#endif
