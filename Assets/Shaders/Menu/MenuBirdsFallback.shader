Shader "The Ravine/Menu/BirdsFallback"
{
    Properties
    {
        _ColorA ("Silhouette Color", Color) = (0.20, 0.24, 0.28, 1)
        _FogColor ("Haze Blend Color", Color) = (0.68, 0.75, 0.80, 1)
        _UiTitleRect ("Protected Title Rect", Vector) = (0.20, 0.10, 0.80, 0.44)
        _UiExitRect ("Protected Exit Rect", Vector) = (0.86, 0.01, 0.99, 0.09)
        _UiFadePadding ("UI Fade Padding", Range(0.01, 0.15)) = 0.06
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-2"
            "RenderPipeline" = "UniversalPipeline"
        }

        Cull Off
        Blend SrcAlpha OneMinusSrcAlpha
        ZWrite Off
        ZTest LEqual

        Pass
        {
            Name "MenuBirdsFallback"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_instancing
            #pragma target 3.0

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float4 _ColorA;
                float4 _FogColor;
                float4 _UiTitleRect;
                float4 _UiExitRect;
                float _UiFadePadding;
            CBUFFER_END

            struct Attributes
            {
                float4 positionOS : POSITION;
                float2 uv : TEXCOORD0;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float4 screenPos : TEXCOORD0;
                float haze : TEXCOORD1;
                UNITY_VERTEX_INPUT_INSTANCE_ID
            };

            float RectClearance(float2 vp, float4 r, float pad)
            {
                float dx = max(max(r.x - vp.x, vp.x - r.z), 0.0);
                float dy = max(max(r.y - vp.y, vp.y - r.w), 0.0);
                return smoothstep(0.0, max(pad, 1e-3), length(float2(dx, dy)));
            }

            Varyings vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                UNITY_SETUP_INSTANCE_ID(v);
                UNITY_TRANSFER_INSTANCE_ID(v, o);
                float3 posWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(posWS);
                o.screenPos = ComputeScreenPos(o.positionCS);
                float dist = length(posWS - _WorldSpaceCameraPos);
                o.haze = saturate((dist - 30.0) / 140.0);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                UNITY_SETUP_INSTANCE_ID(i);
                float2 vp = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                float uiMask = min(
                    RectClearance(vp, _UiTitleRect, _UiFadePadding),
                    RectClearance(vp, _UiExitRect, _UiFadePadding));
                float alpha = (1.0 - i.haze * 0.65) * uiMask * 0.88;
                if (alpha <= 0.01) discard;
                float3 col = lerp(_ColorA.rgb, _FogColor.rgb, i.haze * 0.65);
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
