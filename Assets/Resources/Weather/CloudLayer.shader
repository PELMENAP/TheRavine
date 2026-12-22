Shader "The Ravine/Weather/Cloud Layer"
{
    Properties
    {
        [Header(Cirrus)]
        _Softness ("Edge Softness", Range(0.05, 0.5)) = 0.14
        _CirrusWarp ("Cirrus Bend", Range(0, 2)) = 1
        _CirrusExtinction ("Cirrus Extinction", Range(0, 4)) = 2
        _CirrusOpacity ("Cirrus Opacity Limit", Range(0, 0.6)) = 0.45

        [Header(Light)]
        _CloudColor ("Color", Color) = (0.92, 0.94, 0.98, 1)
        _Sun ("Sun Gain", Float) = 0.85
        _Ambient ("Ambient Gain", Float) = 0.9
        _FlashColor ("Flash Color", Color) = (0.62, 0.7, 1.0, 1)
        _FlashGain ("Flash Gain", Float) = 3.2

        [Header(Cloud Meshes)]
        _StormColor ("Storm Color", Color) = (0.2, 0.22, 0.28, 1)
        _StormDarken ("Storm Darkening", Range(0, 1)) = 0.6
        _Silver ("Silver Lining", Range(0, 2)) = 0.8

        [Header(Debug)]
        [Toggle(_CLOUD_DEBUG_DENSITY)] _DebugDensity ("Density Only", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-5"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "CloudLayer"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma shader_feature_local _ _CLOUD_DEBUG_DENSITY

            #include "Assets/Shaders/Effects/CloudDensity.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float  _Softness;
                float  _CirrusWarp;
                float  _CirrusExtinction;
                float  _CirrusOpacity;
                float4 _CloudColor;
                float  _Sun;
                float  _Ambient;
                float4 _FlashColor;
                float  _FlashGain;
                float4 _StormColor;
                float  _StormDarken;
                float  _Silver;
            CBUFFER_END

            float4 _CloudPlane;
            float4 _CirrusAxis;
            float4 _CirrusShift;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
            };

            Varyings vert(uint vid : SV_VertexID)
            {
                float2 corner = WeatherCorners[vid];
                float3 camera = _WorldSpaceCameraPos;

                Varyings o;
                o.positionWS = float3(camera.x + (corner.x * 2.0 - 1.0) * _CloudPlane.x, _CloudPlane.y, camera.z + (corner.y * 2.0 - 1.0) * _CloudPlane.x);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.positionCS.z = o.positionCS.w * UNITY_RAW_FAR_CLIP_VALUE;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 toPoint = i.positionWS - _WorldSpaceCameraPos;
                float3 dir = toPoint / max(length(toPoint), 1e-3);
                float range = length(toPoint.xz) / max(_CloudPlane.x, 1.0);
                float fade = 1.0 - smoothstep(0.55, 1.0, range);
                if (fade <= 0.002) discard;

                float2 p = i.positionWS.xz;
                float2 uv = (float2(dot(p, _CirrusAxis.xy), dot(p, float2(-_CirrusAxis.y, _CirrusAxis.x))) - _CirrusShift.xy) * _CirrusAxis.z;
                float along;
                float density = CloudCirrus(uv, _CloudPlane.w, _Softness, _CirrusWarp, along);
                if (density <= 0.004) discard;
                #if defined(_CLOUD_DEBUG_DENSITY)
                    return half4(density, density, density, fade);
                #endif

                Light sun = GetMainLight();
                half3 ambient = WeatherAmbient() * _Ambient;
                half3 lit = sun.color * (_Sun * 0.5 * lerp(0.75, 1.1, along));
                half3 body = _CloudColor.rgb * (ambient + lit);
                body += _FlashColor.rgb * (_LightningFlash * _FlashGain * 0.35);

                float alpha = 1.0 - exp(-density * _CirrusExtinction / max(abs(dir.y), 0.25));
                return half4(body, alpha * _CirrusOpacity * fade);
            }
            ENDHLSL
        }
    }
}
