#ifndef RAVINE_BIOME_COMMON_INCLUDED
#define RAVINE_BIOME_COMMON_INCLUDED

#define RAVINE_MAX_BIOMES 16

float4 _BiomeCenters[RAVINE_MAX_BIOMES];
float4 _BiomeTint[RAVINE_MAX_BIOMES];
float4 _BiomeGrassTint[RAVINE_MAX_BIOMES];
float _BiomeCount;
float _BiomeBlendRcp2;

struct BiomeBlend
{
    uint indexA;
    uint indexB;
    float layerA;
    float layerB;
    float weightA;
    float weightB;
};

float BiomeWeight(float2 climate, uint i, out float dist2)
{
    float2 d = climate - _BiomeCenters[i].xy;
    dist2 = dot(d, d);
    float w = saturate(1.0 - dist2 * _BiomeBlendRcp2);
    return w * w * (3.0 - 2.0 * w);
}

BiomeBlend BiomeTop2(float2 climate)
{
    uint count = (uint)_BiomeCount;
    uint i1 = 0, i2 = 0, nearest = 0;
    float w1 = 0.0, w2 = 0.0, w3 = 0.0;
    float nearestDist = 1e9;

    [loop]
    for (uint i = 0; i < count; i++)
    {
        float dist2;
        float w = BiomeWeight(climate, i, dist2);

        if (dist2 < nearestDist)
        {
            nearestDist = dist2;
            nearest = i;
        }

        if (w > w1)
        {
            w3 = w2;
            w2 = w1; i2 = i1;
            w1 = w;  i1 = i;
        }
        else if (w > w2)
        {
            w3 = w2;
            w2 = w;  i2 = i;
        }
        else if (w > w3)
        {
            w3 = w;
        }
    }

    BiomeBlend blend;
    float a = w1 - w3;
    float b = w2 - w3;
    float sum = a + b;

    if (w1 <= 1e-4 || sum <= 1e-5)
    {
        i1 = nearest;
        i2 = nearest;
        a = 1.0;
        b = 0.0;
        sum = 1.0;
    }

    float rcpSum = 1.0 / sum;
    blend.indexA = i1;
    blend.indexB = i2;
    blend.layerA = _BiomeCenters[i1].z;
    blend.layerB = _BiomeCenters[i2].z;
    blend.weightA = a * rcpSum;
    blend.weightB = b * rcpSum;
    return blend;
}

float HeightBlend(float heightA, float heightB, float weightB, float depth)
{
    float ha = heightA + (1.0 - weightB);
    float hb = heightB + weightB;
    float top = max(ha, hb) - depth;
    float ba = max(ha - top, 0.0);
    float bb = max(hb - top, 0.0);
    return bb / max(ba + bb, 1e-5);
}

float3 BiomeTint(float2 climate)
{
    BiomeBlend blend = BiomeTop2(climate);
    return _BiomeTint[blend.indexA].rgb * blend.weightA + _BiomeTint[blend.indexB].rgb * blend.weightB;
}

float3 BiomeGrassTint(float2 climate)
{
    BiomeBlend blend = BiomeTop2(climate);
    return _BiomeGrassTint[blend.indexA].rgb * blend.weightA + _BiomeGrassTint[blend.indexB].rgb * blend.weightB;
}

float TerrainHash(float2 p)
{
    p = frac(p * float2(0.1031, 0.1030));
    p += dot(p, p.yx + 33.33);
    return frac((p.x + p.y) * p.x);
}

float TerrainValueNoise(float2 p)
{
    float2 i = floor(p);
    float2 f = frac(p);
    f = f * f * (3.0 - 2.0 * f);
    float a = TerrainHash(i);
    float b = TerrainHash(i + float2(1.0, 0.0));
    float c = TerrainHash(i + float2(0.0, 1.0));
    float d = TerrainHash(i + float2(1.0, 1.0));
    return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y);
}

#if defined(SAMPLE_TEXTURE2D_GRAD)
float2 RockOrientation(float2 uv, float tile)
{
    float2 rotated = float2(dot(uv, float2(0.8, -0.6)), dot(uv, float2(0.6, 0.8)));
    return lerp(uv, rotated, frac(tile * 0.5) * 2.0);
}

float2 RockOffset(float tile)
{
    return frac((tile + 1.0) * float2(0.75487767, 0.56984029));
}

// The two neighbouring variants at a place: tile is the first, the result is the share of the next one.
float RockVariation(float2 uv, out float tile)
{
    float variation = TerrainValueNoise(uv * 0.46) * 7.0;
    tile = floor(variation);
    return smoothstep(0.2, 0.8, frac(variation));
}

float3 SampleRockVariant(TEXTURE2D_PARAM(tex, samplerTex), float2 uv, float2 dx, float2 dy, float tile)
{
    return SAMPLE_TEXTURE2D_GRAD(tex, samplerTex, RockOrientation(uv, tile) + RockOffset(tile),
        RockOrientation(dx, tile), RockOrientation(dy, tile)).rgb;
}

float3 SampleRavineRock(TEXTURE2D_PARAM(tex, samplerTex), float2 uv, float2 dx, float2 dy)
{
    UNITY_BRANCH
    if (max(dot(dx, dx), dot(dy, dy)) > 0.36)
        return SAMPLE_TEXTURE2D_GRAD(tex, samplerTex, uv, dx, dy).rgb;

    float tile;
    float blend = RockVariation(uv, tile);
    UNITY_BRANCH
    if (blend <= 0.0) return SampleRockVariant(TEXTURE2D_ARGS(tex, samplerTex), uv, dx, dy, tile);
    UNITY_BRANCH
    if (blend >= 1.0) return SampleRockVariant(TEXTURE2D_ARGS(tex, samplerTex), uv, dx, dy, tile + 1.0);

    float3 a = SampleRockVariant(TEXTURE2D_ARGS(tex, samplerTex), uv, dx, dy, tile);
    float3 b = SampleRockVariant(TEXTURE2D_ARGS(tex, samplerTex), uv, dx, dy, tile + 1.0);
    return lerp(a, b, blend);
}
#endif

#endif
