Shader "Solaria/Sky"
{
    SubShader
    {
        Tags { "Queue" = "Background" "RenderType" = "Background" "PreviewType" = "Skybox" }
        Cull Off
        ZWrite Off
        Pass
        {
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ SOLARIA_FX
            #include "Common.hlsl"

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 dir : TEXCOORD0; };

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                o.dir = v.positionOS.xyz;
                return o;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sun = normalize(_SolarSun.xyz);
            #ifdef SOLARIA_FX
                return half4(SkyRadiance(_WorldSpaceCameraPos, d, true) + RainbowColor(d, sun), 1);
            #else
                half3 sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, pow(saturate(d.y), 0.55));
                float cosSun = saturate(dot(d, sun));
                sky += half3(1.0, 0.85, 0.6) * pow(cosSun, 12) * 0.22 * (1 - _SolarCloud);
                sky += half3(1.0, 0.95, 0.85) * smoothstep(0.9994, 0.9997, cosSun) * 14 * (1 - _SolarCloud);

                sky += RainbowColor(d, sun);

                if (d.y > 0.005)
                {
                    half4 cloud = CloudLayer(_WorldSpaceCameraPos, d, sun);
                    sky = lerp(sky, cloud.rgb, cloud.a);
                }
                else
                    sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyHorizon.rgb * 0.55, saturate(-d.y * 3));
                return half4(sky, 1);
            #endif
            }
            ENDHLSL
        }
    }
}
