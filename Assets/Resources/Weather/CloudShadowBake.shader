Shader "Hidden/The Ravine/Weather/Cloud Shadow Bake"
{
    Properties
    {
        _BakeRect ("Rect", Vector) = (0, 0, 1, 0)
    }

    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }

        Pass
        {
            Name "Bake"
            ZTest Always
            ZWrite Off
            Cull Off
            Blend One One
            BlendOp Max

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Assets/Shaders/Effects/WeatherCommon.hlsl"
            #include "Assets/Shaders/Effects/CloudMesh.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _BakeRect;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 density : TEXCOORD0;
            };

            // The footprints of the lowest layer and of the storm clouds, seen from above.
            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                CloudInstance cloud = _CloudInstances[iid];
                float3 cloudBase = CloudBase(cloud);
                float scale = CloudEdgeScale(cloudBase);

                Varyings o = (Varyings)0;
                o.positionCS = WeatherCulled();
                if (cloudBase.y > _CloudLowTop || scale <= 0.001) return o;

                float3 positionWS, normalWS;
                float depth;
                CloudTransform(vid, cloud, scale, positionWS, normalWS, depth);

                float2 uv = (positionWS.xz - _BakeRect.xy) / _BakeRect.z;
                o.positionCS = float4(uv * 2.0 - 1.0, 0.5, 1.0);
                #if UNITY_UV_STARTS_AT_TOP
                    o.positionCS.y = -o.positionCS.y;
                #endif
                o.density = float2(abs(normalWS.y), cloud.shape.w < 0.0 ? 0.85 : 1.0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                return half4(smoothstep(0.0, 0.6, i.density.x) * i.density.y, 0.0, 0.0, 1.0);
            }
            ENDHLSL
        }
    }
}
