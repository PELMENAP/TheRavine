Shader "The Ravine/Objects/Remains"
{
    Properties
    {
        _BaseMap ("Bark or Foliage", 2D) = "white" {}
        _BaseColor ("Color", Color) = (1, 1, 1, 1)
        [Toggle(_NORMALMAP)] _UseNormalMap ("Use Normal Map", Float) = 0
        [NoScaleOffset] [Normal] _BumpMap ("Bark Normals", 2D) = "bump" {}
        [Toggle(_ITEM_SURFACES)] _ItemSurfaces ("Item Vertex Colors", Float) = 0
        [NoScaleOffset] [Normal] _StoneNormal ("Stone Normals", 2D) = "bump" {}
        _BumpScale ("Normal Strength", Range(0, 2)) = 1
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
            float _UseNormalMap;
            float _ItemSurfaces;
            float _BumpScale;
            float _Gloss;
            float _Translucency;
            float _AlphaClip;
            float _Cutoff;
            float _Cull;
        CBUFFER_END

        TEXTURE2D(_BaseMap); SAMPLER(sampler_BaseMap);
        TEXTURE2D(_BumpMap); SAMPLER(sampler_BumpMap);
        TEXTURE2D(_StoneNormal); SAMPLER(sampler_StoneNormal);

        // Vertex colour: rgb tint, a weight of the bark texture.
        // On items, alpha stores gloss up to 0.25, 0.5 selects stone and 1 selects wood.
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

        // The meshes have no tangents: the axes of the texture on the surface come from the screen derivatives.
        float3 BarkNormal(float3 normalWS, float3 positionWS, float3 uvWeight)
        {
            #if defined(_NORMALMAP) || defined(_ITEM_SURFACES)
            float3 positionDx = ddx(positionWS);
            float3 positionDy = ddy(positionWS);
            float2 uvDx = ddx(uvWeight.xy);
            float2 uvDy = ddy(uvWeight.xy);
            #if defined(_ITEM_SURFACES)
            if (uvWeight.z <= 0.25) return normalWS;
            half4 packedNormal = uvWeight.z < 0.75
                ? SAMPLE_TEXTURE2D_GRAD(_StoneNormal, sampler_StoneNormal, uvWeight.xy, uvDx, uvDy)
                : SAMPLE_TEXTURE2D_GRAD(_BumpMap, sampler_BumpMap, uvWeight.xy, uvDx, uvDy);
            float3 normalTS = UnpackNormalScale(packedNormal, _BumpScale);
            #else
            float3 normalTS = UnpackNormalScale(SAMPLE_TEXTURE2D(_BumpMap, sampler_BumpMap, uvWeight.xy), _BumpScale * uvWeight.z);
            #endif
            float3 acrossX = cross(positionDy, normalWS);
            float3 acrossY = cross(normalWS, positionDx);
            float3 tangentWS = acrossX * uvDx.x + acrossY * uvDy.x;
            float3 bitangentWS = acrossX * uvDx.y + acrossY * uvDy.y;
            float scale = sign(dot(positionDx, acrossX)) * rsqrt(max(max(dot(tangentWS, tangentWS), dot(bitangentWS, bitangentWS)), 1e-20));
            return normalize(normalWS * normalTS.z + (tangentWS * normalTS.x + bitangentWS * normalTS.y) * scale);
            #else
            return normalWS;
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
            #pragma shader_feature_local_fragment _ _NORMALMAP _ITEM_SURFACES
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _ADDITIONAL_LIGHT_SHADOWS
            #pragma multi_compile_fragment _ _SCREEN_SPACE_OCCLUSION
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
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
                #if defined(_ITEM_SURFACES)
                float3 albedo = input.color.rgb * _BaseColor.rgb;
                float gloss = input.color.a <= 0.25 ? input.color.a : 0.0;
                #else
                float3 bark = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, input.uvFog.xy).rgb;
                float3 albedo = input.color.rgb * lerp(float3(1.0, 1.0, 1.0), bark, input.color.a) * _BaseColor.rgb;
                float gloss = _Gloss;
                #endif
                float3 normalWS = BarkNormal(normalize(input.normalWS), input.positionWS, float3(input.uvFog.xy, input.color.a));
                float3 color = FarLighting(albedo, input.positionWS, normalWS, input.positionCS, _Translucency);

                Light mainLight = GetMainLight(TransformWorldToShadowCoord(input.positionWS));
                float3 halfway = normalize(mainLight.direction + GetWorldSpaceNormalizeViewDir(input.positionWS));
                color += mainLight.color * (mainLight.shadowAttenuation * gloss * pow(saturate(dot(normalWS, halfway)), 40.0));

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
                output.positionCS = TransformWorldToHClip(TransformObjectToWorld(input.positionOS.xyz));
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
            #pragma shader_feature_local_fragment _ _NORMALMAP _ITEM_SURFACES
            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT
            #include "Assets/Shaders/Include/DepthNormals.hlsl"

            struct NormalsVaryings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float3 cut : TEXCOORD1;
                float3 positionWS : TEXCOORD2;
            };

            NormalsVaryings DepthNormalsVert(Attributes input)
            {
                NormalsVaryings output;
                output.positionWS = TransformObjectToWorld(input.positionOS.xyz);
                output.positionCS = TransformWorldToHClip(output.positionWS);
                output.normalWS = TransformObjectToWorldNormal(input.normalOS);
                output.cut = CutData(input);
                return output;
            }

            half4 DepthNormalsFrag(NormalsVaryings input) : SV_Target
            {
                Cut(input.cut);
                return EncodeDepthNormals(BarkNormal(normalize(input.normalWS), input.positionWS, input.cut));
            }
            ENDHLSL
        }
    }

    Fallback "Hidden/Universal Render Pipeline/FallbackError"
}
