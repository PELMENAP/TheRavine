Shader "The Ravine/Biosphere/MyceliumWeb"
{
    Properties
    {
        _BaseColor ("Color", Color) = (0.86, 0.82, 0.72, 1)
        _WebAlpha ("Web Alpha", Range(0, 1)) = 0.45
        _WebSize ("Web Patch Size", Float) = 3.2
    }

    SubShader
    {
        Tags
        {
            "RenderType" = "Transparent"
            "Queue" = "Transparent-10"
            "RenderPipeline" = "UniversalPipeline"
        }

        HLSLINCLUDE
        #pragma target 4.5

        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
        #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"
        #include "Assets/Shaders/Include/IndirectLight.hlsl"

        StructuredBuffer<float4> _MyceliumInstances;
        float _InstanceOffset;

        CBUFFER_START(UnityPerMaterial)
            float4 _BaseColor;
            float _WebAlpha;
            float _WebSize;
        CBUFFER_END

        struct Attributes
        {
            float4 positionOS : POSITION;
            float2 uv : TEXCOORD0;
            uint instanceID : SV_InstanceID;
        };

        struct Varyings
        {
            float4 positionCS : SV_POSITION;
            float2 uv : TEXCOORD0;
            float density : TEXCOORD1;
            float fogFactor : TEXCOORD2;
        };

        float HyphaStrand(float2 p, float angle, float freq, float warp)
        {
            float s = sin(angle);
            float c = cos(angle);
            float2 q = float2(c * p.x - s * p.y, s * p.x + c * p.y);
            float wave = sin(q.x * freq + sin(q.y * freq * 0.7 + warp) * 1.4);
            return pow(saturate(1.0 - abs(wave)), 8.0);
        }

        Varyings vert(Attributes input)
        {
            Varyings output;
            float4 instance = _MyceliumInstances[(uint)_InstanceOffset + input.instanceID];
            float scale = _WebSize * (0.75 + 0.5 * saturate(instance.w));
            float3 posWS = instance.xyz + float3(input.positionOS.x * scale, 0.0, input.positionOS.z * scale);
            output.positionCS = TransformWorldToHClip(posWS);
            output.uv = input.uv;
            output.density = saturate(instance.w);
            output.fogFactor = ComputeFogFactor(output.positionCS.z);
            return output;
        }

        half4 frag(Varyings input) : SV_Target
        {
            float2 p = input.uv * 2.0 - 1.0;
            float r = length(p);
            float radial = smoothstep(1.0, 0.25, r);

            float h0 = HyphaStrand(p, 0.35, 10.5, 0.4);
            float h1 = HyphaStrand(p, 1.42, 13.0, 1.7);
            float h2 = HyphaStrand(p, 2.38, 16.0, 2.9);
            float veil = smoothstep(0.95, 0.0, r) * 0.16;
            float web = saturate(max(max(h0, h1), h2) * 0.85 + veil) * radial;

            float alpha = web * input.density * _WebAlpha * _BaseColor.a;
            clip(alpha - 0.01);

            float3 normalWS = float3(0.0, 1.0, 0.0);
            Light mainLight = GetMainLight();
            float ndl = saturate(dot(normalWS, mainLight.direction));
            float3 ambient = IndirectLight(normalWS, input.positionCS);
            float3 color = _BaseColor.rgb * (mainLight.color * ndl * 0.65 + ambient);
            color = MixFog(color, input.fogFactor);
            return half4(color, alpha);
        }
        ENDHLSL

        Pass
        {
            Name "MyceliumWebForward"
            Tags { "LightMode" = "UniversalForward" }

            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            ZTest LEqual
            Cull Off
            Offset -1, -1

            HLSLPROGRAM
            #pragma vertex vert
            #pragma fragment frag
            #pragma multi_compile_fragment _ _SCREEN_SPACE_IRRADIANCE
            #pragma multi_compile_fog
            ENDHLSL
        }
    }

    Fallback Off
}
