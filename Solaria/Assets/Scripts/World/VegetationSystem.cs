using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace Solaria
{
    /// <summary>Identifie une plante touchée par un outil.</summary>
    public sealed class PlantRef : MonoBehaviour
    {
        public Vector2Int cell;
        public int index;
        public Plant plant;
    }

    /// <summary>Forêts, rochers et herbes : répartition déterministe par case de 32 m, dessin par instances.</summary>
    public sealed class VegetationSystem : MonoBehaviour
    {
        const float CellSize = 32f;
        public float treeDistance = 650f, detailDistance = 45f, lod0 = 42f, lod1 = 150f, density = 1f;
        public Material solid, foliage;
        public TerrainSystem terrain;
        public readonly HashSet<long> removed = new HashSet<long>();
        public readonly List<Vector3> clearings = new List<Vector3>();       // x, z, rayon : sous les constructions

        struct Item { public Plant plant; public int index; public Vector3 position; public float scale; public Matrix4x4 matrix; }
        sealed class Cell { public readonly List<Item> items = new List<Item>(); public Bounds bounds; }

        readonly Dictionary<Vector2Int, Cell> big = new Dictionary<Vector2Int, Cell>();
        readonly Dictionary<Vector2Int, Cell> small = new Dictionary<Vector2Int, Cell>();
        Mesh[][] meshes;

        sealed class Batch { public Matrix4x4[] m = new Matrix4x4[64]; public int count; public void Add(in Matrix4x4 x) { if (count == m.Length) System.Array.Resize(ref m, count * 2); m[count++] = x; } }
        Batch[,] batches;
        readonly Plane[] planes = new Plane[6];
        Vector3 lastPos = Vector3.one * 1e9f, lastDir;
        bool stale = true;

        readonly List<CapsuleCollider> pool = new List<CapsuleCollider>();
        float colliderTimer;

        public Mesh MeshOf(Plant p) => meshes[(int)p][0];

        public void Init()
        {
            meshes = new Mesh[(int)Plant.Count][];
            batches = new Batch[(int)Plant.Count, 3];
            for (int p = 0; p < (int)Plant.Count; p++)
            {
                meshes[p] = Plants.Build((Plant)p);
                for (int l = 0; l < 3; l++) batches[p, l] = new Batch();
            }
            solid.enableInstancing = foliage.enableInstancing = true;
        }

        public void Reload()
        {
            big.Clear();
            small.Clear();
            stale = true;
            colliderTimer = 0;
        }

        static long Key(Vector2Int c, int index) => ((long)c.x << 32) | ((long)c.y << 16) | (uint)index;

        // ------------------------------------------------------------------ répartition
        bool Free(float x, float z, out float h)
        {
            h = World.Height(x, z);
            if (x < 2 || z < 2 || x > World.Size - 2 || z > World.Size - 2) return false;
            if (World.NaturalWater(x, z, out float level) && level > h - .15f) return false;
            foreach (var c in clearings)
                if ((x - c.x) * (x - c.x) + (z - c.y) * (z - c.y) < c.z * c.z) return false;
            return true;
        }

        void Place(Cell cell, Vector2Int key, ref int index, Plant plant, float x, float z, float h, float scale, System.Random rnd)
        {
            int i = index++;
            if (removed.Contains(Key(key, i))) return;
            // plus de sol dessous : la plante a disparu avec la terre
            if (terrain.Edits.chunks.Count > 0 && !terrain.Edits.Solid(new Vector3(x, h - .35f, z))) return;
            float yaw = (float)rnd.NextDouble() * 360f;
            var pos = new Vector3(x, h - .04f, z);
            var rot = Quaternion.Euler(0, yaw, 0);
            if (plant == Plant.Rock) rot = Quaternion.FromToRotation(Vector3.up, World.Normal(x, z)) * rot;
            cell.items.Add(new Item { plant = plant, index = i, position = pos, scale = scale, matrix = Matrix4x4.TRS(pos, rot, Vector3.one * scale) });
        }

        static int Seed(Vector2Int c, int salt) => unchecked(c.x * 73856093 ^ c.y * 19349663 ^ salt);

        Cell BuildBig(Vector2Int key)
        {
            var cell = new Cell();
            var rnd = new System.Random(Seed(key, 17));
            int index = 0;
            const float step = 6f;
            int n = Mathf.CeilToInt(CellSize / step);
            float stride = CellSize / n;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = (key.x * CellSize) + (i + .1f + .8f * (float)rnd.NextDouble()) * stride;
                float z = (key.y * CellSize) + (j + .1f + .8f * (float)rnd.NextDouble()) * stride;
                float roll = (float)rnd.NextDouble(), roll2 = (float)rnd.NextDouble();
                float scale = .75f + .55f * (float)rnd.NextDouble();
                if (!Free(x, z, out float h)) continue;
                var mask = World.MaskAt(x, z);
                if ((mask & (GroundMask.Path | GroundMask.Field | GroundMask.Maze)) != 0) continue;
                float slope = 1f - World.Normal(x, z).y;
                // bosquets : un bruit lent regroupe les arbres
                float grove = Mathf.PerlinNoise(x * .011f + 31f, z * .011f + 7f);
                var biome = World.BiomeAt(x, z);
                Plant? p = null;
                switch (biome)
                {
                    case Biome.Forest:
                        if (roll < .70f * Mathf.Clamp01(grove * 2f)) p = roll2 < .86f ? Plant.Oak : roll2 < .95f ? Plant.Pine : Plant.Bush;
                        break;
                    case Biome.Jungle:
                        if (roll < .80f) p = roll2 < .62f ? Plant.Jungle : roll2 < .80f ? Plant.Palm : Plant.Bush;
                        break;
                    case Biome.PineForest:
                        if (roll < .62f && h < 290) p = roll2 < .95f ? Plant.Pine : Plant.Rock;
                        break;
                    case Biome.Prairie:
                        if (grove > .62f && roll < .28f) p = roll2 < .8f ? Plant.Oak : Plant.Apple;
                        else if (roll < .006f) p = roll2 < .4f ? Plant.Apple : roll2 < .7f ? Plant.Bush : Plant.Rock;
                        break;
                    case Biome.Lavender:
                        if ((mask & GroundMask.Lavender) == 0) { if (roll < .08f) p = roll2 < .65f ? Plant.Olive : roll2 < .85f ? Plant.Pine : Plant.Bush; }
                        break;
                    case Biome.Savanna:
                        if (roll < .035f) p = roll2 < .55f ? Plant.Acacia : roll2 < .85f ? Plant.Bush : Plant.Rock;
                        break;
                    case Biome.Canyon:
                        if (roll < .05f) p = roll2 < .45f ? Plant.Cactus : roll2 < .8f ? Plant.Rock : Plant.Bush;
                        break;
                    case Biome.Marsh:
                        if (roll < .16f) p = roll2 < .7f ? Plant.Willow : Plant.Bush;
                        break;
                    case Biome.Beach:
                        if (roll < .045f && h > .6f) p = Plant.Palm;
                        break;
                    case Biome.Snow:
                        if (roll < .025f) p = Plant.Rock;
                        break;
                }
                if (slope > .28f && p.HasValue && p != Plant.Rock) p = roll2 < .15f ? Plant.Rock : (Plant?)null;
                if (p.HasValue && density < 1f && Plants.IsTree(p.Value) && rnd.NextDouble() > density) { index++; continue; }
                if (p.HasValue) Place(cell, key, ref index, p.Value, x, z, h, scale, rnd);
            }
            Finish(cell, key);
            return cell;
        }

        Cell BuildSmall(Vector2Int key)
        {
            var cell = new Cell();
            var rnd = new System.Random(Seed(key, 91));
            int index = 0;
            float step = 1.15f / Mathf.Sqrt(Mathf.Max(.25f, density));
            int n = Mathf.CeilToInt(CellSize / step);
            float stride = CellSize / n;
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                float x = (key.x * CellSize) + (i + (float)rnd.NextDouble()) * stride;
                float z = (key.y * CellSize) + (j + (float)rnd.NextDouble()) * stride;
                float roll = (float)rnd.NextDouble(), scale = .75f + .6f * (float)rnd.NextDouble();
                var mask = World.MaskAt(x, z);
                if ((mask & (GroundMask.Path | GroundMask.Maze)) != 0) continue;
                var biome = World.BiomeAt(x, z);
                int layer = World.DominantLayer(x, z);
                Plant? p = null;
                if ((mask & GroundMask.Lavender) != 0) p = roll < .9f ? Plant.Lavender : Plant.Grass;
                else if ((mask & GroundMask.Field) != 0) p = Plant.DryGrass;
                else
                    switch (biome)
                    {
                        case Biome.Prairie: p = roll < .55f ? Plant.Grass : roll < .63f ? Plant.Flowers : (Plant?)null; break;
                        case Biome.Forest: p = roll < .28f ? Plant.Grass : roll < .42f ? Plant.Fern : (Plant?)null; break;
                        case Biome.Jungle: p = roll < .45f ? Plant.Fern : roll < .65f ? Plant.Grass : (Plant?)null; break;
                        case Biome.Lavender: p = roll < .35f ? Plant.Grass : (Plant?)null; break;
                        case Biome.Savanna: p = roll < .5f ? Plant.DryGrass : (Plant?)null; break;
                        case Biome.Canyon: p = roll < .05f ? Plant.DryGrass : (Plant?)null; break;
                        case Biome.Marsh: p = roll < .25f ? Plant.Reeds : roll < .55f ? Plant.Grass : (Plant?)null; break;
                        case Biome.PineForest: p = roll < .2f ? Plant.Grass : (Plant?)null; break;
                    }
                if (!p.HasValue || layer == 2 || layer == 4 && biome != Biome.PineForest || layer == 6) continue;
                if (!Free(x, z, out float h))
                {
                    // roseaux les pieds dans l'eau
                    if (p != Plant.Reeds || !World.NaturalWater(x, z, out float level) || level - h > .9f) continue;
                }
                Place(cell, key, ref index, p.Value, x, z, h, scale, rnd);
            }
            Finish(cell, key);
            return cell;
        }

        static void Finish(Cell cell, Vector2Int key)
        {
            float min = 0, max = 0;
            for (int i = 0; i < cell.items.Count; i++)
            {
                float y = cell.items[i].position.y;
                min = i == 0 ? y : Mathf.Min(min, y);
                max = i == 0 ? y : Mathf.Max(max, y);
            }
            cell.bounds = new Bounds();
            cell.bounds.SetMinMax(new Vector3(key.x * CellSize - 5, min - 2, key.y * CellSize - 5),
                new Vector3((key.x + 1) * CellSize + 5, max + 16, (key.y + 1) * CellSize + 5));
        }

        // ------------------------------------------------------------------ mise à jour et dessin
        static float Distance(Vector3 p, Vector2Int c)
        {
            float dx = Mathf.Max(c.x * CellSize - p.x, 0, p.x - (c.x + 1) * CellSize);
            float dz = Mathf.Max(c.y * CellSize - p.z, 0, p.z - (c.y + 1) * CellSize);
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        readonly List<Vector2Int> drop = new List<Vector2Int>();

        /// <summary>Génère les cases manquantes, les plus proches d'abord, dans la limite du budget.</summary>
        public void Stream(Vector3 eye, float budgetMs)
        {
            double end = Time.realtimeSinceStartupAsDouble + budgetMs / 1000.0;
            Stream(eye, small, detailDistance, BuildSmall, end);
            Stream(eye, big, treeDistance, BuildBig, end);
        }

        void Stream(Vector3 eye, Dictionary<Vector2Int, Cell> cells, float distance, System.Func<Vector2Int, Cell> build, double end)
        {
            var here = new Vector2Int(Mathf.FloorToInt(eye.x / CellSize), Mathf.FloorToInt(eye.z / CellSize));
            drop.Clear();
            foreach (var k in cells.Keys) if (Distance(eye, k) > distance + 48) drop.Add(k);
            foreach (var k in drop) { cells.Remove(k); stale = true; }
            int rings = Mathf.CeilToInt(distance / CellSize);
            for (int r = 0; r <= rings; r++)
            for (int z = -r; z <= r; z++)
            for (int x = -r; x <= r; x += (z == -r || z == r) ? 1 : Mathf.Max(1, 2 * r))
            {
                var k = here + new Vector2Int(x, z);
                if (cells.ContainsKey(k) || Distance(eye, k) > distance) continue;
                if (k.x < 0 || k.y < 0 || k.x >= 128 || k.y >= 128) continue;
                cells[k] = build(k);
                stale = true;
                if (Time.realtimeSinceStartupAsDouble > end) return;
            }
        }

        public void Draw(Camera cam)
        {
            var eye = cam.transform.position;
            var dir = cam.transform.forward;
            if (stale || (eye - lastPos).sqrMagnitude > 4f || Vector3.Angle(dir, lastDir) > 4f) Collect(cam);
            for (int p = 0; p < (int)Plant.Count; p++)
            for (int l = 0; l < meshes[p].Length; l++)
            {
                var batch = batches[p, l];
                if (batch.count == 0) continue;
                var mesh = meshes[p][l];
                var casting = l == 0 && !Plants.IsGround((Plant)p) || l == 1 && Plants.IsTree((Plant)p) ? ShadowCastingMode.On : ShadowCastingMode.Off;
                for (int s = 0; s < 2; s++)
                {
                    if (mesh.GetIndexCount(s) == 0) continue;
                    var rp = new RenderParams(s == 0 ? solid : foliage)
                    {
                        layer = Layers.Vegetation, worldBounds = new Bounds(eye, Vector3.one * 2000f), receiveShadows = true,
                        shadowCastingMode = casting, lightProbeUsage = LightProbeUsage.BlendProbes,
                    };
                    for (int start = 0; start < batch.count; start += 1023)
                        Graphics.RenderMeshInstanced(rp, mesh, s, batch.m, Mathf.Min(1023, batch.count - start), start);
                }
            }
        }

        void Collect(Camera cam)
        {
            stale = false;
            var eye = lastPos = cam.transform.position;
            lastDir = cam.transform.forward;
            foreach (var b in batches) b.count = 0;
            // champ élargi : on ne recalcule pas à chaque petite rotation
            var projection = Matrix4x4.Perspective(Mathf.Min(150, cam.fieldOfView + 18), cam.aspect, cam.nearClipPlane, treeDistance + 60);
            GeometryUtility.CalculateFrustumPlanes(projection * cam.worldToCameraMatrix, planes);
            foreach (var cell in small.Values)
            {
                if (!GeometryUtility.TestPlanesAABB(planes, cell.bounds)) continue;
                foreach (var it in cell.items)
                    if ((it.position - eye).sqrMagnitude < detailDistance * detailDistance) batches[(int)it.plant, 0].Add(it.matrix);
            }
            foreach (var cell in big.Values)
            {
                float near = Mathf.Sqrt(cell.bounds.SqrDistance(eye));
                if (near > 30f && !GeometryUtility.TestPlanesAABB(planes, cell.bounds)) continue;
                foreach (var it in cell.items)
                {
                    float d2 = (it.position - eye).sqrMagnitude;
                    int lod = d2 < lod0 * lod0 ? 0 : d2 < lod1 * lod1 ? 1 : 2;
                    if (lod == 2 && it.plant == Plant.Bush && d2 > 250f * 250f) continue;
                    batches[(int)it.plant, lod].Add(it.matrix);
                }
            }
        }

        // ------------------------------------------------------------------ collisions et récolte
        public void UpdateColliders(Vector3 around, float dt)
        {
            colliderTimer -= dt;
            if (colliderTimer > 0) return;
            colliderTimer = .4f;
            int used = 0;
            var here = new Vector2Int(Mathf.FloorToInt(around.x / CellSize), Mathf.FloorToInt(around.z / CellSize));
            for (int z = -1; z <= 1; z++)
            for (int x = -1; x <= 1; x++)
            {
                if (!big.TryGetValue(here + new Vector2Int(x, z), out var cell)) continue;
                foreach (var it in cell.items)
                {
                    if (it.plant == Plant.Bush || (it.position - around).sqrMagnitude > 28f * 28f) continue;
                    if (used == pool.Count)
                    {
                        var go = new GameObject("tronc") { layer = Layers.Vegetation };
                        go.transform.SetParent(transform, false);
                        pool.Add(go.AddComponent<CapsuleCollider>());
                        go.AddComponent<PlantRef>();
                    }
                    var col = pool[used++];
                    col.gameObject.SetActive(true);
                    col.transform.SetPositionAndRotation(it.position, Quaternion.identity);
                    bool rock = it.plant == Plant.Rock;
                    col.radius = (rock ? .9f : it.plant == Plant.Jungle ? .45f : .32f) * it.scale;
                    col.height = (rock ? 1.4f : 4f) * it.scale;
                    col.center = new Vector3(0, col.height * (rock ? .25f : .5f), 0);
                    var r = col.GetComponent<PlantRef>();
                    r.cell = here + new Vector2Int(x, z);
                    r.index = it.index;
                    r.plant = it.plant;
                }
            }
            for (int i = used; i < pool.Count; i++) pool[i].gameObject.SetActive(false);
        }

        /// <summary>Abat la plante visée. Renvoie sa matrice pour l'animation de chute.</summary>
        public bool Remove(PlantRef r, out Matrix4x4 matrix)
        {
            matrix = default;
            if (!big.TryGetValue(r.cell, out var cell)) return false;
            int at = cell.items.FindIndex(i => i.index == r.index);
            if (at < 0) return false;
            matrix = cell.items[at].matrix;
            cell.items.RemoveAt(at);
            removed.Add(Key(r.cell, r.index));
            stale = true;
            colliderTimer = 0;
            return true;
        }

        public void Forget(long key) => removed.Add(key);

        /// <summary>Le sol a changé : les plantes dont le pied a été creusé disparaissent. Renvoie les arbres tombés.</summary>
        public void OnGroundChanged(Vector3 center, float radius, List<(Plant plant, Matrix4x4 matrix)> fallen)
        {
            float r = radius + .4f;
            foreach (var cells in new[] { big, small })
            foreach (var kv in cells)
            {
                if (Distance(center, kv.Key) > r) continue;
                var items = kv.Value.items;
                for (int i = items.Count - 1; i >= 0; i--)
                {
                    var p = items[i].position;
                    if ((p.x - center.x) * (p.x - center.x) + (p.z - center.z) * (p.z - center.z) > (r + 1) * (r + 1)) continue;
                    if (terrain.Edits.Solid(p + Vector3.down * .3f)) continue;
                    if (cells == big) fallen.Add((items[i].plant, items[i].matrix));
                    items.RemoveAt(i);
                    stale = true;
                }
            }
            colliderTimer = 0;
        }
    }
}
