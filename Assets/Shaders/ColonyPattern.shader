Shader "TheRavine/ColonyPattern"
{
    SubShader
    {
        Tags { "RenderPipeline"="UniversalPipeline" "RenderType"="TransparentCutout" "Queue"="AlphaTest" }
        Pass
        {
            Cull Off
            ZWrite On
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma instancing_options assumeuniformscaling maxcount:128
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
            #include "Packages/com.unity.render-pipelines.core/ShaderLibrary/Color.hlsl"

            UNITY_INSTANCING_BUFFER_START(Emblems)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Field)
                UNITY_DEFINE_INSTANCED_PROP(float4, _Ink)
            UNITY_INSTANCING_BUFFER_END(Emblems)

            struct Vertex { float3 pos : POSITION; float2 uv : TEXCOORD0; UNITY_VERTEX_INPUT_INSTANCE_ID };
            struct Varyings
            {
                float4 pos : SV_POSITION;
                float2 uv : TEXCOORD0;
                float4 field : TEXCOORD1;
                float4 ink : TEXCOORD2;
            };

            Varyings Vert(Vertex input)
            {
                UNITY_SETUP_INSTANCE_ID(input);
                Varyings o;
                o.pos = TransformObjectToHClip(input.pos);
                o.uv = input.uv;
                o.field = UNITY_ACCESS_INSTANCED_PROP(Emblems, _Field);
                o.ink = UNITY_ACCESS_INSTANCED_PROP(Emblems, _Ink);
                #ifndef UNITY_COLORSPACE_GAMMA
                    o.field.rgb = SRGBToLinear(o.field.rgb);
                    o.ink.rgb = SRGBToLinear(o.ink.rgb);
                #endif
                return o;
            }

            float Motif(float2 p, float shape)
            {
                float2 a = abs(p);
                if (shape < 0.5) return abs(length(p) - 0.47) - 0.15;
                if (shape < 1.5) return max(a.x - 0.65, abs(p.y + a.x - 0.32) - 0.20);
                if (shape < 2.5) return max(a.y - 0.56, min(a.x, abs(a.x - 0.46)) - 0.12);
                if (shape < 3.5) return length(a - 0.32) - 0.22;
                if (shape < 4.5) return max(min(a.x, a.y) - 0.18, max(a.x, a.y) - 0.66);
                return a.x + a.y - 0.68;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float2 p = i.uv * 2 - 1;
                float edge = length(p);
                if (i.ink.w > 0.5)
                {
                    // Staff and swallowtail, with the charge centred on the uncut cloth.
                    if (i.uv.x < 0.045) return half4(i.field.rgb, 1);
                    p = (i.uv - float2(0.39, 0.66)) / 0.33;
                    edge = max(abs(p.y), (i.uv.x + 0.17 * (1 - abs(p.y))) / 0.99);
                }
                clip(1 - edge);
                float d = min(Motif(p, i.field.w), abs(edge - 0.86) - 0.05);
                float aa = max(fwidth(d) * 0.55, 0.001);
                return half4(lerp(i.ink.rgb, i.field.rgb, smoothstep(-aa, aa, d)), 1);
            }
            ENDHLSL
        }
    }
}
