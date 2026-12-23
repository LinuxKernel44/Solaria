Shader "Solaria/Foliage"
{
    Properties
    {
        _Albedo ("Feuillages", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "TransparentCutout" "Queue" = "AlphaTest" }
        Cull Off

        HLSLINCLUDE
        #include "Common.hlsl"
        TEXTURE2D_ARRAY(_Albedo); SAMPLER(sampler_Albedo);
        struct Attributes
        {
            float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 mat : TEXCOORD1; half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1;
            float3 uvLayer : TEXCOORD2; half4 color : COLOR; half fog : TEXCOORD3;
        };

        float3 Sway(float3 p, float weight)
        {
            float t = _Time.y * (1.3 + _SolarWind.w);
            float wave = sin(t + p.x * 0.37 + p.z * 0.29) + 0.4 * sin(t * 2.7 + p.x * 1.3 + p.y);
            p.xz += _SolarWind.xz * wave * weight * (0.06 + 0.22 * _SolarWind.w);
            return p;
        }

        half Cutout(Varyings i)
        {
            float2 texel = i.uvLayer.xy * 512;
            float mip = max(0, 0.5 * log2(max(dot(ddx(texel), ddx(texel)), dot(ddy(texel), ddy(texel)))));
            half4 c = SAMPLE_TEXTURE2D_ARRAY(_Albedo, sampler_Albedo, i.uvLayer.xy, (int)round(i.uvLayer.z));
            // le feuillage lointain garde sa densité
            half a = c.a * (1 + mip * 0.28);
            clip(a - 0.42);
            return a;
        }
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            AlphaToMask On
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.positionWS = Sway(TransformObjectToWorld(v.positionOS.xyz), v.color.a);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uvLayer = float3(v.uv, v.mat.x);
                // chaque pied a sa nuance
                float3 root = TransformObjectToWorld(float3(0, 0, 0));
                float h = Hash21(floor(root.xz * 3.1));
                o.color = half4(v.color.rgb * (0.86 + 0.28 * h) * lerp(half3(1, 1, 1), half3(1.12, 1.02, 0.78), saturate(h * 3 - 2)), 1);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                half a = Cutout(i);
                half3 albedo = SAMPLE_TEXTURE2D_ARRAY(_Albedo, sampler_Albedo, i.uvLayer.xy, (int)round(i.uvLayer.z)).rgb * i.color.rgb;
                float3 n = normalize(i.normalWS);
                Light sun = GetMainLight(TransformWorldToShadowCoord(i.positionWS));
                float3 view = GetWorldSpaceNormalizeViewDir(i.positionWS);
                half wrap = saturate(dot(n, sun.direction) * 0.6 + 0.4);
                half through = pow(saturate(dot(-view, sun.direction)), 4) * 0.7;
                half shadow = lerp(0.28, 1, sun.shadowAttenuation);
                half3 color = albedo * (SampleSH(n) * 1.05 + sun.color * (wrap + through) * shadow * 0.82);
                color = MixFog(color, i.fog);
                return half4(color, saturate((a - 0.42) / max(fwidth(a), 0.0001) + 0.5));
            }
            ENDHLSL
        }

        Pass
        {
            Name "Shadow"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            float3 _LightDirection;
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
                float3 p = Sway(TransformObjectToWorld(v.positionOS.xyz), v.color.a);
                o.positionCS = ShadowPositionCS(p, TransformObjectToWorldNormal(v.normalOS), _LightDirection);
                o.uvLayer = float3(v.uv, v.mat.x);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { Cutout(i); return 0; }
            ENDHLSL
        }
    }
}
