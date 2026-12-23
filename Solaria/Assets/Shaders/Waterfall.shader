Shader "Solaria/Waterfall"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent+1" }
        Pass
        {
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #pragma multi_compile _ SOLARIA_FX
            #include "Common.hlsl"
            struct Attributes { float4 positionOS : POSITION; float2 uv : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float2 uv : TEXCOORD0; half fog : TEXCOORD1; };
            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.uv = v.uv;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target
            {
                float t = _Time.y;
                float streak = ValueNoise(float2(i.uv.x * 26, i.uv.y * 5 - t * 4.2));
                float clump = ValueNoise(float2(i.uv.x * 9 + 3, i.uv.y * 9 - t * 6.5));
                half white = saturate(streak * 0.7 + clump * 0.6 - 0.25 + i.uv.y * i.uv.y * 0.5);
                half3 color = lerp(half3(0.16, 0.52, 0.6), half3(0.95, 0.98, 1), white);
                color *= 0.5 + 0.5 * saturate(GetMainLight().color.g);
            #ifdef SOLARIA_FX
                float fine = ValueNoise(float2(i.uv.x * 70, i.uv.y * 16 - t * 11));
                color += white * white * smoothstep(0.55, 0.95, fine) * 0.9 * GetMainLight().color;   // sparkling spray
            #endif
                half edge = saturate(min(i.uv.x, 1 - i.uv.x) * 7);
                half alpha = edge * saturate(0.55 + white * 0.5) * saturate(i.uv.y * 10 + 0.4);
                return half4(MixFog(color, i.fog), alpha);
            }
            ENDHLSL
        }
    }
}
