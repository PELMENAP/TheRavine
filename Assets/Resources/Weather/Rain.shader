Shader "The Ravine/Weather/Rain"
{
    Properties
    {
        [Header(Drops)]
        _RainColor ("Color", Color) = (0.74, 0.8, 0.88, 1)
        _Alpha ("Alpha", Range(0, 1)) = 0.38
        _DropLength ("Length", Float) = 1.5
        _DropWidth ("Width", Float) = 0.04
        _FallSpeed ("Fall Speed", Float) = 24
        _WindLean ("Wind Lean", Float) = 10
        _Density ("Density", Float) = 1.4

        [Header(Shafts)]
        _ShaftWidth ("Width Per Radius", Float) = 1.7
        _ShaftAlpha ("Alpha", Range(0, 1)) = 0.5
        _ShaftGain ("Gain", Float) = 1.8
        _ShaftScroll ("Scroll Speed", Float) = 0.9
        _ShaftStreaks ("Streaks", Float) = 22
        _ShaftInside ("Strength Inside", Range(0, 1)) = 0.45

        [Header(Light)]
        _FlashGain ("Flash Gain", Float) = 4
        _AmbientGain ("Ambient Gain", Float) = 1

        [HideInInspector] _Cull ("Cull", Float) = 0
        [HideInInspector] _ZTest ("ZTest", Float) = 4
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
            Name "Rain"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest [_ZTest]
            Cull [_Cull]

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fog
            #pragma multi_compile_local _ RAIN_SHAFT

            #include "Assets/Shaders/Effects/WeatherCommon.hlsl"
#if defined(RAIN_SHAFT)
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
#endif

            CBUFFER_START(UnityPerMaterial)
                float4 _RainColor;
                float  _Alpha;
                float  _DropLength;
                float  _DropWidth;
                float  _FallSpeed;
                float  _WindLean;
                float  _Density;
                float  _ShaftWidth;
                float  _ShaftAlpha;
                float  _ShaftGain;
                float  _ShaftScroll;
                float  _ShaftStreaks;
                float  _ShaftInside;
                float  _FlashGain;
                float  _AmbientGain;
            CBUFFER_END

            float  _RainTime;
            float4 _RainBox;

#if defined(RAIN_SHAFT)
            struct ShaftCell
            {
                float4 a;
                float4 b;
                float4 motion;
            };

            StructuredBuffer<ShaftCell> _RainShafts;
            float4 _CloudShift;
            float  _ShaftDepth;
            TEXTURE2D(_CloudNoise);
            SAMPLER(sampler_CloudNoise);

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                // xy: centre under the cloud, z: radius, w: alpha.
                nointerpolation float4 axis : TEXCOORD1;
                // Bottom, top, seed, share of the height over which the rain dries up.
                nointerpolation float4 data : TEXCOORD2;
            };
#else
            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 data : TEXCOORD1;
                float fogFactor : TEXCOORD2;
            };
#endif

            Varyings Culled()
            {
                Varyings o = (Varyings)0;
                o.positionCS = WeatherCulled();
                return o;
            }

