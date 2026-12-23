using UnityEngine;

namespace Solaria
{
    /// <summary>Sons synthétisés au lancement : aucun fichier audio dans le jeu.</summary>
    public sealed class Sfx : MonoBehaviour
    {
        public enum Sound { Step, Dig, Chop, Stone, Splash, Pop, Thunder, Bird, Leaves }
        const int Rate = 22050;

        static Sfx instance;
        AudioClip[] clips;
        AudioSource oneShot, wind, rain, sea, engine;
        System.Random rnd = new System.Random(3);
        float nextBird;

        float N() => (float)rnd.NextDouble() * 2 - 1;

        static AudioClip Make(string name, float seconds, System.Func<float, int, float> f)
        {
            var data = new float[(int)(seconds * Rate)];
            for (int i = 0; i < data.Length; i++) data[i] = Mathf.Clamp(f((float)i / Rate, i), -1, 1);
            var clip = AudioClip.Create(name, data.Length, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        AudioClip Noise(string name, float seconds, float low, float decay, float gain)
        {
            float state = 0;
            return Make(name, seconds, (t, i) =>
            {
                state += (N() - state) * low;
                return state * gain * Mathf.Exp(-t * decay) * Mathf.Min(1, t * 200);
            });
        }

        // boucle sans couture : la fin est fondue dans le début
        AudioClip Loop(string name, float seconds, float low, float gain, System.Func<float, float> shape)
        {
            int n = (int)(seconds * Rate), fade = Rate / 4;
            var raw = new float[n + fade];
            float state = 0;
            for (int i = 0; i < raw.Length; i++)
            {
                state += (N() - state) * low;
                raw[i] = state * gain * shape((float)i / Rate);
            }
            var data = new float[n];
            for (int i = 0; i < n; i++)
                data[i] = Mathf.Clamp(i < fade ? Mathf.Lerp(raw[n + i], raw[i], (float)i / fade) : raw[i], -1, 1);
            var clip = AudioClip.Create(name, n, 1, Rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        AudioSource Source(AudioClip clip)
        {
            var s = gameObject.AddComponent<AudioSource>();
            s.spatialBlend = 0;
            if (clip == null) return s;
            s.clip = clip;
            s.loop = true;
            s.volume = 0;
            s.Play();
            return s;
        }

        void Awake()
        {
            instance = this;
            clips = new[]
            {
                Noise("pas", .14f, .25f, 30, 1.2f),
                Noise("terre", .3f, .12f, 14, 2.6f),
                Make("bois", .25f, (t, i) => (Mathf.Sin(t * 900) * .5f + N() * .35f) * Mathf.Exp(-t * 26)),
                Make("pierre", .25f, (t, i) => (Mathf.Sin(t * 5200) * .3f + Mathf.Sin(t * 8100) * .2f + N() * .4f) * Mathf.Exp(-t * 28)),
                Noise("plouf", .6f, .35f, 6, 1.3f),
                Make("pop", .18f, (t, i) => Mathf.Sin(t * (2400 + 5000 * t)) * .4f * Mathf.Exp(-t * 18)),
                Noise("tonnerre", 3.5f, .03f, 1.1f, 5f),
                Make("oiseau", .7f, (t, i) => Mathf.Sin(2 * Mathf.PI * (3200 * t + 120 * Mathf.Sin(t * 38))) * .25f
                    * Mathf.Max(0, Mathf.Sin(t * 26)) * Mathf.Sin(Mathf.PI * t / .7f)),
                Noise("feuilles", .5f, .6f, 7, .6f),
            };
            oneShot = Source(null);
            wind = Source(Loop("vent", 6, .04f, 1.6f, t => .65f + .35f * Mathf.Sin(t * Mathf.PI / 3)));
            rain = Source(Loop("pluie", 3, .55f, .55f, t => 1));
            sea = Source(Loop("vagues", 8, .09f, 1.5f, t => .25f + .75f * Mathf.Pow(Mathf.Sin(t * Mathf.PI / 8), 2)));
            engine = Source(Make("moteur", 1, (t, i) => (Mathf.Repeat(t * 62, 1) - .5f) * .5f + (Mathf.Repeat(t * 31, 1) - .5f) * .4f));
        }

        public static void Play(Sound s, float volume = 1f, float pitch = 1f)
        {
            if (instance == null) return;
            instance.oneShot.pitch = pitch * Random.Range(.92f, 1.08f);
            instance.oneShot.PlayOneShot(instance.clips[(int)s], volume * Settings.Volume);
        }

        public static void Ambience(float windAmount, float rainAmount, float seaAmount, bool birds)
        {
            if (instance == null) return;
            instance.wind.volume = windAmount * Settings.Volume * .35f;
            instance.rain.volume = rainAmount * Settings.Volume * .5f;
            instance.sea.volume = seaAmount * Settings.Volume * .45f;
            if (birds && Time.time > instance.nextBird)
            {
                instance.nextBird = Time.time + Random.Range(4f, 14f);
                Play(Sound.Bird, Random.Range(.12f, .35f), Random.Range(.7f, 1.3f));
            }
        }

        public static void Engine(float volume, float pitch)
        {
            if (instance == null) return;
            instance.engine.volume = volume * Settings.Volume * .4f;
            instance.engine.pitch = pitch;
        }
    }
}
