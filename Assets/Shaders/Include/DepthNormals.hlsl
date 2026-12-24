#ifndef RAVINE_DEPTH_NORMALS_INCLUDED
#define RAVINE_DEPTH_NORMALS_INCLUDED

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

// Output of a DepthNormals pass. The pass needs the vertex function and the clip of ForwardLit:
// with depth priming a pixel whose depth differs between the two passes is not drawn.
half4 EncodeDepthNormals(float3 normalWS)
{
#if defined(_GBUFFER_NORMALS_OCT)
    float2 octNormalWS = PackNormalOctQuadEncode(normalize(normalWS));
    return half4(PackFloat2To888(saturate(octNormalWS * 0.5 + 0.5)), 0.0);
#else
    return half4(NormalizeNormalPerPixel(normalWS), 0.0);
#endif
}

#endif
