Shader "The Ravine/Terrain/FallenLeaves"
{
    Properties
    {
        _AutumnColor ("Autumn Color", Color) = (0.72, 0.44, 0.14, 1)
        _SeasonTintStrength ("Season Tint Strength", Range(0, 1)) = 0.7
        _FadeStart ("Fade Start", Float) = 45
        _FadeEnd ("Fade End", Float) = 85
        _AmbientGain ("Ambient Gain", Range(0, 2)) = 0.9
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
        #include "Assets/Shaders/Effects/WeatherCommon.hlsl"
        #include "Assets/Shaders/Include/IndirectLight.hlsl"
        #include "Assets/Shaders/Include/SnowLine.hlsl"

        struct FallenLeafGpu
        {
            float4 posSize;
            float4 normalYaw;
            float4 colorSeed;
        };

        StructuredBuffer<FallenLeafGpu> _FallenLeaves;
        float _WinterTint;

        CBUFFER_START(UnityPerMaterial)
            float4 _AutumnColor;
            float _SeasonTintStrength;
            float _FadeStart;
            float _FadeEnd;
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

        void ComputeFallenLeaf(uint vid, uint iid, out float3 positionWS, out float2 uv, out float4 colorSeed, out float3 normalWS)
        {
            FallenLeafGpu leaf = _FallenLeaves[iid];
            float3 n = normalize(leaf.normalYaw.xyz);
            float dist = distance(_WorldSpaceCameraPos, leaf.posSize.xyz);
            float fade = 1.0 - smoothstep(_FadeStart, max(_FadeEnd, _FadeStart + 0.1), dist);
            float size = leaf.posSize.w * fade;

            float3 refUp = abs(n.y) > 0.99 ? float3(1.0, 0.0, 0.0) : float3(0.0, 1.0, 0.0);
            float3 tangent = normalize(cross(refUp, n));
            float3 bitangent = cross(n, tangent);

            float sn, cs;
            sincos(leaf.normalYaw.w, sn, cs);
            float2 corner = QuadCorners[vid] * size;
            float2 rotated = float2(corner.x * cs - corner.y * sn, corner.x * sn + corner.y * cs);

            positionWS = leaf.posSize.xyz + tangent * rotated.x + bitangent * rotated.y;
            uv = QuadUVs[vid];
            colorSeed = leaf.colorSeed;
            normalWS = n;
        }

        float LeafShapeMask(float2 uv, float seed, out float vein)
        {
            float2 p = uv * 2.0 - 1.0;
            float y = p.y * 0.5 + 0.5;
            float width = sin(saturate(y) * 3.14159265) * (0.68 - 0.18 * y + 0.08 * sin(seed * 6.2831853 + y * 9.0));
            float shape = width - abs(p.x);
            vein = saturate(1.0 - abs(p.x) * 14.0) * 0.18;
            return shape;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            ZWrite On
            ZTest LEqual

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation float4 colorSeed : TEXCOORD2;
                nointerpolation float3 normalWS : TEXCOORD3;
                float fogFactor : TEXCOORD4;
            };

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 colorSeed;
                ComputeFallenLeaf(vid, iid, positionWS, uv, colorSeed, normalWS);

                Varyings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.positionWS = positionWS;
                o.uv = uv;
                o.colorSeed = colorSeed;
                o.normalWS = normalWS;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float vein;
                float mask = LeafShapeMask(i.uv, i.colorSeed.a, vein);
                clip(mask);

                float snow = SnowCover(i.positionWS, i.normalWS);
                clip(0.55 - snow);

                half3 albedo = i.colorSeed.rgb;
                albedo = lerp(albedo, _AutumnColor.rgb, saturate(_WinterTint * _SeasonTintStrength));
                albedo *= (1.0 - vein) * (0.9 + 0.18 * i.uv.y);

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float cloudShade = WeatherCloudShade(i.positionWS);
                float atten = mainLight.shadowAttenuation * mainLight.distanceAttenuation * cloudShade;
                half ndl = saturate(dot(i.normalWS, mainLight.direction));
                half3 ambient = IndirectLight(i.normalWS, i.positionCS) * _AmbientGain * lerp(1.0, cloudShade, 0.35);
                half3 rgb = albedo * (mainLight.color * (atten * ndl) + ambient);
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
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation float seed : TEXCOORD2;
                nointerpolation float3 normalWS : TEXCOORD3;
            };

            DepthVaryings DepthVert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 colorSeed;
                ComputeFallenLeaf(vid, iid, positionWS, uv, colorSeed, normalWS);

                DepthVaryings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.positionWS = positionWS;
                o.uv = uv;
                o.seed = colorSeed.a;
                o.normalWS = normalWS;
                return o;
            }

            half DepthFrag(DepthVaryings i) : SV_Target
            {
                float vein;
                clip(LeafShapeMask(i.uv, i.seed, vein));
                clip(0.55 - SnowCover(i.positionWS, i.normalWS));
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
                float3 positionWS : TEXCOORD0;
                float2 uv : TEXCOORD1;
                nointerpolation float seed : TEXCOORD2;
                nointerpolation float3 normalWS : TEXCOORD3;
            };

            NormalsVaryings NormalsVert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float3 positionWS, normalWS;
                float2 uv;
                float4 colorSeed;
                ComputeFallenLeaf(vid, iid, positionWS, uv, colorSeed, normalWS);

                NormalsVaryings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                o.positionWS = positionWS;
                o.uv = uv;
                o.seed = colorSeed.a;
                o.normalWS = normalWS;
                return o;
            }

            half4 NormalsFrag(NormalsVaryings i) : SV_Target
            {
                float vein;
                clip(LeafShapeMask(i.uv, i.seed, vein));
                clip(0.55 - SnowCover(i.positionWS, i.normalWS));
                return EncodeDepthNormals(i.normalWS);
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
