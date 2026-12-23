using UnityEngine;

namespace Solaria
{
    public enum Plant { Oak, Pine, Jungle, Olive, Palm, Acacia, Willow, Apple, Bush, Rock, Cactus, Grass, DryGrass, Lavender, Flowers, Reeds, Fern, Count }

    /// <summary>Modèles des plantes, fabriqués au lancement : 3 niveaux de détail pour les grands végétaux.</summary>
    public static class Plants
    {
        public static bool IsTree(Plant p) => p <= Plant.Apple;
        public static bool IsGround(Plant p) => p >= Plant.Grass;

        static System.Random rnd;
        static float R(float a, float b) => a + (float)rnd.NextDouble() * (b - a);
        static Vector3 InBall() { Vector3 d; do d = new Vector3(R(-1, 1), R(-1, 1), R(-1, 1)); while (d.sqrMagnitude > 1); return d; }

        static readonly Color Bark = new Color(.82f, .76f, .68f);

        public static Mesh[] Build(Plant plant)
        {
            var lods = new Mesh[IsGround(plant) ? 1 : 3];
            for (int lod = 0; lod < lods.Length; lod++)
            {
                rnd = new System.Random(1000 + (int)plant);
                var m = new MeshBuilder();
                Shape(m, plant, lod);
                lods[lod] = m.Build(plant + " " + lod);
            }
            return lods;
        }

        // couronne de cartes réparties dans un ellipsoïde, normales rayonnantes pour un éclairage doux
        static void Crown(MeshBuilder m, Vector3 center, Vector3 radius, int cards, float size, int layer, Color color, int lod)
        {
            if (lod == 2)
            {
                for (int i = 0; i < 3; i++)
                {
                    var right = Quaternion.Euler(0, i * 60, 0) * Vector3.right * radius.x * 1.25f;
                    m.Card(center, right, Vector3.up * radius.y * 1.25f, (Vector3.up + Vector3.Cross(right, Vector3.up).normalized).normalized, layer, color * .92f, .1f, .2f);
                }
                m.Card(center, Vector3.right * radius.x * 1.15f, Vector3.forward * radius.z * 1.15f, Vector3.up, layer, color, .1f, .1f);
                return;
            }
            if (lod == 1) { cards = Mathf.Max(6, cards / 3); size *= 1.6f; }
            for (int i = 0; i < cards; i++)
            {
                var d = InBall();
                var p = center + Vector3.Scale(d, radius);
                var rot = Quaternion.Euler(R(-55, 55), R(0, 360), R(-30, 30));
                float s = size * R(.8f, 1.2f) * .5f;
                var normal = (Vector3.Scale(d, new Vector3(1 / radius.x, 1 / radius.y, 1 / radius.z)).normalized + Vector3.up * .45f).normalized;
                float shade = Mathf.Lerp(.72f, 1.12f, (d.y + 1) * .5f);          // sombre dessous, clair dessus
                m.Card(p, rot * Vector3.right * s, rot * Vector3.up * s, normal, layer, color * shade, .15f, .45f);
            }
        }

        static void Trunk(MeshBuilder m, float height, float radius, int lod, float lean = 0f)
        {
            int sides = lod == 0 ? 9 : lod == 1 ? 6 : 4;
            var mid = new Vector3(lean * .35f, height * .55f, 0);
            m.Tube(new Vector3(0, -.4f, 0), new Vector3(0, .35f, 0), radius * 1.6f, radius, sides, Tex.Bark, Bark);
            m.Tube(new Vector3(0, .35f, 0), mid, radius, radius * .8f, sides, Tex.Bark, Bark);
            m.Tube(mid, new Vector3(lean, height, 0), radius * .8f, radius * .45f, sides, Tex.Bark, Bark);
        }

        static void Branches(MeshBuilder m, Vector3 from, int count, float length, float radius, float rise, int lod)
        {
            for (int i = 0; i < count; i++)
            {
                var dir = Quaternion.Euler(0, i * 360f / count + R(-25, 25), 0) * new Vector3(1, rise * R(.6f, 1.4f), 0).normalized;
                if (lod == 0) m.Tube(from + Vector3.up * R(-.6f, .6f), from + dir * length * R(.7f, 1.1f), radius, radius * .3f, 5, Tex.Bark, Bark);
            }
        }

