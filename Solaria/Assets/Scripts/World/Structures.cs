using System;
using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    /// <summary>Un morceau de construction que les outils peuvent casser.</summary>
    public sealed class Piece : MonoBehaviour
    {
        public int id, hp;
        public bool grounded, wood, regrows;
        public Color color;
        public float regrowAt;
        public readonly List<Piece> above = new List<Piece>();
        public readonly List<Piece> below = new List<Piece>();
        public bool Alive => gameObject.activeSelf;
    }

    public sealed class Chest : MonoBehaviour
    {
        public int id, crystals, stone;
        public string label = "Trésor";
    }

    /// <summary>Village, phare, ruines, labyrinthe... et les trésors enfouis.</summary>
    public sealed class Structures : MonoBehaviour
    {
        public Material surface, foliage;
        public TerrainSystem terrain;
        public Effects effects;
        public VegetationSystem vegetation;
        public readonly HashSet<int> destroyed = new HashSet<int>();
        public readonly HashSet<int> opened = new HashSet<int>();

        readonly List<GameObject> groups = new List<GameObject>();
        readonly List<Vector3> centers = new List<Vector3>();
        readonly List<Piece> pieces = new List<Piece>();
        readonly List<Piece> regrowing = new List<Piece>();
        readonly List<(Vector3 at, Chest chest)> buried = new List<(Vector3, Chest)>();
        readonly Dictionary<string, Mesh> meshes = new Dictionary<string, Mesh>();
        readonly Dictionary<int, GameObject> maze = new Dictionary<int, GameObject>();
        Transform mazeRoot;
        Transform windmillBlades, lampGlass;
        int mazeNext;
        float cullTimer;

        static readonly Color Wood = new Color(.86f, .72f, .55f), Plaster = new Color(1f, .96f, .86f), Tile = new Color(.95f, .62f, .48f),
            StoneColor = new Color(.82f, .8f, .74f), Red = new Color(1.1f, .68f, .46f), White = Color.white;

        // ------------------------------------------------------------------ fabrique de morceaux
        Transform group;
        int groupId, pieceIndex;
        readonly List<Piece> current = new List<Piece>();

        Mesh Cached(string key, Action<MeshBuilder> build)
        {
            if (meshes.TryGetValue(key, out var m)) return m;
            var b = new MeshBuilder();
            build(b);
            return meshes[key] = b.Build(key);
        }

        GameObject Model(Transform parent, Vector3 local, Quaternion rot, Mesh mesh)
        {
            var go = new GameObject(mesh.name) { layer = Layers.Structure };
            go.transform.SetParent(parent, false);
            go.transform.localPosition = local;
            go.transform.localRotation = rot;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials = new[] { surface, foliage };
            return go;
        }

        Piece Add(Vector3 local, Quaternion rot, Mesh mesh, Color debrisColor, bool wood, int hp)
        {
            var go = Model(group, local, rot, mesh);
            var box = go.AddComponent<BoxCollider>();
            var p = go.AddComponent<Piece>();
            p.id = groupId * 4096 + pieceIndex++;
            p.hp = hp;
            p.wood = wood;
            p.color = debrisColor;
            pieces.Add(p);
            current.Add(p);
            return p;
        }

        Piece Block(Vector3 local, Vector3 size, int layer, Color color, int hp = 3, float yaw = 0, float pitch = 0, float smooth = .12f)
        {
            string key = $"b{size.x:0.00}x{size.y:0.00}x{size.z:0.00}:{layer}:{(Color32)color}";
            var mesh = Cached(key, b => b.Box(Vector3.zero, size, Quaternion.identity, layer, color, smooth));
            return Add(local, Quaternion.Euler(pitch, yaw, 0), mesh, color * .8f, layer == Tex.Planks || layer == Tex.Bark, hp);
        }

        Piece Column(Vector3 local, float r0, float r1, float height, int layer, Color color, int hp = 4, int sides = 12)
        {
            var mesh = Cached($"c{r0:0.00}/{r1:0.00}/{height:0.00}:{layer}:{(Color32)color}",
                b => b.Tube(Vector3.zero, Vector3.up * height, r0, r1, sides, layer, color, .15f, true));
            return Add(local, Quaternion.identity, mesh, color * .8f, layer == Tex.Planks || layer == Tex.Bark, hp);
        }

        // relie chaque morceau à ceux qui le portent : sans appui, il s'écroule
        void Link()
        {
            var bounds = new Bounds[current.Count];
            for (int i = 0; i < current.Count; i++) bounds[i] = current[i].GetComponent<Collider>().bounds;
            float floor = float.MaxValue;
            foreach (var b in bounds) floor = Mathf.Min(floor, b.min.y);
            for (int i = 0; i < current.Count; i++)
            {
                var a = bounds[i];
                current[i].grounded = a.min.y <= World.Height(a.center.x, a.center.z) + .45f;
                for (int j = 0; j < current.Count; j++)
                {
                    var b = bounds[j];
                    if (i == j || b.center.y >= a.center.y - .05f) continue;
                    var grown = a;
                    grown.Expand(.12f);
                    if (grown.Intersects(b))
                    {
                        current[i].below.Add(current[j]);
                        current[j].above.Add(current[i]);
                    }
                }
                if (current[i].below.Count == 0) current[i].grounded = true;
            }
            current.Clear();
        }

        // ------------------------------------------------------------------ construction du monde
        public void Build()
        {
            Physics.SyncTransforms();
            for (int i = 0; i < World.Info.structures.Length; i++)
            {
                var s = World.Info.structures[i];
                float y = Mathf.Max(World.Height(s.x, s.z), 0);
                var go = new GameObject(s.kind);
                go.transform.SetParent(transform, false);
                go.transform.SetPositionAndRotation(new Vector3(s.x, y, s.z), Quaternion.Euler(0, s.rot, 0));
                go.transform.localScale = Vector3.one * s.scale;
                group = go.transform;
                groupId = i + 1;
                pieceIndex = 0;
                float clearing = Make(s.kind, go);
                if (clearing > 0) vegetation.clearings.Add(new Vector3(s.x, s.z, clearing * s.scale));
                Physics.SyncTransforms();
                Link();
                groups.Add(go);
                centers.Add(go.transform.position);
            }
            mazeRoot = new GameObject("labyrinthe").transform;
            mazeRoot.SetParent(transform, false);
            BuryTreasures();
            foreach (var p in pieces)
                if (destroyed.Contains(p.id)) p.gameObject.SetActive(false);
        }

        float Make(string kind, GameObject go)
        {
            switch (kind)
            {
                case "house": House(6f, 5f, 2.8f, Tex.Plaster, Plaster); return 7;
                case "barn": House(10f, 7f, 3.6f, Tex.Planks, new Color(.85f, .42f, .32f)); return 11;
                case "refuge": House(6f, 4.5f, 2.6f, Tex.Stone, StoneColor); return 8;
                case "stilt_house":
                {
                    float floor = Mathf.Max(0, 3.6f - group.position.y) + 1.6f;
                    for (int ix = -1; ix <= 1; ix += 2)
                    for (int iz = -1; iz <= 1; iz += 2)
                        Column(new Vector3(ix * 2.3f, -2.5f, iz * 1.8f), .18f, .18f, floor + 2.5f, Tex.Bark, Wood);
                    Block(new Vector3(0, floor + .12f, .8f), new Vector3(6f, .25f, 6.4f), Tex.Planks, Wood);
                    var keep = group;
                    var up = new GameObject("haut").transform;
                    up.SetParent(keep, false);
                    up.localPosition = new Vector3(0, floor + .25f, 0);
                    group = up;
                    House(4.6f, 3.8f, 2.4f, Tex.Planks, Wood, false);
                    group = keep;
                    for (int s = 0; s < 8; s++)
                        Block(new Vector3(0, floor - .25f - s * .32f, 4.2f + s * .42f), new Vector3(1.4f, .14f, .46f), Tex.Planks, Wood, 2);
                    return 7;
                }
                case "windmill":
                {
                    float y = -.8f;
                    for (int k = 0; k < 5; k++)
                    {
                        Column(new Vector3(0, y, 0), 3f - k * .28f, 2.72f - k * .28f, 1.9f, Tex.Plaster, Plaster, 6, 16);
                        y += 1.9f;
                    }
                    Column(new Vector3(0, y, 0), 2f, .1f, 2f, Tex.Roof, Tile, 4, 16);
                    var hub = new GameObject("ailes").transform;
                    hub.SetParent(group, false);
                    hub.localPosition = new Vector3(0, y - .5f, 2.2f);
                    var arm = Cached("aile", b =>
                    {
                        b.Box(new Vector3(0, 2.8f, 0), new Vector3(.16f, 5.6f, .14f), Quaternion.identity, Tex.Planks, Wood);
                        b.Box(new Vector3(.55f, 3.2f, 0), new Vector3(.95f, 4.2f, .05f), Quaternion.identity, Tex.Flat, new Color(.96f, .94f, .88f));
                    });
                    for (int k = 0; k < 4; k++) Model(hub, Vector3.zero, Quaternion.Euler(0, 0, k * 90), arm);
                    windmillBlades = hub;
                    return 9;
                }
                case "lighthouse":
                {
                    float y = -1f;
                    for (int k = 0; k < 8; k++)
                    {
                        Column(new Vector3(0, y, 0), 3.2f - k * .18f, 3.02f - k * .18f, 2.6f, Tex.Plaster,
                            k % 2 == 0 ? White : new Color(.85f, .2f, .16f), 8, 18);
                        y += 2.6f;
                    }
                    Column(new Vector3(0, y, 0), 2.4f, 2.4f, .35f, Tex.Stone, StoneColor, 8, 18);
                    var lamp = Column(new Vector3(0, y + .35f, 0), 1.1f, 1.1f, 1.8f, Tex.Flat, new Color(1f, .92f, .55f), 3, 12);
                    Column(new Vector3(0, y + 2.15f, 0), 1.6f, .1f, 1.4f, Tex.Roof, new Color(.7f, .2f, .18f), 3, 16);
                    lampGlass = lamp.transform;
                    var light = new GameObject("feu").AddComponent<Light>();
                    light.transform.SetParent(lamp.transform, false);
                    light.transform.localPosition = Vector3.up;
                    light.type = LightType.Point;
                    light.color = new Color(1f, .85f, .5f);
                    light.range = 18;
                    light.intensity = 6;
                    return 9;
                }
                case "tent":
                {
                    var canvas = new Color(.93f, .86f, .66f);
                    foreach (int s in new[] { -1, 1 })
                        for (int k = -1; k <= 1; k++)
                            Block(new Vector3(s * .9f, .95f, k * 1.15f), new Vector3(.1f, 2.6f, 1.12f), Tex.Flat, canvas, 1).transform.localRotation = Quaternion.Euler(0, 0, s * 42);
                    return 4;
                }
                case "watchtower":
                {
                    for (int ix = -1; ix <= 1; ix += 2)
                    for (int iz = -1; iz <= 1; iz += 2)
                    {
                        Column(new Vector3(ix * 1.6f, -.6f, iz * 1.6f), .2f, .18f, 3.6f, Tex.Bark, Wood);
                        Column(new Vector3(ix * 1.6f, 3f, iz * 1.6f), .18f, .16f, 3.4f, Tex.Bark, Wood);
                    }
                    Block(new Vector3(0, 6.5f, 0), new Vector3(4.2f, .22f, 4.2f), Tex.Planks, Wood);
                    foreach (int s in new[] { -1, 1 })
                    {
                        Block(new Vector3(0, 7.2f, s * 2f), new Vector3(4.2f, .7f, .1f), Tex.Planks, Wood, 2);
                        Block(new Vector3(s * 2f, 7.2f, 0), new Vector3(.1f, .7f, 4.2f), Tex.Planks, Wood, 2);
                    }
                    for (int s = 0; s < 20; s++)
                        Block(new Vector3(3.1f, .25f + s * .33f, 4.2f - s * .36f), new Vector3(1.2f, .12f, .5f), Tex.Planks, Wood, 2);
                    return 6;
                }
                case "pier":
                {
                    float deck = Mathf.Max(.9f, 1.1f - group.position.y + .2f);
                    for (int k = 0; k < 14; k++)
                    {
                        float z = k * 2.4f;
                        foreach (int s in new[] { -1, 1 })
                            Column(new Vector3(s * 1.1f, deck - 4.5f, z), .16f, .16f, 4.4f, Tex.Bark, Wood, 3, 8);
                        Block(new Vector3(0, deck, z), new Vector3(2.7f, .2f, 2.4f), Tex.Planks, Wood);
                    }
                    return 4;
                }
                case "ruin":
                {
                    var r = new System.Random(groupId * 31);
                    for (int x = -2; x <= 2; x++)
                        for (int y = 0; y < 1 + r.Next(4); y++)
                            Block(new Vector3(x * 1.3f + (y % 2) * .3f, y * .72f + .1f, 0), new Vector3(1.26f, .72f, .8f), Tex.Stone, new Color(.72f, .76f, .62f), 4);
                    Column(new Vector3(3.6f, -.3f, 1.5f), .45f, .4f, 1.5f + (float)r.NextDouble() * 2f, Tex.Stone, StoneColor);
                    return 6;
                }
                case "temple":
                {
                    for (int step = 0; step < 3; step++)
                    {
                        float size = 14f - step * 2.4f;
                        for (int i = 0; i < 4; i++)
                        for (int j = 0; j < 4; j++)
                            Block(new Vector3((i - 1.5f) * size / 4, step * .5f + .1f, (j - 1.5f) * size / 4), new Vector3(size / 4, .5f, size / 4),
                                Tex.Stone, new Color(.74f, .73f, .6f), 5);
                    }
                    for (int i = -1; i <= 1; i++)
                        foreach (int s in new[] { -1, 1 })
                        {
                            Column(new Vector3(i * 3.2f, 1.35f, s * 3.2f), .42f, .34f, 4f, Tex.Stone, StoneColor, 6);
                            Block(new Vector3(i * 3.2f, 5.55f, s * 3.2f), new Vector3(3.2f, .5f, 1f), Tex.Stone, StoneColor, 4);
                        }
                    Chest_(group, new Vector3(0, 1.55f, 0), 90000 + groupId, 6, 10, "Coffre du temple");
                    return 12;
                }
                case "arch":
                {
                    for (int k = 0; k <= 14; k++)
                    {
                        float a = Mathf.PI * k / 14;
                        var mesh = Cached("arc" + (k % 3), b => b.Rock(Vector3.zero, new Vector3(2.2f, 2.2f, 2f), 40 + k % 3, Red, 7));
                        Add(new Vector3(Mathf.Cos(a) * 9f, Mathf.Sin(a) * 11f - .6f, 0), Quaternion.Euler(0, k * 47, 0), mesh, Red * .8f, false, 8);
                    }
                    return 12;
                }
                case "shipwreck":
                {
                    group.position = new Vector3(group.position.x, World.Height(group.position.x, group.position.z) + .4f, group.position.z);
                    group.rotation *= Quaternion.Euler(0, 0, 16);
                    var old = new Color(.55f, .42f, .3f);
                    for (int k = -4; k <= 4; k++)
                    {
                        float half = 2.4f * (1 - Mathf.Abs(k) / 6f);
                        Block(new Vector3(0, .1f, k * 1.6f), new Vector3(half * 1.6f, .25f, 1.6f), Tex.Planks, old);
                        foreach (int s in new[] { -1, 1 })
                            if ((k * s + 40) % 7 != 3)
                                Block(new Vector3(s * half, .95f, k * 1.6f), new Vector3(.22f, 1.7f, 1.62f), Tex.Planks, old);
                    }
                    Column(new Vector3(0, .2f, -1f), .28f, .16f, 7.5f, Tex.Bark, old);
                    Chest_(group, new Vector3(0, .65f, -4.5f), 90000 + groupId, 8, 4, "Coffre de l'épave");
                    return 0;
                }
                case "crystals":
                {
                    var r = new System.Random(5);
                    for (int k = 0; k < 16; k++)
                    {
                        float a = (float)r.NextDouble() * 6.28f, d = 1.5f + (float)r.NextDouble() * 5f;
                        var local = new Vector3(Mathf.Cos(a) * d, 0, Mathf.Sin(a) * d);
                        var world = group.TransformPoint(local);
                        local.y = World.Height(world.x, world.z) - group.position.y - .2f;
                        float height = 1f + (float)r.NextDouble() * 2.2f;
                        var color = k % 2 == 0 ? new Color(.45f, .9f, 1f) : new Color(.8f, .55f, 1f);
                        var mesh = Cached($"cristal{k}", b => b.Tube(Vector3.zero, Vector3.up * height, height * .17f, .02f, 6, Tex.Flat, color, .92f));
                        var p = Add(local, Quaternion.Euler((float)r.NextDouble() * 40 - 20, 0, (float)r.NextDouble() * 40 - 20), mesh, color, false, 3);
                        p.name = "cristal";
                    }
                    return 8;
                }
                case "maze_treasure":
                {
                    Block(new Vector3(0, .15f, 0), new Vector3(4f, .7f, 4f), Tex.Stone, StoneColor, 20);
                    Chest_(group, new Vector3(0, .9f, 0), 90000 + groupId, 20, 0, "Trésor du labyrinthe");
                    return 3;
                }
            }
            return 0;
        }

        // murs en panneaux de 1,5 à 2 m, porte, fenêtres, toit à deux pentes
        void House(float w, float d, float h, int layer, Color color, bool plinth = true)
        {
            if (plinth)
                Block(new Vector3(0, -.65f, 0), new Vector3(w + .4f, 1.5f, d + .4f), Tex.Stone, StoneColor, 6);
            float floor = plinth ? .1f : 0f;
            for (int side = 0; side < 4; side++)
            {
                bool wide = side % 2 == 0;
                float length = wide ? w : d, off = wide ? d / 2 : w / 2;
                int n = Mathf.Max(3, Mathf.RoundToInt(length / 1.8f));
                if (n % 2 == 0) n++;
                float panel = length / n;
                var rot = Quaternion.Euler(0, side * 90, 0);
                for (int i = 0; i < n; i++)
                {
                    float x = -length / 2 + panel * (i + .5f);
                    Vector3 At(float y) => rot * new Vector3(x, y, off) + Vector3.up * floor;
                    bool door = side == 0 && i == n / 2;
                    bool window = !door && i % 2 == (n / 2 + 1) % 2;
                    if (door)
                    {
                        Block(At(2.05f + (h - 2.05f) / 2), new Vector3(panel, h - 2.05f, .22f), layer, color, 3, side * 90);
                        var leaf = Block(At(1.02f) - rot * new Vector3(0, 0, .06f), new Vector3(panel * .72f, 2.04f, .08f), Tex.Planks, Wood, 2, side * 90);
                        leaf.name = "porte";
                        leaf.gameObject.AddComponent<Door>();
                    }
                    else if (window)
                    {
                        Block(At(.5f), new Vector3(panel, 1f, .22f), layer, color, 3, side * 90);
                        Block(At(2.1f + (h - 2.1f) / 2), new Vector3(panel, h - 2.1f, .22f), layer, color, 3, side * 90);
                        Block(At(1.55f), new Vector3(panel * .14f, 1.1f, .24f), layer, color, 3, side * 90);
                        Block(At(1.55f), new Vector3(panel * .86f, .08f, .1f), Tex.Planks, Wood, 1, side * 90);
                        Block(At(1.55f), new Vector3(panel * .86f, 1.1f, .04f), Tex.Flat, new Color(.2f, .36f, .48f), 1, side * 90, 0, .92f);
                    }
                    else Block(At(h / 2), new Vector3(panel, h, .22f), layer, color, 3, side * 90);
                }
            }
            float rise = d * .32f, slope = Mathf.Sqrt(d * d / 4 + rise * rise) + .45f, pitch = Mathf.Atan2(rise, d / 2) * Mathf.Rad2Deg;
            int parts = Mathf.RoundToInt(w / 2f);
            foreach (int s in new[] { -1, 1 })
                for (int i = 0; i < parts; i++)
                {
                    float x = -w / 2 + w / parts * (i + .5f);
                    var mid = new Vector3(x, floor + h + rise / 2 + .02f, s * (d / 4 + .14f));
                    Block(mid, new Vector3(w / parts + (i == 0 || i == parts - 1 ? .35f : .01f), .16f, slope), Tex.Roof, Tile, 2, 0, s * pitch);
                }
            var gable = Cached($"pignon{d}:{rise}:{layer}:{(Color32)color}", b =>
            {
                b.Triangle(new Vector3(0, 0, -d / 2), new Vector3(0, rise, 0), new Vector3(0, 0, d / 2), layer, color);
                b.Triangle(new Vector3(0, 0, d / 2), new Vector3(0, rise, 0), new Vector3(0, 0, -d / 2), layer, color);
            });
            foreach (int s in new[] { -1, 1 })
                Add(new Vector3(s * w / 2, floor + h, 0), Quaternion.identity, gable, color * .8f, false, 3);
        }

        // ------------------------------------------------------------------ coffres
        Chest Chest_(Transform parent, Vector3 local, int id, int crystals, int stone, string label)
        {
            var mesh = Cached("coffre", b =>
            {
                b.Box(Vector3.zero, new Vector3(1f, .55f, .65f), Quaternion.identity, Tex.Planks, new Color(.75f, .5f, .3f));
                b.Tube(new Vector3(-.5f, .27f, 0), new Vector3(.5f, .27f, 0), .325f, .325f, 12, Tex.Planks, new Color(.7f, .45f, .26f), .2f, true);
                foreach (float x in new[] { -.36f, .36f })
                    b.Box(new Vector3(x, .14f, 0), new Vector3(.09f, .86f, .69f), Quaternion.identity, Tex.Flat, new Color(.9f, .72f, .25f), .8f);
                b.Box(new Vector3(0, .18f, .34f), new Vector3(.16f, .2f, .04f), Quaternion.identity, Tex.Flat, new Color(1f, .85f, .3f), .85f);
            });
            var go = Model(parent, local, Quaternion.identity, mesh);
            var box = go.AddComponent<BoxCollider>();
            var chest = go.AddComponent<Chest>();
            chest.id = id;
            chest.crystals = crystals;
            chest.stone = stone;
            chest.label = label;
            if (opened.Contains(id)) go.SetActive(false);
            return chest;
        }

        void BuryTreasures()
        {
            var r = new System.Random(1234);
            var root = new GameObject("trésors enfouis").transform;
            root.SetParent(transform, false);
            int made = 0;
            for (int attempt = 0; made < 260 && attempt < 4000; attempt++)
            {
                // quelques-uns tout près du village, le reste partout sur l'île et de plus en plus profond
                bool close = made < 14;
                float x = close ? World.Info.spawn[0] + r.Next(-70, 70) : r.Next(200, 3900);
                float z = close ? World.Info.spawn[1] + r.Next(-70, 70) : r.Next(200, 3900);
                float h = World.Height(x, z);
                if (h < 3 || World.InMaze(x, z) || World.NaturalWater(x, z, out _)) continue;
                float depth = close ? 2f + (float)r.NextDouble() * 5f : 3f + Mathf.Pow((float)r.NextDouble(), 2) * 300f;
                var at = new Vector3(x, Mathf.Max(h - depth, World.BedrockY + 2), z);
                int id = 1000 + made++;
                if (opened.Contains(id)) continue;
                var chest = Chest_(root, at, id, 2 + (int)(depth / 20), 3 + (int)(depth / 8), depth > 100 ? "Relique des profondeurs" : "Trésor enfoui");
                chest.gameObject.SetActive(false);
                buried.Add((at, chest));
            }
        }

        public void Reveal(Vector3 center, float radius)
        {
            foreach (var (at, chest) in buried)
                if (!chest.gameObject.activeSelf && !opened.Contains(chest.id) && (at - center).sqrMagnitude < (radius + 1.2f) * (radius + 1.2f))
                {
                    chest.gameObject.SetActive(true);
                    Sfx.Play(Sfx.Sound.Pop, 1f, .7f);
                    effects.Dust(at, new Color(1f, .85f, .3f), 25, .7f);
                    Revealed?.Invoke(chest);
                }
        }

        public event Action<Chest> Revealed;

        public void Open(Chest chest)
        {
            opened.Add(chest.id);
            chest.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ casser, faire tomber, repousser
        public bool Hit(Piece p, int damage, Vector3 at)
        {
            if (!p.Alive) return false;
            p.hp -= damage;
            effects.Dust(at, p.color, 6, .15f);
            if (p.hp > 0) return false;
            Break(p);
            return true;
        }

        void Break(Piece first)
        {
            var queue = new Queue<Piece>();
            queue.Enqueue(first);
            int chips = 0;
            while (queue.Count > 0)
            {
                var p = queue.Dequeue();
                if (!p.Alive) continue;
                var b = p.GetComponent<Collider>().bounds;
                if (chips < 24)
                {
                    int count = Mathf.Clamp((int)(b.size.x * b.size.y * b.size.z * 2), 3, 8);
                    effects.Debris(b.center, b.extents * .8f, p.color, count, Mathf.Clamp(b.extents.magnitude * .3f, .15f, .55f));
                    chips += count;
                }
                effects.Dust(b.center, p.color, 8, b.extents.magnitude * .5f);
                p.gameObject.SetActive(false);
                if (p.regrows)
                {
                    p.regrowAt = Time.time + 9f;
                    regrowing.Add(p);
                }
                else destroyed.Add(p.id);
                foreach (var a in p.above)
                    if (a.Alive && !a.grounded && !a.below.Exists(x => x.Alive)) queue.Enqueue(a);
            }
        }

        /// <summary>Le sol a été creusé : ce qui n'a plus d'appui s'écroule.</summary>
        public void OnGroundChanged(Vector3 center, float radius)
        {
            Reveal(center, radius);
            float reach = (radius + 7f) * (radius + 7f);
            Physics.SyncTransforms();
            foreach (var p in pieces)
            {
                if (!p.grounded || p.regrows || !p.Alive) continue;
                if ((p.transform.position - center).sqrMagnitude > reach + 40f) continue;
                var b = p.GetComponent<Collider>().bounds;
                if (b.SqrDistance(center) > (radius + 1) * (radius + 1)) continue;
                if (p.below.Exists(x => x.Alive)) continue;
                bool held = false;
                for (int ix = -1; ix <= 1 && !held; ix++)
                for (int iz = -1; iz <= 1 && !held; iz++)
                    held = terrain.Edits.Solid(new Vector3(b.center.x + ix * b.extents.x * .8f, b.min.y - .15f, b.center.z + iz * b.extents.z * .8f));
                if (!held) Break(p);
            }
        }

        // ------------------------------------------------------------------ labyrinthe
        const float HedgeHeight = 4.6f;

        Mesh Hedge(float length) => Cached($"haie{length:0.0}", b =>
        {
            var r = new System.Random(8);
            const float t = 2.6f;
            int n = Mathf.CeilToInt(length / 2.3f);
            float w = length / n;
            var green = new Color(.78f, .92f, .7f);
            for (int i = 0; i < n; i++)
            {
                float x = -length / 2 + w * (i + .5f);
                for (int j = 0; j < 2; j++)
                {
                    float y = HedgeHeight * (j + .5f) / 2;
                    foreach (int s in new[] { -1, 1 })
                        b.Card(new Vector3(x, y, s * t / 2), Vector3.right * (w / 2) * -s, Vector3.up * HedgeHeight / 4,
                            (Vector3.forward * s + Vector3.up * .3f).normalized, Tex.Hedge, green * (j == 0 ? .8f : 1f), 0, 0);
                }
                b.Card(new Vector3(x, HedgeHeight, 0), Vector3.right * (w / 2), Vector3.forward * t / 2, Vector3.up, Tex.Hedge, green * 1.1f, 0, 0);
                // touffes qui dépassent, pour le relief
                for (int k = 0; k < 7; k++)
                {
                    var p = new Vector3(x + (float)r.NextDouble() * w - w / 2, .4f + (float)r.NextDouble() * (HedgeHeight - .4f),
                        (r.Next(2) * 2 - 1) * (t / 2 + .1f));
                    var rot = Quaternion.Euler(r.Next(-30, 30), r.Next(-35, 35), r.Next(360));
                    b.Card(p, rot * Vector3.right * .55f, rot * Vector3.up * .55f, new Vector3(0, .5f, Mathf.Sign(p.z)).normalized, Tex.Oak, green * .9f, .1f, .25f);
                }
            }
            foreach (int s in new[] { -1, 1 })
                b.Card(new Vector3(s * length / 2, HedgeHeight / 2, 0), Vector3.forward * t / 2 * s, Vector3.up * HedgeHeight / 2,
                    Vector3.right * s, Tex.Hedge, green * .9f, 0, 0);
        });

        void StreamMaze(Vector3 player)
        {
            var walls = World.Info.mazeWalls;
            float distance = Vector2.Distance(new Vector2(player.x, player.z), World.MazeCenter) - World.MazeRadius;
            if (distance > 260f) return;
            for (int budget = 0; budget < 40 && mazeNext < walls.Length; budget++, mazeNext++)
            {
                var w = walls[mazeNext];
                var a = new Vector3(w.a, 0, w.b);
                var c = new Vector3(w.c, 0, w.d);
                float length = Vector3.Distance(a, c);
                var dir = (c - a) / length;
                var rot = Quaternion.LookRotation(Vector3.Cross(dir, Vector3.up), Vector3.up);
                for (int k = 0; k < 3; k++)
                {
                    var mid = a + dir * (length * (k + .5f) / 3);
                    mid.y = World.Height(mid.x, mid.z) - .15f;
                    var go = Model(mazeRoot, Vector3.zero, Quaternion.identity, Hedge(length / 3 + .7f));
                    go.name = "haie";
                    go.transform.SetPositionAndRotation(mid, rot);
                    var box = go.AddComponent<BoxCollider>();
                    box.center = new Vector3(0, HedgeHeight / 2, 0);
                    box.size = new Vector3(length / 3 + .7f, HedgeHeight, 2.6f);
                    var p = go.AddComponent<Piece>();
                    p.hp = 5;
                    p.wood = true;
                    p.regrows = true;
                    p.grounded = true;
                    p.color = new Color(.35f, .6f, .25f);
                }
            }
        }

        // ------------------------------------------------------------------ chaque image
        public void Tick(Vector3 player, float wind)
        {
            StreamMaze(player);
            if (windmillBlades != null) windmillBlades.Rotate(0, 0, (14f + wind * 60f) * Time.deltaTime, Space.Self);
            for (int i = regrowing.Count - 1; i >= 0; i--)
            {
                var p = regrowing[i];
                if (Time.time < p.regrowAt || (p.transform.position - player).sqrMagnitude < 16f) continue;
                if (!p.Alive)
                {
                    p.gameObject.SetActive(true);
                    p.hp = 5;
                    p.transform.localScale = new Vector3(1, .02f, 1);
                }
                float y = Mathf.MoveTowards(p.transform.localScale.y, 1f, Time.deltaTime * .8f);
                p.transform.localScale = new Vector3(1, y, 1);
                if (y >= 1f) regrowing.RemoveAt(i);
            }
            cullTimer -= Time.deltaTime;
            if (cullTimer > 0) return;
            cullTimer = .5f;
            for (int i = 0; i < groups.Count; i++)
            {
                bool near = (centers[i] - player).sqrMagnitude < 800f * 800f;
                if (groups[i].activeSelf != near) groups[i].SetActive(near);
            }
        }
    }

    /// <summary>Porte qui s'ouvre et se ferme.</summary>
    public sealed class Door : MonoBehaviour
    {
        bool open;
        Vector3 closed;
        Quaternion closedRot;
        bool initialised;

        public void Toggle()
        {
            if (!initialised)
            {
                initialised = true;
                closed = transform.localPosition;
                closedRot = transform.localRotation;
            }
            open = !open;
            float half = GetComponent<BoxCollider>().size.x / 2;
            var hinge = closed + closedRot * new Vector3(-half, 0, 0);
            var rot = closedRot * Quaternion.Euler(0, open ? 100 : 0, 0);
            transform.localRotation = rot;
            transform.localPosition = hinge + rot * new Vector3(half, 0, 0);
        }
    }
}
