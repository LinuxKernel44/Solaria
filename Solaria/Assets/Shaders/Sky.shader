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

                if (d.y > 0.01)
                {
                    float2 p = d.xz / (d.y + 0.12) * 1.6 + _SolarWind.xz * _Time.y * 0.012;
                    float shape = SolarFbm(p + SolarFbm(p * 2.1, 5) * 0.6, 5);
                    float c = smoothstep(0.74 - _SolarCloud * 0.55, 0.98 - _SolarCloud * 0.4, shape);
                    float lit = saturate(0.55 + (shape - SolarFbm(p + sun.xz * 0.18, 5)) * 3);
                    half3 cloud = lerp(half3(0.62, 0.68, 0.8), half3(1.08, 1.05, 1.0), lit);
                    cloud = lerp(cloud, cloud * half3(0.36, 0.39, 0.46), _SolarStorm);
                    cloud += half3(1, 0.8, 0.55) * pow(cosSun, 8) * 0.25 * (1 - c);
                    sky = lerp(sky, cloud, c * saturate(d.y * 7));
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
