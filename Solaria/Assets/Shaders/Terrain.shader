Shader "Solaria/Terrain"
{
    Properties
    {
        _Albedo ("Sols", 2DArray) = "" {}
        _Normals ("Reliefs", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Common.hlsl"
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; half2 extra : TEXCOORD2; };
        ENDHLSL

        Pass
        {
            Name "Forward"
            Tags { "LightMode" = "UniversalForward" }
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #pragma multi_compile _ _ADDITIONAL_LIGHTS
            #pragma multi_compile_fragment _ _SHADOWS_SOFT
            #pragma multi_compile_fog

            TEXTURE2D_FLOAT(_WorldHeight);          // pleine précision : les Mali lisent sinon à un mètre près
            TEXTURE2D(_Splat0);
            TEXTURE2D(_Splat1);
            TEXTURE2D(_TintMap);
            SAMPLER(world_linear_clamp_sampler);
            TEXTURE2D_ARRAY(_Albedo); SAMPLER(sampler_Albedo);
            TEXTURE2D_ARRAY(_Normals); SAMPLER(sampler_Normals);

            Varyings Vert(Attributes v)
            {
                Varyings o;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = TransformWorldToHClip(o.positionWS);
                o.normalWS = TransformObjectToWorldNormal(v.normalOS);
                o.extra = half2(v.color.r, ComputeFogFactor(o.positionCS.z));
                return o;
            }

            // échantillonnage triplanaire d'une couche (vertical seul sur les pentes douces)
            void Layer(int layer, float3 p, float3 n, float3 w, float3 dx, float3 dy, out half3 albedo, out float3 normal)
            {
                const float k = 0.28;
                half3 ty = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Albedo, sampler_Albedo, p.xz * k, layer, dx.xz * k, dy.xz * k).rgb;
                half3 ny = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Normals, sampler_Normals, p.xz * k, layer, dx.xz * k, dy.xz * k).rgb * 2 - 1;
                albedo = ty * w.y;
                normal = float3(ny.x + n.x, n.y, ny.y + n.z) * w.y;
                UNITY_BRANCH if (w.x > 0.02)
                {
                    half3 t = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Albedo, sampler_Albedo, p.zy * k, layer, dx.zy * k, dy.zy * k).rgb;
                    half3 m = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Normals, sampler_Normals, p.zy * k, layer, dx.zy * k, dy.zy * k).rgb * 2 - 1;
                    albedo += t * w.x;
                    normal += float3(n.x, m.y + n.y, m.x + n.z) * w.x;
                }
                UNITY_BRANCH if (w.z > 0.02)
                {
                    half3 t = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Albedo, sampler_Albedo, p.xy * k, layer, dx.xy * k, dy.xy * k).rgb;
                    half3 m = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Normals, sampler_Normals, p.xy * k, layer, dx.xy * k, dy.xy * k).rgb * 2 - 1;
                    albedo += t * w.z;
                    normal += float3(m.x + n.x, m.y + n.y, n.z) * w.z;
                }
            }

            half4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.positionWS;
                float3 n = normalize(i.normalWS);
                float2 uv = p.xz / 4096.0;
                float height = SAMPLE_TEXTURE2D(_WorldHeight, world_linear_clamp_sampler, uv).r * 1310.7 - 100.0;
                // au loin le maillage est grossier et passe sous la vraie surface : ce n'est pas du sous-sol
                float depth = distance(p, _WorldSpaceCameraPos) < 240 ? height - p.y : min(height - p.y, 0);
                half4 s0 = SAMPLE_TEXTURE2D(_Splat0, world_linear_clamp_sampler, uv);
                half4 s1 = SAMPLE_TEXTURE2D(_Splat1, world_linear_clamp_sampler, uv);
                half3 tint = SAMPLE_TEXTURE2D(_TintMap, world_linear_clamp_sampler, uv).rgb;

                float wobble = ValueNoise(p.xz * 0.23 + p.y * 0.11);
                half w[8] = { s0.r, s0.g, s0.b, s0.a, s1.r, s1.g, s1.b, s1.a };

                // falaises : la roche affleure
                half steep = saturate((0.74 - n.y + (wobble - 0.5) * 0.12) * 6);
                int rock = s1.g > 0.25 ? 5 : 4;
                for (int k = 0; k < 8; k++) w[k] *= 1 - steep;
                w[rock] += steep;

                int a = 0, b = 4;
                half wa = -1, wb = -1;
                for (int j = 0; j < 8; j++)
                {
                    half v = w[j];
                    if (v > wa) { b = a; wb = wa; a = j; wa = v; }
                    else if (v > wb) { b = j; wb = v; }
                }
                half blend = saturate(0.5 + (wa - wb) * 1.6 + (ValueNoise(p.xz * 0.9) - 0.5) * 0.7);
                if (wb < 0.02) blend = 1;

                half3 deep = half3(1, 1, 1);
                half under = saturate((depth - 0.45 + (wobble - 0.5) * 0.3) * 3);
                half refilled = step(0.5, i.extra.x);
                if (under > 0 || refilled > 0)
                {
                    float d = depth + (ValueNoise(p.xz * 0.09 + p.y * 0.3) - 0.5) * 3.0;
                    int l = 7;
                    half3 c = half3(1, 1, 1);
                    if (d > 9) { l = rock; c = half3(0.95, 0.93, 0.9); }
                    else if (d > 3.2) c = half3(1.35, 0.9, 0.6);          // argile
                    if (d > 70) c = half3(0.62, 0.6, 0.62);
                    if (d > 250) c = half3(0.34, 0.33, 0.4);
                    if (p.y < -497) { l = 4; c = half3(0.1, 0.09, 0.12); }
                    if (s1.g > 0.5 && d > 1 && d < 250) { l = 5; c = half3(1, 1, 1); }
                    if (refilled > 0 && d < 9) { l = 7; c = half3(0.9, 0.85, 0.8); under = 1; }
                    b = a; a = l;
                    blend = saturate(under * 1.2);
                    deep = c;
                }

                float3 weights = pow(abs(n), 6);
                weights /= weights.x + weights.y + weights.z;
                float3 dx = ddx(p), dy = ddy(p);
                half3 albedoA, albedoB = 0;
                float3 normalA, normalB = 0;
                Layer(a, p, n, weights, dx, dy, albedoA, normalA);
                UNITY_BRANCH if (blend < 0.98) Layer(b, p, n, weights, dx, dy, albedoB, normalB);
                half3 albedo = lerp(albedoB, albedoA * deep, blend);
                float3 normal = normalize(lerp(normalB, normalA, blend));
                if (blend >= 0.98) { albedo = albedoA * deep; normal = normalize(normalA); }

                // teinte du biome sur l'herbe et la mousse, et variations à grande échelle
                half green = saturate(s0.r + s0.g + s0.a) * (1 - under) * (1 - steep);
                half3 hue = tint / max(dot(tint, half3(0.33, 0.34, 0.33)), 0.05);
                albedo *= lerp(half3(1, 1, 1), hue, 0.38 * green);
                albedo *= 0.84 + 0.32 * ValueNoise(p.xz * 0.021) * (1 - under) + 0.16 * under;

                half smooth = 0.08;
                if (depth < 0.5)
                {
                    albedo *= 1 - 0.32 * _SolarWetness;
                    smooth += 0.45 * _SolarWetness;
                    half snow = _SolarSnow * saturate((p.y - 190) / 60) * saturate((n.y - 0.6) * 4);
                    albedo = lerp(albedo, half3(0.86, 0.89, 0.95), snow);
                }
                // fonds marins : sable qui bleuit avec la profondeur
                albedo = lerp(albedo, albedo * half3(0.45, 0.8, 0.95), saturate(-p.y / 14) * (1 - under));

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.smoothness = smooth;
                s.occlusion = lerp(1, 0.16, saturate((depth - 0.8) / 9));
                s.alpha = 1;
                InputData input = MakeInput(p, normal, i.positionCS, i.extra.y);
                half4 color = UniversalFragmentPBR(input, s);
                // sous terre, plus de brouillard (un facteur 0 le supprime)
                color.rgb = MixFog(color.rgb, i.extra.y * saturate(1 - depth / 6));
                return half4(color.rgb, 1);
            }
            ENDHLSL
        }

        Pass
        {
            Name "Shadow"
            Tags { "LightMode" = "ShadowCaster" }
            Cull Off
            ColorMask 0
            HLSLPROGRAM
            #pragma vertex Vert
            #pragma fragment Frag
            float3 _LightDirection;
            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                o.positionWS = TransformObjectToWorld(v.positionOS.xyz);
                o.positionCS = ShadowPositionCS(o.positionWS, TransformObjectToWorldNormal(v.normalOS), _LightDirection);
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
            Varyings Vert(Attributes v)
            {
                Varyings o = (Varyings)0;
                o.positionCS = TransformObjectToHClip(v.positionOS.xyz);
                return o;
            }
            half4 Frag(Varyings i) : SV_Target { return i.positionCS.z; }
            ENDHLSL
        }
    }
}
