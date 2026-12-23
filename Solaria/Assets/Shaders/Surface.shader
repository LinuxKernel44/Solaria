Shader "Solaria/Surface"
{
    Properties
    {
        _Albedo ("Materials", 2DArray) = "" {}
        _Normals ("Normals", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" }

        HLSLINCLUDE
        #include "Common.hlsl"
        struct Attributes
        {
            float4 positionOS : POSITION; float3 normalOS : NORMAL; float2 uv : TEXCOORD0; float2 mat : TEXCOORD1; half4 color : COLOR;
            UNITY_VERTEX_INPUT_INSTANCE_ID
        };
        struct Varyings
        {
            float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1;
            float4 uvMat : TEXCOORD2; half4 color : COLOR; half fog : TEXCOORD3;
        };
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog
            #pragma multi_compile _ SOLARIA_FX

            TEXTURE2D_ARRAY(_Albedo); SAMPLER(sampler_Albedo);
            TEXTURE2D_ARRAY(_Normals); SAMPLER(sampler_Normals);

            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.uvMat = float4(v.uv, v.mat);
                o.color = v.color;
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 n = normalize(i.normalWS);
                half3 albedo = i.color.rgb;
                int layer = (int)round(i.uvMat.z);
                float2 uv = i.uvMat.xy;
                if (layer >= 0)
                {
                    albedo *= SAMPLE_TEXTURE2D_ARRAY(_Albedo, sampler_Albedo, uv, layer).rgb;
                    half3 t = SAMPLE_TEXTURE2D_ARRAY(_Normals, sampler_Normals, uv, layer).rgb * 2 - 1;
                    // tangent frame rebuilt from screen derivatives
                    float3 dp1 = ddx(i.positionWS), dp2 = ddy(i.positionWS);
                    float2 du1 = ddx(uv), du2 = ddy(uv);
                    float3 a = cross(dp2, n), b = cross(n, dp1);
                    float3 tangent = a * du1.x + b * du2.x, bitangent = a * du1.y + b * du2.y;
                    float scale = rsqrt(max(max(dot(tangent, tangent), dot(bitangent, bitangent)), 1e-12));
                    n = normalize(tangent * scale * t.x + bitangent * scale * t.y + n * t.z);
                }
                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo * (1 - 0.2 * _SolarWetness);
                s.smoothness = saturate(i.uvMat.w + 0.35 * _SolarWetness);
                s.occlusion = 1;
                s.alpha = 1;
                InputData input = MakeInput(i.positionWS, n, i.positionCS, i.fog);
                half4 color = UniversalFragmentPBR(input, s);
            #ifdef SOLARIA_FX
                float3 view = input.viewDirectionWS;
                Light sunLight = GetMainLight(input.shadowCoord);
                // reflective materials and rain-soaked tops mirror the sky
                half mirror = saturate((s.smoothness - 0.45) * 1.8) * saturate(n.y * 2 + 1);
                half fresnel = 0.04 + 0.96 * pow(1 - saturate(dot(n, view)), 5);
                UNITY_BRANCH if (mirror > 0.01)
                {
                    float3 r = reflect(-view, n);
                    color.rgb = lerp(color.rgb, SkyRadiance(i.positionWS, r, false), mirror * fresnel);
                }
                // soft rim of sunlight around silhouettes
                half rim = pow(1 - saturate(dot(n, view)), 4) * saturate(dot(-view, sunLight.direction) + 0.3);
                color.rgb += s.albedo * sunLight.color * rim * sunLight.shadowAttenuation * 0.7;
                color.rgb *= CloudShadow(i.positionWS);
            #endif
                color.rgb = MixFog(color.rgb, i.fog);
                return half4(color.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Shadow"
            Tags { "LightMode" = "ShadowCaster" }
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            float3 _LightDirection;
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
                o.positionCS = ShadowPositionCS(TransformObjectToWorld(v.positionOS.xyz), TransformObjectToWorldNormal(v.normalOS), _LightDirection);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return 0; }
            ENDHLSL
        }

        Pass
        {
            Name "Depth"
            Tags { "LightMode" = "DepthOnly" }
            ColorMask R
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_instancing
            Varyings Vert(Attributes v)
            {
                UNITY_SETUP_INSTANCE_ID(v);
                Varyings o = (Varyings)0;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }
    }
}
