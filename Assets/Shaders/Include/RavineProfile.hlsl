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

// How much a ray that goes up from the valley is hidden by the wall, and the way to it. Shaders that cannot see the backdrop
// use it (the water), so it must follow any change of its shape. The ends and the top are soft: the drawn mesh ends abruptly.
float RavineRayCover(float3 originWS, float3 dirWS, out float travel)
{
    float side = dirWS.z < 0.0 ? -1.0 : 1.0;
    float run = _RavineProfile.x + 0.5 / max(_RavineProfile.y, 1e-6) - originWS.z * side;
    travel = max(run, 0.0) / max(abs(dirWS.z), 1e-4);
    if (_RavineProfile.z <= 0.0 || run <= 0.0 || RavineBlend(originWS.z) > 0.0) return 0.0;

    float top = 1.0 - smoothstep(0.6, 1.0, (originWS.y + dirWS.y * travel) / _RavineProfile.z);
    float ends = 1.0 - smoothstep(0.5, 1.0, abs(dirWS.x) * travel / max(_RavineProfile.w, 1.0));
    return top * ends;
}

#endif
