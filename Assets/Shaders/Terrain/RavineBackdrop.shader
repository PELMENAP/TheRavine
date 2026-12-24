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

        [Header(Mountain Range)]
        _ScreeColor ("Scree Tint", Color) = (0.62, 0.55, 0.46, 1)
        _SnowColor ("Snow Tint", Color) = (0.93, 0.95, 1, 1)
        _RangeRock ("Rock Brightness on the Range", Range(0, 1)) = 0.6
        _GullyStrength ("Gully Relief", Range(0, 1)) = 0.55

        [Header(Unexplored Land)]
        _HillSize ("Hill Size", Float) = 1200
        _HillRange ("Hill Heights (low, high)", Vector) = (6, 110, 0, 0)
        _SeaSpacing ("Sea Spacing", Float) = 3600
        _SeaFloor ("Sea Floor", Float) = -30
        _MassifSpacing ("Mountain Spacing", Float) = 3400
        _MassifHeight ("Mountain Height", Float) = 640
        _ClimateSpread ("Climate Spread", Range(0, 0.5)) = 0.3
        _WaterColor ("Water", Color) = (0.12, 0.27, 0.33, 1)

        [Header(Night)]
        _NightAmbient ("Night Ambient", Range(0, 1)) = 0.03

        [Header(Haze)]
        _HazeTop ("Haze Height", Float) = 2600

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
        #include "Assets/Shaders/Include/SnowLine.hlsl"
        #include "Assets/Shaders/Include/SkyGlobals.hlsl"

        CBUFFER_START(UnityPerMaterial)
            float _TexScale;
            float4 _BackdropClimate;
            float _PlateauCooling;
            float _RockScale;
            float _RockSlopeMin;
            float _RockSlopeMax;
            float4 _RockColor;
            float4 _ScreeColor;
            float4 _SnowColor;
            float _RangeRock;
            float _GullyStrength;
            float _HillSize;
            float4 _HillRange;
            float _SeaSpacing;
            float _SeaFloor;
            float _MassifSpacing;
            float _MassifHeight;
            float _ClimateSpread;
            float4 _WaterColor;
            float _NightAmbient;
            float _HazeTop;
            float _PullStart;
            float _PullLimit;
        CBUFFER_END

        float _BackdropSide;
        float _BackdropHaze;
        // x: half length of the mesh, y: its depth from the axis of the valley, z: water surface of the valley.
        float4 _BackdropExtent;
        float _LightningFlash;
        // y: cloud cover of the sky, see ClientGraphics.
        float4 _WaterReflection;

        TEXTURE2D_ARRAY(_BiomeAlbedo); SAMPLER(sampler_BiomeAlbedo);
        TEXTURE2D(_RockTex); SAMPLER(sampler_RockTex);

        // Land the player has been near, see ExploredRelief.cs. Values are weighted by the mark of the explored: relief, mark
        // and temperature, moisture, water, mark. Area: x, y scale of the world to the texture, z offset, w last mip.
        TEXTURE2D(_ExploredRelief); SAMPLER(sampler_ExploredRelief);
        TEXTURE2D(_ExploredGround);
        float4 _ExploredArea;

        struct BackdropAttributes
        {
            float4 positionOS : POSITION;
        };

        struct BackdropLand
        {
            float3 groundWS;
            float2 slope;       // of the relief alone, without the mountain range
            float2 climate;
            float dry;          // above zero on land, below on water
        };

        // Looks like the land of the valley and tells nothing true about it.
        float UnexploredRelief(float2 xz)
        {
            float2 p = xz / _HillSize;
            float2 warp = float2(TerrainValueNoise(p * 0.41 + 31.7), TerrainValueNoise(p * 0.41 + 77.1)) - 0.5;
            p += warp * 1.6;
            float hills = TerrainValueNoise(p) * 0.58 + TerrainValueNoise(p * 2.3 + 11.3) * 0.27 + TerrainValueNoise(p * 6.1 + 5.9) * 0.15;
            float high = smoothstep(0.2, 0.95, hills);
            float relief = lerp(_HillRange.x, _HillRange.y, high * high);

            float crags = smoothstep(0.62, 0.8, TerrainValueNoise(xz / 900.0 + 67.0));
            if (crags > 0.0) relief += crags * 60.0 * smoothstep(0.56, 0.74, TerrainValueNoise(xz / 130.0 + 3.0));

            // Few wide seas with dry plains between them.
            float sea = TerrainValueNoise(xz / _SeaSpacing + 19.0 + warp * 0.5) + (hills - 0.5) * 0.2;
            float shore = smoothstep(0.22, 0.32, sea);
            float bed = _SeaFloor;
            float group = shore < 1.0 ? smoothstep(0.42, 0.58, TerrainValueNoise(xz / 2600.0 + 43.0)) : 0.0;
            if (group > 0.0)
            {
                float island = TerrainValueNoise(xz / 380.0 + 29.0 + warp);
                bed = lerp(bed, 45.0 * island, group * smoothstep(0.5, 0.76, island));
            }
            relief = lerp(bed, relief, shore);

            float2 m = xz / _MassifSpacing + 53.0;
            float massif = smoothstep(0.77, 0.95, TerrainValueNoise(m + (TerrainValueNoise(m * 3.1) - 0.5) * 0.35)) * smoothstep(0.22, 0.37, sea);
            float ridges = 1.0 - abs(TerrainValueNoise(p * 2.2 + 91.0) * 2.0 - 1.0);
            float spurs = 1.0 - abs(TerrainValueNoise(p * 5.7 + 23.0) * 2.0 - 1.0);
            relief += massif * _MassifHeight * (0.3 + 0.4 * ridges + 0.3 * ridges * spurs);

            // The range takes little of it, as in RangeCalmJob.cs.
            float blend = RavineBlend(xz.y);
            return lerp(relief, 20.0, 0.85 * smoothstep(0.0, 0.2, blend) * (1.0 - smoothstep(0.93, 1.0, blend)));
        }

        float2 ExploredUV(float2 xz)
        {
            return float2(frac(xz.x * _ExploredArea.x), xz.y * _ExploredArea.y + _ExploredArea.z);
        }

        // The mips carry the edge of the explored land on into the unknown and fade it there.
        float BackdropRelief(float2 xz)
        {
            float2 uv = ExploredUV(xz);
            float2 known = SAMPLE_TEXTURE2D_LOD(_ExploredRelief, sampler_ExploredRelief, uv, 0).xy;
            if (known.y > 0.999) return known.x;

            float relief = UnexploredRelief(xz);
            [unroll]
            for (int mip = 4; mip > 0; mip--)
            {
                float2 wide = SAMPLE_TEXTURE2D_LOD(_ExploredRelief, sampler_ExploredRelief, uv, min((float)mip, _ExploredArea.w)).xy;
                relief = lerp(relief, wide.x / max(wide.y, 1e-3), smoothstep(0.0, 1.0, wide.y));
            }
            return lerp(relief, known.x / max(known.y, 1e-3), smoothstep(0.0, 1.0, known.y));
        }

        BackdropLand LandAt(float2 xz)
        {
            BackdropLand land;
            float2 uv = ExploredUV(xz);
            float relief = BackdropRelief(xz);
            float blend = RavineBlend(xz.y);
            float water = _BackdropExtent.z;

            const float step = 32.0;
            land.slope = float2(BackdropRelief(xz + float2(step, 0.0)), BackdropRelief(xz + float2(0.0, step))) - relief;
            land.slope /= step;

            float2 spread = float2(TerrainValueNoise(xz / (_HillSize * 3.7) + 7.0), TerrainValueNoise(xz / (_HillSize * 3.7) + 41.0)) - 0.5;
            land.climate = _BackdropClimate.xy + spread * 2.0 * _ClimateSpread;
            land.dry = (relief - water) * 0.1;
            [unroll]
            for (int mip = 3; mip >= 0; mip--)
            {
                float4 seen = SAMPLE_TEXTURE2D_LOD(_ExploredGround, sampler_ExploredRelief, uv, min((float)mip, _ExploredArea.w));
                float mark = smoothstep(0.0, 1.0, seen.a);
                land.climate = lerp(land.climate, seen.rg / max(seen.a, 1e-3), mark);
                land.dry = lerp(land.dry, 1.0 - 2.0 * seen.b / max(seen.a, 1e-3), mark);
            }

            float surface = RavineSurface(xz);
            bool shore = blend <= 0.0 || blend >= 1.0 || surface < 60.0;
            if (!shore) land.dry = 1.0;
            else relief = max(relief, water);
            land.groundWS = float3(xz.x, surface + relief, xz.y);
            return land;
        }

        void BackdropVertex(BackdropAttributes input, out BackdropLand land, out float3 drawnWS, out float trueDistance)
        {
            land = LandAt(TransformObjectToWorld(float3(input.positionOS.x, 0.0, input.positionOS.z * _BackdropSide)).xz);
            float3 p = land.groundWS;

            float3 toVertex = p - _WorldSpaceCameraPos;
            trueDistance = length(toVertex);
            float farPlane = _ProjectionParams.z;
            float start = farPlane * _PullStart;
            float limit = farPlane * max(_PullLimit, _PullStart);
            float pulled = trueDistance <= start
                ? trueDistance
                : start + (limit - start) * (trueDistance - start) / (trueDistance - start + farPlane);
            drawnWS = _WorldSpaceCameraPos + toVertex * (pulled / max(trueDistance, 1e-4));
        }

        float4 BackdropPositionCS(float3 drawnWS)
        {
            float4 positionCS = TransformWorldToHClip(drawnWS);
            float farDepth = positionCS.w * UNITY_RAW_FAR_CLIP_VALUE;
            positionCS.z = farDepth + (positionCS.z - farDepth) * (1.0 / 4096.0);
            return positionCS;
        }

        float2 RidgeSlope(float3 groundWS)
        {
            float blend = RavineBlend(groundWS.z);
            if (blend <= 0.0 || blend >= 1.0) return 0.0;

            const float step = 20.0;
            float2 rise = float2(
                RavineSurface(groundWS.xz + float2(step, 0.0)) - RavineSurface(groundWS.xz - float2(step, 0.0)),
                RavineSurface(groundWS.xz + float2(0.0, step)) - RavineSurface(groundWS.xz - float2(0.0, step)));
            return rise / (2.0 * step);
        }

        float3 NormalOfSlope(float2 slope)
        {
            return normalize(float3(-slope.x, 1.0, -slope.y));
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
                float4 slopeClimate : TEXCOORD1;
                float2 dryDistance : TEXCOORD2;
            };

            Varyings vert(BackdropAttributes input)
            {
                Varyings output;
                BackdropLand land;
                float3 drawnWS;
                BackdropVertex(input, land, drawnWS, output.dryDistance.y);
                output.groundWS = land.groundWS;
                output.slopeClimate = float4(land.slope, land.climate);
                output.dryDistance.x = land.dry;
                output.positionCS = BackdropPositionCS(drawnWS);
                return output;
            }

            // Slope of small relief that the mesh is too coarse for; it fades before it gets smaller than a pixel.
            float2 FineSlope(float2 xz, float wave, float footprint)
            {
                float fade = saturate(1.5 - 3.0 * footprint / wave);
                if (fade <= 0.0) return 0.0;
                float2 p = xz / wave;
                float at = TerrainValueNoise(p);
                return (float2(TerrainValueNoise(p + float2(0.25, 0.0)), TerrainValueNoise(p + float2(0.0, 0.25))) - at) * 4.0 * fade;
            }

            // The range shades its own slopes. The steps grow with the distance.
            float RangeSun(float3 groundWS, float3 sunDir)
            {
                if (sunDir.y <= 0.0) return 1.0;
                float light = 1.0;
                float distance = 90.0;
                [unroll]
                for (int i = 0; i < 7; i++)
                {
                    float3 at = groundWS + sunDir * distance;
                    light = min(light, 0.5 + (at.y - RavineRidgeRough(at.xz)) / (0.09 * distance));
                    distance *= 1.75;
                }
                return smoothstep(0.0, 1.0, light);
            }

            float3 SkyBehind(float3 dirWS)
            {
                SkyParams params = SkyOfGlobals();
                SkyAir air = SkyAirAt(params, normalize(float3(dirWS.x, max(dirWS.y, 0.02), dirWS.z)), normalize(_MainLightPosition.xyz), _MainLightColor.rgb);
                float3 sky = SkyFinish(params, air, air.color, _LightningFlash);
                return lerp(sky, Luminance(sky) * 0.6, saturate(_WaterReflection.y));
            }

            // Haze lies low: a look at the crest passes less of it than a look at the foot.
            float HazeAmount(float3 groundWS, float trueDistance)
            {
                float a = max(_WorldSpaceCameraPos.y, 0.0) / _HazeTop;
                float b = max(groundWS.y, 0.0) / _HazeTop;
                float air = abs(b - a) < 0.01 ? exp(-a) : (exp(-a) - exp(-b)) / (b - a);
                float haze = 1.0 - exp(-_BackdropHaze * trueDistance * air);

                // The mesh dissolves before it ends.
                float along = abs(groundWS.x - _WorldSpaceCameraPos.x) / _BackdropExtent.x;
                float across = abs(groundWS.z) / _BackdropExtent.y;
                return max(haze, smoothstep(0.55, 0.97, max(along, across)));
            }

            half4 frag(Varyings input) : SV_Target
            {
                float3 rockPosition = input.groundWS * _RockScale;
                float3 rockDx = ddx(rockPosition);
                float3 rockDy = ddy(rockPosition);

                float2 xz = input.groundWS.xz;
                float footprint = max(length(ddx(xz)), length(ddy(xz)));
                float blend = RavineBlend(xz.y);
                bool wall = blend > 0.0 && blend < 1.0;

                float2 fine = FineSlope(xz, 170.0, footprint) + FineSlope(xz + 13.0, 61.0, footprint) * 0.7;
                float2 slope = input.slopeClimate.xy + RidgeSlope(input.groundWS);
                float steep = saturate(length(slope));
                slope += fine * lerp(0.12, _GullyStrength, wall ? steep : 0.0);
                float3 normalWS = NormalOfSlope(slope);
                float3 toGround = input.groundWS - _WorldSpaceCameraPos;
                float3 dirWS = toGround / max(length(toGround), 1e-3);

                float2 climate = input.slopeClimate.zw;
                climate.x -= _PlateauCooling * blend;
                BiomeBlend biome = BiomeTop2(climate);
                float3 albedo = SAMPLE_TEXTURE2D_ARRAY(_BiomeAlbedo, sampler_BiomeAlbedo, xz * _TexScale, biome.layerA).rgb;
                albedo *= _BiomeTint[biome.indexA].rgb * biome.weightA + _BiomeTint[biome.indexB].rgb * biome.weightB;
                albedo *= 0.8 + 0.4 * TerrainValueNoise(xz / 310.0);

                // Sediment of the streams at the foot of the range, drawn out down the slope.
                float fan = wall ? smoothstep(0.0, 0.02, blend) * (1.0 - smoothstep(0.13, 0.42, blend)) : 0.0;
                if (fan > 0.0)
                {
                    float streaks = TerrainValueNoise(float2(xz.x / 95.0 + TerrainValueNoise(xz / 700.0) * 5.0, xz.y / 1300.0));
                    albedo = lerp(albedo, _ScreeColor.rgb * 0.45, fan * smoothstep(0.25, 0.75, streaks) * (1.0 - steep) * 0.8);
                }

                float rockMask = smoothstep(_RockSlopeMin, _RockSlopeMax, 1.0 - saturate(normalWS.y));
                UNITY_BRANCH
                if (rockMask > 0.001)
                {
                    bool xSide = abs(normalWS.x) > abs(normalWS.z);
                    float2 uv = xSide ? rockPosition.zy : rockPosition.xy;
                    float2 dx = xSide ? rockDx.zy : rockDx.xy;
                    float2 dy = xSide ? rockDy.zy : rockDy.xy;
                    float3 rock = SampleRavineRock(TEXTURE2D_ARGS(_RockTex, sampler_RockTex), uv, dx, dy) * _RockColor.rgb * lerp(1.0, _RangeRock, smoothstep(0.0, 0.1, blend));
                    albedo = lerp(albedo, rock, rockMask);
                }
                albedo = lerp(albedo, _SnowColor.rgb, SnowCover(input.groundWS, normalWS));

                Light mainLight = GetMainLight();
                float day = 1.0 - saturate(_WorldNightBlend);
                float sun = saturate(dot(normalWS, mainLight.direction)) * day;
                UNITY_BRANCH
                if (wall && sun > 0.0) sun *= lerp(1.0, RangeSun(input.groundWS, mainLight.direction), smoothstep(0.0, 0.05, blend));
                float3 lighting = mainLight.color * sun + SampleSH(normalWS) * lerp(_NightAmbient, 1.0, day * day);
                float3 color = albedo * lighting;

                float shore = (TerrainValueNoise(xz / 47.0) - 0.5) * 0.5 * saturate(1.5 - footprint / 24.0);
                float water = 1.0 - smoothstep(-0.08, 0.08, input.dryDistance.x + shore);
                UNITY_BRANCH
                if (water > 0.0)
                {
                    float mirror = 0.04 + 0.96 * pow(1.0 - saturate(-dirWS.y), 5.0);
                    float3 lake = _WaterColor.rgb * (mainLight.color * saturate(mainLight.direction.y) * day + SampleSH(float3(0.0, 1.0, 0.0)) * day);
                    color = lerp(color, lerp(lake, SkyBehind(float3(dirWS.x, abs(dirWS.y), dirWS.z)), mirror), water);
                }

                color = lerp(color, SkyBehind(dirWS), HazeAmount(input.groundWS, input.dryDistance.y));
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
                BackdropLand land;
                float3 drawnWS;
                float trueDistance;
                BackdropVertex(input, land, drawnWS, trueDistance);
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
                BackdropLand land;
                float3 drawnWS;
                float trueDistance;
                BackdropVertex(input, land, drawnWS, trueDistance);
                output.normalWS = NormalOfSlope(land.slope + RidgeSlope(land.groundWS));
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