#if defined(RAIN_SHAFT)
            static const int ShaftSteps = 8;
            // The most the wind moves the foot of a shaft from under its cloud, in radii.
            static const float ShaftLeanMax = 0.15;

            // Way of the falling rain sideways per unit of height, the same wind that slants the drops.
            float2 ShaftLean(float radius, float height)
            {
                float2 lean = _WeatherWind.xy * (_WindLean / max(_FallSpeed, 1.0));
                float most = ShaftLeanMax * radius / max(height, 1.0);
                return lean * min(1.0, most / max(length(lean), 1e-5));
            }

            float ShaftNoise(float2 cells)
            {
                return SAMPLE_TEXTURE2D_LOD(_CloudNoise, sampler_CloudNoise, cells * (1.0 / 16.0), 0.0).r;
            }

            // A box around the shaft, only its far sides: they cover the shaft from outside and from within.
            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                ShaftCell c = _RainShafts[iid];
                float2 shift = _CloudShift.xy + c.motion.xy * _CloudShift.z;
                float2 center = c.a.xy + shift;
                float radius = max(c.a.z * max(0.0, _ShaftWidth) * 0.5, 1.0);
                float height = max(c.b.y - c.b.x, 1.0);

                float away = distance(_WorldSpaceCameraPos.xz, center) / radius;
                float strength = min(saturate(c.a.w * _ShaftGain) * _ShaftAlpha, 0.95);
                strength *= lerp(_ShaftInside, 1.0, smoothstep(0.5, 1.3, away));
                if (strength <= 0.002) return Culled();

                float2 corner = WeatherCorners[vid % 6] * 2.0 - 1.0;
                uint face = vid / 6;
                float side = face < 3 ? 1.0 : -1.0;
                float3 box = float3(side, corner.x * side, corner.y);
                box = face % 3 == 0 ? box.xyz : face % 3 == 1 ? box.zxy : box.yzx;

                float fall = (0.5 - 0.5 * box.y) * height;
                float2 lean = ShaftLean(radius, height);
                float3 positionWS;
                positionWS.xz = center + box.xz * radius + lean * fall;
                positionWS.y = c.b.y - fall;

                Varyings o;
                o.positionCS = TransformWorldToHClip(positionWS);
                // Nothing is tested against this depth: the far plane must not cut the box.
                o.positionCS.z = o.positionCS.w * UNITY_RAW_FAR_CLIP_VALUE;
                o.positionWS = positionWS;
                o.axis = float4(center, radius, strength);
                o.data = c.b;
                return o;
            }

            // Marches through a leaning column of rain. In the frame that leans with it the column is upright and the ray stays straight.
            half4 frag(Varyings i) : SV_Target
            {
                float3 origin = _WorldSpaceCameraPos;
                float3 ray = normalize(i.positionWS - origin);
                float radius = i.axis.z;
                float bottom = i.data.x;
                float height = max(i.data.y - bottom, 1.0);
                float2 lean = ShaftLean(radius, height);

                float2 from = (origin.xz - i.axis.xy - lean * (i.data.y - origin.y)) / radius;
                float2 along = (ray.xz + lean * ray.y) / radius;
                float a = max(dot(along, along), 1e-12);
                float b = dot(from, along);
                float d = b * b - a * (dot(from, from) - 1.0);
                if (d <= 0.0) discard;
                d = sqrt(d);

                float rise = abs(ray.y) > 1e-5 ? ray.y : 1e-5;
                float2 slab = (float2(bottom, i.data.y) - origin.y) / rise;
                float enter = max(max((-b - d) / a, min(slab.x, slab.y)), 0.0);
                float leave = min((-b + d) / a, max(slab.x, slab.y));
                if (_ShaftDepth > 0.5)
                {
                    float eye = LinearEyeDepth(LoadSceneDepth(uint2(i.positionCS.xy)), _ZBufferParams);
                    leave = min(leave, eye / max(dot(ray, -UNITY_MATRIX_V[2].xyz), 1e-3));
                }
                if (leave <= enter) discard;

                float seed = i.data.z * 31.0;
                float foot = max(i.data.w, 0.04);
                float curtain = 1.0 / 0.4;
                float streak = _ShaftStreaks * 0.5;
                float stride = (leave - enter) / ShaftSteps;
                // A level ray through the middle of the shaft gets the alpha of the material.
                float extinction = -log(1.0 - i.axis.w) / radius * stride;
                float2 toSun = _WeatherSunDirection.xz * _WeatherSunDirection.w;

                float clear = 1.0;
                float2 light = 0.0;
                for (int k = 0; k < ShaftSteps; k++)
                {
                    float t = enter + (k + 0.5) * stride;
                    float2 q = from + along * t;
                    float h = saturate((origin.y + ray.y * t - bottom) / height);
                    float body = saturate(1.0 - dot(q, q));
                    float fall = h * 2.2 + _RainTime * _ShaftScroll * 0.25;
                    float sheets = ShaftNoise(q * curtain + seed);
                    float streaks = ShaftNoise(q * streak + seed * 1.7 + fall * float2(0.35, 0.6));
                    float rain = 0.8 * body * smoothstep(0.0, foot, h) * (1.0 - smoothstep(0.92, 1.0, h));
                    rain *= lerp(0.15, 1.85, smoothstep(0.2, 0.8, sheets)) * lerp(0.1, 1.9, smoothstep(0.15, 0.85, streaks));

                    float left = clear * exp(-extinction * rain);
                    // x: under the cloud it is darker, y: the side of the sun is brighter.
                    light += (clear - left) * float2(lerp(1.0, 0.55, h), saturate(0.6 + 0.5 * dot(q, toSun)));
                    clear = left;
                }

                float alpha = 1.0 - clear;
                if (alpha <= 0.002) discard;
                light /= alpha;

                half3 daylight = GetMainLight().color * (0.4 * light.y);
                half3 rgb = _RainColor.rgb * ((WeatherAmbient() * _AmbientGain + daylight) * light.x + _FlashGain * _LightningFlash);
                float3 middle = origin + ray * (0.5 * (enter + leave));
                rgb = MixFog(rgb, ComputeFogFactor(TransformWorldToHClip(middle).z));
                return half4(rgb, alpha);
            }
