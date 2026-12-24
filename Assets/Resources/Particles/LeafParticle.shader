Shader "The Ravine/Particles/LeafParticle"
{
    Properties
    {
        _BaseMap ("Texture", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (0.67627156, 0.6830191, 0.33442098, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.247
        _SeasonTintStrength ("Season Tint Strength", Range(0, 1)) = 0.65
        _AutumnColor ("Autumn Color", Color) = (0.85, 0.62, 0.18, 1)
        _WindTiltStrength ("Wind Tilt Strength", Range(0, 1)) = 0.18
        _AmbientGain ("Ambient Gain", Range(0, 2)) = 0.85
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "TransparentCutout"
            "Queue" = "AlphaTest"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Cull Off

        HLSLINCLUDE
        #pragma target 4.5

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Include/IndirectLight.hlsl"

        struct ParticleGpuData
        {
            float4 posSize;
            float4 color;
            float4 rotAgeSeed;
        };

        StructuredBuffer<ParticleGpuData> _Particles;
        float4 _ParticleWind;
        float _WinterTint;

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _Cutoff;
            float _SeasonTintStrength;
            float4 _AutumnColor;
            float _WindTiltStrength;
            float _AmbientGain;
        CBUFFER_END

        static const float2 QuadCorners[6] =
        {
            float2(-0.5, -0.5), float2(0.5, -0.5), float2(0.5, 0.5),
            float2(-0.5, -0.5), float2(0.5, 0.5), float2(-0.5, 0.5)
        };

        static const float2 QuadUVs[6] =
        {
            float2(0.0, 0.0), float2(1.0, 0.0), float2(1.0, 1.0),
            float2(0.0, 0.0), float2(1.0, 1.0), float2(0.0, 1.0)
        };

        void ComputeLeafVertex(uint vid, uint iid, out float3 positionWS, out float2 uv, out float4 color, out float3 normalWS)
        {
            ParticleGpuData p = _Particles[iid];
            float2 corner = QuadCorners[vid] * p.posSize.w;

            float sn, cs;
            sincos(p.rotAgeSeed.x, sn, cs);
            float2 rotated = float2(corner.x * cs - corner.y * sn, corner.x * sn + corner.y * cs);

            // Camera-facing basis with subtle tilt toward the live wind direction.
            float3 camRight = UNITY_MATRIX_V[0].xyz;
            float3 camUp = UNITY_MATRIX_V[1].xyz;
            float3 camForward = -UNITY_MATRIX_V[2].xyz;

            float windSpeed = length(_ParticleWind.xy);
            float tilt = saturate(windSpeed * _WindTiltStrength);
            float3 windDirWS = windSpeed > 1e-4
                ? float3(_ParticleWind.x / windSpeed, 0.0, _ParticleWind.y / windSpeed)
                : float3(0.0, 0.0, 0.0);

            float flutter = sin(p.rotAgeSeed.x * 2.0 + p.rotAgeSeed.z * 6.2831853) * 0.25;
            float3 leafRight = normalize(camRight + windDirWS * (tilt * 0.35));
            float3 leafUp = normalize(camUp - windDirWS * (tilt * 0.5 + flutter * 0.15));
            positionWS = p.posSize.xyz + leafRight * rotated.x + leafUp * rotated.y;
            uv = QuadUVs[vid];
            color = p.color;
            normalWS = normalize(lerp(-camForward, float3(0.0, 1.0, 0.0), 0.35));
        }
        ENDHLSL

        Pass
        {
            Name "LeafParticles"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 color : TEXCOORD1;
                nointerpolation float3 normalWS : TEXCOORD2;
                float fogFactor : TEXCOORD3;
            };

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 color;
                ComputeLeafVertex(vid, iid, positionWS, uv, color, normalWS);

                Varyings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = uv;
                o.color = color;
                o.normalWS = normalWS;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv);
                half alpha = tex.a * _BaseColor.a * i.color.a;
                clip(alpha - _Cutoff);

                half3 baseRgb = tex.rgb * _BaseColor.rgb * i.color.rgb;
                half tint = saturate(_WinterTint * _SeasonTintStrength);
                baseRgb = lerp(baseRgb, tex.rgb * _AutumnColor.rgb, tint);

                Light mainLight = GetMainLight();
                half ndl = saturate(dot(i.normalWS, mainLight.direction) * 0.5 + 0.5);
                half3 ambient = IndirectLight(i.normalWS, i.positionCS) * _AmbientGain;
                half3 rgb = baseRgb * (mainLight.color * ndl + ambient);
                rgb = MixFog(rgb, i.fogFactor);
                return half4(rgb, 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ZTest LEqual
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float alphaMul : TEXCOORD1;
            };

            DepthVaryings DepthVert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 color;
                ComputeLeafVertex(vid, iid, positionWS, uv, color, normalWS);

                DepthVaryings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = uv;
                o.alphaMul = _BaseColor.a * color.a;
                return o;
            }

            half DepthFrag(DepthVaryings i) : SV_Target
            {
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * i.alphaMul;
                clip(alpha - _Cutoff);
                return i.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex NormalsVert
            #pragma fragment NormalsFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Shaders/Include/DepthNormals.hlsl"

            struct NormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float alphaMul : TEXCOORD1;
                nointerpolation float3 normalWS : TEXCOORD2;
            };

            NormalsVaryings NormalsVert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 color;
                ComputeLeafVertex(vid, iid, positionWS, uv, color, normalWS);

                NormalsVaryings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.uv = uv;
                o.alphaMul = _BaseColor.a * color.a;
                o.normalWS = normalWS;
                return o;
            }

            half4 NormalsFrag(NormalsVaryings i) : SV_Target
            {
                half alpha = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * i.alphaMul;
                clip(alpha - _Cutoff);
                return EncodeDepthNormals(i.normalWS);
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
