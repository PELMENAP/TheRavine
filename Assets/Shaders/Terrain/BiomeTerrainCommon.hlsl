#ifndef RAVINE_BIOME_TERRAIN_COMMON_INCLUDED
#define RAVINE_BIOME_TERRAIN_COMMON_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
#include "Assets/Shaders/Include/BiomeCommon.hlsl"

CBUFFER_START(UnityPerMaterial)
    float _TexScale;
    float _HeightBlendDepth;
    float _Smoothness;

    float _RockScale;
    float _RockSlopeMin;
    float _RockSlopeMax;
    float _RockSideSlope;
    float4 _RockColor;

    float _SnowTempMin;
    float _SnowTempMax;
    float _SnowFlatness;
    float _SnowSeasonShift;
    float4 _SnowColor;

    float _WaterLevel;
    float _SandHeight;
    float4 _SandColor;

    float _WetStrength;
    float _WetDarken;
    float _WetSmoothness;

    float _MacroScale;
    float _MacroStrength;

    float _DetailFarDistance;

    float _NormalStrength;
    float _NormalFarDistance;
CBUFFER_END

TEXTURE2D_ARRAY(_BiomeAlbedo); SAMPLER(sampler_BiomeAlbedo);
TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);
TEXTURE2D(_SnowTex); SAMPLER(sampler_SnowTex);
TEXTURE2D(_SandTex); SAMPLER(sampler_SandTex);
TEXTURE2D_ARRAY(_SurfaceNormals); SAMPLER(sampler_SurfaceNormals);

float3 _LightDirection;
float3 _LightPosition;
float _Season;
float _SurfaceNormalsOff;

struct TerrainAttributes
{
    float4 positionOS : POSITION;
    float3 normalOS : NORMAL;
    float2 climate : TEXCOORD2;
    float river : TEXCOORD3;
};

void TerrainVertexWorld(TerrainAttributes input, out float3 flatPositionWS, out float3 flatNormalWS, out float3 positionWS, out float3 normalWS)
{
    flatPositionWS = TransformObjectToWorld(input.positionOS.xyz);
    flatNormalWS = TransformObjectToWorldNormal(input.normalOS);
    positionWS = flatPositionWS;
    normalWS = flatNormalWS;
}

float4 TerrainShadowPositionCS(float3 positionWS, float3 normalWS)
{
#if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
    float3 lightDirectionWS = normalize(_LightPosition - positionWS);
#else
    float3 lightDirectionWS = _LightDirection;
#endif

    float4 positionCS = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirectionWS));

#if UNITY_REVERSED_Z
    positionCS.z = min(positionCS.z, positionCS.w * UNITY_NEAR_CLIP_VALUE);
#else
    positionCS.z = max(positionCS.z, positionCS.w * UNITY_NEAR_CLIP_VALUE);
#endif
    return positionCS;
}

float3 RockWeights(float3 normalWS)
{
    return max(pow(abs(normalWS), 4.0) - 0.02, 0.0);
}

float3 SampleRockTriplanar(float3 position, float3 dx, float3 dy, float3 normalWS)
{
    float3 weights = RockWeights(normalWS);
    float3 rock = 0.0;
    UNITY_BRANCH
    if (weights.x > 0.0) rock += SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), position.zy, dx.zy, dy.zy) * weights.x;
    UNITY_BRANCH
    if (weights.y > 0.0) rock += SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), position.xz, dx.xz, dy.xz) * weights.y;
    UNITY_BRANCH
    if (weights.z > 0.0) rock += SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), position.xy, dx.xy, dy.xy) * weights.z;
    return rock / max(weights.x + weights.y + weights.z, 1e-4);
}

#define SURFACE_LAYER_SAND 8
#define SURFACE_LAYER_ROCK 10
#define SURFACE_LAYER_SNOW 11

// What lies on the ground here. The colour and the relief blend by the same shares.
struct TerrainCover
{
    BiomeBlend blend;
    float rock;
    float snow;
    float sand;
};