        static void Shape(MeshBuilder m, Plant plant, int lod)
        {
            var white = Color.white;
            switch (plant)
            {
                case Plant.Oak:
                    Trunk(m, 5.2f, .34f, lod);
                    Branches(m, new Vector3(0, 3.8f, 0), 5, 3f, .13f, .8f, lod);
                    Crown(m, new Vector3(0, 6.3f, 0), new Vector3(3.6f, 2.6f, 3.6f), 80, 2.1f, Tex.Oak, white, lod);
                    break;
                case Plant.Apple:
                    Trunk(m, 2.6f, .2f, lod);
                    Branches(m, new Vector3(0, 2f, 0), 4, 1.7f, .08f, .7f, lod);
                    Crown(m, new Vector3(0, 3.1f, 0), new Vector3(2f, 1.5f, 2f), 36, 1.4f, Tex.Apple, white, lod);
                    break;
                case Plant.Pine:
                    Trunk(m, 11f, .28f, lod);
                    int tiers = lod == 0 ? 11 : lod == 1 ? 6 : 1;
                    for (int t = 0; t < tiers && lod < 2; t++)
                    {
                        float k = (float)t / tiers, y = 2.2f + k * 9f, reach = Mathf.Lerp(3f, .7f, k) * (lod == 1 ? 1.1f : 1f);
                        int branches = lod == 0 ? 7 : 5;
                        for (int i = 0; i < branches; i++)
                        {
                            var dir = Quaternion.Euler(0, i * 360f / branches + t * 37, 0) * Vector3.forward;
                            var side = Vector3.Cross(Vector3.up, dir);
                            var along = (dir - Vector3.up * .28f).normalized;
                            m.Card(new Vector3(0, y, 0) + along * reach * .5f, side * reach * .42f, along * reach * .56f,
                                (dir * .4f + Vector3.up).normalized, Tex.Pine, white * Mathf.Lerp(.8f, 1.1f, k), 0f, .35f);
                        }
                    }
                    if (lod == 2)
                        for (int i = 0; i < 3; i++)
                        {
                            var right = Quaternion.Euler(0, i * 60, 0) * Vector3.right * 2.4f;
                            m.Card(new Vector3(0, 6.6f, 0), right, Vector3.up * 4.8f, Vector3.up, Tex.Pine, white * .85f, 0, .2f);
                        }
                    else Crown(m, new Vector3(0, 11.2f, 0), new Vector3(.6f, 1f, .6f), 6, 1.3f, Tex.Pine, white, 0);
                    break;
                case Plant.Jungle:
                    Trunk(m, 10.5f, .42f, lod, .5f);
                    Branches(m, new Vector3(.4f, 9f, 0), 5, 3.6f, .14f, .45f, lod);
                    Crown(m, new Vector3(.5f, 11f, 0), new Vector3(4.6f, 2f, 4.6f), 85, 2.5f, Tex.Jungle, white, lod);
                    if (lod < 2) Crown(m, new Vector3(0, 4.5f, 0), new Vector3(1.3f, 2.2f, 1.3f), 18, 1.2f, Tex.Jungle, white * .8f, lod);
                    break;
                case Plant.Olive:
                    Trunk(m, 2.1f, .26f, lod, .25f);
                    Branches(m, new Vector3(.2f, 1.5f, 0), 4, 1.5f, .1f, .8f, lod);
                    Crown(m, new Vector3(.2f, 2.8f, 0), new Vector3(2f, 1.4f, 2f), 38, 1.3f, Tex.Olive, white, lod);
                    break;
                case Plant.Acacia:
                    Trunk(m, 3.6f, .24f, lod, .4f);
                    Branches(m, new Vector3(.3f, 3.2f, 0), 4, 3f, .13f, .65f, lod);
                    Crown(m, new Vector3(.3f, 5.1f, 0), new Vector3(4.2f, .8f, 4.2f), 55, 2.1f, Tex.Acacia, white, lod);
                    break;
                case Plant.Willow:
                    Trunk(m, 3.8f, .36f, lod, .3f);
                    Branches(m, new Vector3(.2f, 3.2f, 0), 5, 2.4f, .13f, .9f, lod);
                    Crown(m, new Vector3(.3f, 4.2f, 0), new Vector3(3f, 1.9f, 3f), 65, 2f, Tex.Willow, white, lod);
                    break;
                case Plant.Palm:
                {
                    var p = new Vector3(0, -.3f, 0);
                    int segments = lod == 0 ? 8 : 4;
                    for (int i = 0; i < segments; i++)
                    {
                        float k = (i + 1f) / segments;
                        var q = new Vector3(k * k * 1.6f, k * 7.2f, 0);
                        m.Tube(p, q, .24f - .09f * (i / (float)segments), .2f - .09f * k, lod == 0 ? 8 : 5, Tex.Bark, Bark);
                        p = q;
                    }
                    int fronds = lod == 2 ? 6 : 10, parts = lod == 0 ? 4 : 2;
                    for (int f = 0; f < fronds; f++)
                    {
                        var dir = Quaternion.Euler(0, f * 360f / fronds + R(-12, 12), 0) * Vector3.forward;
                        var side = Vector3.Cross(Vector3.up, dir);
                        float lift = R(.2f, .9f), length = R(3.2f, 4.2f);
                        Vector3 At(float t) => p + dir * (length * t) + Vector3.up * (length * (lift * t - .85f * t * t));
                        for (int s = 0; s < parts; s++)
                            Frond(m, At((float)s / parts), At((s + 1f) / parts), side * .85f, (float)s / parts, (s + 1f) / parts);
                    }
                    break;
                }
                case Plant.Bush:
                    Crown(m, new Vector3(0, .5f, 0), new Vector3(.8f, .55f, .8f), 14, .9f, Tex.Olive, new Color(.9f, 1.05f, .8f), lod);
                    break;
                case Plant.Rock:
                    m.Rock(new Vector3(0, .35f, 0), new Vector3(1.1f, .8f, .95f), 7, new Color(.95f, .93f, .9f), lod == 0 ? 9 : lod == 1 ? 6 : 4);
                    break;
                case Plant.Cactus:
                {
                    var green = new Color(.32f, .55f, .25f);
                    int sides = lod == 0 ? 10 : 6;
                    m.Tube(new Vector3(0, -.2f, 0), new Vector3(0, 3f, 0), .3f, .27f, sides, Tex.Flat, green, .25f, true);
                    foreach (int s in new[] { -1, 1 })
                    {
                        float y = s < 0 ? 1.2f : 1.7f;
                        m.Tube(new Vector3(0, y, 0), new Vector3(s * .75f, y + .2f, 0), .17f, .17f, sides, Tex.Flat, green, .25f, true);
                        m.Tube(new Vector3(s * .75f, y + .1f, 0), new Vector3(s * .75f, y + 1.1f, 0), .18f, .15f, sides, Tex.Flat, green, .25f, true);
                    }
                    break;
                }
                case Plant.Grass: Tuft(m, Tex.Grass, .75f, .5f); break;
                case Plant.DryGrass: Tuft(m, Tex.DryGrass, .8f, .65f); break;
                case Plant.Lavender: Tuft(m, Tex.Lavender, .85f, .75f); break;
                case Plant.Flowers: Tuft(m, Tex.Flowers, .7f, .5f); break;
                case Plant.Reeds: Tuft(m, Tex.Reeds, .9f, 1.7f); break;
                case Plant.Fern:
                    for (int i = 0; i < 7; i++)
                    {
                        var dir = Quaternion.Euler(0, i * 51f, 0) * Vector3.forward;
                        m.Card(dir * .4f + Vector3.up * .35f, Vector3.Cross(Vector3.up, dir) * .28f, (dir + Vector3.up * .55f).normalized * .5f,
                            Vector3.up, Tex.Jungle, new Color(.8f, 1f, .7f), .1f, .5f);
                    }
                    break;
            }
        }

        static void Frond(MeshBuilder m, Vector3 a, Vector3 b, Vector3 side, float va, float vb)
        {
            // portion de palme : la texture est découpée dans le sens de la longueur
            m.Strip(a, b, side, va, vb, Tex.Palm, Color.white, .2f + va * .5f, .2f + vb * .5f);
        }

        static void Tuft(MeshBuilder m, int layer, float width, float height)
        {
            for (int i = 0; i < 3; i++)
            {
                var right = Quaternion.Euler(0, i * 60 + 15, 0) * Vector3.right * width * .5f;
                m.Card(new Vector3(0, height * .5f - .05f, 0), right, Vector3.up * height * .5f, Vector3.up, layer, Color.white, 0f, .7f);
            }
        }
    }
}
