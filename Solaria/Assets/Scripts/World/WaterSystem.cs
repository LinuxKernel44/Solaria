using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Solaria
{
    /// <summary>
    /// Mer, lac, rivières (maillages fixes) et eau qui envahit ce que l'on creuse : elle part des étendues
    /// naturelles et remplit, de proche en proche, tout le vide relié situé sous leur niveau.
    /// </summary>
    public sealed class WaterSystem : MonoBehaviour
    {
        const float TileSize = 128f;
        const int Region = 16;                         // côté d'une région d'eau creusée, en cellules de 1 m
        const int CellsPerTick = 160;

        public Material material;
        public TerrainSystem terrain;

        readonly Dictionary<Vector3Int, float> wet = new Dictionary<Vector3Int, float>();    // cellule -> niveau
        readonly SortedDictionary<int, Queue<(Vector3Int cell, float level)>> frontier =
            new SortedDictionary<int, Queue<(Vector3Int, float)>>();                           // les plus basses d'abord
        readonly Dictionary<Vector3Int, GameObject> regions = new Dictionary<Vector3Int, GameObject>();
        readonly HashSet<Vector3Int> dirtyRegions = new HashSet<Vector3Int>();
        float tick;

        static readonly Vector3Int[] Around =
            { Vector3Int.down, Vector3Int.left, Vector3Int.right, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1), Vector3Int.up };

        // ------------------------------------------------------------------ eau naturelle
        public void BuildNatural()
        {
            for (int tz = 0; tz < (int)(World.Size / TileSize); tz++)
            for (int tx = 0; tx < (int)(World.Size / TileSize); tx++)
                BuildTile(tx * TileSize, tz * TileSize);
            BuildOuterSea();
        }

        void BuildTile(float ox, float oz)
        {
            bool fresh = false;                        // lac, rivière ou mare dans la tuile
            bool any = false;
            int i0 = (int)(ox / 2), j0 = (int)(oz / 2);
            for (int j = 0; j <= 64; j += 2)
            for (int i = 0; i <= 64; i += 2)
            {
                ushort w = World.WaterRaw(i0 + i, j0 + j);
                if (w == 0) continue;
                any = true;
                if (w > 5010) fresh = true;            // au-dessus du niveau de la mer
            }
            if (!any) return;
            float cell = fresh ? 4f : 8f;
            int n = (int)(TileSize / cell);
            var level = new float[(n + 1) * (n + 1)];
            var ground = new float[(n + 1) * (n + 1)];
            var has = new bool[(n + 1) * (n + 1)];
            for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                int k = i + (n + 1) * j;
                float x = ox + i * cell, z = oz + j * cell;
                has[k] = World.NaturalWater(Mathf.Min(x, World.Size - .1f), Mathf.Min(z, World.Size - .1f), out level[k]);
                ground[k] = World.Height(x, z);
            }
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var index = new int[(n + 1) * (n + 1)];
            for (int i = 0; i < index.Length; i++) index[i] = -1;
            var corner = new int[4];
            // un sommet sans eau prend le niveau le plus bas de ses voisins mouillés, et jamais au-dessus du sol :
            // sur les torrents en pente, l'eau ne reste pas suspendue
            float DryLevel(int k)
            {
                int ci = k % (n + 1), cj = k / (n + 1);
                float best = float.MaxValue;
                for (int dj = -1; dj <= 1; dj++)
                for (int di = -1; di <= 1; di++)
                {
                    int a = ci + di, b = cj + dj;
                    if (a >= 0 && b >= 0 && a <= n && b <= n && has[a + (n + 1) * b]) best = Mathf.Min(best, level[a + (n + 1) * b]);
                }
                return Mathf.Min(best, ground[k] - .3f);
            }
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                corner[0] = i + (n + 1) * j;
                corner[1] = corner[0] + n + 1;
                corner[2] = corner[1] + 1;
                corner[3] = corner[0] + 1;
                float top = float.MinValue, low = float.MaxValue;
                foreach (int k in corner)
                {
                    if (has[k]) top = Mathf.Max(top, level[k]);
                    low = Mathf.Min(low, ground[k]);
                }
                if (top == float.MinValue || low > top + .05f) continue;
                foreach (int k in corner)
                    if (index[k] < 0)
                    {
                        index[k] = verts.Count;
                        verts.Add(new Vector3((k % (n + 1)) * cell, has[k] ? level[k] : DryLevel(k), (k / (n + 1)) * cell));
                    }
                tris.Add(index[corner[0]]); tris.Add(index[corner[1]]); tris.Add(index[corner[2]]);
                tris.Add(index[corner[0]]); tris.Add(index[corner[2]]); tris.Add(index[corner[3]]);
            }
            if (tris.Count > 0) Spawn("eau", new Vector3(ox, 0, oz), verts, tris);
        }

        /// <summary>La nappe qui tombe de la falaise, avec la matière « Waterfall ».</summary>
        public void BuildWaterfall(WaterfallInfo w, Material falling)
        {
            const int across = 8, down = 14;
            var flow = new Vector3(w.dx, 0, w.dz).normalized;
            var side = Vector3.Cross(Vector3.up, flow);
            var verts = new List<Vector3>();
            var uv = new List<Vector2>();
            var tris = new List<int>();
            for (int j = 0; j <= down; j++)
            for (int i = 0; i <= across; i++)
            {
                float s = (float)j / down, t = (float)i / across;
                verts.Add(new Vector3(w.x, Mathf.Lerp(w.top + .05f, w.bottom - .4f, s * s), w.z)
                    + side * (t - .5f) * w.width * (1f + .2f * s) + flow * (-4.8f + 5.5f * s));
                uv.Add(new Vector2(t, s));
            }
            for (int j = 0; j < down; j++)
            for (int i = 0; i < across; i++)
            {
                int a = i + (across + 1) * j;
                tris.Add(a); tris.Add(a + across + 1); tris.Add(a + across + 2);
                tris.Add(a); tris.Add(a + across + 2); tris.Add(a + 1);
            }
            var go = Spawn("cascade", Vector3.zero, verts, tris);
            go.GetComponent<MeshFilter>().sharedMesh.SetUVs(0, uv);
            go.GetComponent<MeshRenderer>().sharedMaterial = falling;
        }

        void BuildOuterSea()
        {
            const float far = 6000f, s = World.Size;
            var rects = new[]
            {
                new Rect(-far, -far, s + 2 * far, far), new Rect(-far, s, s + 2 * far, far),
                new Rect(-far, 0, far, s), new Rect(s, 0, far, s),
            };
            foreach (var r in rects)
            {
                const int n = 24;
                var verts = new List<Vector3>();
                var tris = new List<int>();
                for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                    verts.Add(new Vector3(r.x + r.width * i / n, 0, r.y + r.height * j / n));
                for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = i + (n + 1) * j;
                    tris.Add(a); tris.Add(a + n + 1); tris.Add(a + n + 2);
                    tris.Add(a); tris.Add(a + n + 2); tris.Add(a + 1);
                }
                Spawn("large", Vector3.zero, verts, tris);
            }
        }

        GameObject Spawn(string name, Vector3 at, List<Vector3> verts, List<int> tris)
        {
            var mesh = new Mesh { indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
            mesh.SetVertices(verts);
            mesh.SetTriangles(tris, 0);
            var go = new GameObject(name) { layer = Layers.Water };
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        // ------------------------------------------------------------------ requêtes
        static Vector3Int CellOf(Vector3 p) => Vector3Int.FloorToInt(p);
        static Vector3 Center(Vector3Int c) => (Vector3)c + Vector3.one * .5f;

        /// <summary>Le point est-il dans l'eau ? Donne le niveau de la surface.</summary>
        public bool Submerged(Vector3 p, out float level)
        {
            if (wet.TryGetValue(CellOf(p), out level)) return p.y < level;
            if (World.NaturalWater(p.x, p.z, out level) && p.y < level && p.y > World.Height(p.x, p.z) - .6f) return true;
            return false;
        }

        // ------------------------------------------------------------------ propagation
        bool Open(Vector3Int c)
        {
            var p = Center(c);
            return p.y < World.Height(p.x, p.z) && terrain.Edits.Density(p) <= 0f;
        }

        static bool Source(Vector3Int c, out float level)
        {
            var p = Center(c);
            return World.NaturalWater(p.x, p.z, out level) && p.y < level && p.y >= World.Height(p.x, p.z);
        }

        void Push(Vector3Int cell, float level)
        {
            if (!frontier.TryGetValue(cell.y, out var q)) frontier[cell.y] = q = new Queue<(Vector3Int, float)>();
            q.Enqueue((cell, level));
        }

        void Seed(Vector3Int c)
        {
            if (!Open(c)) return;
            foreach (var d in Around)
            {
                var n = c + d;
                if (Source(n, out float level) && Center(c).y < level) Push(c, level);
                else if (wet.TryGetValue(n, out level) && Center(c).y < level) Push(c, level);
            }
        }

        /// <summary>À appeler après chaque coup de pelle ou rebouchage.</summary>
        public void OnGroundChanged(Vector3 center, float radius, bool added)
        {
            var lo = Vector3Int.FloorToInt(center - Vector3.one * (radius + 1));
            var hi = Vector3Int.FloorToInt(center + Vector3.one * (radius + 1));
            for (int z = lo.z; z <= hi.z; z++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int x = lo.x; x <= hi.x; x++)
            {
                var c = new Vector3Int(x, y, z);
                if (added)
                {
                    if (wet.ContainsKey(c) && !Open(c)) { wet.Remove(c); Touch(c); }
                }
                else if (!wet.ContainsKey(c)) Seed(c);
            }
        }

        /// <summary>Au chargement d'une partie : remplit d'un coup tout ce qui doit l'être.</summary>
        public void Restore()
        {
            foreach (var kv in terrain.Edits.chunks)
            {
                var o = Vector3Int.FloorToInt((Vector3)kv.Key * EditStore.ChunkSize);
                for (int z = 0; z < 16; z++)
                for (int y = 0; y < 16; y++)
                for (int x = 0; x < 16; x++)
                {
                    var c = o + new Vector3Int(x, y, z);
                    if (c.y < 60 && !wet.ContainsKey(c)) Seed(c);
                }
            }
            Flow(400000);
        }

        void Flow(int count)
        {
            while (count > 0 && frontier.Count > 0 && wet.Count < 300000)
            {
                int y = 0;
                foreach (var key in frontier.Keys) { y = key; break; }
                var q = frontier[y];
                var (cell, level) = q.Dequeue();
                if (q.Count == 0) frontier.Remove(y);
                if (wet.TryGetValue(cell, out float old) && old >= level) continue;
                if (!Open(cell)) continue;
                wet[cell] = level;
                Touch(cell);
                count--;
                foreach (var d in Around)
                {
                    var n = cell + d;
                    if (Center(n).y < level && !(wet.TryGetValue(n, out float l) && l >= level) && Open(n)) Push(n, level);
                }
            }
        }

        static Vector3Int RegionOf(Vector3Int c) => Vector3Int.FloorToInt((Vector3)c / Region);

        void Touch(Vector3Int c)
        {
            dirtyRegions.Add(RegionOf(c));
            dirtyRegions.Add(RegionOf(c + Vector3Int.down));
        }

        void Update()
        {
            tick += Time.deltaTime;
            if (tick < .1f) return;
            tick = 0;
            Flow(CellsPerTick);
            if (dirtyRegions.Count == 0) return;
            foreach (var key in dirtyRegions) Remesh(key);
            dirtyRegions.Clear();
        }

        void Remesh(Vector3Int key)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var o = key * Region;
            for (int z = 0; z < Region; z++)
            for (int y = 0; y < Region; y++)
            for (int x = 0; x < Region; x++)
            {
                var c = o + new Vector3Int(x, y, z);
                if (!wet.TryGetValue(c, out float level) || wet.ContainsKey(c + Vector3Int.up)) continue;
                float top = Mathf.Min(c.y + 1f, level) - o.y;
                int a = verts.Count;                   // débord volontaire : les parois masquent le surplus
                verts.Add(new Vector3(x - .2f, top, z - .2f));
                verts.Add(new Vector3(x - .2f, top, z + 1.2f));
                verts.Add(new Vector3(x + 1.2f, top, z + 1.2f));
                verts.Add(new Vector3(x + 1.2f, top, z - .2f));
                tris.Add(a); tris.Add(a + 1); tris.Add(a + 2);
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 3);
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 1);      // visible aussi d'en dessous
                tris.Add(a); tris.Add(a + 3); tris.Add(a + 2);
            }
            if (regions.TryGetValue(key, out var old))
            {
                Destroy(old.GetComponent<MeshFilter>().sharedMesh);
                Destroy(old);
                regions.Remove(key);
            }
            if (tris.Count > 0) regions[key] = Spawn("eau creusée", o, verts, tris);
        }
    }
}
