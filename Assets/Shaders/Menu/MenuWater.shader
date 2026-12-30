Shader "The Ravine/Menu/Water"
{
    Properties
    {
        [NoScaleOffset] _ReflectionTex ("Captured Landscape", 2D) = "gray" {}
        [NoScaleOffset] _WaterMask ("Visible Water", 2D) = "black" {}
        _PlateTint ("Plate Tint", Color) = (1,1,1,1)
        _PlateExposure ("Plate Exposure", Float) = 1
        _PlateSaturation ("Plate Saturation", Float) = 1
        _HasReflectionTex ("Has Reflection Plate", Float) = 0
        _CropScaleOffset ("Crop Scale (xy) Offset (zw)", Vector) = (1, 1, 0, 0)

        _ShallowColor ("Shallow Color", Color) = (0.24, 0.38, 0.40, 1)
        _DeepColor ("Deep Color", Color) = (0.06, 0.15, 0.22, 1)
        _SkyTint ("Sky Fallback Tint", Color) = (0.58, 0.69, 0.78, 1)
        _IceColor ("Shoreline Ice Color", Color) = (0.78, 0.85, 0.90, 1)

        _RippleScale ("Ripple Strength", Range(0, 1)) = 0.26
        _RippleTiling ("Ripple World Tiling", Float) = 0.45
        _RippleSpeed ("Ripple Speed", Float) = 0.28
        _ReflectionStrength ("Reflection Strength", Range(0, 1)) = 0.78
        _ReflectionDistort ("Reflection Distortion", Range(0, 0.08)) = 0.016
        _FresnelF0 ("Fresnel F0", Range(0.01, 0.15)) = 0.03
        _ShoreFade ("Shore Fade Distance", Range(0.1, 4.0)) = 0.9
        _IceAmount ("Shoreline Ice Amount", Range(0, 1)) = 0.0
        _SunGlintStrength ("Sun Glint Strength", Range(0, 2)) = 0.32
        _SunGlintPower ("Sun Glint Power", Range(32, 512)) = 220
        _FogMatchColor ("Atmospheric Horizon Match", Color) = (0.68, 0.75, 0.80, 1)
        _FogMatchDistance ("Horizon Fade Distance", Float) = 85.0
        _WindDir ("Menu Wind Dir (xy)", Vector) = (0.86, 0.51, 0, 0)
        _MenuTime ("Menu Unscaled Time", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        Cull Back

        Pass
        {
            Name "MenuWater"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            TEXTURE2D(_ReflectionTex);
            SAMPLER(sampler_ReflectionTex);

            TEXTURE2D(_WaterMask);
            SAMPLER(sampler_WaterMask);

            CBUFFER_START(UnityPerMaterial)
                float4 _PlateTint;
                float _PlateExposure;
                float _PlateSaturation;
                float4 _CropScaleOffset;
                float4 _ShallowColor;
                float4 _DeepColor;
                float4 _SkyTint;
                float4 _IceColor;
                float4 _FogMatchColor;
                float4 _WindDir;
                float _HasReflectionTex;
                float _RippleScale;
                float _RippleTiling;
                float _RippleSpeed;
                float _ReflectionStrength;
                float _ReflectionDistort;
                float _FresnelF0;
                float _ShoreFade;
                float _IceAmount;
                float _SunGlintStrength;
                float _SunGlintPower;
                float _FogMatchDistance;
                float _MenuTime;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                float4 color : COLOR; // r = shoreline proximity (0 shore, 1 deep), g = ice mask
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                float2 uv : TEXCOORD2;
                float4 color : TEXCOORD3;
            };

            float RippleWave(float2 p, float t)
            {
                float2 dirA = normalize(_WindDir.xy + float2(1e-4, 0.0));
                float2 dirB = float2(-dirA.y, dirA.x);
                float a = sin(dot(p, dirA) * 5.2 + t * 1.4) * 0.5;
                float b = sin(dot(p, dirB * 0.8 + dirA * 0.6) * 8.7 - t * 1.1) * 0.3;
                float c = sin(dot(p, float2(0.42, -0.91)) * 13.4 + t * 1.7) * 0.2;
                return a + b + c;
            }

            Varyings vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.screenPos = ComputeScreenPos(o.positionCS);
                o.uv = v.uv;
                o.color = v.color;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float t = _MenuTime * _RippleSpeed;
                float2 p = i.positionWS.xz * _RippleTiling;
                float eps = 0.08;
                float h0 = RippleWave(p, t);
                float hx = RippleWave(p + float2(eps, 0.0), t);
                float hz = RippleWave(p + float2(0.0, eps), t);
                float iceEdge = saturate((1.0 - i.color.r) * 1.6 + i.color.g * 0.4);
                float iceMask = saturate(smoothstep(1.0 - _IceAmount * 1.15, 1.0 - _IceAmount * 0.65, iceEdge) * (_IceAmount > 0.01 ? 1.0 : 0.0));

                float amp = _RippleScale * (1.0 - iceMask * 0.85) * 0.35;
                float3 normalWS = normalize(float3((h0 - hx) * amp / eps, 1.0, (h0 - hz) * amp / eps));
                float3 viewDir = normalize(_WorldSpaceCameraPos - i.positionWS);

                float NdotV = saturate(dot(normalWS, viewDir));
                float fresnel = _FresnelF0 + (1.0 - _FresnelF0) * pow(1.0 - NdotV, 5.0);
                fresnel *= _ReflectionStrength;

                // Depth testing against the local bank masks submerged triangles. Only a
                // feathered water mask authorizes motion inside the original photograph.
                if (_HasReflectionTex > 0.5)
                {
                    float2 screenUv = i.screenPos.xy / i.screenPos.w;
                    float2 uv = screenUv * _CropScaleOffset.xy + _CropScaleOffset.zw;
                    float mask = SAMPLE_TEXTURE2D(_WaterMask, sampler_WaterMask, uv).r;
                    float fade = smoothstep(0.0, 0.18, i.color.r) * mask;
                    uv += normalWS.xz * _ReflectionDistort * fade * 0.25;
                    half3 plate = SAMPLE_TEXTURE2D(_ReflectionTex, sampler_ReflectionTex, clamp(uv, 0.0005, 0.9995)).rgb;
                    float lum = dot(plate, half3(0.2126, 0.7152, 0.0722));
                    return half4(lerp(lum.xxx, plate, _PlateSaturation) * _PlateTint.rgb * _PlateExposure, 1);
                }

                float3 envRefl = SAMPLE_TEXTURECUBE(unity_SpecCube0, samplerunity_SpecCube0, reflect(-viewDir, normalWS)).rgb;
                float3 reflColor = lerp(_SkyTint.rgb, envRefl, 0.35);

                float depthT = saturate(i.color.r);
                float3 body = lerp(_ShallowColor.rgb, _DeepColor.rgb, depthT);

                Light mainLight = GetMainLight();
                float3 halfDir = normalize(mainLight.direction + viewDir);
                float glint = pow(saturate(dot(normalWS, halfDir)), _SunGlintPower) * _SunGlintStrength * (1.0 - iceMask);
                // Keep bright sun highlights subdued so lower-center text stays quiet.
                float distToCam = length(_WorldSpaceCameraPos - i.positionWS);
                glint *= saturate(distToCam / 14.0);

                float3 waterCol = lerp(body, reflColor, fresnel) + mainLight.color * glint;
                waterCol = lerp(waterCol, _IceColor.rgb * (0.65 + 0.35 * saturate(dot(normalWS, mainLight.direction))), iceMask * 0.88);

                float horizonFade = smoothstep(18.0, max(_FogMatchDistance, 20.0), distToCam);
                waterCol = lerp(waterCol, _FogMatchColor.rgb, horizonFade * 0.72);

                float shoreAlpha = smoothstep(0.0, max(_ShoreFade, 0.05), i.color.r + 0.12);
                float alpha = saturate(lerp(0.55, 0.96, max(depthT, max(fresnel, iceMask))) * shoreAlpha);
                return half4(waterCol, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
