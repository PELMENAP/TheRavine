Shader "The Ravine/Terrain/RavineBackdrop"
{
    Properties
    {
        [Header(Ground)]
        _TexScale ("Biome Texture Scale", Float) = 0.1
        _BackdropClimate ("Valley Climate (temperature, moisture)", Vector) = (0.5, 0.5, 0, 0)
        _PlateauCooling ("Plateau Cooling", Range(0, 1)) = 0.35

        [Header(Rock)]
        _RockTex ("Rock", 2D) = "gray" {}
        _RockColor ("Rock Tint", Color) = (1, 1, 1, 1)
        _RockScale ("Rock Scale", Float) = 0.08
        _RockSlopeMin ("Rock Slope Min", Range(0, 1)) = 0.25
        _RockSlopeMax ("Rock Slope Max", Range(0, 1)) = 0.45

        [Header(Silhouette)]
        _NoiseScale ("Noise Scale", Float) = 0.002
        _NoiseHeight ("Noise Height", Float) = 120
        _ValleyNoise ("Valley Floor Noise", Range(0, 1)) = 0

        [Header(Night)]
        _NightAmbient ("Night Ambient", Range(0, 1)) = 0.03
        _NightHaze ("Night Haze", Range(0, 1)) = 0.02

        [Header(Distance)]
        _PullStart ("Pull Start (fraction of far plane)", Range(0.5, 0.99)) = 0.9
        _PullLimit ("Pull Limit (fraction of far plane)", Range(0.5, 0.999)) = 0.98
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Opaque"
            "Queue" = "Transparent-1"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Back

        HLSLINCLUDE
        #pragma target 4.5
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Include/BiomeCommon.hlsl"
        #include "Assets/Shaders/Include/RavineProfile.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _TexScale;
            float4 _BackdropClimate;
            float _PlateauCooling;
            float _RockScale;
            float _RockSlopeMin;
            float _RockSlopeMax;
            float4 _RockColor;
            float _NoiseScale;
            float _NoiseHeight;
            float _ValleyNoise;
            float _NightAmbient;
            float _NightHaze;
            float _PullStart;
            float _PullLimit;
        CBUFFER_END

        float _BackdropSide;
        float _WorldNightBlend;
        float _BackdropHaze;

        TEXTURE2D_ARRAY(_BiomeAlbedo); SAMPLER(sampler_BiomeAlbedo);
        TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);

        struct BackdropAttributes
        {
            float4 positionOS : POSITION;
        };

        float BackdropHeight(float2 xz)
        {
            float2 p = xz * _NoiseScale;
            float n = TerrainValueNoise(p) * 0.65 + TerrainValueNoise(p * 2.9) * 0.35;
            return RavineElevation(xz.y) + n * _NoiseHeight * lerp(_ValleyNoise, 1.0, RavineBlend(xz.y));
        }

        void BackdropVertex(BackdropAttributes input, out float3 groundWS, out float3 normalWS, out float3 drawnWS, out float trueDistance)
        {
            float3 p = TransformObjectToWorld(float3(input.positionOS.x, 0.0, input.positionOS.z * _BackdropSide));
            float h = BackdropHeight(p.xz);
            float hx = BackdropHeight(p.xz + float2(1.0, 0.0));
            float hz = BackdropHeight(p.xz + float2(0.0, 1.0));
            p.y = h;
            groundWS = p;
            normalWS = normalize(float3(h - hx, 1.0, h - hz));

            float3 toVertex = p - _WorldSpaceCameraPos;
            trueDistance = length(toVertex);
            float farPlane = _ProjectionParams.z;
            float start = farPlane * _PullStart;
            float limit = farPlane * max(_PullLimit, _PullStart);
            float pulled = trueDistance <= start
                ? trueDistance
                : start + (limit - start) * (1.0 - exp(-(trueDistance - start) / farPlane));
            drawnWS = _WorldSpaceCameraPos + toVertex * (pulled / max(trueDistance, 1e-4));
        }

        float4 BackdropPositionCS(float3 drawnWS)
        {
            float4 positionCS = TransformWorldToHClip(drawnWS);
            float farDepth = positionCS.w * UNITY_RAW_FAR_CLIP_VALUE;
            positionCS.z = farDepth + (positionCS.z - farDepth) * (1.0 / 4096.0);
            return positionCS;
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

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 groundWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float trueDistance : TEXCOORD2;
            };

            Varyings vert(BackdropAttributes input)
            {
                Varyings output;
                float3 drawnWS;
                BackdropVertex(input, output.groundWS, output.normalWS, drawnWS, output.trueDistance);
                output.positionCS = BackdropPositionCS(drawnWS);
                return output;
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 rockPosition = input.groundWS * _RockScale;
                float3 rockDx = ddx(rockPosition);
                float3 rockDy = ddy(rockPosition);

                float3 normalWS = normalize(input.normalWS);
                float blend = RavineBlend(input.groundWS.z);

                float2 climate = _BackdropClimate.xy;
                climate.x -= _PlateauCooling * blend;
                BiomeBlend biome = BiomeTop2(climate);
                float3 albedo = SAMPLE_TEXTURE2D_ARRAY(_BiomeAlbedo, sampler_BiomeAlbedo, input.groundWS.xz * _TexScale, biome.layerA).rgb;
                albedo *= _BiomeTint[biome.indexA].rgb * biome.weightA + _BiomeTint[biome.indexB].rgb * biome.weightB;

                float rockMask = smoothstep(_RockSlopeMin, _RockSlopeMax, 1.0 - saturate(normalWS.y));
                UNITY_BRANCH
                if (rockMask > 0.001)
                {
                    bool xSide = abs(normalWS.x) > abs(normalWS.z);
                    float2 uv = xSide ? rockPosition.zy : rockPosition.xy;
                    float2 dx = xSide ? rockDx.zy : rockDx.xy;
                    float2 dy = xSide ? rockDy.zy : rockDy.xy;
                    float3 rock = SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), uv, dx, dy) * _RockColor.rgb;
                    albedo = lerp(albedo, rock, rockMask);
                }

                Light mainLight = GetMainLight();
                float day = 1.0 - saturate(_WorldNightBlend);
                float3 lighting = mainLight.color * saturate(dot(normalWS, mainLight.direction)) * day
                    + SampleSH(normalWS) * lerp(_NightAmbient, 1.0, day * day);
                float3 color = albedo * lighting;

                float haze = 1.0 - exp(-_BackdropHaze * input.trueDistance);
                color = lerp(color, unity_FogColor.rgb * lerp(_NightHaze, 1.0, day * day), haze);
                return half4(color, 1.0);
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
            };

            DepthVaryings DepthVert(BackdropAttributes input)
            {
                DepthVaryings output;
                float3 groundWS, normalWS, drawnWS;
                float trueDistance;
                BackdropVertex(input, groundWS, normalWS, drawnWS, trueDistance);
                output.positionCS = BackdropPositionCS(drawnWS);
                return output;
            }

            half DepthFrag(DepthVaryings input) : SV_Target
            {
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
            };

            NormalsVaryings DepthNormalsVert(BackdropAttributes input)
            {
                NormalsVaryings output;
                float3 groundWS, drawnWS;
                float trueDistance;
                BackdropVertex(input, groundWS, output.normalWS, drawnWS, trueDistance);
                output.positionCS = BackdropPositionCS(drawnWS);
                return output;
            }

            half4 DepthNormalsFrag(NormalsVaryings input) : SV_Target
            {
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

    Fallback Off
}
