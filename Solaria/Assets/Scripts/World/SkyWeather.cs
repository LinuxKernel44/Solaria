using UnityEngine;

namespace Solaria
{
    public enum Weather { Sunny, Cloudy, Rain, Storm, Fog }

    /// <summary>Sun, sky and weather. Night never falls: the day swings between 8 AM and 6 PM.</summary>
    public sealed class SkyWeather : MonoBehaviour
    {
        public Material particle, sky;
        public float Hour = 10f;
        public Weather Current { get; private set; } = Weather.Sunny;
        public bool Frozen;                             // weather picked by the player
        public static readonly string[] Names = { "Sunny", "Cloudy", "Rain", "Storm", "Fog" };

        public float Wind { get; private set; } = .3f;
        public float Rain { get; private set; }

        Light sun;
        float cloud = .2f, storm, fog, wetness, snow, rainbow, rainbowLeft;
        float changeIn = 240f, flashIn = 8f, flash, thunderIn = -1f, hourDirection = 1f;
        ParticleSystem rainFx, snowFx;
        Vector2 windDir = new Vector2(.8f, .6f);
        // how far the plants have swayed and the gusts and clouds have traveled: see Tick
        float sway;
        Vector2 gust, drift, flashAt;

        static Texture2D cloudNoise;                   // kept when the scene reloads

