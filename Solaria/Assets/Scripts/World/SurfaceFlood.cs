using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;
using UnityEngine.Rendering;

namespace Solaria
{
    /// <summary>
    /// Water under the open sky, on 1 m columns: a "virtual pipes" simulation. Natural water is an endless
    /// reservoir at its own level. Water leaves it only through ground that was dug, then runs down the slopes,
    /// overflows, fills the hollows and ends up in a river or in the sea.
    /// </summary>
    public sealed class SurfaceFlood
    {
        public const int N = 16;                                   // side of a tile, in 1 m cells
        const int Cells = N * N;
        const int MaxTiles = 1200;
        public const float Dt = 1f / 30f;
        const float Gravity = 9.81f, Damping = .985f, MaxSpeed = 6f;
        public const float Wet = .025f;                            // thinner than this, there is no water to see

        sealed class Tile
        {
            public Vector2Int key;
            public Tile left, right, back, front;                  // -x, +x, -z, +z
            public readonly float[] bed = new float[Cells], original = new float[Cells], level = new float[Cells];
            public readonly float[] depth = new float[Cells], qx = new float[Cells], qz = new float[Cells];
            public readonly float[] surface = new float[Cells], scale = new float[Cells], drawn = new float[Cells];
            public readonly float[] checkedAt = new float[Cells];
            public readonly float[] pending = new float[Cells];   // water still welling up from under a roof
            public bool welling;
            public readonly bool[] natural = new bool[Cells];
            public bool dirty, changed, linked;                    // linked: dug ground that water may enter
            public bool holds, active, near;                       // has water; takes part in the flow; is read by it
            public GameObject go;
            public Mesh mesh;
        }

        readonly Dictionary<Vector2Int, Tile> tiles = new Dictionary<Vector2Int, Tile>();
        readonly List<Tile> list = new List<Tile>();
        readonly EditStore edits;
        readonly Transform parent;
        readonly Material material;
        float calm;                                                // seconds without any visible change
        float clock;

        public bool MeshesChanged { get; private set; }

        public SurfaceFlood(EditStore edits, Transform parent, Material material)
        {
            this.edits = edits;
            this.parent = parent;
            this.material = material;
        }

        // ------------------------------------------------------------------ the ground under the water
        /// <summary>Highest solid ground of a column: the original ground, or the bottom of what was dug from above.</summary>
        float Scan(int x, int z, float original)
        {
            if (!edits.columns.ContainsKey(new Vector2Int(x >> 4, z >> 4))) return original;
            var p = new Vector3(x + .5f, original - .25f, z + .5f);
            float previous = edits.Density(p);
            if (previous > 0) return original;
            while (p.y > World.BedrockY)
            {
                float above = p.y;
                p.y -= .5f;
                float d = edits.Density(p);
                if (d > 0) return Mathf.Lerp(above, p.y, previous / (previous - d));
                previous = d;
            }
            return p.y;
        }

        public float Bed(int x, int z)
        {
            if (tiles.TryGetValue(new Vector2Int(x >> 4, z >> 4), out var t)) return t.bed[(x & 15) + N * (z & 15)];
            return Scan(x, z, World.Height(x + .5f, z + .5f));
        }

        /// <summary>The water standing in a column, natural or flooded.</summary>
        public bool Column(int x, int z, out float surface, out float bed)
        {
            int i = (x & 15) + N * (z & 15);
            if (tiles.TryGetValue(new Vector2Int(x >> 4, z >> 4), out var t))
            {
                bed = t.bed[i];
                if (t.natural[i]) { surface = t.level[i]; return surface > bed; }
                surface = bed + t.depth[i];
                return t.depth[i] > Wet;
            }
            float original = World.Height(x + .5f, z + .5f);
            bed = Scan(x, z, original);
            return World.NaturalWater(x + .5f, z + .5f, out surface) && original < surface - .02f && surface > bed;
        }

        /// <summary>Is this column flooded (natural water aside)?</summary>
        public bool Flooded(int x, int z)
        {
            if (!tiles.TryGetValue(new Vector2Int(x >> 4, z >> 4), out var t)) return false;
            int i = (x & 15) + N * (z & 15);
            return !t.natural[i] && t.depth[i] > Wet;
        }

