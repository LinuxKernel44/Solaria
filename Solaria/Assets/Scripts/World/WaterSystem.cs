using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Solaria
{
    /// <summary>
    /// Sea, lake and rivers (static meshes) and the water that floods whatever you dig. Under the open sky it
    /// flows (see <see cref="SurfaceFlood"/>); in tunnels and caves, under a roof, it fills step by step all
    /// the connected void below its level.
    /// </summary>
    public sealed class WaterSystem : MonoBehaviour
    {
        const float TileSize = 128f;
        const int Region = 16;                         // side of a dug-water region, in 1 m cells
        const int CellsPerTick = 160;
        const int MaskSize = 256;                      // meters around the camera where the shader knows what was dug

        public Material material;
        public TerrainSystem terrain;

        readonly Dictionary<Vector3Int, float> wet = new Dictionary<Vector3Int, float>();    // cell -> level
        readonly SortedDictionary<int, Queue<(Vector3Int cell, float level)>> frontier =
            new SortedDictionary<int, Queue<(Vector3Int, float)>>();                           // lowest first
        readonly Dictionary<Vector3Int, GameObject> regions = new Dictionary<Vector3Int, GameObject>();
        readonly HashSet<Vector3Int> dirtyRegions = new HashSet<Vector3Int>();
        readonly Dictionary<Vector2Int, int> columns = new Dictionary<Vector2Int, int>();  // flooded cells per column
        Texture2D mask;
        Vector2Int maskCorner;
        bool maskDirty = true;
        Camera view;
        float tick, risen;
        SurfaceFlood flood;

        static readonly Vector3Int[] Around =
            { Vector3Int.down, Vector3Int.left, Vector3Int.right, new Vector3Int(0, 0, 1), new Vector3Int(0, 0, -1), Vector3Int.up };

        // ------------------------------------------------------------------ natural water
        public void BuildNatural()
        {
            for (int tz = 0; tz < (int)(World.Size / TileSize); tz++)
            for (int tx = 0; tx < (int)(World.Size / TileSize); tx++)
                BuildTile(tx * TileSize, tz * TileSize);
            BuildOuterSea();
            flood = new SurfaceFlood(terrain.Edits, transform, material);
            mask = new Texture2D(MaskSize, MaskSize, TextureFormat.R8, false, true) { wrapMode = TextureWrapMode.Clamp };
            UpdateMask(Vector3.zero);
        }

        void BuildTile(float ox, float oz)
        {
            bool fresh = false;                        // lake, river or pond in the tile
            bool any = false;
            int i0 = (int)(ox / 2), j0 = (int)(oz / 2);
            for (int j = 0; j <= 64; j += 2)
            for (int i = 0; i <= 64; i += 2)
            {
                ushort w = World.WaterRaw(i0 + i, j0 + j);
                if (w == 0) continue;
                any = true;
                if (w > 5010) fresh = true;            // above sea level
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
            var shore = new List<Vector2>();           // y > 0 on the triangles that reach past the water data
            // a dry vertex takes the lowest level of its wet neighbors: the sheet stays level up to the bank
            // (the shader removes what reaches over low ground where there is no natural water)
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
                return best < float.MaxValue ? best : ground[k] - .3f;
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
                        shore.Add(new Vector2(0, has[k] ? 0 : .25f));
                    }
                tris.Add(index[corner[0]]); tris.Add(index[corner[1]]); tris.Add(index[corner[2]]);
                tris.Add(index[corner[0]]); tris.Add(index[corner[2]]); tris.Add(index[corner[3]]);
            }
            if (tris.Count > 0) Spawn("water", new Vector3(ox, 0, oz), verts, tris).GetComponent<MeshFilter>().sharedMesh.SetUVs(0, shore);
        }

        /// <summary>The sheet falling off the cliff, with the "Waterfall" material.</summary>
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
            var go = Spawn("waterfall", Vector3.zero, verts, tris);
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
            mesh.SetUVs(0, new Vector2[verts.Count]);   // y = 0: natural water (the shader treats dug water apart)
            var go = new GameObject(name) { layer = Layers.Water };
            go.transform.SetParent(transform, false);
            go.transform.position = at;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            return go;
        }

        // ------------------------------------------------------------------ queries
        static Vector3Int CellOf(Vector3 p) => Vector3Int.FloorToInt(p);
        static Vector3 Center(Vector3Int c) => (Vector3)c + Vector3.one * .5f;

        /// <summary>Is the point in water? Gives the surface level.</summary>
        public bool Submerged(Vector3 p, out float level)
        {
            var cell = CellOf(p);
            if (wet.TryGetValue(cell, out level)) return p.y < level;
            if (p.x >= 0 && p.z >= 0 && p.x < World.Size && p.z < World.Size)
                return flood.Column(cell.x, cell.z, out level, out float bed) && p.y < level && p.y > bed - .6f;
            return World.NaturalWater(p.x, p.z, out level) && p.y < level;
        }

        // ------------------------------------------------------------------ flooding
        // a void under a roof (what is open to the sky belongs to the flowing water)
        bool Open(Vector3Int c)
        {
            var p = Center(c);
            return p.y < flood.Bed(c.x, c.z) && terrain.Edits.Density(p) <= 0f;
        }

        // water standing in the open, natural or flooded, that can run into a void beside it
        bool Source(Vector3Int c, out float level)
        {
            var p = Center(c);
            return flood.Column(c.x, c.z, out level, out float bed) && p.y < level && p.y >= bed;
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

        /// <summary>Call after every shovel stroke or refill.</summary>
        public void OnGroundChanged(Vector3 center, float radius, bool added)
        {
            flood.OnGroundChanged(center, radius);
            var lo = Vector3Int.FloorToInt(center - Vector3.one * (radius + 1));
            var hi = Vector3Int.FloorToInt(center + Vector3.one * (radius + 1));
            if (!added)
                // a roof dug away: the water that filled the void below now stands in the open
                for (int z = lo.z; z <= hi.z; z++)
                for (int x = lo.x; x <= hi.x; x++)
                {
                    float bed = flood.Bed(x, z);
                    for (int y = lo.y - 24; y <= hi.y; y++)
                    {
                        var c = new Vector3Int(x, y, z);
                        if (y + .5f < bed || !wet.TryGetValue(c, out float level)) continue;
                        flood.Raise(x, z, level);
                        Dry(c);
                        Touch(c);
                    }
                }
            for (int z = lo.z; z <= hi.z; z++)
            for (int y = lo.y; y <= hi.y; y++)
            for (int x = lo.x; x <= hi.x; x++)
            {
                var c = new Vector3Int(x, y, z);
                if (added)
                {
                    if (wet.ContainsKey(c) && !Open(c)) { Dry(c); Touch(c); }
                }
                else if (!wet.ContainsKey(c)) Seed(c);
            }
        }

        public void Save(string floodPath) => flood.Save(floodPath);

        public string FloodStats() => flood.Stats() + $", {wet.Count} cells under roofs";

        /// <summary>When a game is loaded: fills at once everything that must be.</summary>
        public void Restore(string floodPath)
        {
            flood.Restore(floodPath);
            maskDirty = true;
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
                Flood(cell, level);
                Touch(cell);
                count--;
                Surge(cell, level);
                foreach (var d in Around)
                {
                    var n = cell + d;
                    if (Center(n).y < level && !(wet.TryGetValue(n, out float l) && l >= level) && Open(n)) Push(n, level);
                }
            }
        }

        // from under a roof into a shaft open to the sky: that water is the flowing water's business
        void Surge(Vector3Int cell, float level)
        {
            foreach (var d in Around)
            {
                var n = cell + d;
                var p = Center(n);
                if (d != Vector3Int.down && p.y < level && p.y >= flood.Bed(n.x, n.z) && terrain.Edits.Density(p) <= 0f) flood.Pour(n.x, n.z, level);
            }
        }

        void Flood(Vector3Int c, float level)
        {
            if (!wet.ContainsKey(c))
            {
                var column = new Vector2Int(c.x, c.z);
                columns.TryGetValue(column, out int n);
                columns[column] = n + 1;
                if (n == 0) maskDirty = true;
            }
            wet[c] = level;
        }

        void Dry(Vector3Int c)
        {
            if (!wet.Remove(c)) return;
            var column = new Vector2Int(c.x, c.z);
            if (--columns[column] > 0) return;
            columns.Remove(column);
            maskDirty = true;
        }

        // the flood rose beside a cave or a tunnel: let it in
        void Enter(int x, int z, float floor, float surface)
        {
            for (int side = 1; side <= 4; side++)
            {
                var n = new Vector3Int(x, 0, z) + Around[side];
                float roof = Mathf.Min(surface, flood.Bed(n.x, n.z));
                for (n.y = Mathf.FloorToInt(floor); n.y + .5f < roof; n.y++)
                    if (!wet.ContainsKey(n) && Open(n)) Push(n, surface);
            }
        }

        // Where the ground was dug and flooded, the natural water next to it must forget the old shore
        // (foam, transparency): the shader reads this small texture centered on the camera.
        void UpdateMask(Vector3 at)
        {
            var corner = new Vector2Int(Mathf.RoundToInt(at.x) - MaskSize / 2, Mathf.RoundToInt(at.z) - MaskSize / 2);
            if (!maskDirty && (corner - maskCorner).sqrMagnitude < 32 * 32) return;
            maskDirty = false;
            maskCorner = corner;
            var pixels = new byte[MaskSize * MaskSize];
            void Mark(int cx, int cz)
            {
                int x = cx - corner.x, z = cz - corner.y;
                if (x > 0 && z > 0 && x < MaskSize - 1 && z < MaskSize - 1) pixels[x + MaskSize * z] = 255;
            }
            foreach (var column in columns.Keys) Mark(column.x, column.y);
            flood.ForEachWet(Mark);
            mask.SetPixelData(pixels, 0);
            mask.Apply(false);
            Shader.SetGlobalTexture("_SolarDug", mask);
            Shader.SetGlobalVector("_SolarDugArea", new Vector4(corner.x, corner.y, 1f / MaskSize, 0));
        }

        static Vector3Int RegionOf(Vector3Int c) => Vector3Int.FloorToInt((Vector3)c / Region);

        void Touch(Vector3Int c)
        {
            // the edges of the neighbors depend on this cell, even across a region border
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                dirtyRegions.Add(RegionOf(c + new Vector3Int(dx, 0, dz)));
            dirtyRegions.Add(RegionOf(c + Vector3Int.down));
        }

        void Update()
        {
            if (flood == null) return;
            flood.Update(Time.deltaTime);
            tick += Time.deltaTime;
            if (tick < .1f) return;
            risen += tick;
            tick = 0;
            flood.Remesh();
            if (flood.MeshesChanged) maskDirty = true;
            if (risen > 1f)
            {
                risen = 0;
                flood.ForEachRisen(Enter);
            }
            Flow(CellsPerTick);
            if (view == null) view = Camera.main;
            if (view != null) UpdateMask(view.transform.position);
            if (dirtyRegions.Count == 0) return;
            foreach (var key in dirtyRegions) Remesh(key);
            dirtyRegions.Clear();
        }

        // dug into the bed of a river or of the sea: the water goes on above, there is no surface here
        static bool InsideNatural(Vector3Int c, float top)
        {
            var p = Center(c);
            return World.NaturalWater(p.x, p.z, out float natural) && World.Height(p.x, p.z) < natural && top < natural - .05f;
        }

        // does this flooded cell show a water surface, and at which height?
        bool Surface(Vector3Int c, out float top)
        {
            top = 0;
            var up = c + Vector3Int.up;
            if (!wet.TryGetValue(c, out float level) || wet.ContainsKey(up)) return false;
            var above = Center(up);
            if (above.y >= level) top = level;          // the free surface, exactly level with its source
            else if (above.y < World.Height(above.x, above.z) && terrain.Edits.Density(above) > 0f) return false;   // under a ledge
            else top = c.y + 1f;                        // still filling up
            return !InsideNatural(c, top);
        }

        // Cells against the water, in the walls of the hole: the surface goes on into them and the ground
        // cuts it, so that the shore follows the shape of the hole and not the 1 m grid.
        bool Rim(Vector3Int c, out float top)
        {
            top = float.MinValue;
            var p = Center(c);
            if (World.Height(p.x, p.z) <= c.y) return false;          // open air: nothing to hide the water in
            if (p.y >= flood.Bed(c.x, c.z) && flood.Flooded(c.x, c.z)) return false;   // already drawn by the flood
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if ((dx != 0 || dz != 0) && Surface(c + new Vector3Int(dx, 0, dz), out float other)) top = Mathf.Max(top, other);
            return top > float.MinValue && !InsideNatural(c, top);
        }

        void Remesh(Vector3Int key)
        {
            var verts = new List<Vector3>();
            var tris = new List<int>();
            var uv = new List<Vector2>();
            var o = key * Region;
            for (int z = 0; z < Region; z++)
            for (int y = 0; y < Region; y++)
            for (int x = 0; x < Region; x++)
            {
                var c = o + new Vector3Int(x, y, z);
                float top;
                // one square per position at most: overlapping transparent water would show a grid
                if (wet.ContainsKey(c) ? !Surface(c, out top) : !Rim(c, out top)) continue;
                var p = Center(c);
                var info = new Vector2(World.NaturalWater(p.x, p.z, out float natural) ? natural : -1000f, 1);
                float h = top - o.y;
                int a = verts.Count;
                verts.Add(new Vector3(x, h, z)); verts.Add(new Vector3(x, h, z + 1));
                verts.Add(new Vector3(x + 1, h, z + 1)); verts.Add(new Vector3(x + 1, h, z));
                for (int k = 0; k < 4; k++) uv.Add(info);
                tris.Add(a); tris.Add(a + 1); tris.Add(a + 2);
                tris.Add(a); tris.Add(a + 2); tris.Add(a + 3);
            }
            if (regions.TryGetValue(key, out var old))
            {
                Destroy(old.GetComponent<MeshFilter>().sharedMesh);
                Destroy(old);
                regions.Remove(key);
            }
            if (tris.Count == 0) return;
            regions[key] = Spawn("dug water", o, verts, tris);
            regions[key].GetComponent<MeshFilter>().sharedMesh.SetUVs(0, uv);
        }
    }
}