        public void Init()
        {
            var go = new GameObject("sun");
            go.transform.SetParent(transform, false);
            sun = go.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = .85f;
            if (cloudNoise == null)
            {
                cloudNoise = new Texture2D(512, 512, TextureFormat.RGBA32, true, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
                cloudNoise.SetPixelData(Resources.Load<TextAsset>("World/clouds").bytes, 0);
                cloudNoise.Apply(true, true);
            }
            Shader.SetGlobalTexture("_SolarClouds", cloudNoise);
            RenderSettings.sun = sun;
            RenderSettings.skybox = sky;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;

            rainFx = Precipitation("rain", 5000, 18f, .02f, new Color(.75f, .84f, .95f, .42f));
            var r = rainFx.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = .045f;
            r.lengthScale = 1f;
            snowFx = Precipitation("snow", 3000, 2.2f, .09f, new Color(1f, 1f, 1f, .9f));
            var noise = snowFx.noise;
            noise.enabled = true;
            noise.strength = .6f;
            noise.frequency = .4f;
        }

        ParticleSystem Precipitation(string name, int max, float speed, float size, Color color)
        {
            var ps = Effects.NewSystem(transform, name, particle, max);
            var main = ps.main;
            main.startSpeed = 0;
            main.startSize = size;
            main.startColor = color;
            main.startLifetime = 22f / speed;
            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(46, 1, 46);
            var velocity = ps.velocityOverLifetime;
            velocity.enabled = true;
            velocity.space = ParticleSystemSimulationSpace.World;
            velocity.x = 0f;
            velocity.y = -speed;
            velocity.z = 0f;
            ps.Play();
            return ps;
        }

        public void Set(Weather w, bool byPlayer)
        {
            if (Current == Weather.Rain && w == Weather.Sunny || Current == Weather.Storm && w == Weather.Sunny) rainbowLeft = 150f;
            Current = w;
            Frozen = byPlayer;
            changeIn = Random.Range(150f, 360f);
        }

        void Automatic()
        {
            if (Current == Weather.Rain || Current == Weather.Storm) { Set(Weather.Sunny, false); return; }
            float r = Random.value;
            Set(r < .52f ? Weather.Sunny : r < .74f ? Weather.Cloudy : r < .86f ? Weather.Rain : r < .92f ? Weather.Storm : Weather.Fog, false);
        }

        public void Tick(Camera cam, bool sheltered, float seaNearby, bool underwater)
        {
            float dt = Time.deltaTime;
            if (!Frozen && (changeIn -= dt) < 0) Automatic();

            Hour += dt * hourDirection / 90f;           // one in-game hour = 90 s
            if (Hour >= 18f) { Hour = 18f; hourDirection = -1f; }
            if (Hour <= 8f) { Hour = 8f; hourDirection = 1f; }

            bool wet = Current == Weather.Rain || Current == Weather.Storm;
            float Toward(float v, float target, float speed) => Mathf.MoveTowards(v, target, dt * speed);
            cloud = Toward(cloud, Current == Weather.Sunny ? .18f : Current == Weather.Cloudy ? .62f : Current == Weather.Fog ? .45f : .95f, .08f);
            storm = Toward(storm, Current == Weather.Storm ? 1f : Current == Weather.Rain ? .55f : 0f, .1f);
            fog = Toward(fog, Current == Weather.Fog ? 1f : 0f, .1f);
            Wind = Toward(Wind, Current == Weather.Storm ? 1f : Current == Weather.Rain ? .6f : Current == Weather.Fog ? .08f : .28f, .1f);
            Rain = Toward(Rain, wet && cloud > .7f ? Current == Weather.Storm ? 1f : .65f : 0f, .15f);
            wetness = Toward(wetness, wet ? 1f : 0f, wet ? .05f : .012f);
            // the wind changes speed: what it moves is advanced step by step so that nothing jumps
            sway = Mathf.Repeat(sway + dt * (1.3f + Wind), 20f * Mathf.PI);        // 20 pi: whole cycles for both waves
            gust += windDir * (dt * (.45f + Wind));
            drift += windDir * (dt * .012f * (.6f + Wind * 1.5f));
            bool altitude = cam.transform.position.y > 225f;
            snow = Toward(snow, wet ? 1f : .0f, wet ? .03f : .006f);
            rainbowLeft = Mathf.Max(0, rainbowLeft - dt);
            rainbow = Toward(rainbow, rainbowLeft > 0 && !wet ? 1f : 0f, .15f);

            // sun position: between east and west, never below the horizon
            float t = Mathf.InverseLerp(6f, 20f, Hour);
            float elevation = Mathf.Sin(t * Mathf.PI) * 66f;
            float azimuth = Mathf.Lerp(80f, 280f, t);
            var toSun = Quaternion.Euler(-elevation, azimuth, 0) * Vector3.forward;
            sun.transform.rotation = Quaternion.LookRotation(-toSun);

            float warm = 1f - Mathf.Clamp01((elevation - 12f) / 38f);
            var sunColor = Color.Lerp(new Color(1f, .955f, .87f), new Color(1f, .68f, .42f), warm);
            if (Current == Weather.Storm && (flashIn -= dt) < 0)
            {
                flashIn = Random.Range(5f, 18f);
                flash = 1f;
                flashAt = new Vector2(Random.value, Random.value);
                thunderIn = Random.Range(.3f, 2.5f);
            }
            flash = Mathf.MoveTowards(flash, 0, dt * 5f);
            if (thunderIn >= 0 && (thunderIn -= dt) < 0) Sfx.Play(Sfx.Sound.Thunder, 1f, .8f);
            sun.color = sunColor;
            sun.intensity = Mathf.Lerp(1.55f, .45f, Mathf.Max(storm * cloud, fog * .7f)) + flash * 3f;

            var top = Color.Lerp(Color.Lerp(new Color(.10f, .38f, .84f), new Color(.30f, .38f, .72f), warm), new Color(.23f, .27f, .34f), storm);
            var horizon = Color.Lerp(Color.Lerp(new Color(.62f, .81f, .95f), new Color(.98f, .74f, .56f), warm), new Color(.45f, .49f, .55f), storm);
            horizon = Color.Lerp(horizon, new Color(.74f, .78f, .8f), fog);
            top = Color.Lerp(top, new Color(.6f, .66f, .72f), fog);

            RenderSettings.ambientSkyColor = Color.Lerp(top, Color.white, .42f) * (1f - storm * .3f) + Color.white * flash * .6f;
            RenderSettings.ambientEquatorColor = Color.Lerp(horizon, new Color(.6f, .6f, .55f), .45f) * (.82f - storm * .2f);
            RenderSettings.ambientGroundColor = new Color(.30f, .29f, .2f) * (1f - storm * .3f);

            float height = Mathf.Clamp01((cam.transform.position.y - 40f) / 500f);
            float density = Mathf.Lerp(.00042f, .00022f, height) + storm * .0011f + fog * .011f;
            var fogColor = horizon;
            if (underwater) { fogColor = new Color(.03f, .28f, .36f); density = .06f; }
            RenderSettings.fogColor = fogColor;
            RenderSettings.fogDensity = density;

            Shader.SetGlobalColor("_SolarSkyTop", top.linear);
            Shader.SetGlobalColor("_SolarSkyHorizon", horizon.linear);
            Shader.SetGlobalVector("_SolarSun", toSun);
            Shader.SetGlobalVector("_SolarWind", new Vector4(windDir.x, 0, windDir.y, Wind));
            Shader.SetGlobalFloat("_SolarSway", sway);
            Shader.SetGlobalVector("_SolarGust", gust);
            Shader.SetGlobalVector("_SolarDrift", drift);
            Shader.SetGlobalFloat("_SolarFlash", flash);
            Shader.SetGlobalVector("_SolarFlashAt", flashAt);
            Shader.SetGlobalFloat("_SolarCloud", cloud);
            Shader.SetGlobalFloat("_SolarStorm", storm);
            Shader.SetGlobalFloat("_SolarWetness", altitude ? 0 : wetness);
            Shader.SetGlobalFloat("_SolarSnow", snow);
            Shader.SetGlobalFloat("_SolarRainbow", rainbow);
            Shader.SetGlobalColor("_SolarSunColor", sunColor.linear * Mathf.Clamp01(sun.intensity / 1.55f));
            Shader.SetGlobalFloat("_SolarRain", altitude ? 0 : Rain);
            Shader.SetGlobalFloat("_SolarRainLens", sheltered || altitude || underwater ? 0 : Rain);
            Shader.SetGlobalFloat("_SolarUnderwater", underwater ? 1 : 0);
            // mist: thick in the early morning, gone by noon, back with rain and fog
            Shader.SetGlobalFloat("_SolarMist", sheltered ? 0 : Mathf.Clamp01((11.5f - Hour) / 3f) * .85f + fog * .4f + Rain * .25f + .15f);

            var slant = rainFx.velocityOverLifetime;
            slant.x = windDir.x * Wind * 5f;
            slant.z = windDir.y * Wind * 5f;
            Emit(rainFx, cam, !sheltered && !altitude ? Rain * 3600f : 0);
            Emit(snowFx, cam, !sheltered && altitude ? Rain * 900f : 0);
            Sfx.Ambience(sheltered ? .15f : .35f + Wind * .65f, sheltered ? Rain * .25f : Rain, seaNearby, !wet && !sheltered);
        }

        static void Emit(ParticleSystem ps, Camera cam, float rate)
        {
            var emission = ps.emission;
            emission.rateOverTime = rate * (Settings.Preset == Preset.Low ? .4f : 1f);
            var forward = cam.transform.forward;
            forward.y = 0;
            ps.transform.position = cam.transform.position + Vector3.up * 13f + forward * 10f;
        }
    }
}