        // ------------------------------------------------------------------ tiles
        Tile Get(Vector2Int key)
        {
            if (tiles.TryGetValue(key, out var t)) return t;
            if (tiles.Count >= MaxTiles) return null;
            t = new Tile { key = key };
            for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = x + N * z, wx = key.x * N + x, wz = key.y * N + z;
                float original = World.Height(wx + .5f, wz + .5f);
                t.original[i] = original;
                t.bed[i] = Scan(wx, wz, original);
                t.natural[i] = World.NaturalWater(wx + .5f, wz + .5f, out t.level[i]) && original < t.level[i] - .02f;
                t.drawn[i] = float.NaN;
                t.checkedAt[i] = -1000;
            }
            tiles[key] = t;
            list.Add(t);
            if (tiles.TryGetValue(key + Vector2Int.left, out t.left)) t.left.right = t;
            if (tiles.TryGetValue(key + Vector2Int.right, out t.right)) t.right.left = t;
            if (tiles.TryGetValue(key + Vector2Int.down, out t.back)) t.back.front = t;
            if (tiles.TryGetValue(key + Vector2Int.up, out t.front)) t.front.back = t;
            Link(t);
            return t;
        }

        static void Link(Tile t)
        {
            t.linked = false;
            for (int i = 0; i < Cells; i++)
                if (t.bed[i] < t.original[i] - .25f) { t.linked = true; break; }
        }

        // ------------------------------------------------------------------ digging and refilling
        public void OnGroundChanged(Vector3 center, float radius)
        {
            int x0 = Mathf.FloorToInt(center.x - radius - 2), x1 = Mathf.FloorToInt(center.x + radius + 2);
            int z0 = Mathf.FloorToInt(center.z - radius - 2), z1 = Mathf.FloorToInt(center.z + radius + 2);
            for (int tz = (z0 - 1) >> 4; tz <= (z1 + 1) >> 4; tz++)
            for (int tx = (x0 - 1) >> 4; tx <= (x1 + 1) >> 4; tx++)
                Get(new Vector2Int(tx, tz));
            for (int z = z0; z <= z1; z++)
            for (int x = x0; x <= x1; x++)
            {
                if (!tiles.TryGetValue(new Vector2Int(x >> 4, z >> 4), out var t)) continue;
                int i = (x & 15) + N * (z & 15);
                float old = t.bed[i], next = Scan(x, z, t.original[i]);
                if (Mathf.Abs(next - old) < .001f) continue;
                t.bed[i] = next;
                // refilled ground pushes its water up; filled back completely, the water is gone
                if (next > old)
                {
                    t.depth[i] = next > t.original[i] - .1f ? 0 : Mathf.Max(0, old + t.depth[i] - next);
                    t.pending[i] = 0;
                }
                t.drawn[i] = float.NaN;
                t.checkedAt[i] = -1000;
                t.dirty = true;
                Link(t);
            }
            calm = 0;
        }

        /// <summary>A roof was dug away above flooded voids: their water now stands in the open.</summary>
        public void Raise(int x, int z, float level)
        {
            var t = Get(new Vector2Int(x >> 4, z >> 4));
            if (t == null) return;
            int i = (x & 15) + N * (z & 15);
            if (t.natural[i]) return;
            t.depth[i] = Mathf.Max(t.depth[i], level - t.bed[i]);
            t.holds |= t.depth[i] > 0;
            calm = 0;
        }

        static readonly Vector2Int[] Sides = { Vector2Int.left, Vector2Int.right, Vector2Int.down, Vector2Int.up };

        /// <summary>
        /// Water came through a tunnel into the bottom of a shaft: it wells up, once, in the whole dug basin
        /// around, as high as where it comes from.
        /// </summary>
        public void Pour(int x, int z, float level)
        {
            if (!Short(new Vector2Int(x, z), level)) return;
            var seen = new HashSet<Vector2Int> { new Vector2Int(x, z) };
            var open = new Queue<Vector2Int>(seen);
            while (open.Count > 0 && seen.Count < 20000)
            {
                var c = open.Dequeue();
                var t = Get(new Vector2Int(c.x >> 4, c.y >> 4));
                if (t == null) break;
                int i = (c.x & 15) + N * (c.y & 15);
                t.pending[i] = Mathf.Max(t.pending[i], level - t.bed[i] - t.depth[i]);
                t.welling = true;
                foreach (var side in Sides)
                {
                    var n = c + side;
                    if (!seen.Contains(n) && Short(n, level)) { seen.Add(n); open.Enqueue(n); }
                }
            }
            calm = 0;
        }

