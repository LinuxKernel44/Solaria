#ifndef SOLARIA_FX_INCLUDED
#define SOLARIA_FX_INCLUDED
// Shared pieces of the shader pack: sky, clouds, cloud shadows, caustics, rain ripples.
// Included at the end of Common.hlsl, which provides ValueNoise, Hash21 and the globals.

#define CLOUD_HEIGHT 600.0

float SolarFbm(float2 p, int layers)
{
    float s = 0, a = 0.5;
    for (int i = 0; i < layers; i++) { s += a * ValueNoise(p); p = p * 2.03 + 17.1; a *= 0.5; }
    return s;
}

float2 CloudDrift() { return _SolarWind.xz * _Time.y * 0.012; }

// cloud coordinates seen from a point of the world looking along d: sky and shadows agree
float2 CloudCoords(float3 origin, float3 d)
{
    float t = (CLOUD_HEIGHT - origin.y) / (max(d.y, 0.0) + 0.12);
    return (origin.xz + d.xz * t) * (1.6 / CLOUD_HEIGHT) + CloudDrift();
}

float CloudCoverage(float shape)
{
    return smoothstep(0.74 - _SolarCloud * 0.55, 0.98 - _SolarCloud * 0.4, shape);
}

// share of the sunlight that reaches a point: 1 = clear, lower under a cloud
half CloudShadow(float3 positionWS)
{
    float3 sun = normalize(_SolarSun.xyz);
    float2 p = (positionWS.xz + sun.xz / max(sun.y, 0.25) * (CLOUD_HEIGHT - positionWS.y)) * (1.6 / CLOUD_HEIGHT) + CloudDrift();
    float shape = SolarFbm(p + SolarFbm(p * 2.1, 2) * 0.6, 3) + 0.06;
    return lerp(1.0, 0.55, CloudCoverage(shape));
}

half3 RainbowColor(float3 d, float3 sun)
{
    // rainbow at 42° from the point opposite the sun
    float angle = degrees(acos(clamp(dot(d, -sun), -1, 1)));
    float band = (angle - 40) / 2.6;
    if (_SolarRainbow <= 0 || band <= 0 || band >= 1 || d.y <= 0) return 0;
    half3 hue = saturate(abs(frac(0.75 * (1 - band) + half3(0, 0.667, 0.333)) * 6 - 3) - 1);
    return hue * sin(band * 3.14159) * 0.34 * _SolarRainbow * saturate(d.y * 8);
}

// detailed = the sky itself; false = the cheaper version mirrored by water and puddles
half3 SkyRadiance(float3 origin, float3 d, bool detailed)
{
    float3 sun = normalize(_SolarSun.xyz);
    float cosSun = saturate(dot(d, sun));
    float up = saturate(d.y);
    half3 sky = lerp(_SolarSkyHorizon.rgb, _SolarSkyTop.rgb, pow(up, 0.48));
    sky *= lerp(half3(1, 1, 1), half3(0.86, 0.92, 1.06), up);                       // deeper zenith
    sky += half3(1.0, 0.62, 0.32) * pow(cosSun, 6) * (1 - up) * (1 - up) * 0.35 * (1 - _SolarCloud);
    sky += half3(1.0, 0.85, 0.6) * (pow(cosSun, 12) * 0.16 + pow(cosSun, 260) * 0.9) * (1 - _SolarCloud);

    if (d.y <= 0.005)
        return lerp(_SolarSkyHorizon.rgb, _SolarSkyHorizon.rgb * 0.55, saturate(-d.y * 3));

    float2 p = CloudCoords(origin, d);
    // high, thin cirrus streaks
    if (detailed)
    {
        float2 q = float2(p.x * 0.55 + p.y * 0.2, p.y * 2.6 - p.x * 0.6) + CloudDrift() * 0.6;
        float wisps = SolarFbm(q * 0.8 + SolarFbm(q * 0.35, 3) * 2.2, 4);
        sky = lerp(sky, half3(0.95, 0.97, 1.0) * (0.75 + 0.5 * pow(cosSun, 4)), saturate((wisps - 0.52) * 1.5) * up * 0.55 * (1 - _SolarStorm));
    }
    else sky += half3(1.0, 0.95, 0.85) * smoothstep(0.9990, 0.9996, cosSun) * 6 * (1 - _SolarCloud);

    int layers = detailed ? 5 : 3;
    float warp = SolarFbm(p * 2.1, detailed ? 4 : 2) * 0.6;
    float shape = SolarFbm(p + warp, layers);
    if (!detailed) shape += 0.04;
    float c = CloudCoverage(shape);
    float disk = 0;
    if (detailed) disk = smoothstep(0.99945, 0.9997, cosSun) * (1 - _SolarCloud);
    sky += half3(1.0, 0.93, 0.8) * disk * 40 * (1 - c);                               // bright enough to bloom

    if (c > 0)
    {
        // light marched toward the sun: thick parts in front of it get darker
        float2 toSun = sun.xz * 0.11;
        float ahead = SolarFbm(p + toSun + warp, layers - 1);
        float farther = detailed ? SolarFbm(p + toSun * 2.6 + warp, 3) : ahead;
        float lit = saturate(0.62 + (shape - ahead) * 2.6 + (shape - farther) * 1.4);
        half3 shade = lerp(half3(0.52, 0.60, 0.76), _SolarSkyTop.rgb * 0.9 + 0.3, 0.35);
        half3 bright = half3(1.12, 1.07, 1.0) + _SolarSunColor.rgb * 0.12;
        half3 cloud = lerp(shade, bright, lit * lit);
        cloud = lerp(cloud, cloud * half3(0.34, 0.37, 0.45), _SolarStorm);
        // silver lining on the thin edges around the sun
        cloud += half3(1.0, 0.82, 0.58) * pow(cosSun, 10) * (1 - c) * 2.2 * (1 - _SolarStorm);
        float horizonFade = saturate(d.y * 5);
        cloud = lerp(_SolarSkyHorizon.rgb * 1.08, cloud, saturate(d.y * 3.5));
        sky = lerp(sky, cloud, c * horizonFade);
    }
    return sky;
}

// thin moving lines of light on the floor under water
float Caustics(float2 p)
{
    float t = _Time.y;
    float a = ValueNoise(p * 0.9 + float2(t * 0.35, t * 0.21));
    float b = ValueNoise(p * 1.13 + float2(-t * 0.27, t * 0.31) + 7.3);
    float c = ValueNoise(p * 2.3 + float2(t * 0.5, -t * 0.4) + 3.1);
    float lines = saturate(1 - abs(a - b) * 3.2);
    lines *= lines; lines *= lines;
    return lines * (0.55 + 0.9 * c);
}

// slope (x, z) of the rings made by rain drops on water
float2 RainRipples(float2 p)
{
    float2 slope = 0;
    for (int k = 0; k < 2; k++)
    {
        float2 q = p * (3.1 + k * 1.7) + k * 11.7;
        float2 cell = floor(q), f = frac(q) - 0.5;
        float phase = frac(_Time.y * (0.9 + k * 0.35) + Hash21(cell));
        float2 center = (float2(Hash21(cell + 3.7), Hash21(cell + 9.2)) - 0.5) * 0.4;
        float2 away = f - center;
        float r = length(away);
        float ring = r - phase * 0.5;
        float wave = sin(ring * 55) * saturate(1 - abs(ring) * 12) * (1 - phase);
        slope += away / max(r, 0.001) * wave;
    }
    return slope * 0.35;
}

#endif
