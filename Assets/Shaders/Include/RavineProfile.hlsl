#ifndef RAVINE_PROFILE_INCLUDED
#define RAVINE_PROFILE_INCLUDED

// x: half width of the valley, y: 1 / run of the wall, z: height of the wall, w: how far the backdrop is drawn along x.
float4 _RavineProfile;

float RavineBlend(float z)
{
    float t = saturate((abs(z) - _RavineProfile.x) * _RavineProfile.y);
    return _RavineProfile.z > 0.0 ? t : 0.0;
}

float RavineElevation(float z)
{
    return _RavineProfile.z * RavineBlend(z);
}

// Heights of the mountain range, see RavineRidge.cs. It repeats along x, the other side is half a period away.
// x: 1 / columns, y: 1 / rows, z: 1 / cell, w: metres at the full value.
Texture2D<float> _RavineRidge;
SamplerState sampler_RavineRidge;
float4 _RavineRidgeSize;

float2 RavineRidgeCell(float2 xz)
{
    float column = xz.x * _RavineRidgeSize.z * _RavineRidgeSize.x + (xz.y < 0.0 ? 0.5 : 0.0);
    return float2(frac(column) / _RavineRidgeSize.x, (abs(xz.y) - _RavineProfile.x) * _RavineRidgeSize.z);
}

// One sample, zero in the valley. For shadows and reflections.
float RavineRidgeRough(float2 xz)
{
    return _RavineRidge.SampleLevel(sampler_RavineRidge, (RavineRidgeCell(xz) + 0.5) * _RavineRidgeSize.xy, 0) * _RavineRidgeSize.w;
}

// Uniform cubic B-spline in four bilinear samples, the same surface as RavineProfile.Ridge.
float RavineRidgeHeight(float2 xz)
{
    float2 cell = RavineRidgeCell(xz);
    float2 t = frac(cell);
    float2 s = 1.0 - t;
    float2 t2 = t * t;
    float2 t3 = t2 * t;
    float2 w0 = s * s * s / 6.0;
    float2 w1 = (3.0 * t3 - 6.0 * t2 + 4.0) / 6.0;
    float2 w3 = t3 / 6.0;
    float2 low = w0 + w1;
    float2 a = (cell - t - 0.5 + w1 / low) * _RavineRidgeSize.xy;
    float2 b = (cell - t + 1.5 + w3 / (1.0 - low)) * _RavineRidgeSize.xy;
    float front = lerp(_RavineRidge.SampleLevel(sampler_RavineRidge, float2(b.x, a.y), 0),
        _RavineRidge.SampleLevel(sampler_RavineRidge, a, 0), low.x);
    float back = lerp(_RavineRidge.SampleLevel(sampler_RavineRidge, b, 0),
        _RavineRidge.SampleLevel(sampler_RavineRidge, float2(a.x, b.y), 0), low.x);
    return lerp(back, front, low.y) * _RavineRidgeSize.w;
}

// Ground under the relief, as RavineProfile.Surface.
float RavineSurface(float2 xz)
{
    float t = RavineBlend(xz.y);
    return t > 0.0 && t < 1.0 ? RavineRidgeHeight(xz) : _RavineProfile.z * t;
}

// How much a ray that goes up from the valley is hidden by the mountain range, and the way to it. Shaders that cannot see
// the backdrop use it (the water), so it must follow any change of its shape. The ends and the top are soft: the drawn mesh ends abruptly.
float RavineRayCover(float3 originWS, float3 dirWS, out float travel)
{
    static const float Places[5] = { 0.12, 0.28, 0.44, 0.58, 0.68 };

    float side = dirWS.z < 0.0 ? -1.0 : 1.0;
    float foot = _RavineProfile.x - originWS.z * side;
    float rcpZ = 1.0 / max(abs(dirWS.z), 1e-4);
    travel = max(foot, 0.0) * rcpZ;
    if (_RavineProfile.z <= 0.0 || foot <= 0.0) return 0.0;

    float cover = 0.0;
    float sum = 0.0;
    float way = 0.0;
    [unroll]
    for (int i = 0; i < 5; i++)
    {
        float distance = (foot + Places[i] / max(_RavineProfile.y, 1e-6)) * rcpZ;
        float3 at = originWS + dirWS * distance;
        float over = (at.y - RavineRidgeRough(at.xz)) / (0.2 * _RavineProfile.z);
        float hidden = 1.0 - smoothstep(-0.5, 0.5, over);
        cover = max(cover, hidden);
        sum += hidden;
        way += hidden * distance;
    }
    if (sum > 0.0) travel = way / sum;

    float ends = 1.0 - smoothstep(0.5, 1.0, abs(dirWS.x) * travel / max(_RavineProfile.w, 1.0));
    return cover * ends;
}

#endif
