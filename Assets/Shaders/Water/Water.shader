Shader "The Ravine/Water/WaterShader"
{
    Properties
    {
        [HDR] ShallowColor("Shallow Color", Color) = (0.4, 0.6, 0.8, 1)
        [HDR] DeepColor("Deep Color", Color) = (0.05, 0.15, 0.35, 1)
        [HDR] FoamColor("Foam Color", Color) = (1, 1, 1, 1)

        Smoothness("Smoothness", Range(0, 1)) = 0.9
        ReflectionStrength("Reflection Strength", Range(0, 1)) = 1
        FresnelF0("Fresnel F0", Range(0, 0.1)) = 0.02
        SunGlint("Sun Glint", Float) = 3
        SunGlintPower("Sun Glint Power", Range(64, 2048)) = 512
        ReflectionDistortion("Reflection Distortion", Range(0, 1)) = 0.3
        ReflectionGain("Reflection Gain", Range(0, 8)) = 1
        ReflectionDistance("Shore Reflection Distance (m)", Float) = 300
        ReflectionThickness("Shore Reflection Thickness (m)", Float) = 1.5
        OvercastReflection("Overcast Sky Brightness", Range(0, 1)) = 0.6
        WallColor("Reflected Ravine Wall", Color) = (0.54, 0.52, 0.5, 1)

        RefractionStrength("Refraction Strength", Range(0, 4)) = 1.5

        WindFull("Wind Of The Roughest Water", Float) = 1.2
        CalmRipples("Ripples In A Calm", Range(0, 1)) = 0.3
        GustRipples("Ripples In A Strong Gust", Range(1, 5)) = 2.6
        GustSize("Gust Size (m)", Float) = 18
        GustSpeed("Gust Speed Per Unit Of Wind (m/s)", Float) = 6
        RoughDarkening("Reflection Lost In A Gust", Range(0, 1)) = 0.4
        RainRings("Rain Rings", Range(0, 2)) = 0.5

        NightFloor("Night Floor", Range(0, 0.1)) = 0.01
        BodyBoost("Body Boost", Range(0, 1)) = 0.5

        [HDR] Absorption("Absorption Per Meter", Color) = (0.35, 0.08, 0.04, 1)
        AbsorptionStrength("Absorption Strength", Range(0, 2)) = 0.7

        ShoreSoftness("Shore Softness", Float) = 0.4
        UnderwaterOpacity("Underwater Grazing Opacity", Range(0, 0.65)) = 0.34

        DebugView("Debug View (0 off, 1 reflection, 2 fresnel, 3 water tint, 4 depth fade, 5 normal)", Range(0, 5)) = 0

        [Normal][NoScaleOffset] NormalMap("Normal Map", 2D) = "bump" {}
        UV1("UV1 (TilingXY, OffsetZW)", Vector) = (1, 1, 0, 0)
        UV2("UV2 (TilingXY, OffsetZW)", Vector) = (2, 2, 0, 0)
        WaterSpeed1("Water Speed 1", Vector) = (0.05, 0.02, 0, 0)
        WaterSpeed2("Water Speed 2", Vector) = (0.03, 0.01, 0, 0)
        WaterLerp("Normal Blend", Range(0, 1)) = 0.5
        NormalStrength("Normal Strength", Float) = 1.0

        Depth("Depth", Float) = 5.0

        Foam("Foam Depth", Float) = 1.0
        [NoScaleOffset] FoamTexture("Foam Texture", 2D) = "white" {}
        FoamScale("Foam Scale", Float) = 3.0
        FoamShoreStrength("Shore Foam", Range(0, 10)) = 3
        FoamCrestStrength("Crest Foam", Range(0, 10)) = 2
        FoamRippleStrength("Ripple Foam", Range(0, 10)) = 1
        FoamIntensity("Foam Intensity", Range(0, 1)) = 1
        FoamThreshold("Foam Threshold", Range(0, 0.95)) = 0.1

        RippleRefraction("Ripple Normal Scale", Float) = 2.0
        RippleShading("Ripple Shading", Range(0, 1)) = 0.35
        [HideInInspector][NoScaleOffset] RippleTex("Ripple State Map (R:H, GB:Grad)", 2D) = "black" {}

        Displacement("Displacement", Float) = 0.3
        Scale("Displacement Scale", Float) = 10.0
        Turbidity("Turbidity (1/m)", Range(0, 1)) = 0.1
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent"
            "RenderPipeline" = "UniversalPipeline"
        }

        // Both passes share one vertex stage, one property block and one normal function so that the
        // forward pass and the DepthNormals pass see the same displaced position and the same surface normal.
        HLSLINCLUDE
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"
        #include "Assets/Shaders/Effects/WeatherCommon.hlsl"

        TEXTURE2D(NormalMap);            SAMPLER(samplerNormalMap);
        TEXTURE2D(RippleTex);            SAMPLER(samplerRippleTex);

        CBUFFER_START(RippleBuffer)
            float4 RippleWindow;
        CBUFFER_END

        CBUFFER_START(UnityPerMaterial)
            float4 ShallowColor;
            float4 DeepColor;
            float4 FoamColor;
            float4 UV1;
            float4 UV2;
            float2 WaterSpeed1;
            float2 WaterSpeed2;
            float WaterLerp;
            float NormalStrength;
            float Depth;
            float Foam;
            float FoamScale;
            float FoamShoreStrength;
            float FoamCrestStrength;
            float FoamRippleStrength;
            float FoamIntensity;
            float FoamThreshold;
            float RippleRefraction;
            float RippleShading;
            float Displacement;
            float Scale;
            float Smoothness;
            float ReflectionStrength;
            float FresnelF0;
            float SunGlint;
            float SunGlintPower;
            float ReflectionDistortion;
            float ReflectionGain;
            float ReflectionDistance;
            float ReflectionThickness;
            float OvercastReflection;
            float4 WallColor;
            float RefractionStrength;
            float WindFull;
            float CalmRipples;
            float GustRipples;
            float GustSize;
            float GustSpeed;
            float RoughDarkening;
            float RainRings;
            float NightFloor;
            float BodyBoost;
            float4 Absorption;
            float AbsorptionStrength;
            float ShoreSoftness;
            float UnderwaterOpacity;
            float DebugView;
            float Turbidity;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float3 normalOS   : NORMAL;
            float4 tangentOS  : TANGENT;
        };

        struct Varyings
        {
            float4 positionCS  : SV_POSITION;
            float3 positionWS  : TEXCOORD0;
            float3 normalWS    : TEXCOORD1;
            float4 tangentWS   : TEXCOORD2;
            float2 uv0         : TEXCOORD3;
            float4 positionNDC : TEXCOORD4;
            float3 viewDirWS   : TEXCOORD5;
            float  fogFactor   : TEXCOORD6;
        };

        float2 GradientNoise_Dir(float2 p)
        {
            p = p % 289;
            float x = (34 * p.x + 1) * p.x % 289 + p.y;
            x = (34 * x + 1) * x;
            return normalize(float2(x - floor(x + 0.5), abs(x) - 0.5));
        }

        float GradientNoise(float2 UV, float2 scaleXY)
        {
            float2 p = UV * scaleXY;
            float2 ip = floor(p);
            float2 fp = frac(p);
            float d00 = dot(GradientNoise_Dir(ip), fp);
            float d01 = dot(GradientNoise_Dir(ip + float2(0, 1)), fp - float2(0, 1));
            float d10 = dot(GradientNoise_Dir(ip + float2(1, 0)), fp - float2(1, 0));
            float d11 = dot(GradientNoise_Dir(ip + float2(1, 1)), fp - float2(1, 1));
            fp = fp * fp * fp * (fp * (fp * 6 - 15) + 10);
            return lerp(lerp(d00, d01, fp.y), lerp(d10, d11, fp.y), fp.x) + 0.5;
        }

        float2 TilingAndOffset(float2 UV, float2 Tiling, float2 Offset)
        {
            return UV * Tiling + Offset;
        }

        float2 RotateWaterDetail(float2 uv)
        {
            return float2(dot(uv, float2(0.8, -0.6)), dot(uv, float2(0.6, 0.8)));
        }

        float3 NormalStrengthFun(float3 normal, float strength)
        {
            return float3(normal.rg * strength, lerp(1, normal.b, saturate(strength)));
        }

        float3 GerstnerWave(
            float2 worldXZ,
            float amplitude,
            float wavelength,
            float speed,
            float2 direction,
            inout float2 slopeXZ)
        {
            float k = 6.2831853 / wavelength;
            float phase = k * dot(direction, worldXZ) + speed * _Time.y;
            float s, c;
            sincos(phase, s, c);

            float ka = k * amplitude * c;
            slopeXZ += direction * ka;

            return float3(
                direction.x * amplitude * c,
                amplitude * s,
                direction.y * amplitude * c
            );
        }

        Varyings vert(Attributes input)
        {
            Varyings output;

            float3 worldPos = TransformObjectToWorld(input.positionOS.xyz);
            float2 noiseUV = worldPos.xz / Scale;
            float time = _TimeParameters.x / 100.0;
            float2 animatedUV = TilingAndOffset(noiseUV, float2(1, 1), time.xx);

            float2 slopeXZ = 0.0;
            float3 wave1 = GerstnerWave(worldPos.xz, 0.15, 8.0, 1.5, normalize(float2(1.0, 0.3)), slopeXZ);
            float3 wave2 = GerstnerWave(worldPos.xz, 0.08, 4.73, 2.1, normalize(float2(-0.7, 1.0)), slopeXZ);
            float3 wave3 = GerstnerWave(worldPos.xz, 0.04, 2.31, 3.0, normalize(float2(0.2, -1.0)), slopeXZ);

            float displacement = GradientNoise(animatedUV, float2(10, 10)) * Displacement * 0.15;

            float3 displacedPositionWS = worldPos + wave1 + wave2 + wave3;
            displacedPositionWS.y += displacement;

            float4 positionCS = TransformWorldToHClip(displacedPositionWS);
            float4 ndc = positionCS * 0.5;
            float4 positionNDC;
            positionNDC.xy = float2(ndc.x, ndc.y * _ProjectionParams.x) + ndc.w;
            positionNDC.zw = positionCS.zw;

            VertexNormalInputs normalInputs = GetVertexNormalInputs(input.normalOS, input.tangentOS);
            float3 waveNormalWS = normalize(float3(-slopeXZ.x, 1.0, -slopeXZ.y));
            float3 waveTangentWS = normalize(normalInputs.tangentWS - waveNormalWS * dot(normalInputs.tangentWS, waveNormalWS));

            output.positionCS = positionCS;
            output.positionWS = displacedPositionWS;
            output.normalWS = waveNormalWS;
            output.tangentWS = float4(waveTangentWS, input.tangentOS.w * GetOddNegativeScale());
            output.uv0 = worldPos.xz * RippleWindow.z;
            output.positionNDC = positionNDC;
            output.viewDirWS = GetWorldSpaceNormalizeViewDir(displacedPositionWS);
            output.fogFactor = ComputeFogFactor(positionCS.z);

            return output;
        }

        struct WaterSurface
        {
            float3 normalWS;
            // Normal of the reflection lookup. The DepthNormals pass writes the same vector, so a screen-space
            // hit and the environment term answer the same question.
            float3 reflectWS;
            float rippleHeight;
            // 0 calm water, 1 water in a strong gust or a downpour.
            float rough;
            float2 rotatedUV;
            float2 warp;
        };

        static const float RainRingReach = 40.0;
        static const float RainRingCell = 0.45;
        static const float RainRingRate = 1.3;

        // Slope of the rings that drops leave: two grids of cells, one ring per cell and turn. Rain sets the share of busy cells.
        float2 RainRingSlope(float2 xz, float rain)
        {
            float2 slope = 0.0;
            [unroll]
            for (uint layer = 0; layer < 2; layer++)
            {
                float2 p = xz / (RainRingCell * (1.0 + 0.4 * layer)) + 17.3 * layer;
                float2 cell = floor(p);
                uint id = WeatherHashU((uint)(int)cell.x * 0x8da6b343U ^ (uint)(int)cell.y * 0xd8163841U ^ layer);
                float turn = _Time.y * RainRingRate + WeatherRand(id, 1u);
                uint drop = id + (uint)floor(turn);
                float age = frac(turn);

                float2 away = p - cell - lerp(0.35, 0.65, float2(WeatherRand(drop, 2u), WeatherRand(drop, 3u)));
                float reach = max(length(away), 1e-3);
                float band = (reach - 0.33 * age) * 18.0;
                float wave = sin(band * 2.0) * exp(-band * band) * (1.0 - age) * (1.0 - age);
                slope += away / reach * (wave * step(WeatherRand(drop, 4u), rain));
            }
            return slope;
        }

        // Normal of the visible surface: two scrolling maps scaled by the wind, the ripple field inside its snapped window, rain rings.
        WaterSurface ReadSurface(Varyings input)
        {
            WaterSurface surface;
            float3 positionWS = input.positionWS;
            float rain = saturate(SampleWeather(positionWS).rain);
            float gust = GradientNoise((positionWS.xz - _WeatherShift.zw * GustSpeed) / max(GustSize, 1.0), 1.0);
            float wind = saturate(length(_WeatherWind.xy) / max(WindFull, 1e-3));
            surface.rough = saturate(max(wind * lerp(0.5, 1.5, smoothstep(0.3, 0.7, gust)), rain * 0.6));
            float ripples = lerp(CalmRipples, GustRipples, surface.rough);

            float2 worldUV = input.positionWS.xz;
            float2 uv1 = TilingAndOffset(worldUV, UV1.xy, UV1.zw + _TimeParameters.x * WaterSpeed1);
            float3 normal1 = UnpackNormal(SAMPLE_TEXTURE2D(NormalMap, samplerNormalMap, uv1));

            float2 rotatedUV = RotateWaterDetail(worldUV);
            float2 warp = sin(rotatedUV * float2(0.21, 0.17));
            float2 uv2 = TilingAndOffset(rotatedUV * 1.37, UV2.xy, UV2.zw + _TimeParameters.x * WaterSpeed2) + warp * 0.22;
            float3 normal2 = UnpackNormal(SAMPLE_TEXTURE2D(NormalMap, samplerNormalMap, uv2));
            normal2.xy = float2(dot(normal2.xy, float2(0.8, 0.6)), dot(normal2.xy, float2(-0.6, 0.8)));

            float3 normalTS = NormalStrengthFun(lerp(normal1, normal2, WaterLerp), NormalStrength * ripples);

            float2 rippleUV = input.uv0;
            float2 rippleDelta = abs(rippleUV - RippleWindow.xy);
            float rippleEdge = 1.0 - smoothstep(0.44, 0.49, max(rippleDelta.x, rippleDelta.y));

            float rippleHeight = 0.0;
            float3 finalNormalTS = normalTS;

            [branch]
            if (rippleEdge > 1e-4)
            {
                float3 rippleData = SAMPLE_TEXTURE2D_LOD(RippleTex, samplerRippleTex, rippleUV, 0).rgb;
                rippleHeight = abs(rippleData.r) * rippleEdge;
                float3 rippleNormalTS = normalize(float3(
                    -rippleData.g * RippleRefraction,
                    -rippleData.b * RippleRefraction,
                    1.0));
                finalNormalTS = normalize(lerp(normalTS, rippleNormalTS, saturate(rippleHeight * 2.0)));
            }

            float3x3 tangentToWorld = CreateTangentToWorld(
                normalize(input.normalWS), normalize(input.tangentWS.xyz), input.tangentWS.w);
            float3 baseNormalWS = NormalizeNormalPerPixel(TransformTangentToWorld(normalTS, tangentToWorld));
            float3 rippleNormalWS = NormalizeNormalPerPixel(TransformTangentToWorld(finalNormalTS, tangentToWorld));
            float3 normalWS = NormalizeNormalPerPixel(lerp(baseNormalWS, rippleNormalWS, RippleShading));
            float3 reflectWS = lerp(float3(0.0, 1.0, 0.0), normalWS, saturate(ReflectionDistortion * ripples));

            float ringFade = saturate(1.0 - distance(positionWS, _WorldSpaceCameraPos) / RainRingReach);
            [branch]
            if (rain * ringFade > 0.01)
            {
                float2 slope = RainRingSlope(positionWS.xz, rain) * (RainRings * ringFade);
                normalWS.xz -= slope;
                reflectWS.xz -= slope * 0.5;
            }

            surface.normalWS = normalize(normalWS);
            surface.reflectWS = normalize(reflectWS);
            surface.rippleHeight = rippleHeight;
            surface.rotatedUV = rotatedUV;
            surface.warp = warp;
            return surface;
        }
        ENDHLSL

        Pass
        {
            Name "ForwardLit"
            Tags { "LightMode" = "UniversalForward" }

            Blend One OneMinusSrcAlpha, One OneMinusSrcAlpha
            ZTest LEqual
            ZWrite Off
            Cull Off

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile _ _ADDITIONAL_LIGHTS_VERTEX _ADDITIONAL_LIGHTS
            #pragma multi_compile _ _CLUSTER_LIGHT_LOOP
            #pragma multi_compile_fog
            #pragma multi_compile_fragment _ _SCREEN_SPACE_REFLECTION

            TEXTURE2D(FoamTexture);          SAMPLER(samplerFoamTexture);
            TEXTURE2D(_CameraDepthTexture);  SAMPLER(sampler_CameraDepthTexture);
            TEXTURE2D(_CameraOpaqueTexture); SAMPLER(sampler_CameraOpaqueTexture);

            #include "Assets/Shaders/Include/RavineProfile.hlsl"
            #include "Assets/Shaders/Include/SkyColor.hlsl"

            // x: ray steps of the shore reflection, zero without the opaque texture, which refraction needs too; y: cloud cover of the sky.
            float4 _WaterReflection;
            float _WorldNightBlend;
            float _BackdropHaze;
            // The look of the skybox, see SkyGlobals.
            float4 _RavineSky[8];

            static const int ReflectionRefineSteps = 4;
            static const float RefractionDeepest = 200.0;

            float SceneDepth_Eye(float2 screenUV)
            {
                float rawDepth = SAMPLE_TEXTURE2D_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, screenUV, 0).r;
                return LinearEyeDepth(rawDepth, _ZBufferParams);
            }

            SkyParams SkyOfGlobals()
            {
                SkyParams sky;
                sky.tint = _RavineSky[0].rgb;
                sky.atmosphereDensity = _RavineSky[0].w;
                sky.tintUpward = _RavineSky[1].rgb;
                sky.exposure = _RavineSky[1].w;
                sky.night = _RavineSky[2].rgb;
                sky.mieStrength = _RavineSky[2].w;
                sky.nightTint = _RavineSky[3].rgb;
                sky.mieAnisotropy = _RavineSky[3].w;
                sky.fogColor = _RavineSky[4].rgb;
                sky.fogDaylightInfluence = _RavineSky[4].w;
                sky.sunColor = _RavineSky[5].rgb;
                sky.lightningSky = _RavineSky[5].w;
                sky.fogPower = _RavineSky[6].x;
                sky.fogHeight = max(_RavineSky[6].y, 0.1);
                sky.fogBaseHeight = _RavineSky[6].z;
                sky.fogAmount = _RavineSky[6].w;
                sky.fogMinAmount = _RavineSky[7].x;
                sky.fogAlpha = _RavineSky[7].y;
                sky.nightBlend = saturate(_WorldNightBlend);
                return sky;
            }

            // Share of the ravine wall in the ray and the way to it. The wall is drawn after the opaque texture is taken,
            // so the ray meets it analytically.
            float WallCover(float3 originWS, float3 dirWS, out float travel)
            {
                float side = dirWS.z < 0.0 ? -1.0 : 1.0;
                float run = _RavineProfile.x + 0.5 / max(_RavineProfile.y, 1e-6) - originWS.z * side;
                travel = max(run, 0.0) / max(abs(dirWS.z), 1e-4);
                if (_RavineProfile.z <= 0.0 || run <= 0.0 || RavineBlend(originWS.z) > 0.0) return 0.0;
                return 1.0 - smoothstep(0.9, 1.0, (originWS.y + dirWS.y * travel) / _RavineProfile.z);
            }

            // The sky by the formula of the skybox. The wall hides it and dissolves into the colour of the sky over the horizon.
            float3 ReflectSky(float3 originWS, float3 dirWS)
            {
                float travel;
                float cover = WallCover(originWS, dirWS, travel);

                float3 ray = normalize(float3(dirWS.x, lerp(max(dirWS.y, 0.02), 0.08, cover), dirWS.z));
                SkyParams params = SkyOfGlobals();
                SkyAir air = SkyAirAt(params, ray, normalize(_MainLightPosition.xyz), _MainLightColor.rgb);
                float3 sky = SkyFinish(params, air, air.color, _LightningFlash);
                sky = lerp(sky, Luminance(sky) * OvercastReflection, saturate(_WaterReflection.y));
                if (cover <= 0.0) return sky;

                float day = 1.0 - saturate(_WorldNightBlend);
                float3 wallNormal = float3(0.0, 0.0, dirWS.z < 0.0 ? 1.0 : -1.0);
                float3 wall = WallColor.rgb * (_MainLightColor.rgb * (saturate(dot(wallNormal, _MainLightPosition.xyz)) * day)
                    + SampleSH(wallNormal) * day * day);
                return lerp(sky, wall, cover * exp(-_BackdropHaze * travel));
            }

            // Where the bottom is seen through the slope of the surface; depth becomes that of the shifted point.
            // A point in front of the water keeps the straight look.
            float2 RefractedUV(float2 screenUV, float3 normalWS, float surfaceDepth, inout float depth)
            {
                if (_WaterReflection.x <= 0.0) return screenUV;

                float2 tilt = mul((float3x3)UNITY_MATRIX_V, normalWS - float3(0.0, 1.0, 0.0)).xy;
                float2 scale = float2(UNITY_MATRIX_P._m00, UNITY_MATRIX_P._m11 * _ProjectionParams.x) * 0.5 / max(surfaceDepth, 1e-3);
                float2 uv = screenUV + tilt * scale * (RefractionStrength * min(depth, 2.0));
                if (any(uv != saturate(uv))) return screenUV;

                float shifted = SceneDepth_Eye(uv) - surfaceDepth;
                if (shifted <= 0.0) return screenUV;
                depth = shifted;
                return uv;
            }

            // Signed distance of the ray point behind the opaque scene, in metres of view depth.
            float ReflectionBehind(float4 rayCS, out float2 uv)
            {
                uv = float2(rayCS.x, rayCS.y * _ProjectionParams.x) / rayCS.w * 0.5 + 0.5;
                return rayCS.w - LinearEyeDepth(SAMPLE_TEXTURE2D_LOD(_CameraDepthTexture, sampler_CameraDepthTexture, uv, 0).r, _ZBufferParams);
            }

            // Marches the reflected ray through the depth texture. The steps grow with the distance; a is the confidence.
            float4 ReflectShore(float3 originWS, float3 dirWS, float2 pixel)
            {
                int steps = (int)_WaterReflection.x;
                if (steps <= 0) return 0.0;

                float4 startCS = TransformWorldToHClip(originWS);
                float4 deltaCS = TransformWorldToHClip(originWS + dirWS * ReflectionDistance) - startCS;
                float nearest = _ProjectionParams.y;
                if (startCS.w + deltaCS.w < nearest) deltaCS *= (startCS.w - nearest) / -deltaCS.w;

                float jitter = InterleavedGradientNoise(pixel, 0);
                float last = 0.0;
                float2 uv;

                [loop]
                for (int i = 0; i < steps; i++)
                {
                    float t = (i + jitter) / steps;
                    t *= t;
                    float behind = ReflectionBehind(startCS + deltaCS * t, uv);
                    if (any(uv != saturate(uv))) break;

                    if (behind > 0.0 && behind < abs(deltaCS.w) * (t - last) + ReflectionThickness)
                    {
                        float front = last;
                        float back = t;
                        [unroll]
                        for (int k = 0; k < ReflectionRefineSteps; k++)
                        {
                            float middle = 0.5 * (front + back);
                            if (ReflectionBehind(startCS + deltaCS * middle, uv) > 0.0) back = middle;
                            else front = middle;
                        }

                        if (ReflectionBehind(startCS + deltaCS * back, uv) < ReflectionThickness + abs(deltaCS.w) * (back - front))
                        {
                            float2 border = saturate(min(uv, 1.0 - uv) * 10.0);
                            float confidence = border.x * border.y * saturate((1.0 - back) * 4.0);
                            return float4(SAMPLE_TEXTURE2D_LOD(_CameraOpaqueTexture, sampler_CameraOpaqueTexture, uv, 0).rgb, confidence);
                        }
                    }
                    last = t;
                }
                return 0.0;
            }

            float4 frag(Varyings input, float facing : VFACE) : SV_Target
            {
                float isFrontFace = step(0.0, facing);

                WaterSurface surface = ReadSurface(input);
                float3 normalWS = surface.normalWS;

                float3 viewDirWS = normalize(input.viewDirWS);

                float3 normalDx = ddx(normalWS);
                float3 normalDy = ddy(normalWS);

                if (isFrontFace < 0.5)
                {
                    float3 underNormalWS = -normalize(lerp(input.normalWS, normalWS, 0.35));
                    float underNdotV = saturate(dot(underNormalWS, viewDirWS));
                    float snellWindow = smoothstep(0.45, 0.75, underNdotV);
                    float opacity = saturate(UnderwaterOpacity) * lerp(1.0, 0.24, snellWindow);
                    float3 tint = lerp(DeepColor.rgb, ShallowColor.rgb, snellWindow);
                    return float4(tint * opacity, opacity);
                }

                float2 screenUV = input.positionNDC.xy / input.positionNDC.w;
                float surfaceDepth = LinearEyeDepth(input.positionCS.z, _ZBufferParams);
                float foamDepth = SceneDepth_Eye(screenUV) - surfaceDepth;
                float depthDiff = max(foamDepth, 0.0);
                float2 refractUV = RefractedUV(screenUV, normalWS, surfaceDepth, depthDiff);
                float3 absorbT = exp(-Absorption.rgb * (depthDiff * AbsorptionStrength));
                float murk = 1.0 - exp(-depthDiff * Turbidity);
                float depthFade = saturate(max(depthDiff / max(Depth, 1e-3), murk));
                float3 waterColor = lerp(ShallowColor.rgb * absorbT, DeepColor.rgb, depthFade);

                // === FOAM ===
                float2 foamUV = surface.rotatedUV * FoamScale + surface.warp * 0.31 + _Time.y * float2(0.03, 0.01);
                float4 foamTex = SAMPLE_TEXTURE2D(FoamTexture, samplerFoamTexture, foamUV);

                float shoreFoam = smoothstep(1.0, 0.0, foamDepth / max(Foam, 1e-3));
                float crestFoam = saturate((1.0 - normalWS.y) * 8.0);
                float rippleFoam = saturate(surface.rippleHeight * 2.0);

                float foamMask = saturate(
                    shoreFoam * FoamShoreStrength +
                    crestFoam * FoamCrestStrength +
                    rippleFoam * FoamRippleStrength);
                foamMask = saturate((foamMask - FoamThreshold) / max(1.0 - FoamThreshold, 1e-3)) * FoamIntensity;
                float4 foam = foamTex * foamMask + 0.2 * foamMask;

                float3 baseColor = lerp(waterColor, FoamColor.rgb, foam.rgb);

                float3 reflectNormal = surface.reflectWS;
                float3 reflectDir = reflect(-viewDirWS, reflectNormal);
                reflectDir.y = abs(reflectDir.y);

                #if defined(_SCREEN_SPACE_REFLECTION)
                    float3 reflColor = GlossyEnvironmentReflection(
                        (half3)reflectDir,
                        input.positionWS,
                        (half)(1.0 - Smoothness),
                        1.0h,
                        screenUV) * ReflectionGain;
                #else
                    float4 shore = ReflectShore(input.positionWS, reflectDir, input.positionCS.xy);
                    float3 reflColor = lerp(ReflectSky(input.positionWS, reflectDir), shore.rgb, shore.a) * ReflectionGain;
                #endif

                float NdotV = saturate(dot(reflectNormal, viewDirWS));
                float fresnel = (FresnelF0 + (1.0 - FresnelF0) * pow(1.0 - NdotV, 5.0)) * ReflectionStrength;
                fresnel *= 1.0 - RoughDarkening * surface.rough;

                float dist = length(input.positionWS - _WorldSpaceCameraPos);

                float3 bakedGI = SampleSH(normalWS);
                float3 ambient = bakedGI * lerp(baseColor, float3(0.1, 0.1, 0.1), 0.8);

                float4 shadowCoord = TransformWorldToShadowCoord(input.positionWS);
                Light mainLight = GetMainLight(shadowCoord);
                float NdotL = saturate(dot(normalWS, mainLight.direction));
                float mainAtten = mainLight.shadowAttenuation * mainLight.distanceAttenuation;

                float3 mainDiffuse = baseColor * mainLight.color * (mainAtten * NdotL);
                float3 halfDir = normalize(mainLight.direction + viewDirWS);
                float NdotH = saturate(dot(normalWS, halfDir));
                float specPower = exp2(Smoothness * 10.0) + 1.0;
                float3 mainSpecular = pow(NdotH, specPower) * mainLight.color * mainAtten * Smoothness;

                float3 addDiffuse = 0;
                float3 addSpecular = 0;
                float3 scatteredLight = 0;

                InputData inputData = (InputData)0;
                inputData.positionWS = input.positionWS;
                inputData.normalizedScreenSpaceUV = screenUV;

                uint additionalLightsCount = GetAdditionalLightsCount();
                LIGHT_LOOP_BEGIN(additionalLightsCount)
                    Light addLight = GetAdditionalLight(lightIndex, input.positionWS, half4(1, 1, 1, 1));
                    float NdotLAdd = saturate(dot(normalWS, addLight.direction));
                    addDiffuse += baseColor * addLight.color * addLight.distanceAttenuation * NdotLAdd;

                    float3 halfDirAdd = normalize(addLight.direction + viewDirWS);
                    float NdotHAdd = saturate(dot(normalWS, halfDirAdd));
                    addSpecular += pow(NdotHAdd, specPower) * addLight.color * addLight.distanceAttenuation * Smoothness;

                    scatteredLight += addLight.color * addLight.distanceAttenuation;
                LIGHT_LOOP_END

                float transmission = exp(-depthDiff * 0.15);
                float3 scattering = scatteredLight * transmission * 0.05;

                float3 finalColor = ambient + mainDiffuse + mainSpecular + addDiffuse + addSpecular + scattering;

                float distFade = saturate((dist - 50.0) / 100.0);
                float lightIntensity = saturate(Luminance(bakedGI) + Luminance(mainLight.color));
                float3 deepColorAdjusted = DeepColor.rgb * max(lightIntensity, NightFloor);
                finalColor = lerp(finalColor, deepColorAdjusted, distFade);

                finalColor = lerp(finalColor, reflColor, fresnel);
                float normalVariance = max(dot(normalDx, normalDx), dot(normalDy, normalDy));
                float glintFilter = rcp(1.0 + normalVariance * SunGlintPower * 0.25);
                float glint = pow(NdotH, SunGlintPower * glintFilter) * glintFilter;
                finalColor += glint * SunGlint * mainLight.color * mainAtten;

                float lighting = saturate(Luminance(mainLight.color * mainLight.shadowAttenuation + scatteredLight));
                finalColor += waterColor * lighting * BodyBoost * saturate(lightIntensity);

                finalColor = MixFog(finalColor, input.fogFactor);

                float alpha = max(lerp(lerp(0.2, 0.9, depthFade), 1.0, fresnel), foamMask);

                if (DebugView > 0.5)
                {
                    int view = (int)(DebugView + 0.5);
                    float3 debugColor = view == 1 ? reflColor
                        : view == 2 ? fresnel.xxx
                        : view == 3 ? waterColor
                        : view == 4 ? depthFade.xxx
                        : normalWS * 0.5 + 0.5;
                    return float4(debugColor, 1.0);
                }

                float shoreEdge = smoothstep(0.0, max(ShoreSoftness, 1e-3), foamDepth);
                float shoreMask = max(shoreEdge, foamMask);

                float cover = alpha * shoreMask;
                float3 result = finalColor * cover;

                // The refracted bottom takes the place of the frame behind the water. Bottomless pixels keep the frame:
                // the opaque texture has no far ravine floor.
                if (_WaterReflection.x > 0.0 && depthDiff < RefractionDeepest)
                {
                    float3 bottom = SAMPLE_TEXTURE2D_LOD(_CameraOpaqueTexture, sampler_CameraOpaqueTexture, refractUV, 0).rgb;
                    float share = (1.0 - cover) * saturate(depthDiff * 4.0);
                    result += bottom * share;
                    cover += share;
                }
                return float4(result, cover);
            }
            ENDHLSL
        }

        Pass
        {
            Name "DepthNormals"
            // URP draws the pass by this LightMode tag (DepthNormals or DepthNormalsOnly), and only for materials whose queue is
            // transparent and whose pass is enabled. ClientGraphics reads the same facts before it asks for transparent SSR.
            Tags { "LightMode" = "DepthNormals" }

            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment fragDepthNormals

            #pragma multi_compile_fragment _ _GBUFFER_NORMALS_OCT

            // Used only when URP draws transparent objects into the depth-normal input of screen-space reflections.
            // Smoothness goes to alpha, where the reflection pass expects it. The surface is treated as opaque here,
            // shore fade and foam alpha belong to the forward pass.
            half4 fragDepthNormals(Varyings input) : SV_Target
            {
                float3 reflectNormal = ReadSurface(input).reflectWS;

                #if defined(_GBUFFER_NORMALS_OCT)
                    float2 octNormal = PackNormalOctQuadEncode(reflectNormal);
                    half3 packed = PackFloat2To888(saturate(octNormal * 0.5 + 0.5));
                    return half4(packed, (half)Smoothness);
                #else
                    return half4((half3)NormalizeNormalPerPixel(reflectNormal), (half)Smoothness);
                #endif
            }
            ENDHLSL
        }
    }
}
