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

            float Fbm(float2 p)
            {
                float s = 0, a = 0.5;
                for (int i = 0; i < 5; i++) { s += a * ValueNoise(p); p = p * 2.03 + 17.1; a *= 0.5; }
                return s;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 d = normalize(i.dir);
                float3 sun = normalize(_SolarSun.xyz);
                half3 sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, pow(saturate(d.y), 0.55));
                float cosSun = saturate(dot(d, sun));
                sky += half3(1.0, 0.85, 0.6) * pow(cosSun, 12) * 0.22 * (1 - _SolarCloud);
                sky += half3(1.0, 0.95, 0.85) * smoothstep(0.9994, 0.9997, cosSun) * 14 * (1 - _SolarCloud);

                // arc-en-ciel à 42° du point opposé au soleil
                float angle = degrees(acos(clamp(dot(d, -sun), -1, 1)));
                float band = (angle - 40) / 2.6;
                if (_SolarRainbow > 0 && band > 0 && band < 1 && d.y > 0)
                {
                    half3 hue = saturate(abs(frac(0.75 * (1 - band) + half3(0, 0.667, 0.333)) * 6 - 3) - 1);
                    sky += hue * sin(band * 3.14159) * 0.34 * _SolarRainbow * saturate(d.y * 8);
                }

                if (d.y > 0.01)
                {
                    float2 p = d.xz / (d.y + 0.12) * 1.6 + _SolarWind.xz * _Time.y * 0.012;
                    float shape = Fbm(p + Fbm(p * 2.1) * 0.6);
                    float c = smoothstep(0.74 - _SolarCloud * 0.55, 0.98 - _SolarCloud * 0.4, shape);
                    float lit = saturate(0.55 + (shape - Fbm(p + sun.xz * 0.18)) * 3);
                    half3 cloud = lerp(half3(0.62, 0.68, 0.8), half3(1.08, 1.05, 1.0), lit);
                    cloud = lerp(cloud, cloud * half3(0.36, 0.39, 0.46), _SolarStorm);
                    cloud += half3(1, 0.8, 0.55) * pow(cosSun, 8) * 0.25 * (1 - c);
                    sky = lerp(sky, cloud, c * saturate(d.y * 7));
                }
                else
                    sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyHorizon.rgb * 0.55, saturate(-d.y * 3));
                return half4(sky, 1);
            }
            ENDHLSL
        }
    }
}
