#ifndef RAVINE_CLOUD_DENSITY_INCLUDED
#define RAVINE_CLOUD_DENSITY_INCLUDED

#include "Assets/Shaders/Effects/WeatherCommon.hlsl"

TEXTURE2D(_CloudNoise);
SAMPLER(sampler_CloudNoise);

static const float CloudNoiseCells = 16.0;

float2 CloudMipFilter(float2 worldXZ, float minimumLod)
{
    float2 dx = ddx(worldXZ);
    float2 dy = ddy(worldXZ);
    uint width, height;
    _CloudNoise.GetDimensions(width, height);
    float footprint = sqrt(max(dot(dx, dx), dot(dy, dy))) * (width / CloudNoiseCells);
    return float2(minimumLod, log2(max(footprint, 1e-4)));
}

float2 CloudRotate(float2 p)
{
    return float2(dot(p, float2(0.82, -0.57236)), dot(p, float2(0.57236, 0.82)));
}

float CloudValue(float2 q, float2 filter, float frequency)
{
    float lod = max(filter.x, filter.y + log2(max(frequency, 1e-6)));
    return SAMPLE_TEXTURE2D_LOD(_CloudNoise, sampler_CloudNoise, q * (1.0 / CloudNoiseCells), lod).r;
}

float CloudFine(float2 q, float detail, float2 filter, float frequency)
{
    float2 rotated = CloudRotate(q);
    float n = CloudValue(q, filter, frequency) * 0.62 +
        CloudValue(rotated * 2.13 + 5.3, filter, frequency * 2.13) * 0.38;
    if (detail > 0.01)
        n = lerp(n, n * 0.78 + CloudValue(CloudRotate(rotated) * 4.37 + 9.1, filter, frequency * 4.37) * 0.22, detail);
    return n;
}

float2 CloudDrift(float time, float scroll, float layer)
{
    return float2(0.8, 0.6) * (scroll * time * (1.0 + 0.4 * layer));
}

float CloudCover(float fair, float weatherCloud, float layer)
{
    return saturate(fair * (1.0 - 0.12 * layer) + weatherCloud);
}

float CloudDensity(float2 xz, float2 drift, float detail, float cover, float layer, float2 filter,
    float scale, float softness, float clump)
{
    if (cover <= 0.004) return 0.0;

    float2 p = xz + drift + layer * float2(3417.0, 7193.0);
    float2 rotated = CloudRotate(p);
    float fine = CloudFine(rotated * scale, detail, filter, scale);
    float n;
    if (layer > 1.5)
    {
        float2 feather = float2(dot(p, float2(0.8, 0.6)), dot(p, float2(-0.6, 0.8))) * 0.0011;
        feather.y += (CloudValue(CloudRotate(feather * 0.6), filter, 0.00066) - 0.5) * 1.1;
        float strands = CloudValue(CloudRotate(feather * float2(0.25, 5.0)), filter, 0.0055);
        float veil = CloudValue(CloudRotate(feather * float2(0.7, 1.5)) + 8.4, filter, 0.00165);
        n = strands * 0.58 + veil * 0.32 + fine * 0.1;
    }
    else
    {
        float shapeFrequency = lerp(0.0016, 0.0008, layer);
        float2 shape = CloudRotate(rotated) * shapeFrequency + 11.7;
        float clustered = CloudValue(shape, filter, shapeFrequency) * 0.68 +
            CloudValue(CloudRotate(shape) * 2.07 + 5.3, filter, shapeFrequency * 2.07) * 0.32;
        n = lerp(fine, clustered, clump);
    }

    float threshold = 1.0 - cover;
    return smoothstep(threshold - softness, threshold + softness, n) * saturate(cover * 1.25);
}

#endif
