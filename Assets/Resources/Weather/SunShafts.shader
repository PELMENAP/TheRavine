Shader "The Ravine/Weather/Sun Shafts"
{
    SubShader
    {
        Tags { "RenderType" = "Opaque" "RenderPipeline" = "UniversalPipeline" }
        Cull Off ZWrite Off ZTest Always

        HLSLINCLUDE
        #pragma target 4.5
        #define USE_FULL_PRECISION_BLIT_TEXTURE

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Random.hlsl"
        #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"

        // Fog of the simulated air, one texel per chunk. xy: corner, z: size, w: 1 while there is a map.
        TEXTURE2D(_FogMap);
        float4 _FogRect;
        float  _CameraUnderwater;

        float4 _ShaftSun;   // xyz: direction to the sun
        float4 _ShaftColor; // rgb: light of the shafts
        float4 _FlareColor; // rgb: light of the flares
        float4 _ShaftShape; // x: radius of the glow in screen heights, y: reach toward the sun
        float4 _ShaftFog;   // x: fog at the height of the camera, y: gain of the shafts in haze

        #define SHAFT_SAMPLES 8

        struct SunVaryings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            nointerpolation float2 sun : TEXCOORD1;
        };

        // The inverse of the world position that the fog rebuilds from the same uv.
        float2 SunUV()
        {
            return ComputeNormalizedDeviceCoordinates(GetCameraPositionWS() + _ShaftSun.xyz * 1000.0, UNITY_MATRIX_VP);
        }

        float2 ScreenOffset(float2 from, float2 to)
        {
            return (to - from) * float2(_ScreenParams.x / _ScreenParams.y, 1.0);
        }

        SunVaryings VertSun(Attributes input)
        {
            Varyings full = Vert(input);
            SunVaryings o;
            o.positionCS = full.positionCS;
            o.uv = full.texcoord;
            o.sun = SunUV();
            return o;
        }

        float RadialBlur(float2 uv, float2 sun, float reach, float offset)
        {
            float2 stride = (sun - uv) * (reach / SHAFT_SAMPLES);
            float sum = 0.0;
            float total = 0.0;
            UNITY_UNROLL
            for (int i = 0; i < SHAFT_SAMPLES; ++i)
            {
                float weight = 1.0 - 0.7 * i / SHAFT_SAMPLES;
                sum += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, uv + stride * (i + offset), 0).r * weight;
                total += weight;
            }
            return sum / total;
        }
        ENDHLSL

        Pass
        {
            Name "SunShaftsMask"

            HLSLPROGRAM
            #pragma vertex VertSun
            #pragma fragment FragMask

            // The depth of the camera after transparents: terrain, objects, the backdrop and the meshes of the clouds
            // all write it, so only the open sky keeps the far value.
            float OpenSky(float2 uv)
            {
                float raw = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_PointClamp, uv, 0).r;
                return raw == UNITY_RAW_FAR_CLIP_VALUE ? 1.0 : 0.0;
            }

            float4 FragMask(SunVaryings i) : SV_Target
            {
                float glow = saturate(1.0 - length(ScreenOffset(i.sun, i.uv)) / max(_ShaftShape.x, 1e-3));
                if (glow <= 0.0) return 0.0;

                float2 texel = _BlitTexture_TexelSize.xy;
                float sky = OpenSky(i.uv + texel * float2(-1.0, -1.0)) + OpenSky(i.uv + texel * float2(1.0, -1.0))
                          + OpenSky(i.uv + texel * float2(-1.0, 1.0)) + OpenSky(i.uv + texel * float2(1.0, 1.0));
                return sky * 0.25 * glow * glow;
            }
            ENDHLSL
        }

        Pass
        {
            Name "SunShaftsWide"

            HLSLPROGRAM
            #pragma vertex VertSun
            #pragma fragment FragWide

            float4 FragWide(SunVaryings i) : SV_Target
            {
                return RadialBlur(i.uv, i.sun, _ShaftShape.y, InterleavedGradientNoise(i.positionCS.xy, 0));
            }
            ENDHLSL
        }

        Pass
        {
            // Fills the gaps between the samples of the wide pass.
            Name "SunShaftsFine"

            HLSLPROGRAM
            #pragma vertex VertSun
            #pragma fragment FragFine

            float4 FragFine(SunVaryings i) : SV_Target
            {
                return RadialBlur(i.uv, i.sun, _ShaftShape.y / SHAFT_SAMPLES, 0.0);
            }
            ENDHLSL
        }

        Pass
        {
            Name "SunShaftsComposite"
            Blend One One, Zero One

            HLSLPROGRAM
            #pragma vertex VertComposite
            #pragma fragment FragComposite

            #define FLARE_TAPS 8
            #define GHOSTS 5

            // x: place on the line from the sun through the centre of the screen, y: radius in screen heights, z: brightness.
            static const float3 Ghosts[GHOSTS] =
            {
                float3( 0.45, 0.030, 0.30),
                float3(-0.30, 0.055, 0.22),
                float3(-0.55, 0.022, 0.45),
                float3(-0.85, 0.095, 0.14),
                float3(-1.25, 0.160, 0.08)
            };

            static const float3 GhostTints[GHOSTS] =
            {
                float3(1.0, 0.75, 0.45),
                float3(0.55, 0.9, 0.7),
                float3(1.0, 0.6, 0.35),
                float3(0.5, 0.7, 1.0),
                float3(0.8, 0.6, 1.0)
            };

            struct CompositeVaryings
            {
                float4 positionCS : SV_POSITION;
                float2 uv : TEXCOORD0;
                nointerpolation float4 sun : TEXCOORD1; // xy: uv of the sun, z: shafts, w: flares
            };

            // How much of the disc of the sun is seen: leaves, ridges and clouds cover it bit by bit.
            float SunSeen(float2 sun)
            {
                float2 inside = min(sun, 1.0 - sun);
                float inFrame = smoothstep(0.0, 0.05, min(inside.x, inside.y));
                if (inFrame <= 0.0) return 0.0;

                float seen = 0.0;
                UNITY_UNROLL
                for (int k = 0; k < FLARE_TAPS; ++k)
                {
                    float s, c;
                    sincos(k * (TWO_PI / FLARE_TAPS), s, c);
                    float2 at = sun + float2(c * _ScreenParams.y / _ScreenParams.x, s) * 0.012;
                    seen += SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, at, 0).r;
                }
                return smoothstep(0.1, 0.8, seen / FLARE_TAPS) * inFrame;
            }

            CompositeVaryings VertComposite(Attributes input)
            {
                Varyings full = Vert(input);
                CompositeVaryings o;
                o.positionCS = full.positionCS;
                o.uv = full.texcoord;

                float haze = _ShaftFog.x;
                if (_FogRect.w > 0.0)
                    haze *= SAMPLE_TEXTURE2D_LOD(_FogMap, sampler_LinearClamp, (GetCameraPositionWS().xz - _FogRect.xy) / _FogRect.z, 0).r;
                haze = saturate(haze);

                float2 sun = SunUV();
                float clear = (1.0 - haze) * (1.0 - saturate(_CameraUnderwater));
                o.sun = float4(sun, clear * (1.0 + _ShaftFog.y * haze), clear * SunSeen(sun));
                return o;
            }

            float3 Flares(float2 uv, float2 sun)
            {
                float2 at = ScreenOffset(float2(0.5, 0.5), uv);
                float2 axis = ScreenOffset(float2(0.5, 0.5), sun);
                float3 light = 0.0;
                UNITY_UNROLL
                for (int k = 0; k < GHOSTS; ++k)
                {
                    float r = length(at - axis * Ghosts[k].x) / Ghosts[k].y;
                    // A faint disc with a brighter rim.
                    float disc = (1.0 - smoothstep(0.85, 1.0, r)) * (0.45 + 0.55 * r * r);
                    light += GhostTints[k] * (disc * Ghosts[k].z);
                }
                float star = exp(-9.0 * length(at - axis));
                return light + star * star;
            }

            float4 FragComposite(CompositeVaryings i) : SV_Target
            {
                float shaft = SAMPLE_TEXTURE2D_X_LOD(_BlitTexture, sampler_LinearClamp, i.uv, 0).r;
                float3 light = _ShaftColor.rgb * (shaft * i.sun.z);
                UNITY_BRANCH
                if (i.sun.w > 0.001) light += _FlareColor.rgb * (Flares(i.uv, i.sun.xy) * i.sun.w);
                return float4(light, 0.0);
            }
            ENDHLSL
        }
    }
    Fallback Off
}
