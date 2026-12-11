#ifndef RAVINE_CLOUD_DENSITY_INCLUDED
#define RAVINE_CLOUD_DENSITY_INCLUDED

#include "Assets/Shaders/Effects/WeatherCommon.hlsl"

TEXTURE2D(_CloudNoise);
SAMPLER(sampler_CloudNoise);

static const float CloudNoiseCells = 16.0;
float4 _CloudShape;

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

float CloudFbm(float2 q, float detail, float2 filter, float frequency)
{
    float2 r1 = CloudRotate(q);
    float2 r2 = CloudRotate(r1);
    float n = CloudValue(q, filter, frequency) * 0.5 +
        CloudValue(r1 * 2.03 + 5.3, filter, frequency * 2.03) * 0.26 +
        CloudValue(r2 * 4.11 + 9.1, filter, frequency * 4.11) * 0.15;
    float last = detail * 0.09;
    if (detail > 0.01)
        n += CloudValue(CloudRotate(r2) * 8.3 + 13.7, filter, frequency * 8.3) * last;
    return n / (0.91 + last);
}

float2 CloudDrift(float time, float scroll, float layer)
{
    return float2(0.8, 0.6) * (scroll * time * (1.0 + 0.4 * layer));
}

float CloudCover(float fair, float weatherCloud, float layer)
{
    float fairCover = fair * (1.0 - 0.12 * layer);
    if (layer < 1.5) fairCover += fairCover * (1.0 - fairCover) * 0.32;
    return saturate(fairCover + weatherCloud);
}

float2 CloudWarpedPosition(float2 xz, float2 drift, float layer, float2 filter)
{
    float2 p = xz + drift + layer * float2(3417.0, 7193.0);
    if (layer > 1.5) return p;
    p = CloudRotate(p);
    float2 broad = p * 0.00043;
    float2 warp = float2(CloudValue(broad + 3.1, filter, 0.00043),
        CloudValue(CloudRotate(broad) + 8.7, filter, 0.00043)) - 0.5;
    return p + warp * 550.0;
}

float CloudMass(float2 g, float presence, float radiusScale, float2 radiusRange)
{
    float2 baseCell = floor(g);
    float mass = -1.0;
    for (int y = -1; y <= 1; y++)
    {
        for (int x = -1; x <= 1; x++)
        {
            float2 id = baseCell + float2(x, y);
            uint h = WeatherHashU((uint)(int)id.x * 0x8da6b343U ^ (uint)(int)id.y * 0xd8163841U);
            uint h2 = WeatherHashU(h + 0x9E3779B9U);
            float3 r = float3(h & 1023U, (h >> 10) & 1023U, (h >> 20) & 1023U) * (1.0 / 1023.0);
            float size = (h2 & 1023U) * (1.0 / 1023.0);
            float present = step(r.z, presence);
            float2 center = id + 0.2 + 0.6 * r.xy;
            float radius = lerp(radiusRange.x, radiusRange.y, size) * radiusScale;
            float m = lerp(-1.0, 1.0 - length(g - center) / radius, present);
            mass = max(mass, m);
        }
    }
    return mass;
}

float CloudCoverage(float2 p, float detail, float cover, float layer, float2 filter,
    float scale, float softness, float clump, float stormCover, float2 shape)
{
    if (cover <= 0.004) return 0.0;

    float cellSize = lerp(4200.0, 6800.0, layer);
    float cellFreq = 1.0 / cellSize;
    float2 g = CloudRotate(CloudRotate(p)) * cellFreq + float2(layer * 17.3, 4.1);
    float2 warpCell = g * 1.7;
    float2 edgeWarp = float2(CloudValue(warpCell + 21.7, filter, cellFreq * 1.7),
        CloudValue(CloudRotate(warpCell) + 44.3, filter, cellFreq * 1.7)) - 0.5;
    g += edgeWarp * shape.y;

    float size = _CloudShape.x > 0.05 ? _CloudShape.x : 1.0;
    float mass = CloudMass(g, cover, lerp(0.8, 1.6, cover) * size, float2(0.22, 0.5));
    float2 wispGrid = CloudRotate(p) * (1.0 / (cellSize * 0.3)) + float2(31.7 + layer * 9.1, 12.9);
    wispGrid += edgeWarp * (shape.y * 3.3);
    float wisp = CloudMass(wispGrid, _CloudShape.y * 0.55, lerp(0.7, 1.1, cover), float2(0.16, 0.34));
    float mask = max(smoothstep(-0.05, 0.6, mass), smoothstep(-0.05, 0.6, wisp) * 0.9);

    float fbm = CloudFbm(p * (scale * 0.5), detail, filter, scale * 0.5);
    float erosion = shape.x * lerp(1.0, 0.55, clump);
    float carve = min((1.0 - fbm) * erosion, 0.85);
    float silhouette = (mask - carve) / (1.0 - carve);
    float density = smoothstep(0.0, softness * 3.0 + 0.05, silhouette) * saturate(cover * 1.25);

    float stormCore = smoothstep(0.12, 0.7, stormCover) * lerp(0.55, 1.0, fbm);
    return max(density, stormCore);
}

float CloudCirrus(float2 p, float detail, float cover, float2 filter, float softness, float warpAmount)
{
    if (cover <= 0.004) return 0.0;

    float2 q = p * 0.0009;
    float2 warpA = float2(CloudValue(q + 4.7, filter, 0.0009),
        CloudValue(CloudRotate(q) + 12.1, filter, 0.0009)) - 0.5;
    float2 q2 = q * 2.1 + warpA * (warpAmount * 3.0);
    float2 warpB = float2(CloudValue(q2 + 31.4, filter, 0.0019),
        CloudValue(CloudRotate(q2) + 8.2, filter, 0.0019)) - 0.5;
    float2 u = q + (warpA * 1.2 + warpB * 0.6) * warpAmount;

    float body = CloudValue(u, filter, 0.0009);
    float sheet = CloudValue(u * 1.9 + 17.0, filter, 0.0017);
    float fiber = CloudValue(u * 3.7 + warpB * 2.0, filter, 0.0033);
    float grain = CloudValue(CloudRotate(u) * 8.9 + 5.5, filter, 0.008) * detail;
    float n = (body * 0.5 + sheet * 0.2 + fiber * 0.22 + grain * 0.08) / (0.92 + 0.08 * detail);

    float threshold = 1.0 - cover;
    float edge = smoothstep(threshold - softness, threshold + softness, n);
    float inner = lerp(0.45, 1.0, saturate((fiber - 0.25) * 1.6));
    float along = lerp(0.7, 1.0, saturate(0.5 + (warpA.x * 0.8 + warpA.y * 0.6) * 1.6));
    return edge * inner * along * saturate(cover * 1.25);
}

#endif