        // a dug column that holds less than it should at this level
        bool Short(Vector2Int c, float level)
        {
            var t = Get(new Vector2Int(c.x >> 4, c.y >> 4));
            if (t == null) return false;
            int i = (c.x & 15) + N * (c.y & 15);
            return !t.natural[i] && t.bed[i] < t.original[i] - .25f && t.pending[i] <= 0 && level - t.bed[i] - t.depth[i] > .25f;
        }

        // ------------------------------------------------------------------ the flow
        public void Update(float elapsed)
        {
            clock = Mathf.Min(clock + elapsed, Dt * 2);            // never more than two steps in one frame
            while (clock >= Dt)
            {
                clock -= Dt;
                if (calm < 3f) Step();
            }
        }

        static bool Live(Tile t) => t != null && (t.linked || t.holds);
        static bool Active(Tile t) => t != null && t.active;

        static void Well(Tile t)
        {
            if (!t.welling) return;
            t.welling = false;
            for (int i = 0; i < Cells; i++)
            {
                if (t.pending[i] <= 0) continue;
                float rise = Mathf.Min(t.pending[i], 2f * Dt);
                t.pending[i] -= rise;
                t.depth[i] += rise;
                t.holds = true;
                t.welling |= t.pending[i] > 0;
                t.changed = true;
            }
        }

        public void Step()
        {
            // water that reaches the edge of a tile needs the next one
            for (int n = 0, count = list.Count; n < count; n++)
            {
                var t = list[n];
                for (int k = 0; k < N; k++)
                {
                    if (t.left == null && t.depth[N * k] > 0) Get(t.key + Vector2Int.left);
                    if (t.right == null && t.depth[N - 1 + N * k] > 0) Get(t.key + Vector2Int.right);
                    if (t.back == null && t.depth[k] > 0) Get(t.key + Vector2Int.down);
                    if (t.front == null && t.depth[k + N * (N - 1)] > 0) Get(t.key + Vector2Int.up);
                }
            }
            bool welling = false;
            foreach (var t in list) { Well(t); welling |= t.welling; }
            // only the tiles with water, or that can receive some, and their neighbors: the rest stays asleep
            foreach (var t in list) t.active = Live(t) || Live(t.left) || Live(t.right) || Live(t.back) || Live(t.front);
            foreach (var t in list)
            {
                t.near = t.active || Active(t.left) || Active(t.right) || Active(t.back) || Active(t.front);
                if (!t.near) continue;
                for (int i = 0; i < Cells; i++)
                    t.surface[i] = t.natural[i] ? t.level[i] : t.bed[i] + t.depth[i];
            }

            foreach (var t in list)
            {
                if (!t.active)
                {
                    Array.Clear(t.qx, 0, Cells);
                    Array.Clear(t.qz, 0, Cells);
                    continue;
                }
                for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = x + N * z;
                    if (x < N - 1) Pipe(t, i, t, i + 1, ref t.qx[i]);
                    else if (t.right != null) Pipe(t, i, t.right, i - (N - 1), ref t.qx[i]);
                    if (z < N - 1) Pipe(t, i, t, i + N, ref t.qz[i]);
                    else if (t.front != null) Pipe(t, i, t.front, x, ref t.qz[i]);
                }
            }

            // a column cannot give more than it holds
            foreach (var t in list)
                for (int z = 0; z < N && t.near; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = x + N * z;
                    t.scale[i] = 1;
                    if (t.natural[i]) continue;
                    float qLeft = x > 0 ? t.qx[i - 1] : t.left != null ? t.left.qx[i + N - 1] : 0;
                    float qBack = z > 0 ? t.qz[i - N] : t.back != null ? t.back.qz[x + N * (N - 1)] : 0;
                    float leaving = Mathf.Max(t.qx[i], 0) + Mathf.Max(-qLeft, 0) + Mathf.Max(t.qz[i], 0) + Mathf.Max(-qBack, 0);
                    if (leaving * Dt > t.depth[i]) t.scale[i] = t.depth[i] / (leaving * Dt);
                }
            foreach (var t in list)
                for (int z = 0; z < N && t.active; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = x + N * z;
                    if (t.qx[i] > 0) t.qx[i] *= t.scale[i];
                    else if (t.qx[i] < 0) t.qx[i] *= x < N - 1 ? t.scale[i + 1] : t.right != null ? t.right.scale[i - (N - 1)] : 0;
                    if (t.qz[i] > 0) t.qz[i] *= t.scale[i];
                    else if (t.qz[i] < 0) t.qz[i] *= z < N - 1 ? t.scale[i + N] : t.front != null ? t.front.scale[x] : 0;
                }

