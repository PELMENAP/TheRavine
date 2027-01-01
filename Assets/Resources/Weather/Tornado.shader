Shader "The Ravine/Weather/Tornado"
{
    Properties
    {
        _FunnelColor ("Funnel Color", Color) = (0.42, 0.44, 0.48, 1)
        _DustColor ("Dust Color", Color) = (0.5, 0.43, 0.34, 1)
        _FunnelAlpha ("Funnel Alpha", Range(0, 1)) = 0.8
        _DustAlpha ("Dust Alpha", Range(0, 1)) = 0.45
        _TopWidth ("Top Width Per Core", Float) = 9
        _Turn ("Turns Per Second", Float) = 0.6
        _Twist ("Twist", Float) = 5
        _FlashGain ("Flash Gain", Float) = 3
        _AmbientGain ("Ambient Gain", Float) = 0.8
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent+1"
            "RenderPipeline" = "UniversalPipeline"
            "IgnoreProjector" = "True"
        }

        Pass
        {
            Name "Tornado"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog

            #include "Assets/Shaders/Effects/WeatherCommon.hlsl"

            // Mirrored in TornadoView.VertexCount.
            #define RINGS 40
            #define SEGMENTS 20
            #define FUNNEL_VERTICES (RINGS * SEGMENTS * 6)
            #define FULL_TURN 6.2831853

            CBUFFER_START(UnityPerMaterial)
                float4 _FunnelColor;
                float4 _DustColor;
                float  _FunnelAlpha;
                float  _DustAlpha;
                float  _TopWidth;
                float  _Turn;
                float  _Twist;
                float  _FlashGain;
                float  _AmbientGain;
            CBUFFER_END

            // xyz: foot on the ground, w: strength.
            float4 _TornadoFoot[4];
            // x: core radius, y: height of the cloud base, z: seed.
            float4 _TornadoShape[4];
            float  _TornadoTime;

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                // Funnel: turn, height. Dust: corner.
                float2 uv : TEXCOORD0;
                // x: alpha, y: seed, z: 1 for dust.
                float3 data : TEXCOORD1;
                float3 normalWS : TEXCOORD2;
                float3 viewWS : TEXCOORD3;
                float fogFactor : TEXCOORD4;
            };

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float4 foot = _TornadoFoot[iid];
                float core = _TornadoShape[iid].x;
                float top = _TornadoShape[iid].y;
                float seed = _TornadoShape[iid].z;
                float strength = saturate(foot.w);
                float2 corner = WeatherCorners[vid % 6];
                uint quad = vid / 6;

                Varyings o = (Varyings)0;
                o.positionCS = WeatherCulled();
                if (strength <= 0.01) return o;

                if (vid < FUNNEL_VERTICES)
                {
                    float height = (float(quad / SEGMENTS) + corner.y) / RINGS;
                    float turn = (float(quad % SEGMENTS) + corner.x) / SEGMENTS;
                    float s, c;
                    sincos(turn * FULL_TURN, s, c);

                    // The funnel comes down from the cloud as the swirl grows.
                    float bottom = lerp(top, foot.y, smoothstep(0.0, 0.7, strength));
                    float rise = height * height;
                    float y = lerp(bottom, top, rise);
                    float radius = core * lerp(0.55, _TopWidth, rise * rise) * lerp(0.35, 1.0, strength);

                    float phase = _TornadoTime * 0.7 + seed * 40.0;
                    float2 sway = float2(sin(phase + rise * 7.0), cos(phase * 0.8 + rise * 5.0)) * (core * 2.5 * height * (1.0 - height));
                    float3 positionWS = float3(foot.x + sway.x + c * radius, y, foot.z + sway.y + s * radius);

                    o.positionCS = TransformWorldToHClip(positionWS);
                    o.uv = float2(turn, height);
                    o.data = float3(_FunnelAlpha * smoothstep(0.0, 0.25, strength), seed, 0.0);
                    o.normalWS = float3(c, 0.0, s);
                    o.viewWS = _WorldSpaceCameraPos - positionWS;
                    o.fogFactor = ComputeFogFactor(o.positionCS.z);
                    return o;
                }

                uint id = quad - RINGS * SEGMENTS + iid * 977u;
                float distance01 = WeatherRand(id, 1);
                float around = (WeatherRand(id, 2) + _TornadoTime * _Turn / (0.6 + distance01)) * FULL_TURN;
                float s2, c2;
                sincos(around, s2, c2);
                float reach = core * (0.5 + 2.2 * distance01);
                float lift = WeatherRand(id, 3);
                float3 center = foot.xyz + float3(c2 * reach, core * (0.15 + 2.4 * lift * lift * (1.0 - 0.6 * distance01)), s2 * reach);

                float3 viewPos = TransformWorldToView(center);
                float size = core * lerp(0.5, 1.2, WeatherRand(id, 4));
                viewPos.xy += (corner - 0.5) * size;
                o.positionCS = TransformWViewToHClip(viewPos);
                o.uv = corner;
                o.data = float3(_DustAlpha * smoothstep(0.4, 0.9, strength) * (1.0 - 0.6 * lift), WeatherRand(id, 5), 1.0);
                o.normalWS = float3(0.0, 1.0, 0.0);
                o.viewWS = _WorldSpaceCameraPos - center;
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float alpha;
                half3 albedo;
                if (i.data.z > 0.5)
                {
                    float2 p = i.uv * 2.0 - 1.0;
                    float soft = saturate(1.0 - dot(p, p));
                    alpha = i.data.x * soft * soft * lerp(0.5, 1.0, WeatherValueNoise(i.uv * 4.0 + i.data.y * 50.0));
                    albedo = _DustColor.rgb;
                }
                else
                {
                    // Noise on a circle has no seam where the turn closes.
                    float angle = (i.uv.x - _TornadoTime * _Turn) * FULL_TURN + i.uv.y * _Twist;
                    float s, c;
                    sincos(angle, s, c);
                    float streak = WeatherFbm(float2(c * 2.2 + i.uv.y * 9.0, s * 2.2 - i.uv.y * 6.0) + i.data.y * 50.0);
                    float facing = abs(dot(normalize(i.normalWS), normalize(i.viewWS)));
                    float ends = 1.0 - smoothstep(0.86, 1.0, i.uv.y);
                    alpha = i.data.x * smoothstep(0.05, 0.6, facing) * ends * lerp(0.35, 1.0, streak);
                    albedo = _FunnelColor.rgb * lerp(0.7, 1.15, streak);
                }

                // No wall of colour when the camera is inside.
                alpha *= smoothstep(1.0, 8.0, length(i.viewWS));
                if (alpha <= 0.002) discard;

                half3 daylight = GetMainLight().color * 0.25h;
                half3 rgb = albedo * (WeatherAmbient() * _AmbientGain + daylight + _FlashGain * _LightningFlash);
                rgb = MixFog(rgb, i.fogFactor);
                return half4(rgb, alpha);
            }
            ENDHLSL
        }
    }
}
