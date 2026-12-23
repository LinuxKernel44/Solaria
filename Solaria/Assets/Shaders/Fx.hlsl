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

// tiling noise (tools/build_clouds.py): R soft, G cumulus shapes, B billowing detail, A large-scale weather
TEXTURE2D(_SolarClouds);
SAMPLER(sampler_SolarClouds);
#define CLOUD_TILE 0.11                 // noise tiles per cloud unit: one tile is about 3.4 km

float2 CloudDrift() { return _SolarDrift.xy; }

// cloud coordinates seen from a point of the world looking along d: sky and shadows agree
float2 CloudCoords(float3 origin, float3 d)
{
    float t = (CLOUD_HEIGHT - origin.y) / (max(d.y, 0.0) + 0.12);
    return (origin.xz + d.xz * t) * (1.6 / CLOUD_HEIGHT) + CloudDrift();
}

// level: mip level of the noise, computed by the caller so this also works in vertex shaders and branches
float4 CloudNoise(float2 uv, float level) { return SAMPLE_TEXTURE2D_LOD(_SolarClouds, sampler_SolarClouds, uv, level); }

// thickness 0..1 of the cloud layer at p; detail = ragged, billowing edges
float CloudDensity(float2 p, float level, bool detail)
{
    float2 uv = p * CLOUD_TILE;
    float weather = CloudNoise(uv * 0.27 + 0.41, max(level - 1.9, 0)).a;
    // share of the sky that is covered; the weather gathers the clouds in places while the sky is not full
    float cover = saturate(_SolarCloud * 0.95 + 0.07 + (weather - 0.5) * 0.45 * (1 - _SolarCloud * _SolarCloud));
    float body = CloudNoise(uv, level).g - (1 - cover);
    if (detail) body -= (1 - CloudNoise(uv * 4.3 + 0.17, level + 2.1).b) * 0.1;
    return saturate(body / 0.24);
}

// share of the sunlight that reaches a point: 1 = clear, lower under a cloud
half CloudShadow(float3 positionWS)
{
    float3 sun = normalize(_SolarSun.xyz);
    float2 p = (positionWS.xz + sun.xz / max(sun.y, 0.25) * (CLOUD_HEIGHT - positionWS.y)) * (1.6 / CLOUD_HEIGHT) + CloudDrift();
    // an overcast sky casts no patches: it dims everything alike (SkyWeather lowers the sun)
    float patchy = 1 - saturate(_SolarStorm * 1.6 + (_SolarCloud - 0.65) * 3);
    return 1 - 0.45 * patchy * CloudDensity(p, 1, false);
}

// the cloud layer seen along d: color, and how much it hides the sky behind
half4 CloudLayer(float3 origin, float3 d, float3 sun)
{
    float2 p = CloudCoords(origin, d);
    // one screen pixel covers more noise toward the horizon
    float level = log2(max((CLOUD_HEIGHT - origin.y) * 0.0012 / pow(max(d.y, 0) + 0.12, 1.5) * (1.6 / CLOUD_HEIGHT) * CLOUD_TILE * 512, 1));
    float thick = CloudDensity(p, level, true);
    float cosSun = saturate(dot(d, sun));
    float4 wide = CloudNoise(p * CLOUD_TILE * 0.62 + 0.63, level);

    // fair weather: white cumulus, lit from the side of the sun through their own thickness
    float2 toSun = sun.xz * 0.45;
    float above = CloudDensity(p + toSun * 0.5, level + 0.5, true) * 1.1 + CloudDensity(p + toSun * 1.4, level + 1, false) * 0.8;
    float lit = exp(-(above + thick * 0.45) * 1.0);
    half3 ambient = _SolarSkyTop.rgb * 0.3 + half3(0.3, 0.32, 0.37);
    half3 color = ambient + (_SolarSunColor.rgb * 0.55 + half3(0.42, 0.42, 0.42)) * lit;
    color += _SolarSunColor.rgb * pow(cosSun, 10) * (1 - thick) * 1.4;          // silver lining

    // bad weather: a low, heavy layer, darker where it is thicker, with slow soft lumps
    float heavy = smoothstep(0.28, 0.72, wide.r * 0.6 + CloudNoise(p * CLOUD_TILE * 1.7 + 0.2, level + 0.8).r * 0.25 + thick * 0.15);
    half3 overcast = lerp(half3(0.34, 0.38, 0.45), half3(0.065, 0.078, 0.11), heavy);
    color = lerp(color, overcast, _SolarStorm);
    // lightning lights the clouds from inside, in one region of the sky
    color += half3(0.75, 0.8, 1.0) * _SolarFlash * smoothstep(0.55, 0.85, CloudNoise(p * CLOUD_TILE * 0.4 + _SolarFlashAt.xy, level).r) * 2.5;

    float hide = smoothstep(0, 0.6, thick);
    hide = max(hide, _SolarStorm * 0.9 * saturate(_SolarCloud * 1.3 - 0.2));    // no blue holes in a storm
    // far away the air takes over
    color = lerp(_SolarSkyHorizon.rgb * 1.06, color, saturate(d.y * 3.5 + _SolarStorm * 0.25));
    return half4(color, hide * saturate(d.y * 9));
}

// thin, high streaks of a fair sky
float Cirrus(float3 origin, float3 d)
{
    float2 p = CloudCoords(origin, d) * 0.07;
    float2 q = float2(p.x * 0.6 + p.y * 0.8, (p.y * 0.6 - p.x * 0.8) * 2.4);
    float streak = CloudNoise(q * 0.55, 0).r;
    float grain = CloudNoise(q * float2(1.7, 2.3) + 0.5, 0).r;
    return saturate((streak * 0.7 + grain * 0.3 - 0.54) * 3.2) * saturate(1 - _SolarCloud * 1.5) * saturate(d.y * 3);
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

    // water and puddles mirror the same sky, without the streaks
    if (detailed) sky = lerp(sky, half3(0.92, 0.95, 1.0) * (0.8 + 0.5 * pow(cosSun, 4)), Cirrus(origin, d) * 0.4);
    half4 cloud = CloudLayer(origin, d, sun);
    float disk = detailed ? smoothstep(0.99945, 0.9997, cosSun) * 40 : smoothstep(0.9990, 0.9996, cosSun) * 6;
    sky += half3(1.0, 0.93, 0.8) * disk * (1 - _SolarCloud) * (1 - cloud.a);       // bright enough to bloom
    return lerp(sky, cloud.rgb, cloud.a);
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
