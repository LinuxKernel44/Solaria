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
            #pragma multi_compile _ SOLARIA_FX
            #pragma multi_compile _ _MAIN_LIGHT_SHADOWS _MAIN_LIGHT_SHADOWS_CASCADE
            #include "Common.hlsl"
        #ifdef SOLARIA_FX
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareOpaqueTexture.hlsl"
        #endif

            TEXTURE2D_FLOAT(_WorldHeight);
            SAMPLER(world_linear_clamp_sampler);

            // water: y = 2..3 for flowing flood water, x = its depth, y - 2 = how much it foams
            //        y = 1 for water under a roof, x = natural water level under it
            //        y = 0 for sea, lake and rivers (above 0 near their shore),
            //        x = height of the water at rest (filled by the vertex shader)
            struct Attributes { float4 positionOS : POSITION; float2 water : TEXCOORD0; };
            struct Varyings { float4 positionCS : SV_POSITION; float3 positionWS : TEXCOORD0; half fog : TEXCOORD1; float2 water : TEXCOORD2; };

            TEXTURE2D(_SolarDug);             // 1 m texels around the camera: 1 where a dug column holds water
            float4 _SolarDugArea;             // xy = world position of the first texel, z = 1 / size

            float Opened(float2 xz)
            {
                float2 uv = (xz - _SolarDugArea.xy) * _SolarDugArea.z;
                if (any(uv < 0) || any(uv > 1)) return 0;
                return SAMPLE_TEXTURE2D_LOD(_SolarDug, world_linear_clamp_sampler, uv, 0).r;
            }

            TEXTURE2D(_WorldWater);           // level of the natural water per 2 m texel, 0 = dry

            // is there natural water at this place, or right beside it?
            bool NearNaturalWater(float2 xz)
            {
                if (any(xz < 0) || any(xz > 4096)) return true;
                int2 i = (int2)floor(xz * 0.5 - 0.5);
                int2 low = clamp(i, 0, 2047), high = clamp(i + 1, 0, 2047);
                return LOAD_TEXTURE2D(_WorldWater, int2(low.x, low.y)).r + LOAD_TEXTURE2D(_WorldWater, int2(high.x, low.y)).r
                     + LOAD_TEXTURE2D(_WorldWater, int2(low.x, high.y)).r + LOAD_TEXTURE2D(_WorldWater, int2(high.x, high.y)).r > 0;
            }

            float GroundHeight(float2 xz)
            {
                if (any(xz < 0) || any(xz > 4096)) return -40;
                // interpolated here: filtered by the sampler, some phone GPUs return the height in visible steps,
                // which drew straight bands of foam and color along flat shores
                float2 texel = xz * 0.5 - 0.5;                     // 2048 texels for 4096 m
                int2 i = (int2)floor(texel);
                float2 f = texel - i;
                int2 low = clamp(i, 0, 2047), high = clamp(i + 1, 0, 2047);
                float a = LOAD_TEXTURE2D(_WorldHeight, int2(low.x, low.y)).r, b = LOAD_TEXTURE2D(_WorldHeight, int2(high.x, low.y)).r;
                float c = LOAD_TEXTURE2D(_WorldHeight, int2(low.x, high.y)).r, d = LOAD_TEXTURE2D(_WorldHeight, int2(high.x, high.y)).r;
                return lerp(lerp(a, b, f.x), lerp(c, d, f.x), f.y) * 1310.7 - 100.0;
            }

            Varyings Vert(Attributes v)
            {
                Varyings o;
                float3 p = TransformObjectToWorld(v.positionOS.xyz);
                // no waves in holes nor in the shallows: a swell on 4 m triangles would cut a flat shore into straight shapes
                float deep = v.water.y > 0.5 ? 0 : saturate((p.y - GroundHeight(p.xz) - 0.4) / 2);
                o.water = v.water.y > 0.5 ? v.water : float2(p.y, v.water.y);
                float t = _Time.y;
                p.y += (sin(p.x * 0.31 + t * 1.2) + sin(p.z * 0.43 + t * 1.6)) * 0.045 * deep * (1 + 2 * _SolarStorm);
            #ifdef SOLARIA_FX
                // long swell, only where there is depth (the water mesh is coarse: long waves only)
                p.y += (sin(dot(p.xz, float2(0.21, 0.13)) + t * 1.1) * 0.07 + sin(dot(p.xz, float2(-0.11, 0.24)) + t * 0.9) * 0.05)
                       * deep * (1 + 2.5 * _SolarStorm);
            #endif
                o.positionWS = p;
                o.positionCS = TransformWorldToHClip(p);
                o.fog = ComputeFogFactor(o.positionCS.z);
                return o;
            }

            // white threads running down where flood water falls from a height
            float Falls(float3 p, float foam)
            {
                return smoothstep(0.85, 0.97, foam) * smoothstep(0.35, 0.8, ValueNoise(float2((p.x + p.z) * 5, p.y * 1.3 + _Time.y * 6)));
            }

            float2 Slope(float2 p, float2 dir, float freq, float speed, float amp)
            {
                return dir * cos(dot(p, dir) * freq + _Time.y * speed) * amp;
            }

        #ifdef SOLARIA_FX
            float SceneDepthEye(float2 uv) { return LinearEyeDepth(SampleSceneDepth(uv), _ZBufferParams); }

            float EyeDepth(float3 positionWS) { return -TransformWorldToView(positionWS).z; }

            // reflection of what is on screen: banks, trees and mountains in the water
            half3 ScreenReflection(float3 origin, float3 r, half3 fallback)
            {
                float stepLength = 1.2;
                float3 at = origin, previous = origin;
                half3 result = fallback;
                bool done = false;
                for (int k = 0; k < 20 && !done; k++)
                {
                    previous = at;
                    at += r * stepLength;
                    float3 ndc = ComputeNormalizedDeviceCoordinatesWithZ(at, UNITY_MATRIX_VP);
                    if (any(ndc.xy < 0) || any(ndc.xy > 1)) break;
                    float rayEye = EyeDepth(at);
                    float there_ = SceneDepthEye(ndc.xy);
                    float behind = rayEye - there_;
                    // the tool held in front of the camera is not part of the world: never mirror it
                    if (there_ > 1.6 && behind > 0.05 && behind < stepLength * 1.6 + 1.5)
                    {
                        float3 low = previous, high = at;
                        float2 hit = ndc.xy;
                        for (int j = 0; j < 4; j++)
                        {
                            float3 middle = (low + high) * 0.5;
                            float2 uv = ComputeNormalizedDeviceCoordinatesWithZ(middle, UNITY_MATRIX_VP).xy;
                            if (EyeDepth(middle) > SceneDepthEye(uv)) { high = middle; hit = uv; } else low = middle;
                        }
                        float2 border = saturate(min(hit, 1 - hit) * 9);
                        half3 seen = SAMPLE_TEXTURE2D_X_LOD(_CameraOpaqueTexture, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(hit), 0).rgb;
                        result = lerp(fallback, seen, border.x * border.y);
                        done = true;
                    }
                    stepLength *= 1.28;
                }
                // beyond the reach of the march: distant mountains are where the ray points on screen
                if (!done)
                {
                    float3 far = ComputeNormalizedDeviceCoordinatesWithZ(_WorldSpaceCameraPos + r * 1500, UNITY_MATRIX_VP);
                    if (all(far.xy > 0) && all(far.xy < 1))
                    {
                        float there = SceneDepthEye(far.xy);
                        if (there > 500 && there < _ProjectionParams.z * 0.9)
                        {
                            half3 seen = SAMPLE_TEXTURE2D_X_LOD(_CameraOpaqueTexture, sampler_LinearClamp, UnityStereoTransformScreenSpaceTex(far.xy), 0).rgb;
                            float2 border = saturate(min(far.xy, 1 - far.xy) * 9);
                            result = lerp(fallback, seen, border.x * border.y);
                        }
                    }
                }
                return result;
            }

            void Wave(float2 p, float2 dir, float length, float steep, inout float2 slope)
            {
                float k = 6.2831853 / length;
                float phase = dot(dir, p) * k + _Time.y * sqrt(9.8 * k);
                slope += dir * cos(phase) * steep;
            }

            half4 DeepWater(Varyings i)
            {
                float3 p = i.positionWS;
                float ground = GroundHeight(p.xz);
                float dug = saturate(max(max(step(p.y - ground, -0.4), step(0.5, i.water.y)), Opened(p.xz)));
                half cave = saturate((ground - p.y - 3) / 12);
                float3 view = GetWorldSpaceNormalizeViewDir(p);
                float distanceToEye = length(_WorldSpaceCameraPos - p);
                float2 uv = GetNormalizedScreenSpaceUV(i.positionCS);
                float eye = EyeDepth(p);

                // ripples: six crossing waves plus noise, calmer far away to avoid shimmering
                float2 q = p.xz + ValueNoise(p.xz * 0.11 + _Time.y * 0.12) * 2.4;
                float2 slope = 0;
                Wave(q, float2(0.81, 0.59), 9.0, 0.045, slope);
                Wave(q, float2(-0.45, 0.89), 5.2, 0.040, slope);
                Wave(q, float2(0.97, -0.24), 2.9, 0.038, slope);
                Wave(q, float2(-0.92, -0.39), 1.7, 0.032, slope);
                Wave(q, float2(0.20, 0.98), 1.05, 0.026, slope);
                Wave(q, float2(0.62, -0.78), 0.63, 0.020, slope);
                float2 n1 = p.xz * 1.9 + float2(_Time.y * 0.6, _Time.y * 0.4);
                slope += (float2(ValueNoise(n1), ValueNoise(n1 + 31.7)) - 0.5) * 0.09;
                slope *= (1 - saturate(distanceToEye / 260) * 0.82) * (1 + 1.6 * _SolarStorm) * (1 - dug * 0.6);
                if (_SolarRain > 0.01 && distanceToEye < 35) slope += RainRipples(p.xz) * _SolarRain;
                float3 n = normalize(float3(-slope.x, 1, -slope.y));

                // what lies under the surface, bent by the waves
                float floorEye = SceneDepthEye(uv);
                float thickness = max(floorEye - eye, 0);
                float2 bent = uv + n.xz * 0.05 * saturate(thickness) * saturate(6 / max(eye, 1) + 0.25);
                float bentEye = SceneDepthEye(bent);
                if (bentEye < eye) { bent = uv; bentEye = floorEye; }
                float3 ray = (p - _WorldSpaceCameraPos) / max(eye, 0.01);
                float3 floorWS = _WorldSpaceCameraPos + ray * bentEye;
                float travel = max(bentEye - eye, 0) * length(ray);
                float column = max(p.y - floorWS.y, 0);

                Light sun = GetMainLight(TransformWorldToShadowCoord(p));
                float cloud = CloudShadow(p);
                half3 under = SampleSceneColor(bent);
                float caustic = Caustics(floorWS.xz) * saturate(column * 2.5) * saturate(1 - column / 9);
                under *= 1 + caustic * 1.1 * sun.color * sun.shadowAttenuation * cloud * (1 - cave);
                // red is absorbed first, then green: clear turquoise shallows, deep blue beyond
                half3 transmit = exp(-travel * half3(0.36, 0.085, 0.075));
                half3 body = p.y > 3 ? half3(0.015, 0.14, 0.17) : half3(0.008, 0.13, 0.27);
                body *= (0.55 + 0.45 * saturate(sun.direction.y)) * sun.color.g * cloud * lerp(1, 0.3, cave);
                under = under * transmit + body * (1 - transmit.g);
                under += half3(0.02, 0.22, 0.18) * saturate(travel / 3) * saturate(1 - travel / 14) * (1 - cave) * cloud;

                // what is above, mirrored
                float3 r = reflect(-view, n);
                r.y = max(r.y, 0.015);
                half3 sky = SkyRadiance(p, r, false) * lerp(1, 0.12, max(dug * 0.3, cave));
                half3 reflected = distanceToEye < 900 ? ScreenReflection(p, r, sky) : sky;
                half ndv = saturate(dot(n, view));
                half fresnel = 0.02 + 0.98 * pow(1 - ndv, 5);
                half3 color = lerp(under, reflected, saturate(fresnel * (1 - dug * 0.5)));

                // sun glitter, bright enough to bloom
                half glint = saturate(dot(r, sun.direction));
                color += sun.color * (pow(glint, 900) * 22 + pow(glint, 110) * 0.55) * sun.shadowAttenuation * cloud * (1 - dug) * (1 - _SolarCloud * 0.8);

                // foam lapping on the shore, whitecaps in a storm
                float vertical = max((i.water.y < 0.5 ? i.water.x : p.y) - ground, 0);
                float shallow = min(column, vertical + 0.25);
                float grain = ValueNoise(p.xz * 2.3 + float2(_Time.y * 0.45, -_Time.y * 0.3)) * 0.65
                              + ValueNoise(p.xz * 6.1 - _Time.y * 0.5) * 0.35;
                float surf = sin(shallow * 11 - _Time.y * 2.1) * 0.5 + 0.5;
                // surf on the sea; on a lake or a river only a thin fringe along the bank
                float lap = p.y > 3 ? saturate((0.2 - shallow) * 6) * 0.6 : saturate((0.6 - shallow) * 2.2);
                half foam = (1 - dug) * lap * smoothstep(0.42, 0.72, grain + surf * 0.34);
                foam += (1 - dug) * _SolarStorm * smoothstep(0.62, 0.86, ValueNoise(p.xz * 0.12 + _Time.y * 0.35) * 0.6 + grain * 0.5) * saturate(column / 3);
                foam += saturate(i.water.y - 2) * smoothstep(0.45, 0.85, grain) * 0.8 + Falls(p, i.water.y - 2);  // flood water
                half3 white = half3(0.86, 0.92, 0.95) * (0.35 + 0.65 * saturate(sun.color.g * cloud));
                color = lerp(color, white, saturate(foam) * 0.85);

                color = lerp(under, MixFog(color, i.fog), saturate(column * 7 + foam));
                return half4(color, 1);
            }
        #endif

            half4 Frag(Varyings i) : SV_Target
            {
                float3 p = i.positionWS;
                float ground = GroundHeight(p.xz);
                // depth of the water at rest, so that the shore does not follow the triangles of the swell
                bool flooding = i.water.y > 1.5;
                float depth = flooding ? i.water.x : (i.water.y < 0.5 ? i.water.x : p.y) - ground;
                // natural water runs on under the banks to leave no gap: never show that part, even once dug
                if (i.water.y < 0.5)
                {
                    clip(depth + 0.02);
                    // the sheet must not reach over low ground behind a bank: the flood draws the water there
                    if (i.water.y > 0.001 && depth > 0.1 && !NearNaturalWater(p.xz)) discard;
                }
                // a dug cell level with a river, lake or sea: the natural surface already draws there
                else if (!flooding && depth > -0.1 && p.y <= i.water.x + 0.05) discard;
            #ifdef SOLARIA_FX
                if (_WorldSpaceCameraPos.y > p.y) return DeepWater(i);
            #endif
                // water in a hole, and the river where its shore was dug away (no more foam there)
                float dug = saturate(max(max(step(depth, -0.4), step(0.5, i.water.y)), Opened(p.xz)));
                half cave = saturate((-depth - 3) / 12);      // darker the deeper underground
                if (flooding)
                {
                    cave = saturate((ground - p.y - 3) / 12);
                    depth = max(depth, 0.15);                   // a thin stream stays visible
                }
                else depth = lerp(max(depth, 0), max(depth, 1.6), dug);

                float3 view = GetWorldSpaceNormalizeViewDir(p);
                float far = saturate(length(_WorldSpaceCameraPos - p) / 300);
                float2 q = p.xz + ValueNoise(p.xz * 0.12 + _Time.y * 0.15) * 3;
                float2 slope = Slope(q, float2(0.80, 0.60), 0.9, 1.7, 0.050) + Slope(q, float2(-0.45, 0.89), 1.7, 2.3, 0.038)
                             + Slope(q, float2(0.97, -0.24), 3.1, 3.1, 0.026) + Slope(q, float2(-0.90, -0.43), 0.37, 1.1, 0.045);
                slope *= (1 - far * 0.8) * (1 + 1.5 * _SolarStorm);
                float3 n = normalize(float3(-slope.x, 1, -slope.y));
                if (view.y < 0) n.y = -n.y;                   // seen from below

                Light sun = GetMainLight();
                half ndv = saturate(dot(n, view));
                half fresnel = 0.025 + 0.975 * pow(1 - ndv, 5);
                float3 r = reflect(-view, n);
                half3 sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, saturate(r.y * 1.6));
                half3 body = lerp(half3(0.09, 0.62, 0.56), half3(0.012, 0.17, 0.32), saturate(depth / 9));
                if (p.y > 3) body = lerp(half3(0.12, 0.48, 0.5), half3(0.02, 0.18, 0.24), saturate(depth / 6));
                body *= (0.55 + 0.45 * saturate(sun.direction.y)) * sun.color.g;
                sky *= lerp(1, lerp(0.8, 0.12, cave), dug); body *= lerp(1, lerp(0.95, 0.4, cave), dug);
                half3 color = lerp(body, sky, fresnel);
                color += sun.color * pow(saturate(dot(r, sun.direction)), 380) * 3 * (1 - dug) * (1 - _SolarCloud);

                float foamNoise = ValueNoise(p.xz * 1.7 + float2(_Time.y * 0.5, -_Time.y * 0.3));
                float surf = sin(depth * 9 - _Time.y * 2.2) * 0.5 + 0.5;
                float lap = p.y > 3 ? saturate((0.15 - depth) * 7) * 0.6 : saturate((0.35 - depth) * 3.5);
                half foam = (1 - dug) * lap * smoothstep(0.34, 0.54, foamNoise + surf * 0.3);
                foam += saturate(i.water.y - 2) * smoothstep(0.45, 0.75, foamNoise) * 0.8 + Falls(p, i.water.y - 2);  // flood water
                foam = saturate(foam);
                color = lerp(color, half3(0.95, 0.98, 1) * saturate(sun.color.g), foam * 0.8);

                half alpha = saturate(0.38 + depth * 0.17 + fresnel * 0.6 + foam);
                alpha *= saturate(depth * 6);                 // edge blended into the bank
                color = MixFog(color, i.fog);
                return half4(color, alpha);
            }
            ENDHLSL
        }
    }
}
