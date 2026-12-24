Shader "Solaria/Terrain"
{
    Properties
    {
        _Albedo ("Ground", 2DArray) = "" {}
        _Normals ("Normals", 2DArray) = "" {}
    }
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" "RenderType" = "Opaque" "Queue" = "Geometry" }

        HLSLINCLUDE
        #include "Common.hlsl"
        struct Attributes { float4 positionOS : POSITION; float3 normalOS : NORMAL; half4 color : COLOR; };
        struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; float3 normalWS : TEXCOORD1; half3 extra : TEXCOORD2; };   // refilled, fog, cloud shadow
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
            #pragma multi_compile _ SOLARIA_FX

            TEXTURE2D_FLOAT(_WorldHeight);          // full precision: Mali GPUs otherwise read it to the nearest meter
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
                o.extra = half3(v.color.r, ComputeFogFactor(o.positionCS.z), 1);
            #ifdef SOLARIA_FX
                o.extra.z = CloudShadow(o.positionWS);
            #endif
                return o;
            }

            // triplanar sampling of one layer (vertical only on gentle slopes)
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
                // far away the coarse mesh dips below the true surface: that is not underground
                float depth = distance(p, _WorldSpaceCameraPos) < 240 ? height - p.y : min(height - p.y, 0);
                half4 s0 = SAMPLE_TEXTURE2D(_Splat0, world_linear_clamp_sampler, uv);
                half4 s1 = SAMPLE_TEXTURE2D(_Splat1, world_linear_clamp_sampler, uv);
                half3 tint = SAMPLE_TEXTURE2D(_TintMap, world_linear_clamp_sampler, uv).rgb;

                float wobble = ValueNoise(p.xz * 0.23 + p.y * 0.11);
                half w[8] = { s0.r, s0.g, s0.b, s0.a, s1.r, s1.g, s1.b, s1.a };

                // cliffs: the rock shows through
                half steep = saturate((0.74 - n.y + (wobble - 0.5) * 0.12) * 6);
                half sandy = step(0.45, s0.b);                    // beach, sea floor, desert: sand goes down far
                steep *= 1 - sandy * saturate((depth - 0.05) * 8);    // a wall dug in sand is sand, not rock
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
                    else if (d > 3.2) c = half3(1.35, 0.9, 0.6);          // clay
                    if (d > 70) c = half3(0.62, 0.6, 0.62);
                    if (d > 250) c = half3(0.34, 0.33, 0.4);
                    if (p.y < -497) { l = 4; c = half3(0.1, 0.09, 0.12); }
                    if (s1.g > 0.5 && d > 1 && d < 250) { l = 5; c = half3(1, 1, 1); }
                    if (refilled > 0 && d < 9) { l = 7; c = half3(0.9, 0.85, 0.8); under = 1; }
                    if (sandy > 0.5 && d < 20)
                    {
                        // dry sand, darker damp sand further down, then layers of sandstone before the rock
                        l = 2;
                        c = lerp(half3(1, 0.98, 0.94), half3(0.74, 0.66, 0.54), saturate((d - 0.6) / 3.5));
                        if (d > 12) c = half3(0.86, 0.6, 0.42) * (0.82 + 0.3 * step(0.5, frac(p.y * 0.55 + wobble * 0.4)));
                        if (refilled > 0) { c = half3(0.96, 0.92, 0.86); under = 1; }
                    }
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

                // biome tint on grass and moss, plus large-scale variation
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
                // sea floor: sand turning blue with depth
                albedo = lerp(albedo, albedo * half3(0.45, 0.8, 0.95), saturate(-p.y / 14) * (1 - under));

            #ifdef SOLARIA_FX
                // shader pack: fine relief up close, puddles and ripples when it rains
                float3 toEye = _WorldSpaceCameraPos - p;
                float eyeDistance = length(toEye);
                float3 viewDir = toEye / max(eyeDistance, 0.001);
                UNITY_BRANCH if (eyeDistance < 18 && n.y > 0.6)
                {
                    half3 fine = SAMPLE_TEXTURE2D_ARRAY_GRAD(_Normals, sampler_Normals, p.xz * 1.13, a, dx.xz * 1.13, dy.xz * 1.13).rgb * 2 - 1;
                    normal = normalize(normal + float3(fine.x, 0, fine.y) * 0.55 * saturate((18 - eyeDistance) / 10));
                }
                half puddle = 0;
                UNITY_BRANCH if (_SolarWetness > 0.01 && depth < 0.5 && n.y > 0.9)
                {
                    float level = ValueNoise(p.xz * 0.27) * 0.65 + ValueNoise(p.xz * 0.83) * 0.35;
                    puddle = saturate((level - (0.86 - 0.18 * _SolarWetness)) * 9) * saturate((n.y - 0.95) * 30) * _SolarWetness
                             * saturate((90 - eyeDistance) / 50);       // far puddles would read as snow
                    float3 water = float3(0, 1, 0);
                    if (_SolarRain > 0.01 && eyeDistance < 30) { float2 ripple = RainRipples(p.xz) * _SolarRain; water = normalize(float3(-ripple.x, 1, -ripple.y)); }
                    normal = normalize(lerp(normal, water, puddle));
                    albedo *= 1 - 0.45 * puddle;
                }
            #endif

                SurfaceData s = (SurfaceData)0;
                s.albedo = albedo;
                s.smoothness = smooth;
            #ifdef SOLARIA_FX
                s.smoothness = min(smooth, 0.34);                       // rain shine comes from the puddles
            #endif
                s.occlusion = lerp(1, 0.16, saturate((depth - 0.8) / 9));
                s.alpha = 1;
                InputData input = MakeInput(p, normal, i.positionCS, i.extra.y);
                half4 color = UniversalFragmentPBR(input, s);
            #ifdef SOLARIA_FX
                half outside = saturate(1 - depth * 2);
                Light sunLight = GetMainLight(input.shadowCoord);
                // grass glows when looked at against the sun
                half against = pow(saturate(dot(-viewDir, sunLight.direction) * 0.5 + 0.5), 5);
                color.rgb += albedo * sunLight.color * against * green * sunLight.shadowAttenuation * 0.45;
                color.rgb *= lerp(1, i.extra.z, outside);
                UNITY_BRANCH if (puddle > 0.01)
                {
                    float3 r = reflect(-viewDir, normal);
                    r.y = abs(r.y);
                    half fresnel = 0.06 + 0.94 * pow(1 - saturate(dot(normal, viewDir)), 5);
                    color.rgb = lerp(color.rgb, SkyRadiance(p, r, false), saturate(fresnel + 0.05) * puddle * 0.85);
                }
                if (_SolarUnderwater > 0.5 && p.y < 0)
                    color.rgb *= 1 + Caustics(p.xz) * 0.9 * saturate(1 + p.y / 14) * outside;
            #endif
                // no fog underground (a factor of 0 removes it)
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