#else
            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                float2 corner = WeatherCorners[vid];

                float3 seed = float3(WeatherRand(iid, 1), WeatherRand(iid, 2), WeatherRand(iid, 3));
                float keep = WeatherRand(iid, 4);
                float speed = _FallSpeed * (0.85 + 0.3 * seed.z);
                float2 drift = _WeatherWind.xy * _WindLean;
                float3 velocity = float3(drift.x, -speed, drift.y);

                float3 box = _RainBox.xyz;
                float3 camera = _WorldSpaceCameraPos;
                float3 p = seed * box + velocity * _RainTime;
                float3 rel = (frac((p - camera) / box + 0.5) - 0.5) * box;
                float3 positionWS = camera + rel;

                if (positionWS.y >= _WeatherShadow.y) return Culled();
                float rain = SampleWeather(positionWS).rain;
                if (keep > rain * _Density) return Culled();

                float2 spread = rel.xz / (box.xz * 0.5);
                float3 edge = float3(spread, rel.y / (box.y * 0.5));
                float fade = (1.0 - smoothstep(0.55, 1.0, length(spread))) * (1.0 - smoothstep(0.7, 1.0, abs(edge.z)));
                if (fade <= 0.002) return Culled();

                float3 direction = normalize(velocity);
                float3 viewHead = TransformWorldToView(positionWS);
                float3 viewTail = TransformWorldToView(positionWS - direction * _DropLength);
                float3 axis = viewTail - viewHead;
                float2 side2 = float2(axis.y, -axis.x);
                float3 side = float3(side2 / max(length(side2), 1e-4), 0.0);

                float3 viewPos = viewHead + axis * corner.y + side * ((corner.x - 0.5) * _DropWidth);

                Varyings o;
                o.positionCS = TransformWViewToHClip(viewPos);
                o.uv = corner;
                o.data = float4(fade * _Alpha * saturate(rain * 1.5 + 0.35), 0.0, 0.0, 0.0);
                o.fogFactor = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float across = 1.0 - abs(i.uv.x * 2.0 - 1.0);
                float along = sin(i.uv.y * 3.14159265);
                float alpha = i.data.x * across * along;
                if (alpha <= 0.002) discard;

                half3 rgb = _RainColor.rgb * (WeatherAmbient() * _AmbientGain + _FlashGain * _LightningFlash);
                rgb = MixFog(rgb, i.fogFactor);
                return half4(rgb, alpha);
            }
#endif
            ENDHLSL
        }
    }
}
