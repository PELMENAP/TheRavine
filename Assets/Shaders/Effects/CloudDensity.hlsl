#ifndef RAVINE_CLOUD_DENSITY_INCLUDED
#define RAVINE_CLOUD_DENSITY_INCLUDED

#include "Assets/Shaders/Effects/WeatherCommon.hlsl"

TEXTURE2D(_CloudNoise);
SAMPLER(sampler_CloudNoise);

static const float CloudNoiseCells = 16.0;

// Mip level of a lookup at this position in noise cells.
float CloudMipFilter(float2 cells)
{
    float2 dx = ddx(cells);
    float2 dy = ddy(cells);
    uint width, height;
    _CloudNoise.GetDimensions(width, height);
    float footprint = sqrt(max(dot(dx, dx), dot(dy, dy))) * (width / CloudNoiseCells);
    return log2(max(footprint, 1e-4));
}

float CloudValue(float2 cells)
{
    return SAMPLE_TEXTURE2D_LOD(_CloudNoise, sampler_CloudNoise, cells * (1.0 / CloudNoiseCells), CloudMipFilter(cells)).r;
}

// uv: position along and across the fibre axis in periods. Every frequency is a whole number of
// noise tiles per period, so the offset can wrap without a seam.
float CloudCirrus(float2 uv, float cover, float softness, float warp, out float along)
{
    along = 1.0;
    if (cover <= 0.004) return 0.0;

    float2 cells = uv * CloudNoiseCells;
    float bend = CloudValue(cells + 3.7) - 0.5;
    cells.y += bend * warp * 0.22;

    float patchNoise = CloudValue(cells + 31.4) * 0.7 + CloudValue(cells * 2.0 + 8.2) * 0.3;
    float threshold = lerp(0.8, 0.2, cover);
    float patches = smoothstep(threshold - softness, threshold + softness, patchNoise);

    float fibres = CloudValue(cells * float2(1.0, 9.0) + 17.0) * 0.65
                 + CloudValue(cells * float2(2.0, 18.0) + 5.5) * 0.35;
    float strands = smoothstep(0.5 - softness, 0.5 + softness * 1.5, fibres);

    along = CloudValue(cells * float2(1.0, 2.0) + 57.0);
    return patches * strands * saturate(cover * 2.5);
}

#endif
