using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Solaria
{
    /// <summary>
    /// Affiche le sol : blocs lissés (creusables) autour du joueur et partout où l'on a creusé,
    /// relief simplifié au loin (arbre quaternaire de tuiles).
    /// </summary>
    public sealed class TerrainSystem : MonoBehaviour
    {
        const float Col = EditStore.ChunkSize;              // 16 m
        const float EditedViewDistance = 220f;
        const float TileColliderDistance = 140f;

        public EditStore Edits { get; } = new EditStore();
        public float voxelRadius = 48f;
        public float lodFactor = 1.3f;
        public int tileQuads = 32;
        public Material material;
        public event Action<Vector3, float, bool> Changed;

        sealed class Chunk { public GameObject go; public Mesh mesh; public MeshCollider collider; }
        sealed class Column
        {
            public GameObject root;
            public readonly Dictionary<int, Chunk> chunks = new Dictionary<int, Chunk>();
        }

        readonly Dictionary<Vector2Int, Column> columns = new Dictionary<Vector2Int, Column>();
        readonly Dictionary<Vector3Int, GameObject> tiles = new Dictionary<Vector3Int, GameObject>();
        readonly HashSet<Vector2Int> wantColumns = new HashSet<Vector2Int>();
        readonly HashSet<Vector3Int> wantTiles = new HashSet<Vector3Int>();
        readonly HashSet<Vector3Int> mustSplit = new HashSet<Vector3Int>();
        readonly Queue<Vector2Int> pendingColumns = new Queue<Vector2Int>();
        readonly Queue<Vector3Int> pendingTiles = new Queue<Vector3Int>();
        readonly HashSet<Vector3Int> dirty = new HashSet<Vector3Int>();
        Vector3 focus, planned = new Vector3(1e9f, 0, 1e9f);
        bool replan = true, swapPending;

        public bool Busy => pendingColumns.Count > 0 || pendingTiles.Count > 0;

        public void Invalidate()
        {
            replan = true;
        }

        public void Rebuild()                               // après un changement de réglages
        {
            foreach (var c in columns.Values) Destroy(c);
            foreach (var t in tiles.Values) DestroyTile(t);
            columns.Clear();
            tiles.Clear();
            replan = true;
        }

        public bool IsReady(Vector3 p) =>
            p.x < 0 || p.z < 0 || p.x >= World.Size || p.z >= World.Size ||       // au large : que de l'eau
            columns.TryGetValue(ColumnOf(p), out var c) && c.root.activeSelf;

        static Vector2Int ColumnOf(Vector3 p) => new Vector2Int(Mathf.FloorToInt(p.x / Col), Mathf.FloorToInt(p.z / Col));

        public void SetFocus(Vector3 p) => focus = p;

        void LateUpdate() => Step(4f);

        /// <summary>Avance la construction pendant au plus budgetMs millisecondes.</summary>
        public void Step(float budgetMs)
        {
            float dx = focus.x - planned.x, dz = focus.z - planned.z;
            if (replan || dx * dx + dz * dz > 36f) Plan();

            double end = Time.realtimeSinceStartupAsDouble + budgetMs / 1000.0;
            while (pendingColumns.Count > 0)
            {
                var key = pendingColumns.Dequeue();
                if (wantColumns.Contains(key) && !columns.ContainsKey(key)) BuildColumn(key);
                if (Time.realtimeSinceStartupAsDouble > end) return;
            }
            while (pendingTiles.Count > 0)
            {
                var key = pendingTiles.Dequeue();
                if (wantTiles.Contains(key) && !tiles.ContainsKey(key)) tiles[key] = BuildTile(key);
                if (Time.realtimeSinceStartupAsDouble > end) return;
            }
            if (swapPending) Swap();
        }

        // ------------------------------------------------------------------ choix de ce qu'il faut afficher
        void Plan()
        {
            replan = false;
            planned = focus;
            wantColumns.Clear();
            wantTiles.Clear();
            mustSplit.Clear();

            int r = Mathf.CeilToInt(voxelRadius / Col);
            var here = ColumnOf(focus);
            for (int z = -r; z <= r; z++)
            for (int x = -r; x <= r; x++)
            {
                var key = here + new Vector2Int(x, z);
                if (DistanceToRect(key.x * Col, key.y * Col, Col) <= voxelRadius) AddColumn(key);
            }
            foreach (var key in Edits.columns.Keys)
                if (DistanceToRect(key.x * Col, key.y * Col, Col) <= EditedViewDistance) AddColumn(key);

            Visit(0, 0, 256);

            var order = new List<Vector2Int>(wantColumns);
            order.Sort((a, b) => DistanceToRect(a.x * Col, a.y * Col, Col).CompareTo(DistanceToRect(b.x * Col, b.y * Col, Col)));
            pendingColumns.Clear();
            foreach (var k in order) if (!columns.ContainsKey(k)) pendingColumns.Enqueue(k);
            pendingTiles.Clear();
            foreach (var k in wantTiles) if (!tiles.ContainsKey(k)) pendingTiles.Enqueue(k);
            swapPending = true;
        }

        void AddColumn(Vector2Int key)
        {
            if (key.x < 0 || key.y < 0 || key.x >= 256 || key.y >= 256) return;
            wantColumns.Add(key);
            for (int s = 2; s <= 256; s *= 2)
                mustSplit.Add(new Vector3Int(key.x / s * s, key.y / s * s, s));
        }

        float DistanceToRect(float x, float z, float size)
        {
            float dx = Mathf.Max(x - focus.x, 0, focus.x - (x + size));
            float dz = Mathf.Max(z - focus.z, 0, focus.z - (z + size));
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        // x, z, size en colonnes de 16 m
        void Visit(int x, int z, int size)
        {
            var key = new Vector3Int(x, z, size);
            if (size > 1 && (mustSplit.Contains(key) || DistanceToRect(x * Col, z * Col, size * Col) < size * Col * lodFactor))
            {
                int h = size / 2;
                Visit(x, z, h); Visit(x + h, z, h); Visit(x, z + h, h); Visit(x + h, z + h, h);
            }
            else if (size > 1 || !wantColumns.Contains(new Vector2Int(x, z)))
                wantTiles.Add(key);
        }

        void Swap()
        {
            swapPending = false;
            var goneC = new List<Vector2Int>();
            foreach (var kv in columns)
                if (wantColumns.Contains(kv.Key)) { if (!kv.Value.root.activeSelf) kv.Value.root.SetActive(true); }
                else goneC.Add(kv.Key);
            foreach (var k in goneC) { Destroy(columns[k]); columns.Remove(k); }

            var goneT = new List<Vector3Int>();
            foreach (var kv in tiles)
                if (wantTiles.Contains(kv.Key))
                {
                    if (!kv.Value.activeSelf) kv.Value.SetActive(true);
                    // les tuiles proches servent aussi de sol physique
                    if (kv.Key.z == 1 && !kv.Value.TryGetComponent<MeshCollider>(out _) &&
                        DistanceToRect(kv.Key.x * Col, kv.Key.y * Col, Col) < TileColliderDistance)
                        kv.Value.AddComponent<MeshCollider>().sharedMesh = kv.Value.GetComponent<MeshFilter>().sharedMesh;
                }
                else goneT.Add(kv.Key);
            foreach (var k in goneT) { DestroyTile(tiles[k]); tiles.Remove(k); }
        }

        void Destroy(Column c)
        {
            foreach (var ch in c.chunks.Values) Destroy(ch.mesh);
            Destroy(c.root);
        }

        static void DestroyTile(GameObject go)
        {
            Destroy(go.GetComponent<MeshFilter>().sharedMesh);
            Destroy(go);
        }

        // ------------------------------------------------------------------ blocs creusables
        void BuildColumn(Vector2Int key)
        {
            var column = new Column { root = new GameObject($"col {key.x},{key.y}") };
            column.root.transform.SetParent(transform, false);
            column.root.SetActive(false);
            columns[key] = column;

            float min = float.MaxValue, max = float.MinValue;
            for (float z = -1; z <= Col + 1; z += 1f)
            for (float x = -1; x <= Col + 1; x += 1f)
            {
                float h = World.Height(key.x * Col + x, key.y * Col + z);
                min = Mathf.Min(min, h);
                max = Mathf.Max(max, h);
            }
            var levels = new SortedSet<int>();
            for (int y = Mathf.FloorToInt((min - 1.5f) / Col); y <= Mathf.FloorToInt((max + 1.5f) / Col); y++) levels.Add(y);
            for (int dz = -1; dz <= 1; dz++)
            for (int dx = -1; dx <= 1; dx++)
                if (Edits.columns.TryGetValue(key + new Vector2Int(dx, dz), out var set))
                    foreach (int y in set) { levels.Add(y - 1); levels.Add(y); levels.Add(y + 1); }

            var list = new List<Vector3Int>();
            foreach (int y in levels) list.Add(new Vector3Int(key.x, y, key.y));
            Mesh(column, list);
        }

        void Mesh(Column column, List<Vector3Int> list)
        {
            int n = list.Count;
            var jobs = new SurfaceNetsJob[n];
            var handles = new NativeArray<JobHandle>(n, Allocator.Temp);
            const int S = SurfaceNetsJob.S;
            for (int i = 0; i < n; i++)
            {
                var job = new SurfaceNetsJob
                {
                    density = new NativeArray<float>(S * S * S, Allocator.TempJob, NativeArrayOptions.UninitializedMemory),
                    refilled = new NativeArray<byte>(S * S * S, Allocator.TempJob),
                    voxel = EditStore.Voxel,
                    vertices = new NativeList<float3>(2048, Allocator.TempJob),
                    normals = new NativeList<float3>(2048, Allocator.TempJob),
                    colors = new NativeList<float4>(2048, Allocator.TempJob),
                    indices = new NativeList<int>(8192, Allocator.TempJob),
                };
                Fill(list[i], job.density, job.refilled);
                jobs[i] = job;
                handles[i] = job.Schedule();
            }
            JobHandle.CompleteAll(handles);
            for (int i = 0; i < n; i++)
            {
                var job = jobs[i];
                Apply(column, list[i], job);
                job.density.Dispose(); job.refilled.Dispose();
                job.vertices.Dispose(); job.normals.Dispose(); job.colors.Dispose(); job.indices.Dispose();
            }
        }

        readonly float[] heightCache = new float[SurfaceNetsJob.S * SurfaceNetsJob.S];

        void Fill(Vector3Int c, NativeArray<float> density, NativeArray<byte> refilled)
        {
            const int S = SurfaceNetsJob.S, N = EditChunk.N;
            int bx = c.x * N - 1, by = c.y * N - 1, bz = c.z * N - 1;
            for (int k = 0; k < S; k++)
            for (int i = 0; i < S; i++)
                heightCache[i + S * k] = World.Height((bx + i) * EditStore.Voxel, (bz + k) * EditStore.Voxel);
            for (int k = 0; k < S; k++)
            for (int j = 0; j < S; j++)
            {
                float y = (by + j) * EditStore.Voxel;
                int row = S * (j + S * k);
                for (int i = 0; i < S; i++)
                    density[row + i] = EditStore.BaseDensity(heightCache[i + S * k], y);
            }
            // par-dessus : les blocs modifiés qui recoupent cette zone
            for (int dz = -1; dz <= 1; dz++)
            for (int dy = -1; dy <= 1; dy++)
            for (int dx = -1; dx <= 1; dx++)
            {
                var key = c + new Vector3Int(dx, dy, dz);
                if (!Edits.chunks.TryGetValue(key, out var chunk)) continue;
                int ox = key.x * N - bx, oy = key.y * N - by, oz = key.z * N - bz;
                for (int k = Mathf.Max(0, oz); k < Mathf.Min(S, oz + N); k++)
                for (int j = Mathf.Max(0, oy); j < Mathf.Min(S, oy + N); j++)
                for (int i = Mathf.Max(0, ox); i < Mathf.Min(S, ox + N); i++)
                {
                    int src = EditChunk.Index(i - ox, j - oy, k - oz), dst = i + S * (j + S * k);
                    density[dst] = chunk.density[src] / 127f;
                    refilled[dst] = chunk.refilled[src];
                }
            }
        }

        void Apply(Column column, Vector3Int key, SurfaceNetsJob job)
        {
            column.chunks.TryGetValue(key.y, out var chunk);
            if (job.indices.Length == 0)
            {
                if (chunk != null)
                {
                    Destroy(chunk.mesh);
                    Destroy(chunk.go);
                    column.chunks.Remove(key.y);
                }
                return;
            }
            if (chunk == null)
            {
                chunk = new Chunk { go = new GameObject("bloc " + key.y), mesh = new Mesh() };
                chunk.go.transform.SetParent(column.root.transform, false);
                chunk.go.transform.position = (Vector3)key * Col;
                chunk.go.layer = Layers.Terrain;
                chunk.go.AddComponent<MeshFilter>().sharedMesh = chunk.mesh;
                var r = chunk.go.AddComponent<MeshRenderer>();
                r.sharedMaterial = material;
                r.shadowCastingMode = ShadowCastingMode.TwoSided;
                chunk.collider = chunk.go.AddComponent<MeshCollider>();
                column.chunks[key.y] = chunk;
            }
            var mesh = chunk.mesh;
            chunk.collider.sharedMesh = null;
            mesh.Clear();
            mesh.indexFormat = job.vertices.Length > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(job.vertices.AsArray().Reinterpret<Vector3>());
            mesh.SetNormals(job.normals.AsArray().Reinterpret<Vector3>());
            mesh.SetColors(job.colors.AsArray().Reinterpret<Color>());
            mesh.SetIndices(job.indices.AsArray(), MeshTopology.Triangles, 0);
            chunk.collider.sharedMesh = mesh;
        }

        // ------------------------------------------------------------------ relief lointain
        GameObject BuildTile(Vector3Int key)
        {
            float size = key.z * Col, step = size / tileQuads;
            var origin = new Vector3(key.x * Col, 0, key.y * Col);
            int q = tileQuads, n = q + 1;
            var h = new float[(n + 2) * (n + 2)];
            for (int j = 0; j < n + 2; j++)
            for (int i = 0; i < n + 2; i++)
                h[i + (n + 2) * j] = World.Height(origin.x + (i - 1) * step, origin.z + (j - 1) * step);

            var verts = new List<Vector3>(n * n + 4 * n);
            var normals = new List<Vector3>(n * n + 4 * n);
            var tris = new List<int>(q * q * 6 + q * 48);
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int k = i + 1 + (n + 2) * (j + 1);
                verts.Add(new Vector3(i * step, h[k], j * step));
                normals.Add(new Vector3(h[k - 1] - h[k + 1], 2 * step, h[k - (n + 2)] - h[k + (n + 2)]).normalized);
            }
            for (int j = 0; j < q; j++)
            for (int i = 0; i < q; i++)
            {
                int a = i + n * j;
                tris.Add(a); tris.Add(a + n); tris.Add(a + n + 1);
                tris.Add(a); tris.Add(a + n + 1); tris.Add(a + 1);
            }
            // jupe : cache les jours entre tuiles de finesses différentes
            float drop = Mathf.Max(1.2f, step * 2f);
            for (int side = 0; side < 4; side++)
            {
                int start = verts.Count;
                for (int i = 0; i < n; i++)
                {
                    int src = side == 0 ? i : side == 1 ? i + n * q : side == 2 ? n * i : q + n * i;
                    verts.Add(verts[src] + Vector3.down * drop);
                    normals.Add(normals[src]);
                    if (i == 0) continue;
                    int p = side == 0 ? i - 1 : side == 1 ? i - 1 + n * q : side == 2 ? n * (i - 1) : q + n * (i - 1);
                    int a = start + i - 1, b = start + i;
                    tris.Add(p); tris.Add(src); tris.Add(b); tris.Add(p); tris.Add(b); tris.Add(a);
                    tris.Add(p); tris.Add(b); tris.Add(src); tris.Add(p); tris.Add(a); tris.Add(b);
                }
            }
            var mesh = new Mesh();
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetColors(new Color[verts.Count]);
            mesh.SetTriangles(tris, 0);
            var go = new GameObject($"tuile {key.z}") { layer = Layers.Terrain };
            go.SetActive(false);
            go.transform.SetParent(transform, false);
            go.transform.position = origin;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = key.z <= 4 ? ShadowCastingMode.On : ShadowCastingMode.Off;
            return go;
        }

        // ------------------------------------------------------------------ creuser et reboucher
        public DigResult Brush(Vector3 center, float radius, bool add, float budget = float.MaxValue)
        {
            dirty.Clear();
            var result = Edits.Brush(center, radius, add, dirty, budget);
            if (dirty.Count == 0) return result;

            var perColumn = new Dictionary<Vector2Int, List<Vector3Int>>();
            foreach (var c in dirty)
            {
                var key = new Vector2Int(c.x, c.z);
                if (!columns.ContainsKey(key)) { replan = true; continue; }
                if (!perColumn.TryGetValue(key, out var list)) perColumn[key] = list = new List<Vector3Int>();
                list.Add(c);
            }
            foreach (var kv in perColumn) Mesh(columns[kv.Key], kv.Value);
            Changed?.Invoke(center, radius, add);
            return result;
        }
    }
}
