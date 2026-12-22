Shader "The Ravine/Weather/Cloud Mesh"
{
    Properties
    {
        [Header(Shape)]
        _Opacity ("Opacity", Range(0, 1)) = 0.95
        _EdgeSoftness ("Silhouette Softness", Range(0.05, 0.9)) = 0.45
        _NearFade ("Near Fade Distance", Float) = 350

        [Header(Light)]
        _CloudColor ("Color", Color) = (0.92, 0.94, 0.98, 1)
        _StormColor ("Storm Color", Color) = (0.2, 0.22, 0.28, 1)
        _StormDarken ("Storm Darkening", Range(0, 1)) = 0.6
        _Sun ("Sun Gain", Float) = 0.85
        _Ambient ("Ambient Gain", Float) = 0.9
        _Wrap ("Soft Wrap", Range(0, 1)) = 0.5
        _BaseShade ("Underside Shade", Range(0, 1)) = 0.35
        _DepthShade ("Crevice Shade", Range(0, 1)) = 0.35
        _Silver ("Silver Lining", Range(0, 2)) = 0.8
        _FlashColor ("Flash Color", Color) = (0.62, 0.7, 1.0, 1)
        _FlashGain ("Flash Gain", Float) = 3.2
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
            Name "CloudMesh"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite On
            ZTest LEqual
            Cull Back

            HLSLPROGRAM
            #pragma target 4.5
            #pragma vertex vert
            #pragma fragment frag

            #include "Assets/Shaders/Effects/WeatherCommon.hlsl"
            #include "Assets/Shaders/Effects/CloudMesh.hlsl"

            CBUFFER_START(UnityPerMaterial)
                float  _Opacity;
                float  _EdgeSoftness;
                float  _NearFade;
                float4 _CloudColor;
                float4 _StormColor;
                float  _StormDarken;
                float  _Sun;
                float  _Ambient;
                float  _Wrap;
                float  _BaseShade;
                float  _DepthShade;
                float  _Silver;
                float4 _FlashColor;
                float  _FlashGain;
            CBUFFER_END

            struct Varyings
            {
                float4 positionCS : SV_POSITION;
                float3 positionWS : TEXCOORD0;
                float3 normalWS : TEXCOORD1;
                float3 data : TEXCOORD2;
            };

            // Clouds are beyond the far plane: they are squeezed into a slice that starts at the far value
            // and ends behind anything RavineBackdrop can write (pull limit up to 0.999, depth over 4096).
            // Each cloud owns the part of the slice given by its rank, so clouds never cut into each other;
            // inside its part a cloud is ordered by distance. The bases of a layer share one plane: true depth would flicker there.
            static const float CloudRanks = 4096.0;

            float CloudSliceDepth(float viewDepth, float rank, float nearest)
            {
                #if UNITY_REVERSED_Z
                    float nearPlane = _ProjectionParams.y;
                    float farthestBackdrop = nearPlane * 0.001 / (0.999 * (_ProjectionParams.z - nearPlane)) / 4096.0;
                    // Linear in w, so after the division it is exact across a triangle.
                    return farthestBackdrop * 0.5 / CloudRanks * (rank * viewDepth + nearest);
                #else
                    return viewDepth * UNITY_RAW_FAR_CLIP_VALUE;
                #endif
            }

            // A view depth that no visible point of the cloud goes below; 0.4 is the cosine at the corner of a wide view.
            float CloudNearest(float3 center, float radius, float height)
            {
                float3 eye = _WorldSpaceCameraPos;
                float sphere = distance(center, eye) - radius;
                float gap = max(center.y - eye.y, eye.y - center.y - height);
                return 0.4 * max(max(sphere, gap), max(_NearFade * 0.2, 1.0));
            }

            bool CloudVisible(float3 center, float radius)
            {
                [unroll]
                for (int side = 0; side < 4; side++)
                    if (dot(unity_CameraWorldClipPlanes[side], float4(center, 1.0)) < -radius) return false;
                return true;
            }

            Varyings vert(uint vid : SV_VertexID, uint iid : SV_InstanceID)
            {
                int rank = _CloudInstanceStart + (int)iid;
                CloudInstance cloud = _CloudInstances[rank];
                float3 cloudBase = CloudBase(cloud);
                float scale = CloudEdgeScale(cloudBase);

                Varyings o = (Varyings)0;
                o.positionCS = WeatherCulled();
                float radius = (cloud.place.w + cloud.shape.x) * scale;
                if (scale <= 0.001 || !CloudVisible(cloudBase, radius)) return o;

                float depth;
                CloudTransform(vid, cloud, scale, o.positionWS, o.normalWS, depth);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.positionCS.z = CloudSliceDepth(o.positionCS.w, rank, CloudNearest(cloudBase, radius, cloud.shape.x * scale));
                float layer = cloud.place.y > _CloudLowTop ? 0.82 : 1.0;
                o.data = float3(depth, cloud.shape.w, layer);
                return o;
            }

            half4 frag(Varyings i) : SV_Target
            {
                float3 toPoint = i.positionWS - _WorldSpaceCameraPos;
                float distanceToEye = max(length(toPoint), 1e-3);
                float3 view = -toPoint / distanceToEye;
                float3 normal = normalize(i.normalWS);

                float horizon = 1.0 - smoothstep(0.55, 1.0, length(toPoint.xz) / max(_CloudEye.w, 1.0));
                float soft = smoothstep(0.02, _EdgeSoftness, abs(dot(normal, view)));
                float closeFade = smoothstep(_NearFade * 0.2, _NearFade, distanceToEye);
                float alpha = _Opacity * i.data.z * soft * closeFade * horizon;
                // An invisible edge must not write depth over what lies behind it.
                if (alpha <= 0.02) discard;

                Light sun = GetMainLight();
                float facing = saturate((dot(normal, sun.direction) + _Wrap) / (1.0 + _Wrap));
                float shade = (1.0 - _DepthShade * i.data.x) * (1.0 - _BaseShade * saturate(-normal.y));
                float rim = 1.0 - saturate(abs(dot(normal, view)));
                float towardSun = saturate(dot(-view, sun.direction));
                float silver = rim * rim * towardSun * towardSun * towardSun * towardSun * _Silver;

                half3 ambient = WeatherAmbient() * _Ambient;
                half3 lit = sun.color * (_Sun * 0.5 * facing);
                half3 body = _CloudColor.rgb * ((ambient + lit) * shade + sun.color * silver);

                float darkness = saturate(i.data.y);
                float storm = saturate(darkness * (_StormDarken + 0.4));
                body = lerp(body, _StormColor.rgb * (ambient + lit * 0.35) * shade, storm);
                body += _FlashColor.rgb * (_LightningFlash * _FlashGain * (0.35 + 0.65 * i.data.x));
                return half4(body, alpha);
            }
            ENDHLSL
        }
    }
}
