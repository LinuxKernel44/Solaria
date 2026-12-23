#ifndef SOLARIA_COMMON
#define SOLARIA_COMMON

#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Core.hlsl"
#include "Packages/com.unity.render-pipelines.universal/ShaderLibrary/Lighting.hlsl"

// set by SkyWeather
float4 _SolarSkyTop, _SolarSkyHorizon, _SolarWind, _SolarSun;
float _SolarWetness, _SolarSnow, _SolarCloud, _SolarStorm, _SolarRainbow;
// used by the shader pack (SOLARIA_FX)
float4 _SolarSunColor, _SolarPlayer;
float _SolarUnderwater, _SolarRainLens, _SolarMist, _SolarRain;
// wind and clouds, accumulated frame by frame: time multiplied by a changing wind would make everything jump
float4 _SolarDrift, _SolarGust, _SolarFlashAt;
float _SolarSway, _SolarFlash;

// Integer arithmetic on purpose: with a frac() hash, at world coordinates of several thousands, some phone GPUs
// rounded the same lattice corner differently from one cell to the next, which drew hard-edged squares of foam.
float Hash21(float2 p)
{
    uint2 q = uint2(int2(floor(p * 8.0)));
    uint h = (q.x * 1597334673u) ^ (q.y * 3812015801u);
    h = (h ^ (h >> 15)) * 2246822519u;
    h ^= h >> 13;
    return (h >> 8) * (1.0 / 16777216.0);
}

float ValueNoise(float2 p)
{
    float2 i = floor(p), f = frac(p);
    f = f * f * (3 - 2 * f);
    return lerp(lerp(Hash21(i), Hash21(i + float2(1, 0)), f.x),
                lerp(Hash21(i + float2(0, 1)), Hash21(i + float2(1, 1)), f.x), f.y);
}

InputData MakeInput(float3 positionWS, float3 normalWS, float4 positionCS, float fog)
{
    InputData input = (InputData)0;
    input.positionWS = positionWS;
    input.positionCS = positionCS;
    input.normalWS = normalWS;
    input.viewDirectionWS = GetWorldSpaceNormalizeViewDir(positionWS);
    input.shadowCoord = TransformWorldToShadowCoord(positionWS);
    input.fogCoord = fog;
    input.bakedGI = SampleSH(normalWS);
    input.normalizedScreenSpaceUV = GetNormalizedScreenSpaceUV(positionCS);
    input.shadowMask = half4(1, 1, 1, 1);
    return input;
}

float4 ShadowPositionCS(float3 positionWS, float3 normalWS, float3 lightDirection)
{
    float4 cs = TransformWorldToHClip(ApplyShadowBias(positionWS, normalWS, lightDirection));
#if UNITY_REVERSED_Z
    cs.z = min(cs.z, UNITY_NEAR_CLIP_VALUE);
#else
    cs.z = max(cs.z, UNITY_NEAR_CLIP_VALUE);
#endif
    return cs;
}

#include "Fx.hlsl"

#endif
