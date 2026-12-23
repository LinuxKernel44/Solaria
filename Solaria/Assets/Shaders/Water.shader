Shader "Solaria/Water"
{
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Transparent" "Queue" = "Transparent" }
        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            Blend SrcAlpha OneMinusSrcAlpha
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile_fog
            #include "Common.hlsl"

            TEXTURE2D_FLOAT(_WorldHeight);
            SAMPLER(world_linear_clamp_sampler);

            struct Attributes { float4 positionOS : POSITION; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; };

            float GroundHeight(float2 xz)
            {
                float2 uv = xz / 4096.0;
                if (any(uv < 0) || any(uv > 1)) return -40;
                return SAMPLE_TEXTURE2D_LOD(_WorldHeight, world_linear_clamp_sampler, uv, 0).r * 1310.7 - 100.0;
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                float deep = saturate((p.y - GroundHeight(p.xz)) / 2);
                float t = _Time.y;
                p.y += (sin(p.x * 0.31 + t * 1.2) + sin(p.z * 0.43 + t * 1.6)) * 0.045 * deep * (1 + 2 * _SolarStorm);
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            float2 Slope(float2 p, float2 dir, float freq, float speed, float amp)
            {
                return dir * cos(dot(p, dir) * freq + _Time.y * speed) * amp;
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.positionWS;
                float ground = GroundHeight(p.xz);
                float depth = p.y - ground;
                half dug = step(depth, -0.4);                 // eau dans un trou : sous le sol d'origine
                half cave = saturate((-depth - 3) / 12);      // d'autant plus sombre qu'on est loin sous terre
                depth = dug > 0 ? 1.6 : max(depth, 0);

                float3 view = GetWorldSpaceNormalizeViewDir(p);
                float far = saturate(length(_WorldSpaceCameraPos - p) / 300);
                float2 q = p.xz + ValueNoise(p.xz * 0.12 + _Time.y * 0.15) * 3;
                float2 slope = Slope(q, float2(0.80, 0.60), 0.9, 1.7, 0.050) + Slope(q, float2(-0.45, 0.89), 1.7, 2.3, 0.038)
                             + Slope(q, float2(0.97, -0.24), 3.1, 3.1, 0.026) + Slope(q, float2(-0.90, -0.43), 0.37, 1.1, 0.045);
                slope *= (1 - far * 0.8) * (1 + 1.5 * _SolarStorm);
                float3 n = normalize(float3(-slope.x, 1, -slope.y));
                if (view.y < 0) n.y = -n.y;                   // vue de dessous

                Light sun = GetMainLight();
                half ndv = saturate(dot(n, view));
                half fresnel = 0.025 + 0.975 * pow(1 - ndv, 5);
                float3 r = reflect(-view, n);
                half3 sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, saturate(r.y * 1.6));
                half3 body = lerp(half3(0.09, 0.62, 0.56), half3(0.012, 0.17, 0.32), saturate(depth / 9));
                if (p.y > 3) body = lerp(half3(0.12, 0.48, 0.5), half3(0.02, 0.18, 0.24), saturate(depth / 6));
                body *= (0.55 + 0.45 * saturate(sun.direction.y)) * sun.color.g;
                if (dug > 0) { sky *= lerp(0.8, 0.12, cave); body *= lerp(0.95, 0.4, cave); }
                half3 color = lerp(body, sky, fresnel);
                color += sun.color * pow(saturate(dot(r, sun.direction)), 380) * 3 * (1 - dug) * (1 - _SolarCloud);

                float foamNoise = ValueNoise(p.xz * 1.7 + float2(_Time.y * 0.5, -_Time.y * 0.3));
                float surf = sin(depth * 9 - _Time.y * 2.2) * 0.5 + 0.5;
                half foam = (1 - dug) * saturate((0.55 - depth) * 2.4) * step(0.42, foamNoise + surf * 0.3);
                color = lerp(color, half3(0.95, 0.98, 1) * saturate(sun.color.g), foam * 0.8);

                half alpha = saturate(0.38 + depth * 0.17 + fresnel * 0.6 + foam);
                alpha *= saturate(depth * 6);                 // bord fondu avec la berge
                color = MixFog(color, i.fog);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