TerrainCover TerrainCoverAt(float3 flatPositionWS, float3 normalWS, float2 climate)
{
    TerrainCover cover;
    cover.blend = BiomeTop2(climate);
    cover.rock = smoothstep(_RockSlopeMin, _RockSlopeMax, 1.0 - saturate(normalWS.y));

    float snowShift = -_Season * _SnowSeasonShift;
    cover.snow = smoothstep(_SnowTempMax + snowShift, _SnowTempMin + snowShift, climate.x) * smoothstep(1.0 - _SnowFlatness, 1.0, saturate(normalWS.y));
    cover.sand = saturate(1.0 - (flatPositionWS.y - _WaterLevel) / max(_SandHeight, 1e-3)) * (1.0 - cover.rock);
    return cover;
}

// Rise of the relief along u and v of one layer of the normal map.
float2 SurfaceSlope(float layer, float2 uv, float2 dx, float2 dy)
{
    float3 normalTS = UnpackNormal(SAMPLE_TEXTURE2D_ARRAY_GRAD(_SurfaceNormals, sampler_SurfaceNormals, uv, layer, dx, dy));
    return -normalTS.xy / max(normalTS.z, 0.2);
}

float2 RockSlopeVariant(float2 uv, float2 dx, float2 dy, float tile)
{
    float2 slope = SurfaceSlope(SURFACE_LAYER_ROCK, RockOrientation(uv, tile) + RockOffset(tile), RockOrientation(dx, tile), RockOrientation(dy, tile));
    float2 turnedBack = float2(dot(slope, float2(0.8, 0.6)), dot(slope, float2(-0.6, 0.8)));
    return lerp(slope, turnedBack, frac(tile * 0.5) * 2.0);
}

float2 RockSlope(float2 uv, float2 dx, float2 dy)
{
    float tile;
    float blend = RockVariation(uv, tile);
    float2 slope = 0.0;
    UNITY_BRANCH
    if (blend < 1.0) slope += RockSlopeVariant(uv, dx, dy, tile) * (1.0 - blend);
    UNITY_BRANCH
    if (blend > 0.0) slope += RockSlopeVariant(uv, dx, dy, tile + 1.0) * blend;
    return slope;
}

// The relief is summed as one gradient in world axes, so the projections and the layers need no tangents.
float3 TerrainNormal(TerrainCover cover, float3 flatPositionWS, float3 normalWS, float viewDistance)
{
    float3 dx = ddx(flatPositionWS);
    float3 dy = ddy(flatPositionWS);
    float strength = _NormalStrength * (1.0 - _SurfaceNormalsOff) * saturate(3.0 - 3.0 * viewDistance / max(_NormalFarDistance, 1.0));
    UNITY_BRANCH
    if (strength <= 0.0) return normalWS;

    float2 uv = flatPositionWS.xz * _TexScale;
    float2 uvDx = dx.xz * _TexScale;
    float2 uvDy = dy.xz * _TexScale;
    float3 gradient = 0.0;

    UNITY_BRANCH
    if (max(cover.rock, max(cover.snow, cover.sand)) < 0.99)
    {
        float share = HeightBlend(1.0, 1.0, cover.blend.weightB, _HeightBlendDepth);
        gradient.xz = SurfaceSlope(cover.blend.layerA, uv, uvDx, uvDy);
        UNITY_BRANCH
        if (share > 0.01 && cover.blend.layerB != cover.blend.layerA)
            gradient.xz = lerp(gradient.xz, SurfaceSlope(cover.blend.layerB, uv, uvDx, uvDy), share);
    }

    UNITY_BRANCH
    if (cover.rock > 0.001)
    {
        float3 position = flatPositionWS * _RockScale;
        dx *= _RockScale;
        dy *= _RockScale;
        float3 weights = RockWeights(normalWS);
        float3 rock = 0.0;
        UNITY_BRANCH
        if (weights.x > 0.0) rock.zy += RockSlope(position.zy, dx.zy, dy.zy) * weights.x;
        UNITY_BRANCH
        if (weights.y > 0.0) rock.xz += RockSlope(position.xz, dx.xz, dy.xz) * weights.y;
        UNITY_BRANCH
        if (weights.z > 0.0) rock.xy += RockSlope(position.xy, dx.xy, dy.xy) * weights.z;
        gradient = lerp(gradient, rock / max(weights.x + weights.y + weights.z, 1e-4), cover.rock);
    }

    UNITY_BRANCH
    if (cover.snow > 0.001)
    {
        float2 snow = SurfaceSlope(SURFACE_LAYER_SNOW, uv, uvDx, uvDy);
        gradient = lerp(gradient, float3(snow.x, 0.0, snow.y), cover.snow);
    }

    UNITY_BRANCH
    if (cover.sand > 0.001)
    {
        float2 sand = SurfaceSlope(SURFACE_LAYER_SAND, uv, uvDx, uvDy);
        gradient = lerp(gradient, float3(sand.x, 0.0, sand.y), cover.sand);
    }

    gradient *= strength;
    return normalize(normalWS - gradient + normalWS * dot(gradient, normalWS));
}