            float largest = 0;
            foreach (var t in list)
            {
                if (!t.active) continue;
                t.holds = false;
                for (int z = 0; z < N; z++)
                for (int x = 0; x < N; x++)
                {
                    int i = x + N * z;
                    if (t.natural[i]) continue;
                    float qLeft = x > 0 ? t.qx[i - 1] : t.left != null ? t.left.qx[i + N - 1] : 0;
                    float qBack = z > 0 ? t.qz[i - N] : t.back != null ? t.back.qz[x + N * (N - 1)] : 0;
                    float gain = (qLeft - t.qx[i] + qBack - t.qz[i]) * Dt;
                    float before = t.depth[i], after = Mathf.Max(0, before + gain);
                    // films that nothing feeds soak into the ground
                    if (after < Wet * 1.5f && gain <= 0) after = Mathf.Max(0, after - .02f * Dt);
                    if (after < .0005f && gain <= 0) after = 0;
                    t.depth[i] = after;
                    t.holds |= after > 0;
                    largest = Mathf.Max(largest, Mathf.Abs(after - before));
                    bool wet = after > Wet, was = !float.IsNaN(t.drawn[i]);
                    if (wet != was || (wet && Mathf.Abs(t.bed[i] + after - t.drawn[i]) > .02f)) t.changed = true;
                }
                if (!t.changed) continue;
                t.changed = false;
                t.dirty = true;
            }
            calm = largest < .0004f && !welling ? calm + Dt : 0;
        }

        // flux through the face between two columns, positive from a to b (m³/s through 1 m)
        static void Pipe(Tile a, int i, Tile b, int j, ref float q)
        {
            bool na = a.natural[i], nb = b.natural[j];
            if (na && nb) { q = 0; return; }
            float difference = a.surface[i] - b.surface[j];
            float over = (difference > 0 ? a.surface[i] : b.surface[j]) - Mathf.Max(a.bed[i], b.bed[j]);   // water above the sill
            if (over <= 0) { q = 0; return; }
            // natural water only escapes through ground that was dug (puddles along the shores are not fed), so
            // that refilling a breach really stops the flood
            if (difference > 0 && na && b.bed[j] > b.original[j] - .25f) { q = 0; return; }
            if (difference < 0 && nb && a.bed[i] > a.original[i] - .25f) { q = 0; return; }
            // leaving the reservoir, even a shallow edge feeds a lively stream: the whole body of water is behind it
            float section = Mathf.Clamp(over, (difference > 0 ? na : nb) ? .35f : 0, 2f), most = section * MaxSpeed;
            q = Mathf.Clamp(q * Damping + Dt * Gravity * section * difference, -most, most);
        }

        // ------------------------------------------------------------------ drawing
        static bool Neighbor(Tile t, int x, int z, out Tile at, out int i)
        {
            at = t;
            if (x < 0) { at = at.left; x += N; } else if (x >= N) { at = at.right; x -= N; }
            if (at != null) { if (z < 0) { at = at.back; z += N; } else if (z >= N) { at = at.front; z -= N; } }
            i = x + N * z;
            return at != null;
        }

        static readonly float[] cornerHeight = new float[(N + 1) * (N + 1)];
        static readonly float[] cornerDepth = new float[(N + 1) * (N + 1)];
        static readonly float[] cornerFoam = new float[(N + 1) * (N + 1)];
        static readonly int[] cornerIndex = new int[(N + 1) * (N + 1)];

        // height of the water at a corner of the grid, from the columns around it (NaN: all dry)
        static void Corner(Tile t, int cx, int cz, out float height, out float depth, out float foam)
        {
            float sum = 0, low = float.MaxValue, high = float.MinValue, lip = float.MinValue, deep = 0, speed = 0, reservoir = float.MinValue;
            int count = 0;
            for (int dz = -1; dz <= 0; dz++)
            for (int dx = -1; dx <= 0; dx++)
            {
                if (!Neighbor(t, cx + dx, cz + dz, out var at, out int i)) continue;
                if (at.natural[i]) { reservoir = Mathf.Max(reservoir, at.level[i]); continue; }
                if (at.depth[i] <= Wet) continue;
                float surface = at.bed[i] + at.depth[i];
                sum += surface;
                low = Mathf.Min(low, surface);
                high = Mathf.Max(high, surface);
                lip = Mathf.Max(lip, at.bed[i]);
                deep += at.depth[i];
                speed += (Mathf.Abs(at.qx[i]) + Mathf.Abs(at.qz[i])) / Mathf.Max(at.depth[i], .12f);
                count++;
            }
            if (count == 0) { height = float.NaN; depth = foam = 0; return; }
            // next to the reservoir the sheet meets it exactly; over a drop it bends down from the lip
            height = reservoir > float.MinValue ? reservoir : Mathf.Max(sum / count, lip + .02f);
            depth = deep / count;
            // 1 = falling water, drawn with streaks
            float drop = (reservoir > float.MinValue ? reservoir : high) - low;
            foam = drop > 1.2f ? 1f : Mathf.Clamp((speed / count - 2f) / 6f + (high - low - .4f) * .3f, 0, .8f);
        }

        readonly HashSet<Tile> outdated = new HashSet<Tile>();

        public void Remesh()
        {
            foreach (var t in list)
            {
                if (!t.dirty) continue;
                t.dirty = false;
                // the corners along the edges belong to the neighbors too
                outdated.Add(t);
                if (t.left != null) outdated.Add(t.left);
                if (t.right != null) outdated.Add(t.right);
                if (t.back != null) outdated.Add(t.back);
                if (t.front != null) outdated.Add(t.front);
            }
            MeshesChanged = outdated.Count > 0;
            foreach (var t in outdated) Build(t);
            outdated.Clear();
        }

        /// <summary>Calls back for every flooded column (natural water aside).</summary>
        public void ForEachWet(Action<int, int> column)
        {
            foreach (var t in list)
                for (int i = 0; i < Cells && t.holds; i++)
                    if (!t.natural[i] && t.depth[i] > Wet) column(t.key.x * N + i % N, t.key.y * N + i / N);
        }

        /// <summary>Calls back (x, z, floor, surface) for the columns whose water rose since the last call.</summary>
        public void ForEachRisen(Action<int, int, float, float> column)
        {
            foreach (var t in list)
                for (int i = 0; i < Cells && t.holds; i++)
                {
                    if (t.natural[i] || t.depth[i] <= Wet) continue;
                    float surface = t.bed[i] + t.depth[i];
                    if (surface < t.checkedAt[i] + .25f) continue;
                    t.checkedAt[i] = surface;
                    column(t.key.x * N + i % N, t.key.y * N + i / N, t.bed[i], surface);
                }
        }

        static readonly List<Vector3> verts = new List<Vector3>();
        static readonly List<Vector2> uvs = new List<Vector2>();
        static readonly List<int> tris = new List<int>();

        void Build(Tile t)
        {
            verts.Clear();
            uvs.Clear();
            tris.Clear();
            for (int k = 0; k < cornerIndex.Length; k++)
            {
                Corner(t, k % (N + 1), k / (N + 1), out cornerHeight[k], out cornerDepth[k], out cornerFoam[k]);
                cornerIndex[k] = -1;
            }
            for (int z = 0; z < N; z++)
            for (int x = 0; x < N; x++)
            {
                int i = x + N * z;
                bool wet = !t.natural[i] && t.depth[i] > Wet;
                t.drawn[i] = wet ? t.bed[i] + t.depth[i] : float.NaN;
                if (t.natural[i]) continue;                        // the natural water mesh draws there

                int a = x + (N + 1) * z, b = a + N + 1, c = b + 1, d = a + 1;
                float fallback = float.MinValue, under = 0;
                if (!float.IsNaN(cornerHeight[a])) fallback = Mathf.Max(fallback, cornerHeight[a]);
                if (!float.IsNaN(cornerHeight[b])) fallback = Mathf.Max(fallback, cornerHeight[b]);
                if (!float.IsNaN(cornerHeight[c])) fallback = Mathf.Max(fallback, cornerHeight[c]);
                if (!float.IsNaN(cornerHeight[d])) fallback = Mathf.Max(fallback, cornerHeight[d]);
                if (!wet)
                {
                    // dry ground standing above the water next to it: the sheet goes on into it and the ground
                    // cuts it, so that the shore follows the shape of the ground and not the grid
                    if (fallback == float.MinValue || t.bed[i] <= fallback) continue;
                    under = .02f;
                }
                Vertex(a, x, z, fallback, under);
                Vertex(b, x, z + 1, fallback, under);
                Vertex(c, x + 1, z + 1, fallback, under);
                Vertex(d, x + 1, z, fallback, under);
                tris.Add(cornerIndex[a]); tris.Add(cornerIndex[b]); tris.Add(cornerIndex[c]);
                tris.Add(cornerIndex[a]); tris.Add(cornerIndex[c]); tris.Add(cornerIndex[d]);
            }
            if (tris.Count == 0)
            {
                if (t.go != null) t.go.SetActive(false);
                return;
            }
            if (t.go == null)
            {
                t.mesh = new Mesh();
                t.go = new GameObject("flood") { layer = Layers.Water };
                t.go.transform.SetParent(parent, false);
                t.go.transform.position = new Vector3(t.key.x * N, 0, t.key.y * N);
                t.go.AddComponent<MeshFilter>().sharedMesh = t.mesh;
                var r = t.go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.Off;
            }
            t.go.SetActive(true);
            t.mesh.Clear();
            t.mesh.SetVertices(verts);
            t.mesh.SetUVs(0, uvs);                                 // x = depth, y = 2 + foam (see the water shader)
            t.mesh.SetTriangles(tris, 0);
        }

        static void Vertex(int k, int x, int z, float fallback, float depth)
        {
            if (cornerIndex[k] >= 0) return;
            cornerIndex[k] = verts.Count;
            bool dry = float.IsNaN(cornerHeight[k]);
            verts.Add(new Vector3(x, dry ? fallback : cornerHeight[k], z));
            uvs.Add(new Vector2(dry ? depth : cornerDepth[k], 2f + (dry ? 0 : cornerFoam[k] * .99f)));
        }

        public string Stats()
        {
            int wet = 0;
            float volume = 0;
            foreach (var t in list)
                for (int i = 0; i < Cells; i++)
                    if (!t.natural[i] && t.depth[i] > Wet) { wet++; volume += t.depth[i]; }
            var watch = System.Diagnostics.Stopwatch.StartNew();
            float still = calm;
            for (int n = 0; n < 10; n++) Step();
            calm = still;
            return $"flood: {list.Count} tiles, {wet} wet columns, {volume:0} m³, step {watch.Elapsed.TotalMilliseconds / 10:0.00} ms, calm {calm:0.0} s";
        }

        // ------------------------------------------------------------------ saved games
        public void Save(string path)
        {
            using var file = File.Create(path + ".tmp");
            using (var zip = new DeflateStream(file, System.IO.Compression.CompressionLevel.Fastest))
            using (var w = new BinaryWriter(zip))
            {
                w.Write(1);
                var wet = list.FindAll(t => t.holds);
                w.Write(wet.Count);
                foreach (var t in wet)
                {
                    w.Write(t.key.x); w.Write(t.key.y);
                    foreach (float d in t.depth) w.Write(d);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(path + ".tmp", path);
        }

        bool Load(string path)
        {
            if (!File.Exists(path)) return false;
            try
            {
                using var file = File.OpenRead(path);
                using var zip = new DeflateStream(file, CompressionMode.Decompress);
                using var r = new BinaryReader(zip);
                if (r.ReadInt32() != 1) return false;
                for (int n = r.ReadInt32(); n > 0; n--)
                {
                    var t = Get(new Vector2Int(r.ReadInt32(), r.ReadInt32()));
                    for (int i = 0; i < Cells; i++)
                    {
                        float d = r.ReadSingle();
                        if (t == null) continue;
                        t.depth[i] = d;
                        t.holds |= d > 0;
                    }
                }
                return true;
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                return false;
            }
        }

        /// <summary>After a game is loaded: brings back the water, or lets it run if none was saved.</summary>
        public void Restore(string path)
        {
            foreach (var column in edits.columns.Keys) Get(column);
            if (!Load(path))
            {
                // a save from an older version: give the water a minute to find its way, within two real seconds
                float end = Time.realtimeSinceStartup + 2f;
                for (int n = 0; n < 1800 && calm < 3f && Time.realtimeSinceStartup < end; n++) Step();
            }
            foreach (var t in list) t.dirty = true;
            Remesh();
        }
    }
}
