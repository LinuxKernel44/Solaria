using System;
using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    [Serializable] public class PoiInfo { public int id; public string name; public float x, z; }
    [Serializable] public class StructureInfo { public string kind; public float x, z, rot, scale = 1f; }
    [Serializable] public class WallInfo { public float a, b, c, d; }
    [Serializable] public class WaterfallInfo { public float x, z, top, bottom, width, dx, dz; }

    [Serializable]
    public class WorldInfo
    {
        public int size, splatSize;
        public float world, lakeLevel, heightOffset, heightScale;
        public float[] spawn;
        public WaterfallInfo waterfall;
        public PoiInfo[] pois;
        public StructureInfo[] structures;
        public WallInfo[] mazeWalls;
    }

    public enum Biome : byte
    {
        Prairie = 0, Forest = 1, Lavender = 2, Jungle = 3, Savanna = 4, Canyon = 5, Marsh = 6,
        PineForest = 7, Snow = 8, Beach = 9
    }

    [Flags] public enum GroundMask : byte { None = 0, Path = 1, Lavender = 2, Field = 4, Maze = 8 }

    /// <summary>The world of the approved map: terrain, water, biomes and ground textures.</summary>
    public static class World
    {
        public const float Size = 4096f;
        public const float SeaLevel = 0f;
        public const float BedrockY = -500f;
        const int N = 2048;
        const float Cell = Size / N;

        public static WorldInfo Info { get; private set; }
        public static Vector2 MazeCenter { get; private set; }
        public static float MazeRadius { get; private set; }
        static ushort[] height, water;
        static byte[] biome, mask, splat0, splat1;

        public static Texture2D HeightTex, Splat0Tex, Splat1Tex, TintTex;

        static byte[] Bytes(string name)
        {
            var asset = Resources.Load<TextAsset>("World/" + name);
            if (asset == null) throw new InvalidOperationException("Missing world data: " + name);
            var b = asset.bytes;
            Resources.UnloadAsset(asset);
            return b;
        }

        public static void Load()
        {
            var json = Resources.Load<TextAsset>("World/info");
            Info = JsonUtility.FromJson<WorldInfo>(json.text);

            var hb = Bytes("height");
            height = new ushort[N * N];
            Buffer.BlockCopy(hb, 0, height, 0, hb.Length);
            var wb = Bytes("water");
            water = new ushort[N * N];
            Buffer.BlockCopy(wb, 0, water, 0, wb.Length);
            biome = Bytes("biome");
            mask = Bytes("mask");
            splat0 = Bytes("splat0");
            splat1 = Bytes("splat1");

            HeightTex = new Texture2D(N, N, TextureFormat.R16, false, true) { wrapMode = TextureWrapMode.Clamp };
            HeightTex.LoadRawTextureData(hb);
            HeightTex.Apply(false, true);
            Splat0Tex = Raw(splat0, Info.splatSize, true);
            Splat1Tex = Raw(splat1, Info.splatSize, true);
            TintTex = Raw(Bytes("tint"), Info.splatSize, false);

            var waterTex = new Texture2D(N, N, TextureFormat.R16, false, true) { filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp };
            waterTex.LoadRawTextureData(wb);
            waterTex.Apply(false, true);
            Shader.SetGlobalTexture("_WorldWater", waterTex);
            Shader.SetGlobalTexture("_WorldHeight", HeightTex);
            Shader.SetGlobalTexture("_Splat0", Splat0Tex);
            Shader.SetGlobalTexture("_Splat1", Splat1Tex);
            Shader.SetGlobalTexture("_TintMap", TintTex);

            float cx = 0, cz = 0, r = 0;
            foreach (var w in Info.mazeWalls) { cx += w.a + w.c; cz += w.b + w.d; }
            MazeCenter = new Vector2(cx, cz) / (2f * Mathf.Max(1, Info.mazeWalls.Length));
            foreach (var w in Info.mazeWalls) r = Mathf.Max(r, Vector2.Distance(MazeCenter, new Vector2(w.a, w.b)));
            MazeRadius = r + 4f;
        }

        static Texture2D Raw(byte[] data, int size, bool linear)
        {
            var t = new Texture2D(size, size, TextureFormat.RGBA32, false, linear) { wrapMode = TextureWrapMode.Clamp };
            t.LoadRawTextureData(data);
            t.Apply(false, true);
            return t;
        }

        static float Meters(ushort v) => v / 50f - 100f;

        /// <summary>Original ground height (before any digging).</summary>
        public static float Height(float x, float z)
        {
            float u = x / Cell - .5f, v = z / Cell - .5f;
            if (u < -1 || v < -1 || u > N || v > N) return -38f;
            int i = Mathf.FloorToInt(u), j = Mathf.FloorToInt(v);
            float fx = u - i, fz = v - j;
            int i0 = Mathf.Clamp(i, 0, N - 1), i1 = Mathf.Clamp(i + 1, 0, N - 1);
            int j0 = Mathf.Clamp(j, 0, N - 1) * N, j1 = Mathf.Clamp(j + 1, 0, N - 1) * N;
            float a = height[j0 + i0] + (height[j0 + i1] - height[j0 + i0]) * fx;
            float b = height[j1 + i0] + (height[j1 + i1] - height[j1 + i0]) * fx;
            return (a + (b - a) * fz) / 50f - 100f;
        }

        public static Vector3 Normal(float x, float z, float e = 2f) =>
            new Vector3(Height(x - e, z) - Height(x + e, z), 2 * e, Height(x, z - e) - Height(x, z + e)).normalized;

        static int Index(float x, float z) =>
            Mathf.Clamp((int)(z / Cell), 0, N - 1) * N + Mathf.Clamp((int)(x / Cell), 0, N - 1);

        /// <summary>Level of a natural body of water (sea, lake, river, pond), if there is one here.</summary>
        public static bool NaturalWater(float x, float z, out float level)
        {
            if (x < 0 || z < 0 || x >= Size || z >= Size) { level = SeaLevel; return true; }
            ushort w = water[Index(x, z)];
            level = w == 0 ? 0f : Meters(w);
            return w != 0;
        }

        public static ushort WaterRaw(int i, int j) => water[Mathf.Clamp(j, 0, N - 1) * N + Mathf.Clamp(i, 0, N - 1)];

        public static Biome BiomeAt(float x, float z) => (Biome)biome[Index(x, z)];
        public static GroundMask MaskAt(float x, float z) => (GroundMask)mask[Index(x, z)];

        /// <summary>Weights of the 8 ground layers: grass, undergrowth, sand, dry grass, rock, red rock, snow, soil.</summary>
        public static int DominantLayer(float x, float z)
        {
            int s = Info.splatSize;
            int k = (Mathf.Clamp((int)(z / Size * s), 0, s - 1) * s + Mathf.Clamp((int)(x / Size * s), 0, s - 1)) * 4;
            int best = 0, bv = -1;
            for (int l = 0; l < 8; l++)
            {
                int v = l < 4 ? splat0[k + l] : splat1[k + l - 4];
                if (v > bv) { bv = v; best = l; }
            }
            return best;
        }

        public static bool InMaze(float x, float z) =>
            (new Vector2(x, z) - MazeCenter).sqrMagnitude < MazeRadius * MazeRadius;

        public static IEnumerable<PoiInfo> Pois => Info.pois;

        public static Vector3 OnGround(float x, float z, float lift = 0f) => new Vector3(x, Height(x, z) + lift, z);
    }
}