void TerrainSurface(TerrainCover cover, float3 flatPositionWS, float3 normalWS, float river, float viewDistance,
    out float3 albedo, out float smoothness)
{
    bool far = viewDistance > _DetailFarDistance;
    float2 uv = flatPositionWS.xz * _TexScale;
    float3 rockPosition = flatPositionWS * _RockScale;
    float3 rockDx = ddx(rockPosition);
    float3 rockDy = ddy(rockPosition);

    BiomeBlend blend = cover.blend;
    float4 a = SAMPLE_TEXTURE2D_ARRAY(_BiomeAlbedo, sampler_BiomeAlbedo, uv, blend.layerA);
    albedo = a.rgb;

    UNITY_BRANCH
    if (!far && blend.weightB > 0.01 && blend.layerB != blend.layerA)
    {
        float4 b = SAMPLE_TEXTURE2D_ARRAY(_BiomeAlbedo, sampler_BiomeAlbedo, uv, blend.layerB);
        albedo = lerp(a.rgb, b.rgb, HeightBlend(a.a, b.a, blend.weightB, _HeightBlendDepth));
    }

    albedo *= _BiomeTint[blend.indexA].rgb * blend.weightA + _BiomeTint[blend.indexB].rgb * blend.weightB;

    float macro = TerrainValueNoise(flatPositionWS.xz * _MacroScale) * 0.65 + TerrainValueNoise(flatPositionWS.xz * _MacroScale * 3.7) * 0.35;
    albedo *= lerp(1.0 - _MacroStrength, 1.0 + _MacroStrength, macro);

    UNITY_BRANCH
    if (cover.rock > 0.001)
    {
        float3 rock;
        UNITY_BRANCH
        if (far)
        {
            bool wall = 1.0 - saturate(normalWS.y) >= _RockSideSlope;
            bool xSide = wall && abs(normalWS.x) > abs(normalWS.z);
            float2 rockUV = wall ? (xSide ? rockPosition.zy : rockPosition.xy) : rockPosition.xz;
            float2 dx = wall ? (xSide ? rockDx.zy : rockDx.xy) : rockDx.xz;
            float2 dy = wall ? (xSide ? rockDy.zy : rockDy.xy) : rockDy.xz;
            rock = SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), rockUV, dx, dy);
        }
        else
        {
            rock = SampleRockTriplanar(rockPosition, rockDx, rockDy, normalWS);
        }
        albedo = lerp(albedo, rock * _RockColor.rgb, cover.rock);
    }

    UNITY_BRANCH
    if (cover.snow > 0.001)
    {
        float3 snow = SAMPLE_TEXTURE2D(_SnowTex, sampler_SnowTex, uv).rgb * _SnowColor.rgb;
        albedo = lerp(albedo, snow, cover.snow);
    }

    UNITY_BRANCH
    if (cover.sand > 0.001)
    {
        float3 sand = SAMPLE_TEXTURE2D(_SandTex, sampler_SandTex, uv).rgb * _SandColor.rgb;
        albedo = lerp(albedo, sand, cover.sand);
    }

    float wet = saturate(river * _WetStrength) * (1.0 - cover.snow);
    albedo *= lerp(1.0, _WetDarken, wet);
    smoothness = lerp(_Smoothness, _WetSmoothness, wet);
}

#endif
