Shader "The Ravine/Menu/BakedPlate"
{
    Properties
    {
        [NoScaleOffset] _MainTex ("Baked Far Plate", 2D) = "gray" {}
        [NoScaleOffset] _SilhouetteMask ("Silhouette Mask (Optional)", 2D) = "white" {}
        _UseSilhouetteMask ("Use Silhouette Mask", Float) = 0
        _CropScaleOffset ("Crop Scale (xy) Offset (zw)", Vector) = (1, 1, 0, 0)
        _PlateTint ("Season Tint", Color) = (1, 1, 1, 1)
        _PlateExposure ("Plate Exposure", Float) = 1.0
        _PlateSaturation ("Plate Saturation", Range(0, 1.5)) = 1.0
        _SkyColorTop ("Fallback Sky Top", Color) = (0.22, 0.38, 0.64, 1)
        _SkyColorHorizon ("Fallback Sky Horizon", Color) = (0.68, 0.76, 0.84, 1)
        _HorizonY ("Horizon Viewport Y", Range(0, 1)) = 0.5
        _EdgeSoftness ("Silhouette Edge Softness", Range(0.001, 0.1)) = 0.015
        _HazeWash ("Optional Aerial Haze Tint", Color) = (0.72, 0.78, 0.84, 0)
    }

    SubShader
    {
        // Rendered behind opaque geometry and never affected by Unity scene fog (prevents double fogging).
        Tags
        {
            "RenderType" = "Background"
            "Queue" = "Geometry-10"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        ZWrite On
        ZTest LEqual

        HLSLINCLUDE
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            TEXTURE2D(_MainTex);
            SAMPLER(sampler_MainTex);
            TEXTURE2D(_SilhouetteMask);
            SAMPLER(sampler_SilhouetteMask);

            CBUFFER_START(UnityPerMaterial)
                float4 _CropScaleOffset;
                float4 _PlateTint;
                float4 _SkyColorTop;
                float4 _SkyColorHorizon;
                float4 _HazeWash;
                float _UseSilhouetteMask;
                float _PlateExposure;
                float _PlateSaturation;
                float _HorizonY;
                float _EdgeSoftness;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 screenPos : TEXCOORD0;
            };

            Varyings vert(Attributes v)
            {
                Varyings o;
                // Keep at least one D16 step ahead of the skybox, including GL's half-range mapping.
                // All passes use this same literal clip depth.
                #if UNITY_REVERSED_Z
                    float4 clip = float4(v.positionOS.xy, 0.00004, 1.0);
                #else
                    float4 clip = float4(v.positionOS.xy, 0.99996, 1.0);
                #endif
                o.positionCS = clip;
                o.screenPos = ComputeScreenPos(clip);
                return o;
            }

            float depthFrag(Varyings i) : SV_Target { return i.positionCS.z; }
            half4 normalFrag(Varyings i) : SV_Target { return half4(UNITY_MATRIX_V[2].xyz, 0); }
        ENDHLSL

        Pass
        {
            Name "DepthOnly"
            Tags { "LightMode" = "DepthOnly" }
            ZWrite On
            ColorMask R
            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment depthFrag

            ENDHLSL
        }

        Pass
        {
            Name "DepthNormalsOnly"
            Tags { "LightMode" = "DepthNormalsOnly" }
            ZWrite On

            HLSLPROGRAM
            #pragma target 3.0
            #pragma vertex vert
            #pragma fragment normalFrag

            ENDHLSL
        }

        Pass
        {
            Name "BakedPlate"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 3.0

            half4 frag(Varyings i) : SV_Target
            {
                float2 viewportUv = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                // Crop-only transform (never stretches): clamp safely inside texture border to prevent wrap seams.
                float2 plateUv = clamp(viewportUv * _CropScaleOffset.xy + _CropScaleOffset.zw, 0.0005, 0.9995);

                half3 plate = SAMPLE_TEXTURE2D(_MainTex, sampler_MainTex, plateUv).rgb;

                // Gentle seasonal grading applied once without re-applying scene fog.
                float lum = dot(plate, half3(0.2126, 0.7152, 0.0722));
                plate = lerp(lum.xxx, plate, _PlateSaturation) * _PlateTint.rgb * _PlateExposure;
                plate = lerp(plate, _HazeWash.rgb, saturate(_HazeWash.a));

                if (_UseSilhouetteMask > 0.5)
                {
                    float mask = SAMPLE_TEXTURE2D(_SilhouetteMask, sampler_SilhouetteMask, plateUv).r;
                    float alpha = smoothstep(0.5 - _EdgeSoftness, 0.5 + _EdgeSoftness, mask);
                    float skyT = saturate((viewportUv.y - _HorizonY) / max(1.0 - _HorizonY, 0.05));
                    half3 sky = lerp(_SkyColorHorizon.rgb, _SkyColorTop.rgb, pow(skyT, 0.65));
                    plate = lerp(sky, plate, alpha);
                }

                return half4(max(plate, 0.0), 1.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
