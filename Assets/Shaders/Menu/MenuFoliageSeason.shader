Shader "The Ravine/Menu/FoliageSeason"
{
    Properties
    {
        _BaseMap ("Base Map", 2D) = "white" {}
        _BaseColor ("Base Color", Color) = (1, 1, 1, 1)
        _SeasonPrimary ("Season Primary Tint", Color) = (0.32, 0.48, 0.20, 1)
        _SeasonSecondary ("Season Secondary Tint", Color) = (0.50, 0.58, 0.24, 1)
        _FrostColor ("Frost Color", Color) = (0.82, 0.86, 0.91, 1)
        _Cutoff ("Alpha Cutoff", Range(0, 1)) = 0.42
        _AlphaClip ("Enable Alpha Clip", Float) = 0
        _LeafDensity ("Leaf Density (Winter Bare Control)", Range(0, 1)) = 1
        _FrostAmount ("Frost Amount", Range(0, 1)) = 0
        _WetnessAmount ("Shore Wetness", Range(0, 1)) = 0.2
        _Smoothness ("Smoothness", Range(0, 1)) = 0.18
        _WindStrength ("Wind Strength", Range(0, 2)) = 0.35
        _WindSpeed ("Wind Speed", Float) = 1.25
        _WindDir ("Wind Direction (xz)", Vector) = (0.86, 0.51, 0, 0)
        _MenuTime ("Menu Time", Float) = 0
        _Translucency ("Backlit Translucency", Range(0, 1)) = 0.25
        _Cull ("Cull Mode", Float) = 2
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
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

        TEXTURE2D(_BaseMap);
        SAMPLER(sampler_BaseMap);

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseMap_ST;
            float4 _BaseColor;
            float4 _SeasonPrimary;
            float4 _SeasonSecondary;
            float4 _FrostColor;
            float4 _WindDir;
            float _Cutoff;
            float _AlphaClip;
            float _LeafDensity;
            float _FrostAmount;
            float _WetnessAmount;
            float _Smoothness;
            float _WindStrength;
            float _WindSpeed;
            float _MenuTime;
            float _Translucency;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS : NORMAL;
            float2 uv : TEXCOORD0;
            float2 lightmapUV : TEXCOORD1;
            float4 color : COLOR; // r = frost/moss weight, g = season tint mask, b = leaf-bare mask (1 = sheds in winter), a = sway weight
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };

        float3 ApplyMenuWind(float3 positionOS, float swayWeight, float3 worldOrigin)
        {
            if (_WindStrength <= 1e-4 || swayWeight <= 1e-4) return positionOS;
            float phase = dot(worldOrigin.xz, float2(0.31, 0.27)) + dot(positionOS.xz, float2(1.4, 1.1));
            float gust = sin(_MenuTime * _WindSpeed + phase) * 0.65 + sin(_MenuTime * (_WindSpeed * 1.93) + phase * 1.7) * 0.35;
            float2 dir = normalize(_WindDir.xy + float2(1e-4, 0.0));
            float amp = gust * _WindStrength * swayWeight * 0.14;
            positionOS.xz += dir * amp;
            positionOS.y -= abs(amp) * 0.12;
            return positionOS;
        }

        float3 _LightDirection;
        float3 _LightPosition;

        float3 WindPositionWS(Attributes v)
        {
            float3 originWS = TransformObjectToWorld(float3(0, 0, 0));
            return TransformObjectToWorld(ApplyMenuWind(v.positionOS.xyz, v.color.a, originWS));
        }

        void ClipLeaves(half alpha, float shedMask)
        {
            if (_AlphaClip > 0.5)
                clip(alpha * lerp(1.0, _LeafDensity, shedMask) - _Cutoff);
        }


        struct DepthVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float shedMask : TEXCOORD1;
            float3 normalWS : TEXCOORD2;
        };

        DepthVaryings menuDepth(Attributes v, bool shadow)
        {
            DepthVaryings o;
            UNITY_SETUP_INSTANCE_ID(v);
            float3 posWS = WindPositionWS(v);
            float3 normalWS = TransformObjectToWorldNormal(v.normalOS);
            o.normalWS = normalWS;
            if (shadow)
            {
                #if defined(_CASTING_PUNCTUAL_LIGHT_SHADOW)
                    float3 lightDir = normalize(_LightPosition - posWS);
                #else
                    float3 lightDir = _LightDirection;
                #endif
                posWS = ApplyShadowBias(posWS, normalWS, lightDir);
            }
            o.positionCS = TransformWorldToHClip(posWS);
            o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
            o.shedMask = v.color.b;
            return o;
        }

        float depthFrag(DepthVaryings i) : SV_Target
        {
            ClipLeaves(SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv).a * _BaseColor.a, i.shedMask);
            return i.positionCS.z;
        }

        DepthVaryings vertDepth(Attributes v) { return menuDepth(v, false); }
        DepthVaryings vertShadow(Attributes v) { return menuDepth(v, true); }
        half4 normalFrag(DepthVaryings i) : SV_Target
        {
            depthFrag(i);
            return half4(normalize(i.normalWS), 0);
        }
        ENDHLSL

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vertDepth
            #pragma fragment depthFrag
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vertDepth
            #pragma fragment normalFrag
            #pragma multi_compile_instancing
            ENDHLSL
        }

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ LIGHTMAP_ON
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma target 3.0

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 color : TEXCOORD3;
                float fogFactor : TEXCOORD4;
                DECLARE_LIGHTMAP_OR_SH(lightmapUV, vertexSH, 5);
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);

                float3 posWS = WindPositionWS(v);
                o.positionWS = posWS;
                o.positionCS = TransformWorldToHClip(posWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uv = TRANSFORM_TEX(v.uv, _BaseMap);
                o.color = v.color;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                OUTPUT_LIGHTMAP_UV(v.lightmapUV, unity_LightmapST, o.lightmapUV);
                OUTPUT_SH(o.normalWS, o.vertexSH);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                half4 tex = SAMPLE_TEXTURE2D(_BaseMap, sampler_BaseMap, i.uv) * _BaseColor;

                ClipLeaves(tex.a, i.color.b);

                float3 seasonTint = lerp(_SeasonPrimary.rgb, _SeasonSecondary.rgb, i.color.g);
                float3 albedo = lerp(tex.rgb, tex.rgb * seasonTint, saturate(i.color.g + i.color.b * 0.5));

                float upMask = saturate(i.normalWS.y * 1.25 - 0.15);
                float frost = saturate(_FrostAmount * (0.35 + 0.65 * upMask) * max(i.color.r, upMask * 0.65));
                albedo = lerp(albedo, _FrostColor.rgb, frost * 0.78);

                float wetDarken = lerp(1.0, 0.72, saturate(_WetnessAmount * (1.0 - upMask * 0.5) * i.color.r));
                albedo *= wetDarken;

                float4 shadowCoord = TransformWorldToShadowCoord(i.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float3 n = normalize(i.normalWS);
                float ndl = saturate(dot(n, mainLight.direction));
                float atten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;

                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);
                float backlit = pow(saturate(dot(viewDir, -mainLight.direction)), 2.5) * _Translucency * i.color.b;

                float3 gi = SAMPLE_GI(i.lightmapUV, i.vertexSH, n);
                float3 lit = albedo * (gi + mainLight.color * (ndl * atten + backlit * atten));

                lit = MixFog(lit, i.fogFactor);
                return half4(lit, 1.0);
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
            #pragma multi_compile_vertex _ _CASTING_PUNCTUAL_LIGHT_SHADOW
            #pragma vertex vertShadow
            #pragma fragment depthFrag
            #pragma multi_compile_instancing
            #pragma target 3.0

            ENDHLSL
        }
    }
    Fallback Off
}
