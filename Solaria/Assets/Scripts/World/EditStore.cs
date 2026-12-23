using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace Solaria
{
    /// <summary>Un bloc de 32³ points modifié. La densité est positive dans la matière, en 1/127 m.</summary>
    public sealed class EditChunk
    {
        public const int N = 32;
        public readonly sbyte[] density = new sbyte[N * N * N];
        public readonly byte[] refilled = new byte[N * N * N];
        public static int Index(int i, int j, int k) => i + N * (j + N * k);
    }

    public struct DigResult
    {
        public float removed;          // m³ enlevés
        public float added;            // m³ ajoutés
        public float deepest;          // profondeur sous le sol d'origine, en m
    }

    /// <summary>Tout ce qui a été creusé ou rebouché. Le reste du sol se déduit du relief d'origine.</summary>
    public sealed class EditStore
    {
        public const float Voxel = .5f;
        public const float ChunkSize = Voxel * EditChunk.N;
        const float VoxelVolume = Voxel * Voxel * Voxel;

        public readonly Dictionary<Vector3Int, EditChunk> chunks = new Dictionary<Vector3Int, EditChunk>();
        public readonly Dictionary<Vector2Int, SortedSet<int>> columns = new Dictionary<Vector2Int, SortedSet<int>>();

        public static sbyte Quantize(float d) => (sbyte)Mathf.RoundToInt(Mathf.Clamp(d, -1f, 1f) * 127f);
        public static float BaseDensity(float height, float y) => Mathf.Clamp(height - y, -1f, 1f);

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);
        public static Vector3Int ChunkOfSample(int x, int y, int z) =>
            new Vector3Int(FloorDiv(x, EditChunk.N), FloorDiv(y, EditChunk.N), FloorDiv(z, EditChunk.N));

        EditChunk GetOrCreate(Vector3Int c)
        {
            if (chunks.TryGetValue(c, out var chunk)) return chunk;
            chunk = new EditChunk();
            for (int k = 0; k < EditChunk.N; k++)
            for (int i = 0; i < EditChunk.N; i++)
            {
                float h = World.Height((c.x * EditChunk.N + i) * Voxel, (c.z * EditChunk.N + k) * Voxel);
                for (int j = 0; j < EditChunk.N; j++)
                    chunk.density[EditChunk.Index(i, j, k)] = Quantize(BaseDensity(h, (c.y * EditChunk.N + j) * Voxel));
            }
            Add(c, chunk);
            return chunk;
        }

        void Add(Vector3Int c, EditChunk chunk)
        {
            chunks[c] = chunk;
            var col = new Vector2Int(c.x, c.z);
            if (!columns.TryGetValue(col, out var set)) columns[col] = set = new SortedSet<int>();
            set.Add(c.y);
        }

        /// <summary>Densité actuelle en un point quelconque (interpolation trilinéaire).</summary>
        public float Density(Vector3 p)
        {
            float x = p.x / Voxel, y = p.y / Voxel, z = p.z / Voxel;
            int i = Mathf.FloorToInt(x), j = Mathf.FloorToInt(y), k = Mathf.FloorToInt(z);
            var cc = ChunkOfSample(i, j, k);
            if (!chunks.ContainsKey(cc) && !chunks.ContainsKey(ChunkOfSample(i + 1, j + 1, k + 1)))
                return BaseDensity(World.Height(p.x, p.z), p.y);
            float fx = x - i, fy = y - j, fz = z - k;
            float a = Mathf.Lerp(Mathf.Lerp(Sample(i, j, k), Sample(i + 1, j, k), fx), Mathf.Lerp(Sample(i, j + 1, k), Sample(i + 1, j + 1, k), fx), fy);
            float b = Mathf.Lerp(Mathf.Lerp(Sample(i, j, k + 1), Sample(i + 1, j, k + 1), fx), Mathf.Lerp(Sample(i, j + 1, k + 1), Sample(i + 1, j + 1, k + 1), fx), fy);
            return Mathf.Lerp(a, b, fz);
        }

        public float Sample(int x, int y, int z)
        {
            var c = ChunkOfSample(x, y, z);
            if (chunks.TryGetValue(c, out var chunk))
                return chunk.density[EditChunk.Index(x - c.x * EditChunk.N, y - c.y * EditChunk.N, z - c.z * EditChunk.N)] / 127f;
            return BaseDensity(World.Height(x * Voxel, z * Voxel), y * Voxel);
        }

        public bool Solid(Vector3 p) => Density(p) > 0f;

        /// <summary>Creuse (add = false) ou rebouche (add = true) une boule. Le rebouchage ne dépasse jamais le sol d'origine.</summary>
        public DigResult Brush(Vector3 center, float radius, bool add, HashSet<Vector3Int> dirty, float budget = float.MaxValue)
        {
            var result = new DigResult();
            float reach = radius + 1f;
            Vector3Int lo = Vector3Int.FloorToInt((center - Vector3.one * reach) / Voxel);
            Vector3Int hi = Vector3Int.CeilToInt((center + Vector3.one * reach) / Voxel);
            EditChunk chunk = null;
            Vector3Int cc = default;
            for (int z = lo.z; z <= hi.z; z++)
            for (int x = lo.x; x <= hi.x; x++)
            {
                float h = World.Height(x * Voxel, z * Voxel);
                for (int y = lo.y; y <= hi.y; y++)
                {
                    float wy = y * Voxel;
                    if (wy < World.BedrockY) continue;
                    float dist = Vector3.Distance(new Vector3(x * Voxel, wy, z * Voxel), center);
                    if (dist > reach) continue;
                    float old = Sample(x, y, z);
                    float next = add
                        ? Mathf.Max(old, Mathf.Min(radius - dist, BaseDensity(h, wy)))
                        : Mathf.Min(old, dist - radius);
                    sbyte q = Quantize(next);
                    if (q == Quantize(old)) continue;
                    bool wasSolid = old > 0f, isSolid = q > 0;
                    if (add && !wasSolid && isSolid)
                    {
                        if (result.added + VoxelVolume > budget) continue;
                        result.added += VoxelVolume;
                    }
                    if (!add && wasSolid && !isSolid)
                    {
                        result.removed += VoxelVolume;
                        result.deepest = Mathf.Max(result.deepest, h - wy);
                    }
                    var c = ChunkOfSample(x, y, z);
                    if (chunk == null || c != cc) { chunk = GetOrCreate(c); cc = c; }
                    int idx = EditChunk.Index(x - c.x * EditChunk.N, y - c.y * EditChunk.N, z - c.z * EditChunk.N);
                    chunk.density[idx] = q;
                    if (add) chunk.refilled[idx] = 1;
                    MarkDirty(x, y, z, dirty);
                }
            }
            return result;
        }

        // un point sert aux maillages des blocs voisins (un point de recouvrement avant, deux après)
        static void MarkDirty(int x, int y, int z, HashSet<Vector3Int> dirty)
        {
            var a = ChunkOfSample(x - 1, y - 1, z - 1);
            var b = ChunkOfSample(x + 1, y + 1, z + 1);
            for (int cz = a.z; cz <= b.z; cz++)
            for (int cy = a.y; cy <= b.y; cy++)
            for (int cx = a.x; cx <= b.x; cx++)
                dirty.Add(new Vector3Int(cx, cy, cz));
        }

        public void Save(string path)
        {
            using var file = File.Create(path + ".tmp");
            using (var zip = new DeflateStream(file, System.IO.Compression.CompressionLevel.Fastest))
            using (var w = new BinaryWriter(zip))
            {
                w.Write(1);
                w.Write(chunks.Count);
                var buffer = new byte[EditChunk.N * EditChunk.N * EditChunk.N];
                foreach (var kv in chunks)
                {
                    w.Write(kv.Key.x); w.Write(kv.Key.y); w.Write(kv.Key.z);
                    System.Buffer.BlockCopy(kv.Value.density, 0, buffer, 0, buffer.Length);
                    w.Write(buffer);
                    w.Write(kv.Value.refilled);
                }
            }
            if (File.Exists(path)) File.Delete(path);
            File.Move(path + ".tmp", path);
        }

        public void Load(string path)
        {
            chunks.Clear();
            columns.Clear();
            if (!File.Exists(path)) return;
            using var file = File.OpenRead(path);
            using var zip = new DeflateStream(file, CompressionMode.Decompress);
            using var r = new BinaryReader(zip);
            if (r.ReadInt32() != 1) return;
            int count = r.ReadInt32();
            int size = EditChunk.N * EditChunk.N * EditChunk.N;
            for (int n = 0; n < count; n++)
            {
                var c = new Vector3Int(r.ReadInt32(), r.ReadInt32(), r.ReadInt32());
                var chunk = new EditChunk();
                var d = r.ReadBytes(size);
                System.Buffer.BlockCopy(d, 0, chunk.density, 0, size);
                var f = r.ReadBytes(size);
                System.Buffer.BlockCopy(f, 0, chunk.refilled, 0, size);
                Add(c, chunk);
            }
        }
    }
}
