Shader "The Ravine/Objects/Remains"
{
    Properties
    {
        _BaseMap ("Bark or Foliage", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        _Gloss ("Wet Gloss", Range(0, 1)) = 0
        _Translucency ("Translucency", Range(0, 1)) = 0
        [Toggle(_ALPHATEST_ON)] _AlphaClip ("Cut By Texture Alpha", Float) = 0
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.4
        [Enum(UnityEngine.Rendering.CullMode)] _Cull ("Cull", Float) = 2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Geometry"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull [_Cull]

        HLSLINCLUDE
        #pragma target 4.5
        #pragma shader_feature_local_fragment _ALPHATEST_ON
        #include "Assets/Shaders/Objects/FarObjectCommon.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float _Gloss;
            float _Translucency;
            float _AlphaClip;
            float _Cutoff;
            float _Cull;
        CBUFFER_END

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);

        // Vertex colour: rgb tint, a weight of the bark texture.
        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            float4 color : COLOR;
        };

        // The texture cuts only where it is used: x, y are the texture place, z its weight.
        void Cut(float3 uvWeight)
        {
            #if defined(_ALPHATEST_ON)
            clip(lerp(1.0, SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, uvWeight.xy).a, uvWeight.z) - _Cutoff);
            #endif
        }

        float3 CutData(Attributes input)
        {
            return float3(TRANSFORM_TEX(input.uv, _BaseMap), input.color.a);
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
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fog

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 uvFog : TEXCOORD2;
                float4 color : COLOR;
            };

            Varyings vert(Attributes input)
            {
                Varyings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.uvFog = float3(TRANSFORM_TEX(input.uv, _BaseMap), ComputeFogFactor(output.positionCS.z));
                output.color = input.color;
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                Cut(float3(input.uvFog.xy, input.color.a));
                float3 bark = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uvFog.xy).rgb;
                float3 albedo = input.color.rgb * lerp(float3(1.0, 1.0, 1.0), bark, input.color.a) * _BaseColor.rgb;
                float3 normalWS = normalize(input.normalWS);
                float3 color = FarLighting(albedo, input.positionWS, normalWS, input.positionCS, _Translucency);

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                float3 halfway = normalize(mainLight.direction + GetWorldSpaceNormalizeViewDir(input.positionWS));
                color += mainLight.color * (mainLight.shadowAttenuation * _Gloss * pow(saturate(dot(normalWS, halfway)), 40.0));

                return half4(MixFog(color, input.uvFog.z), 1.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "ShadowCaster"
            Tags { "LightMode" = "ShadowCaster" }

            ZWrite On
            ZTest LEqual
            ColorMask 0

            HLSLPROGRAM
            #pragma vertex ShadowVert
            #pragma fragment ShadowFrag
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW

            struct ShadowVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 cut : TEXCOORD0;
            };

            ShadowVaryings ShadowVert(Attributes input)
            {
                ShadowVaryings output;
                output.positionCS = FarShadowPositionCS(TransformObjectToWorld(input.positionOS.xyz), TransformObjectToWorldNormal(input.normalOS));
                output.cut = CutData(input);
                return output;
            }

            half4 ShadowFrag(ShadowVaryings input) : SV_Target
            {
                Cut(input.cut);
                return 0;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }

            ZWrite On
            ColorMask R

            HLSLPROGRAM
            #pragma vertex DepthVert
            #pragma fragment DepthFrag

            struct DepthVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 cut : TEXCOORD0;
            };

            DepthVaryings DepthVert(Attributes input)
            {
                DepthVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.cut = CutData(input);
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
                Cut(input.cut);
                return input.positionCS.z;
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On

            HLSLPROGRAM
            #pragma vertex DepthNormalsVert
            #pragma fragment DepthNormalsFrag
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            struct NormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 cut : TEXCOORD1;
            };

            NormalsVaryings DepthNormalsVert(Attributes input)
            {
                NormalsVaryings output;
                output.positionCS = TransformObjectToHClip(input.positionOS.xyz);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.cut = CutData(input);
                return output;
            }

            half4 DepthNormalsFrag(NormalsVaryings input) : SV_Target
            {
                Cut(input.cut);
                float3 normalWS = normalize(input.normalWS);
                #if defined(_GBUFFER_NORMALS_OCT)
                float2 octNormalWS = PackNormalOctQuadEncode(normalWS);
                float2 remapped = saturate(octNormalWS * 0.5 + 0.5);
                return half4(PackFloat2To888(remapped), 0.0);
                #else
                return half4(NormalizeNormalPerPixel(normalWS), 0.0);
                #endif
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
