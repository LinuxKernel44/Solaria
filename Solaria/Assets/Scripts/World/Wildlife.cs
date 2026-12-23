using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    /// <summary>Animaux paisibles autour du joueur : cerfs qui broutent et fuient, oiseaux, papillons, poissons.</summary>
    public sealed class Wildlife : MonoBehaviour
    {
        enum Kind { Deer, Bird, Butterfly, Fish }

        sealed class Animal
        {
            public Kind kind;
            public Transform t;
            public Transform[] parts;
            public Vector3 home, target;
            public float phase, wait, speed;
        }

        readonly List<Animal> animals = new List<Animal>();
        Game game;
        readonly Mesh[] bodies = new Mesh[4];
        Mesh leg, head, wingBird, wingButterfly;
        float spawnIn;

        public void Init(Game g)
        {
            game = g;
            Mesh Make(string name, System.Action<MeshBuilder> build)
            {
                var b = new MeshBuilder();
                build(b);
                return b.Build(name);
            }
            var fur = new Color(.62f, .4f, .22f);
            var cream = new Color(.92f, .84f, .68f);
            var dark = new Color(.14f, .1f, .08f);
            bodies[0] = Make("cerf", b =>
            {
                b.Rock(new Vector3(0, 1.02f, -.05f), new Vector3(.3f, .34f, .68f), 4, fur, 7, Tex.Flat);
                b.Rock(new Vector3(0, 1.05f, -.62f), new Vector3(.17f, .2f, .14f), 9, cream, 5, Tex.Flat);
                b.Tube(new Vector3(0, 1.15f, .45f), new Vector3(0, 1.62f, .72f), .16f, .1f, 8, Tex.Flat, fur);
            });
            head = Make("tête", b =>
            {
                b.Rock(new Vector3(0, .02f, .08f), new Vector3(.12f, .13f, .2f), 2, fur, 6, Tex.Flat);
                b.Box(new Vector3(0, 0, .27f), new Vector3(.09f, .08f, .09f), Quaternion.identity, Tex.Flat, dark, .5f);
                foreach (int s in new[] { -1, 1 })
                {
                    b.Box(new Vector3(s * .12f, .13f, 0), new Vector3(.05f, .15f, .09f), Quaternion.Euler(0, 0, -s * 35), Tex.Flat, cream);
                    b.Tube(new Vector3(s * .05f, .1f, 0), new Vector3(s * .17f, .4f, -.05f), .022f, .016f, 5, Tex.Flat, cream);
                    b.Tube(new Vector3(s * .12f, .27f, -.02f), new Vector3(s * .28f, .38f, .08f), .015f, .008f, 5, Tex.Flat, cream);
                    b.Box(new Vector3(s * .09f, .05f, .12f), Vector3.one * .035f, Quaternion.identity, Tex.Flat, dark, .9f);
                }
            });
            leg = Make("patte", b => b.Tube(Vector3.zero, Vector3.down * .9f, .085f, .042f, 7, Tex.Flat, fur, .1f, true));
            bodies[1] = Make("oiseau", b => b.Rock(Vector3.zero, new Vector3(.08f, .08f, .22f), 5, new Color(.95f, .95f, .97f), 4, Tex.Flat));
            wingBird = Make("aile", b => b.Box(new Vector3(.25f, 0, 0), new Vector3(.5f, .015f, .16f), Quaternion.identity, Tex.Flat, new Color(.85f, .87f, .92f)));
            bodies[2] = Make("papillon", b => b.Box(Vector3.zero, new Vector3(.012f, .012f, .08f), Quaternion.identity, Tex.Flat, dark));
            wingButterfly = Make("aile", b => b.Box(new Vector3(.032f, 0, 0), new Vector3(.058f, .003f, .05f), Quaternion.identity, Tex.Flat, new Color(1f, .7f, .15f)));
            bodies[3] = Make("poisson", b =>
            {
                var orange = new Color(1f, .55f, .18f);
                b.Rock(Vector3.zero, new Vector3(.06f, .11f, .22f), 6, orange, 5, Tex.Flat);
                b.Box(new Vector3(0, 0, -.25f), new Vector3(.015f, .16f, .11f), Quaternion.identity, Tex.Flat, orange, .6f);
            });
        }

        Transform Part(Transform parent, Mesh mesh, Vector3 local)
        {
            var go = new GameObject(mesh.name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterials = new[] { game.SurfaceMaterial, game.FoliageMaterial };
            return go.transform;
        }

        void Spawn(Kind kind, Vector3 at)
        {
            var root = Part(transform, bodies[(int)kind], at);
            root.position = at;
            var a = new Animal { kind = kind, t = root, home = at, target = at, phase = Random.value * 6f };
            if (kind == Kind.Deer)
            {
                a.parts = new[]
                {
                    Part(root, head, new Vector3(0, 1.66f, .76f)),
                    Part(root, leg, new Vector3(-.17f, .9f, .38f)), Part(root, leg, new Vector3(.17f, .9f, .38f)),
                    Part(root, leg, new Vector3(-.17f, .9f, -.46f)), Part(root, leg, new Vector3(.17f, .9f, -.46f)),
                };
                root.localScale = Vector3.one * Random.Range(.8f, 1.05f);
            }
            else if (kind != Kind.Fish)
            {
                var wing = kind == Kind.Bird ? wingBird : wingButterfly;
                var left = Part(root, wing, Vector3.zero);
                left.localScale = new Vector3(-1, 1, 1);
                a.parts = new[] { left, Part(root, wing, Vector3.zero) };
            }
            animals.Add(a);
        }

        int Count(Kind k)
        {
            int n = 0;
            foreach (var a in animals) if (a.kind == k) n++;
            return n;
        }

        void Populate(Vector3 player)
        {
            var around = Random.insideUnitCircle.normalized * Random.Range(35f, 80f);
            float x = player.x + around.x, z = player.z + around.y;
            float h = World.Height(x, z);
            var biome = World.BiomeAt(x, z);
            bool water = World.NaturalWater(x, z, out float level) && level > h + .8f;
            if (water)
            {
                if (Count(Kind.Fish) < 14)
                    for (int i = 0; i < 5; i++) Spawn(Kind.Fish, new Vector3(x + Random.Range(-2f, 2f), level - .7f, z + Random.Range(-2f, 2f)));
                return;
            }
            if (World.InMaze(x, z)) return;
            if (Count(Kind.Deer) < 5 && (biome == Biome.Forest || biome == Biome.Prairie || biome == Biome.Savanna || biome == Biome.PineForest))
                Spawn(Kind.Deer, new Vector3(x, h, z));
            if (Count(Kind.Bird) < 10)
            {
                float y = Mathf.Max(h, 0) + Random.Range(14f, 30f);
                for (int i = 0; i < 4; i++) Spawn(Kind.Bird, new Vector3(x + i * 2f, y + i * .4f, z + i));
            }
            if (Count(Kind.Butterfly) < 14 && (biome == Biome.Prairie || biome == Biome.Lavender || biome == Biome.Jungle))
                for (int i = 0; i < 4; i++)
                {
                    float bx = player.x + Random.Range(-18f, 18f), bz = player.z + Random.Range(-18f, 18f);
                    Spawn(Kind.Butterfly, new Vector3(bx, World.Height(bx, bz) + 1f, bz));
                }
        }

        public void Tick(Vector3 player)
        {
            float dt = Time.deltaTime, time = Time.time;
            if ((spawnIn -= dt) < 0)
            {
                spawnIn = .7f;
                Populate(player);
            }
            for (int i = animals.Count - 1; i >= 0; i--)
            {
                var a = animals[i];
                var p = a.t.position;
                float distance = Vector3.Distance(p, player);
                if (distance > 150f || a.kind == Kind.Butterfly && distance > 45f)
                {
                    Destroy(a.t.gameObject);
                    animals.RemoveAt(i);
                    continue;
                }
                switch (a.kind)
                {
                    case Kind.Deer:
                    {
                        bool scared = distance < (InputHub.Run ? 22f : 11f);
                        if (scared)
                        {
                            var away = p - player;
                            away.y = 0;
                            a.target = p + away.normalized * 15f;
                            a.wait = 0;
                        }
                        var to = a.target - p;
                        to.y = 0;
                        a.speed = Mathf.MoveTowards(a.speed, to.magnitude > 1f && a.wait <= 0 ? scared ? 8f : 1.2f : 0, dt * 6f);
                        if (to.magnitude <= 1f && (a.wait -= dt) <= 0)
                        {
                            var r = Random.insideUnitCircle * 14f;
                            a.target = a.home + new Vector3(r.x, 0, r.y);
                            if (Random.value < .5f) a.wait = Random.Range(2f, 7f);
                        }
                        if (to.sqrMagnitude > .1f) a.t.rotation = Quaternion.Slerp(a.t.rotation, Quaternion.LookRotation(to), dt * 4f);
                        var next = p + a.t.forward * a.speed * dt;
                        float ground = World.Height(next.x, next.z);
                        if (World.NaturalWater(next.x, next.z, out float level) && level > ground + .5f) { a.target = a.home; next = p; ground = p.y; }
                        next.y = ground;
                        a.t.position = next;
                        a.phase += dt * a.speed * 3.2f;
                        float swing = Mathf.Sin(a.phase) * Mathf.Min(35f, a.speed * 14f);
                        a.parts[1].localRotation = a.parts[4].localRotation = Quaternion.Euler(swing, 0, 0);
                        a.parts[2].localRotation = a.parts[3].localRotation = Quaternion.Euler(-swing, 0, 0);
                        // tête baissée pour brouter
                        a.parts[0].localRotation = Quaternion.Slerp(a.parts[0].localRotation, Quaternion.Euler(a.speed < .1f && a.wait > 1f ? 45 : 0, 0, 0), dt * 3f);
                        break;
                    }
                    case Kind.Bird:
                    case Kind.Butterfly:
                    {
                        bool bird = a.kind == Kind.Bird;
                        float radius = bird ? 22f : 2.5f, rate = bird ? .32f : .9f;
                        var next = a.home + new Vector3(Mathf.Cos(time * rate + a.phase) * radius, Mathf.Sin(time * (bird ? .7f : 2.3f) + a.phase) * (bird ? 2f : .4f),
                            Mathf.Sin(time * rate * (bird ? 1f : 1.7f) + a.phase) * radius);
                        if ((next - p).sqrMagnitude > .000001f) a.t.rotation = Quaternion.LookRotation(next - p);
                        a.t.position = next;
                        float flap = Mathf.Sin(time * (bird ? 9f : 24f) + a.phase) * (bird ? 32f : 65f);
                        a.parts[0].localRotation = Quaternion.Euler(0, 0, -flap);
                        a.parts[1].localRotation = Quaternion.Euler(0, 0, flap);
                        break;
                    }
                    case Kind.Fish:
                    {
                        var next = a.home + new Vector3(Mathf.Cos(time * .5f + a.phase) * 2.5f, Mathf.Sin(time + a.phase) * .2f, Mathf.Sin(time * .5f + a.phase) * 2.5f);
                        if (World.Height(next.x, next.z) < next.y - .2f)
                        {
                            if ((next - p).sqrMagnitude > .000001f) a.t.rotation = Quaternion.LookRotation(next - p) * Quaternion.Euler(0, Mathf.Sin(time * 8 + a.phase) * 12, 0);
                            a.t.position = next;
                        }
                        break;
                    }
                }
            }
        }
    }
}
