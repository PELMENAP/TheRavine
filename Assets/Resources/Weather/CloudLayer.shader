Shader "The Ravine/Weather/Cloud Layer"
{
    Properties
    {
        [Header(Shape)]
        _Scale ("Fine Detail Scale", Float) = 0.0016
        _Scroll ("Drift Speed", Float) = 4
        _Softness ("Edge Softness", Range(0.02, 0.5)) = 0.14
        _Opacity ("Opacity", Range(0, 1)) = 0.92
        _LowCloudCoreOpacity ("Low Cloud Core Opacity", Range(0, 1)) = 1
        _Erosion ("Silhouette Erosion", Range(0, 1.5)) = 1
        _EdgeWarp ("Silhouette Warp", Range(0, 1)) = 0.7

        [Header(Volume)]
        _Powder ("Powder Edge Lightening", Range(0, 1)) = 0.6
        _Silver ("Silver Lining", Range(0, 2)) = 0.8
        _BaseDark ("Dark Thick Cores", Range(0, 1)) = 0.35
        _Extinction ("Extinction Per Unit", Float) = 0.01
        _CirrusThickness ("Cirrus Thickness", Range(60, 120)) = 90
        _CirrusWarp ("Cirrus Warp", Range(0, 2)) = 1
        _CirrusShade ("Cirrus Self Shadow", Range(0, 1)) = 0.3
        _MarchSteps ("March Steps", Range(4, 12)) = 10
        _StepGrowth ("Step Spacing Growth", Range(1, 3)) = 1.6
        _SlabBase ("Flat Base Height", Range(0.02, 0.5)) = 0.15
        _SlabTop ("Lowest Top Height", Range(0.1, 1)) = 0.3
        _BaseShade ("Underside Shade", Range(0, 1)) = 0.35

        [Header(Light)]
        _CloudColor ("Color", Color) = (0.92, 0.94, 0.98, 1)
        _StormColor ("Storm Color", Color) = (0.2, 0.22, 0.28, 1)
        _StormDarken ("Storm Darkening", Range(0, 1)) = 0.9
        _Sun ("Sun Gain", Float) = 0.85
        _Ambient ("Ambient Gain", Float) = 0.9
        _StepLength ("Sun Step", Float) = 90
        _Absorb ("Absorption", Float) = 0.55
        _FlashColor ("Flash Color", Color) = (0.62, 0.7, 1.0, 1)
        _FlashGain ("Flash Gain", Float) = 3.2

        [Header(Debug)]
        [Toggle(_CLOUD_DEBUG_DENSITY)] _DebugDensity ("Density Only", Float) = 0
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-2"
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
                float  _Scale;
                float  _Scroll;
                float  _Softness;
                float  _Opacity;
                float  _LowCloudCoreOpacity;
                float  _Erosion;
                float  _EdgeWarp;
                float  _Powder;
                float  _Silver;
                float  _BaseDark;
                float  _Extinction;
                float  _CirrusThickness;
                float  _CirrusWarp;
                float  _CirrusShade;
                float  _MarchSteps;
                float  _StepGrowth;
                float  _SlabBase;
                float  _SlabTop;
                float  _BaseShade;
                float4 _CloudColor;
                float4 _StormColor;
                float  _StormDarken;
                float  _Sun;
                float  _Ambient;
                float  _StepLength;
                float  _Absorb;
                float4 _FlashColor;
                float  _FlashGain;
            CBUFFER_END

            float4 _CloudPlane;
            float4 _CloudLayer;
            float4 _CloudSlab;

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

            float CloudSlabProfile(float coverage, float h)
            {
                float top = lerp(_SlabTop, 1.0, coverage);
                float rise = smoothstep(0.0, _SlabBase, h);
                float fall = 1.0 - smoothstep(top * 0.5, top, h);
                return coverage * rise * fall;
            }

            half4 ShadeSlab(Varyings i, float range, float fade, float2 filter, float detail, float layer, float clump, float2 shape)
            {
                float3 camera = _WorldSpaceCameraPos;
                float3 toPoint = i.positionWS - camera;
                float3 dir = toPoint / max(length(toPoint), 1e-3);
                float thickness = max(layer < 0.5 ? _CloudSlab.x : _CloudSlab.y, 1.0);
                float baseY = _CloudPlane.y;

                float safeY = dir.y < 0.0 ? min(dir.y, -1e-3) : max(dir.y, 1e-3);
                float tBase = (baseY - camera.y) / safeY;
                float tTop = (baseY + thickness - camera.y) / safeY;
                float t0 = max(min(tBase, tTop), 0.0);
                float t1 = min(max(tBase, tTop), t0 + _CloudPlane.x);
                float span = t1 - t0;
                if (span <= 0.0) discard;

                float stepScale = layer < 0.5 ? 1.0 : 0.8;
                int steps = clamp((int)(lerp(_MarchSteps, _MarchSteps * 0.5, smoothstep(0.35, 0.9, range)) * stepScale + 0.5), 4, 12);
                float invSteps = 1.0 / steps;
                float jitter = frac(52.9829189 * frac(dot(i.positionCS.xy, float2(0.06711056, 0.00583715))));
                float2 drift = CloudDrift(_CloudPlane.z, _Scroll, layer);

                float transmit = 1.0;
                float accSun = 0.0;
                float accDensity = 0.0;
                float3 accStorm = 0.0;
                float peak = 0.0;
                float bestContrib = 0.0;
                float2 bestXZ = 0.0;
                float bestH = 0.0;
                float bestD = 0.0;
                float bestCover = 0.0;
                float bestStorm = 0.0;

                [loop]
                for (int k = 0; k < steps; k++)
                {
                    float e0 = pow(k * invSteps, _StepGrowth);
                    float e1 = pow((k + 1) * invSteps, _StepGrowth);
                    float3 pos = camera + dir * (t0 + span * lerp(e0, e1, jitter));
                    float dt = span * (e1 - e0);
                    float h = saturate((pos.y - baseY) / thickness);

                    WeatherSample w = (WeatherSample)0;
                    if (layer < 0.5) w = SampleWeatherCloud(pos);
                    float cover = CloudCover(_CloudPlane.w, w.cloud, layer);
                    float2 cloudXZ = CloudWarpedPosition(pos.xz, drift, layer, filter);
                    float coverage = CloudCoverage(cloudXZ, detail, cover, layer, filter, _Scale, _Softness, clump, w.cloud, shape);
                    float d = CloudSlabProfile(coverage, h);
                    if (d <= 0.003) continue;

                    float stepT = exp(-d * _Extinction * dt);
                    float contrib = transmit * (1.0 - stepT);
                    accSun += contrib * lerp(1.0 - _BaseShade, 1.0, h);
                    accDensity += contrib * d;
                    accStorm += contrib * float3(w.cloud, w.charge, w.rain);
                    peak = max(peak, d);
                    if (contrib > bestContrib)
                    {
                        bestContrib = contrib;
                        bestXZ = cloudXZ;
                        bestH = h;
                        bestD = d;
                        bestCover = cover;
                        bestStorm = w.cloud;
                    }
                    transmit *= stepT;
                    if (transmit < 0.02) break;
                }

                float alpha = 1.0 - transmit;
                if (alpha <= 0.004) discard;
                #if defined(_CLOUD_DEBUG_DENSITY)
                    return half4(peak, peak, peak, fade);
                #endif

                float invAlpha = 1.0 / alpha;
                float sunMean = accSun * invAlpha;
                float dMean = accDensity * invAlpha;
                float3 stormMean = accStorm * invAlpha;

                Light sun = GetMainLight();
                float taps = layer < 0.5 ? 1.0 - smoothstep(0.5, 0.7, range) : 0.0;
                float sunTransmit = exp(-dMean * 1.5 * _Absorb);
                float powder = 1.0;
                float silver = 0.0;
                if (taps > 0.01)
                {
                    float2 sunStep = CloudRotate(sun.direction.xz / max(sun.direction.y, 0.2) * _StepLength);
                    float hStep = _StepLength / thickness;
                    float tapNear = CloudSlabProfile(CloudCoverage(bestXZ + sunStep, 0.0, bestCover, layer, filter, _Scale, _Softness, clump, bestStorm, shape), bestH + hStep);
                    float tapMid = CloudSlabProfile(CloudCoverage(bestXZ + sunStep * 2.0, 0.0, bestCover, layer, filter, _Scale, _Softness, clump, bestStorm, shape), bestH + hStep * 2.0);
                    float tapFar = CloudSlabProfile(CloudCoverage(bestXZ + sunStep * 4.0, 0.0, bestCover, layer, filter, _Scale, _Softness, clump, bestStorm, shape), bestH + hStep * 4.0);
                    float lightDepth = lerp(dMean * 1.5, tapNear + tapMid + tapFar, taps);
                    sunTransmit = exp(-lightDepth * _Absorb);
                    powder = lerp(1.0, 1.0 - exp(-bestD * 3.0), _Powder * taps);
                    float rim = saturate(bestD - tapNear);
                    silver = rim * rim * _Silver * taps;
                }

                half3 ambient = WeatherAmbient() * _Ambient;
                half3 lit = sun.color * (_Sun * (sunTransmit * powder * sunMean + silver));
                half3 body = _CloudColor.rgb * (ambient + lit);
                body *= 1.0 - _BaseDark * smoothstep(0.3, 1.0, peak);
                float storm = saturate(max(stormMean.x * 0.7, stormMean.y) * _StormDarken + stormMean.z * 0.4);
                body = lerp(body, _StormColor.rgb * (ambient + lit * 0.35), storm);
                body += _FlashColor.rgb * (_LightningFlash * _FlashGain * (0.35 + dMean));

                float opacity = alpha * _Opacity * (1.0 - layer * 0.18);
                if (layer < 0.5)
                    opacity = max(opacity, smoothstep(0.38, 0.55, peak) * _LowCloudCoreOpacity * alpha);
                return half4(body, opacity * fade);
            }

            half4 ShadeCirrus(Varyings i, float fade, float2 filter, float detail, float layer)
            {
                float3 toPoint = i.positionWS - _WorldSpaceCameraPos;
                float3 dir = toPoint / max(length(toPoint), 1e-3);
                float2 cloudXZ = CloudWarpedPosition(i.positionWS.xz, CloudDrift(_CloudPlane.z, _Scroll, layer), layer, filter);
                float cover = CloudCover(_CloudPlane.w, 0.0, layer);
                float density = CloudCirrus(cloudXZ, detail, cover, filter, _Softness, _CirrusWarp);
                if (density <= 0.004) discard;
                #if defined(_CLOUD_DEBUG_DENSITY)
                    return half4(density, density, density, fade);
                #endif

                Light sun = GetMainLight();
                float2 sunStep = sun.direction.xz / max(sun.direction.y, 0.2) * (_StepLength * 2.0);
                float tap = CloudCirrus(cloudXZ + sunStep, 0.0, cover, filter, _Softness, _CirrusWarp);
                float sunTransmit = exp(-tap * _Absorb * _CirrusShade * 4.0);
                float silver = saturate(density - tap) * _Silver;

                half3 ambient = WeatherAmbient() * _Ambient;
                half3 lit = sun.color * (_Sun * (sunTransmit + silver));
                half3 body = _CloudColor.rgb * (ambient + lit);
                body *= 1.0 - _BaseDark * smoothstep(0.3, 1.0, density);
                body += _FlashColor.rgb * (_LightningFlash * _FlashGain * (0.35 + density));

                float pathLength = max(_CirrusThickness, 1.0) / max(abs(dir.y), 0.1);
                float alpha = 1.0 - exp(-density * _Extinction * pathLength);
                return half4(body, alpha * _Opacity * fade);
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 toPoint = i.positionWS - _WorldSpaceCameraPos;
                float range = length(toPoint.xz) / max(_CloudPlane.x, 1.0);
                float fade = 1.0 - smoothstep(0.55, 1.0, range);

                float layer = _CloudLayer.x;
                float clump = _CloudLayer.y;
                float2 filter = CloudMipFilter(i.positionWS.xz, 3.0 * smoothstep(0.15, 1.0, range));
                if (fade <= 0.002) discard;
                float detail = 1.0 - smoothstep(0.35, 0.7, range);
                float2 shape = float2(_Erosion, _EdgeWarp);

                if (layer < 1.5) return ShadeSlab(i, range, fade, filter, detail, layer, clump, shape);
                return ShadeCirrus(i, fade, filter, detail, layer);
            }
            ENDHLSL
        }
    }
}
