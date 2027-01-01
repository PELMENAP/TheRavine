Shader "The Ravine/Menu/BirdsRender"
{
    Properties
    {
        _ColorA ("Near Silhouette Color", Color) = (0.18, 0.20, 0.23, 1)
        _ColorB ("Far Silhouette Color", Color) = (0.46, 0.52, 0.58, 1)
        _FogColor ("Haze Blend Color", Color) = (0.68, 0.75, 0.80, 1)
        _Scale ("Wing Scale", Float) = 0.55
        _FlapSpeed ("Flap Speed", Float) = 6.2
        _FlapAmp ("Flap Amplitude", Float) = 0.42
        _BankGain ("Bank Gain", Float) = 0.14
        _NearFade ("Near Fade Start/End (m)", Vector) = (18, 34, 0, 0)
        _FarFade ("Far Fade Start/End (m)", Vector) = (120, 240, 0, 0)
        _UiTitleRect ("Protected Title Rect (xmin, ymin, xmax, ymax)", Vector) = (0.20, 0.10, 0.80, 0.44)
        _UiExitRect ("Protected Exit Rect (xmin, ymin, xmax, ymax)", Vector) = (0.86, 0.01, 0.99, 0.09)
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
            Name "MenuBirdsGpu"
            Tags { "LightMode" = "UniversalForward" }

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma target 4.5

            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

            struct Boid
            {
                float3 position;
                float phase;
                float3 velocity;
                float bank;
            };

            StructuredBuffer<Boid> _Boids;
            float3 _Center;
            float _Tm;

            CBUFFER_START(UnityPerMaterial)
                float4 _ColorA;
                float4 _ColorB;
                float4 _FogColor;
                float4 _NearFade;
                float4 _FarFade;
                float4 _UiTitleRect;
                float4 _UiExitRect;
                float _Scale;
                float _FlapSpeed;
                float _FlapAmp;
                float _BankGain;
                float _UiFadePadding;
            CBUFFER_END

            struct Attributes
            {
                float3 positionOS : POSITION;
                float3 normalOS : NORMAL;
                float2 uv : TEXCOORD0; // x = wing articulation weight (0 body, 1 outer tip), y = feather depth
            };

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 normalWS : TEXCOORD0;
                float4 screenPos : TEXCOORD1;
                float3 color : TEXCOORD2;
                float distFade : TEXCOORD3;
            };

            float RectClearance(float2 vp, float4 r, float pad)
            {
                float dx = max(max(r.x - vp.x, vp.x - r.z), 0.0);
                float dy = max(max(r.y - vp.y, vp.y - r.w), 0.0);
                float d = length(float2(dx, dy));
                return smoothstep(0.0, max(pad, 1e-3), d);
            }

            Varyings vert(Attributes v, uint id : SV_InstanceID)
            {
                Boid b = _Boids[id];
                float speed = length(b.velocity);
                float3 fwd = b.velocity / max(speed, 1e-4);
                float3 refUp = abs(fwd.y) > 0.96 ? float3(1, 0, 0) : float3(0, 1, 0);
                float3 right = normalize(cross(refUp, fwd));
                float3 up = cross(fwd, right);

                float sn, cs;
                sincos(clamp(b.bank * _BankGain, -0.75, 0.75), sn, cs);
                float3 r2 = right * cs + up * sn;
                float3 u2 = cross(fwd, r2);

                float flapPhase = _Tm * _FlapSpeed * (0.78 + frac(b.phase * 0.31) * 0.44) + b.phase;
                float flap = sin(flapPhase) * _FlapAmp;
                float wing = v.uv.x;
                float3 local = v.positionOS * _Scale;
                local.y += flap * wing * wing * _Scale;
                local.x *= 1.0 - abs(flap) * wing * 0.16;

                float3 posWS = _Center + b.position + r2 * local.x + u2 * local.y + fwd * local.z;
                float3 normalWS = normalize(r2 * v.normalOS.x + u2 * v.normalOS.y + fwd * v.normalOS.z);

                Varyings o;
                o.positionCS = TransformWorldToHClip(posWS);
                o.normalWS = normalWS;
                o.screenPos = ComputeScreenPos(o.positionCS);

                float dist = length(posWS - _WorldSpaceCameraPos);
                float nearAlpha = smoothstep(_NearFade.x, max(_NearFade.y, _NearFade.x + 0.1), dist);
                float farAlpha = 1.0 - smoothstep(_FarFade.x, max(_FarFade.y, _FarFade.x + 1.0), dist);
                float hazeT = saturate((dist - _NearFade.y) / max(_FarFade.y - _NearFade.y, 1.0));
                float3 baseCol = lerp(_ColorA.rgb, _ColorB.rgb, hazeT);
                o.color = lerp(baseCol, _FogColor.rgb, hazeT * 0.68);
                o.distFade = nearAlpha * farAlpha;
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float2 vp = i.screenPos.xy / max(i.screenPos.w, 1e-5);
                float uiMask = min(
                    RectClearance(vp, _UiTitleRect, _UiFadePadding),
                    RectClearance(vp, _UiExitRect, _UiFadePadding));

                Light l = GetMainLight();
                float ndl = saturate(abs(dot(normalize(i.normalWS), l.direction)));
                float3 col = i.color * (0.58 + 0.42 * ndl);
                float alpha = i.distFade * uiMask * 0.92;
                if (alpha <= 0.01) discard;
                return half4(col, alpha);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
