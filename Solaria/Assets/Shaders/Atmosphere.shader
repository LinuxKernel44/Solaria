Shader "Solaria/Atmosphere"
{
    // full-screen pass of the shader pack: sharpening, ambient occlusion, haze, valley mist, light shafts, underwater, rain on the lens
    SubShader
    {
        Tags { "RenderPipeline" = "UniversalPipeline" }
        Pass
        {
            Name "Atmosphere"
            ZTest Always
            ZWrite Off
            Cull Off
            HLSLPROGRAM
            #pragma target 3.5
            #pragma vertex Vert
            #pragma fragment Frag
            #include "Common.hlsl"
            #include "Packages/com.unity.render-pipelines.core/Runtime/Utilities/Blit.hlsl"
            #include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/DeclareDepthTexture.hlsl"

            half3 Screen_(float2 uv) { return SAMPLE_TEXTURE2D_X(_BlitTexture, sampler_LinearClamp, uv).rgb; }

            bool IsSky(float depth)
            {
            #if UNITY_REVERSED_Z
                return depth <= 0.000001;
            #else
                return depth >= 0.999999;
            #endif
            }

            // ambient occlusion from the depth buffer: corners, feet of grass and walls get darker
            float Occlusion(float2 uv, float3 world, float distance, float2 pixel)
            {
                float3 normal = normalize(cross(ddy(world), ddx(world)));
                if (dot(normal, _WorldSpaceCameraPos - world) < 0) normal = -normal;
                const float radius = 0.7;
                float aspect = _ScreenParams.x / _ScreenParams.y;
                float spread = min(radius * abs(UNITY_MATRIX_P._m11) * 0.5 / max(distance, 0.5), 0.09);
                float angle = frac(52.9829189 * frac(dot(pixel, float2(0.06711056, 0.00583715)))) * 6.2831853;
                float sum = 0;
                const int samples = 8;
                for (int k = 0; k < samples; k++)
                {
                    float r = spread * sqrt((k + 0.5) / samples);
                    float a = angle + k * 2.3999632;                       // golden angle spiral
                    float2 at = uv + float2(cos(a) / aspect, sin(a)) * r;
                    float3 other = ComputeWorldSpacePosition(at, SampleSceneDepth(at), UNITY_MATRIX_I_VP);
                    float3 v = other - world;
                    float length2 = dot(v, v);
                    sum += saturate(dot(normal, v) * rsqrt(length2 + 0.0001) - 0.12) * saturate(1 - length2 / (radius * radius * 2.5));
                }
                return saturate(1 - sum / samples * 2.1);
            }

            // false on the pixels of the held tool
            bool BehindTool(float2 uv)
            {
                float depth = SampleSceneDepth(uv);
                return IsSky(depth) || LinearEyeDepth(depth, _ZBufferParams) > 1.6;
            }

            // drops running down the view: each one bends the image behind it
            float2 LensDrops(float2 uv, float aspect)
            {
                float2 offset = 0;
                for (int k = 0; k < 2; k++)
                {
                    float2 grid = float2(7.0 + k * 6, 4.0 + k * 3);
                    float2 q = uv * grid + float2(k * 3.1, _Time.y * (0.10 + k * 0.07));
                    float2 cell = floor(q), f = frac(q) - 0.5;
                    float life = frac(_Time.y * 0.22 + Hash21(cell + k));
                    if (Hash21(cell * 1.7 + 4.2) > 0.22) continue;
                    float2 center = (float2(Hash21(cell + 1.3), Hash21(cell + 8.1)) - 0.5) * 0.5;
                    float2 d = (f - center) * float2(aspect * grid.y / grid.x, 1);
                    float drop = smoothstep(0.17, 0.11, length(d)) * saturate((1 - life) * 3);
                    offset += d * drop * -0.11;
                }
                return offset;
            }

            half4 Frag(Varyings input) : SV_Target
            {
                float2 uv = input.texcoord;
                float aspect = _ScreenParams.x / _ScreenParams.y;

                if (_SolarUnderwater > 0.5)
                {
                    // the water bends the view, not the tool held in front of the camera
                    float2 bent = uv + float2(sin(uv.y * 28 + _Time.y * 2.3), cos(uv.x * 22 + _Time.y * 1.9)) * 0.0035;
                    if (BehindTool(uv) && BehindTool(bent)) uv = bent;
                }
                if (_SolarRainLens > 0.05)
                    uv += LensDrops(uv, aspect) * _SolarRainLens;

                // contrast-adaptive sharpening: restores the detail lost by rendering below screen resolution
                float2 texel = 1.0 / _ScreenParams.xy;
                half3 color = Screen_(uv);
                half3 north = Screen_(uv + float2(0, texel.y)), south = Screen_(uv - float2(0, texel.y));
                half3 east = Screen_(uv + float2(texel.x, 0)), west = Screen_(uv - float2(texel.x, 0));
                half3 low = min(color, min(min(north, south), min(east, west)));
                half3 high = max(color, max(max(north, south), max(east, west)));
                half3 sharp = color + (color * 4 - north - south - east - west) * 0.16;
                color = clamp(sharp, low, high);

                float depth = SampleSceneDepth(uv);
                bool sky = IsSky(depth);
                float3 world = ComputeWorldSpacePosition(uv, sky ? UNITY_RAW_FAR_CLIP_VALUE : depth, UNITY_MATRIX_I_VP);
                float3 ray = world - _WorldSpaceCameraPos;
                float distance = length(ray);
                float3 dir = ray / max(distance, 0.001);
                float3 sun = normalize(_SolarSun.xyz);
                float cosSun = saturate(dot(dir, sun));
                float clear = 1 - _SolarCloud * 0.8;

                if (_SolarUnderwater > 0.5)
                {
                    float travel = sky ? 40 : distance;
                    half3 transmit = exp(-travel * half3(0.13, 0.04, 0.032));
                    color = color * transmit + half3(0.008, 0.11, 0.17) * (1 - transmit.g) * max(_SolarSunColor.g, 0.4);
                    // shafts of light falling from the surface
                    float swirl = ValueNoise(float2(dir.x * 9 + dir.z * 7 + _Time.y * 0.25, dir.y * 1.3 - _Time.y * 0.1));
                    color += half3(0.10, 0.32, 0.34) * pow(saturate(swirl * 1.25), 4) * saturate(dir.y + 0.55) * 0.6;
                    return half4(color, 1);
                }

                // the held tool (closer than 1.2 m) and the far landscape are left alone
                if (!sky && distance > 1.2 && distance < 70)
                    color *= lerp(Occlusion(uv, world, distance, input.positionCS.xy), 1, saturate((distance - 40) / 30));

                // Water writes no depth: the buffer holds the sea floor inside the map and nothing beyond it, which drew
                // the map as a huge square in the sea. Looking down, the air ends at the sea's surface.
                if (_WorldSpaceCameraPos.y > 0 && dir.y < -0.0005)
                {
                    float toSea = _WorldSpaceCameraPos.y / -dir.y;
                    if (sky || toSea < distance)
                    {
                        sky = false;
                        distance = toSea;
                        world = _WorldSpaceCameraPos + dir * toSea;
                    }
                }

                // aerial perspective: distant ground takes the color of the air, warmer toward the sun
                if (!sky)
                {
                    float haze = 1 - exp(-max(distance - 70, 0) * 0.00028);
                    half3 air = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, 0.3);
                    air += _SolarSunColor.rgb * half3(1.0, 0.75, 0.45) * pow(cosSun, 6) * 0.45 * clear;
                    color = lerp(color, air, haze * 0.36);
                    // mist lying low in the valleys, mostly in the morning
                    float low_ = exp(-max(world.y - 30, 0) / 14.0);
                    float patches = 0.55 + 0.9 * ValueNoise(world.xz * 0.006 + _Time.y * 0.03);
                    float mist = saturate((distance - 45) / 260) * low_ * patches * _SolarMist;
                    color = lerp(color, lerp(_SolarSkyHorizon.rgb, half3(1.0, 0.93, 0.82), 0.45 * clear), saturate(mist) * 0.4);
                }

                // light shafts: march toward the sun on screen and count the open sky
                float3 forward = -UNITY_MATRIX_V[2].xyz;
                float facing = saturate((dot(forward, sun) - 0.15) * 1.8);
                if (facing > 0 && clear > 0.25)
                {
                    float2 sunUV = ComputeNormalizedDeviceCoordinatesWithZ(_WorldSpaceCameraPos + sun * 1000, UNITY_MATRIX_VP).xy;
                    const int steps = 18;
                    float2 delta = (sunUV - uv) * (0.92 / steps);
                    float jitter = frac(52.9829189 * frac(dot(input.positionCS.xy, float2(0.06711056, 0.00583715))));
                    float2 at = uv + delta * jitter;
                    float light = 0, weight = 1;
                    for (int k = 0; k < steps; k++)
                    {
                        if (all(at > 0) && all(at < 1) && IsSky(SampleSceneDepth(at)))
                        {
                            float2 away = (at - sunUV) * float2(aspect, 1);
                            light += weight * saturate(1 - length(away) * 1.7);
                        }
                        weight *= 0.93;
                        at += delta;
                    }
                    light /= steps * 0.55;
                    color += _SolarSunColor.rgb * half3(1.0, 0.86, 0.62) * light * facing * clear * (IsSky(depth) ? 0.18 : 0.38);
                }
                return half4(color, 1);
            }
            ENDHLSL
        }
    }
}
