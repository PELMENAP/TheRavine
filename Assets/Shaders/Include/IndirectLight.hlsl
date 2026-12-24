#ifndef RAVINE_INDIRECT_LIGHT_INCLUDED
#define RAVINE_INDIRECT_LIGHT_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// Indirect light of an opaque surface. The lit pass needs #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE.
// Surface Cache GI already applied the normal of the DepthNormals pass. It leaves exact zero outside its volume
// and where it has no patch yet: the ambient probe lights those.
float3 IndirectLightOr(float3 ambient, float4 positionCS)
{
#if defined(_SCREEN_SPACE_IRRADIANCE)
    float3 irradiance = LOAD_TEXTURE2D_X(_ScreenSpaceIrradiance, positionCS.xy).rgb;
    return any(irradiance > 0.0) ? irradiance : ambient;
#else
    return ambient;
#endif
}

float3 IndirectLight(float3 normalWS, float4 positionCS)
{
    return IndirectLightOr(SampleSH(normalWS), positionCS);
}

#endif
