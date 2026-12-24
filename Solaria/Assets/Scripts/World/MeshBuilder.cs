using System.Collections.Generic;
using UnityEngine;

namespace Solaria
{
    /// <summary>Material numbers (see tools/build_textures.py).</summary>
    public static class Tex
    {
        public const int Flat = -1, Bark = 0, Planks = 1, Roof = 2, Plaster = 3, Brick = 4, Stone = 5;
        public const int Oak = 0, Pine = 1, Jungle = 2, Olive = 3, Palm = 4, Acacia = 5, Willow = 6, Grass = 7,
            Lavender = 8, Flowers = 9, Hedge = 10, Reeds = 11, DryGrass = 12, Apple = 13;
    }

    /// <summary>Builds meshes: submesh 0 = opaque materials, 1 = cut-out foliage.</summary>
    public sealed class MeshBuilder
    {
        readonly List<Vector3> v = new List<Vector3>();
        readonly List<Vector3> n = new List<Vector3>();
        readonly List<Vector2> uv = new List<Vector2>();
        readonly List<Vector2> uv2 = new List<Vector2>();       // material, smoothness
        readonly List<Color> c = new List<Color>();            // tint; alpha = wind grip
        readonly List<int> solid = new List<int>();
        readonly List<int> leaf = new List<int>();

        public bool Empty => v.Count == 0;

        void Vertex(Vector3 p, Vector3 normal, float u, float w, int layer, float smooth, Color color)
        {
            v.Add(p); n.Add(normal); uv.Add(new Vector2(u, w)); uv2.Add(new Vector2(layer, smooth)); c.Add(color);
        }

        public void Tube(Vector3 a, Vector3 b, float ra, float rb, int sides, int layer, Color color, float smooth = .1f, bool caps = false)
        {
            var axis = (b - a).normalized;
            var side = Vector3.Cross(axis, Mathf.Abs(axis.y) < .9f ? Vector3.up : Vector3.right).normalized;
            var side2 = Vector3.Cross(axis, side);
            float length = Vector3.Distance(a, b);
            int start = v.Count;
            color.a = 0;
            for (int i = 0; i <= sides; i++)
            {
                float t = i * Mathf.PI * 2 / sides;
                var dir = side * Mathf.Cos(t) + side2 * Mathf.Sin(t);
                float u = (float)i / sides * Mathf.Max(1, Mathf.Round(ra * 6));
                Vertex(a + dir * ra, dir, u, 0, layer, smooth, color);
                Vertex(b + dir * rb, dir, u, length / Mathf.Max(.4f, ra * 4), layer, smooth, color);
            }
            for (int i = 0; i < sides; i++)
            {
                int k = start + i * 2;
                solid.Add(k); solid.Add(k + 1); solid.Add(k + 3);
                solid.Add(k); solid.Add(k + 3); solid.Add(k + 2);
            }
            if (!caps) return;
            foreach (var (center, radius, normal) in new[] { (a, ra, -axis), (b, rb, axis) })
            {
                int mid = v.Count;
                Vertex(center, normal, .5f, .5f, layer, smooth, color);
                for (int i = 0; i <= sides; i++)
                {
                    float t = i * Mathf.PI * 2 / sides;
                    var dir = side * Mathf.Cos(t) + side2 * Mathf.Sin(t);
                    Vertex(center + dir * radius, normal, .5f + Mathf.Cos(t) * .5f, .5f + Mathf.Sin(t) * .5f, layer, smooth, color);
                }
                bool flip = Vector3.Dot(normal, axis) > 0;
                for (int i = 0; i < sides; i++)
                {
                    solid.Add(mid);
                    solid.Add(mid + 1 + (flip ? i : i + 1));
                    solid.Add(mid + 1 + (flip ? i + 1 : i));
                }
            }
        }

        /// <summary>A bar of varying thickness along a curve drawn in the XY plane, without seams; its ends must be thin.</summary>
        public void Sweep(Vector3[] path, float[] radius, int sides, int layer, Color color, float smooth = .1f)
        {
            int start = v.Count, ring = sides + 1;
            color.a = 0;
            float along = 0;
            for (int s = 0; s < path.Length; s++)
            {
                if (s > 0) along += Vector3.Distance(path[s - 1], path[s]);
                var axis = (path[Mathf.Min(s + 1, path.Length - 1)] - path[Mathf.Max(s - 1, 0)]).normalized;
                var side = Vector3.forward;
                var side2 = Vector3.Cross(axis, side);
                for (int i = 0; i <= sides; i++)
                {
                    float t = i * Mathf.PI * 2 / sides;
                    var dir = side * Mathf.Cos(t) + side2 * Mathf.Sin(t);
                    Vertex(path[s] + dir * radius[s], dir, (float)i / sides, along * 6, layer, smooth, color);
                }
            }
            for (int s = 0; s < path.Length - 1; s++)
            for (int i = 0; i < sides; i++)
            {
                int k = start + s * ring + i;
                solid.Add(k); solid.Add(k + ring); solid.Add(k + ring + 1);
                solid.Add(k); solid.Add(k + ring + 1); solid.Add(k + 1);
            }
        }

        /// <summary>Textured quad. a-b-c-d clockwise seen from the front.</summary>
        void Face(Vector3 a, Vector3 b, Vector3 c2, Vector3 d, Vector3 normal, float w, float h, int layer, float smooth, Color color)
        {
            int k = v.Count;
            Vertex(a, normal, 0, 0, layer, smooth, color);
            Vertex(b, normal, 0, h, layer, smooth, color);
            Vertex(c2, normal, w, h, layer, smooth, color);
            Vertex(d, normal, w, 0, layer, smooth, color);
            solid.Add(k); solid.Add(k + 1); solid.Add(k + 2);
            solid.Add(k); solid.Add(k + 2); solid.Add(k + 3);
        }

        public void Box(Vector3 center, Vector3 size, Quaternion rot, int layer, Color color, float smooth = .12f, float texScale = .5f)
        {
            color.a = 0;
            var h = size * .5f;
            foreach (var (normal, right, up) in new[]
            {
                (Vector3.forward, Vector3.left, Vector3.up), (Vector3.back, Vector3.right, Vector3.up),
                (Vector3.right, Vector3.forward, Vector3.up), (Vector3.left, Vector3.back, Vector3.up),
                (Vector3.up, Vector3.right, Vector3.forward), (Vector3.down, Vector3.right, Vector3.back),
            })
            {
                var o = center + rot * Vector3.Scale(normal, h);
                var r = rot * Vector3.Scale(right, h);
                var u = rot * Vector3.Scale(up, h);
                Face(o - r - u, o - r + u, o + r + u, o + r - u, rot * normal,
                    r.magnitude * 2 * texScale, u.magnitude * 2 * texScale, layer, smooth, color);
            }
        }

        /// <summary>Double-sided foliage card. base = middle of the bottom edge.</summary>
        public void Card(Vector3 middle, Vector3 right, Vector3 up, Vector3 normal, int layer, Color color, float windBottom, float windTop)
        {
            int k = v.Count;
            Color bottom = color, top = color;
            bottom.a = windBottom;
            top.a = windTop;
            Vertex(middle - right - up, normal, 0, 0, layer, .15f, bottom);
            Vertex(middle - right + up, normal, 0, 1, layer, .15f, top);
            Vertex(middle + right + up, normal, 1, 1, layer, .15f, top);
            Vertex(middle + right - up, normal, 1, 0, layer, .15f, bottom);
            leaf.Add(k); leaf.Add(k + 1); leaf.Add(k + 2);
            leaf.Add(k); leaf.Add(k + 2); leaf.Add(k + 3);
        }

        /// <summary>Segment of a long leaf (palm frond) from a to b, using the va..vb part of the texture.</summary>
        public void Strip(Vector3 a, Vector3 b, Vector3 side, float va, float vb, int layer, Color color, float windA, float windB)
        {
            var normal = Vector3.Cross(b - a, side).normalized;
            if (normal.y < 0) normal = -normal;
            Color ca = color, cb = color;
            ca.a = windA;
            cb.a = windB;
            int k = v.Count;
            Vertex(a - side, normal, 0, va, layer, .2f, ca);
            Vertex(b - side, normal, 0, vb, layer, .2f, cb);
            Vertex(b + side, normal, 1, vb, layer, .2f, cb);
            Vertex(a + side, normal, 1, va, layer, .2f, ca);
            leaf.Add(k); leaf.Add(k + 1); leaf.Add(k + 2);
            leaf.Add(k); leaf.Add(k + 2); leaf.Add(k + 3);
        }

        /// <summary>Rock: a dented sphere.</summary>
        public void Rock(Vector3 center, Vector3 radius, int seed, Color color, int detail = 8, int layer = Tex.Stone)
        {
            var rnd = new System.Random(seed);
            float ox = (float)rnd.NextDouble() * 50, oy = (float)rnd.NextDouble() * 50;
            int lat = detail, lon = detail * 2, start = v.Count;
            color.a = 0;
            for (int j = 0; j <= lat; j++)
            for (int i = 0; i <= lon; i++)
            {
                float th = Mathf.PI * j / lat, ph = Mathf.PI * 2 * (i % lon) / lon;
                var d = new Vector3(Mathf.Sin(th) * Mathf.Cos(ph), Mathf.Cos(th), Mathf.Sin(th) * Mathf.Sin(ph));
                float bump = .72f + .45f * Mathf.PerlinNoise(ox + d.x * 1.7f + d.y, oy + d.z * 1.7f - d.y)
                             + .12f * Mathf.PerlinNoise(oy + d.x * 5f, ox + d.z * 5f + d.y * 4f);
                var p = center + Vector3.Scale(d, radius) * bump;
                Vertex(p, d, (float)i / lon * 4, (float)j / lat * 2, layer, .12f, color);
            }
            for (int j = 0; j < lat; j++)
            for (int i = 0; i < lon; i++)
            {
                int a = start + j * (lon + 1) + i, b = a + lon + 1;
                solid.Add(a); solid.Add(a + 1); solid.Add(b + 1);
                solid.Add(a); solid.Add(b + 1); solid.Add(b);
            }
        }

        public void Triangle(Vector3 a, Vector3 b, Vector3 c2, int layer, Color color, float texScale = .5f, float smooth = .1f)
        {
            color.a = 0;
            var normal = Vector3.Cross(b - a, c2 - a).normalized;
            var right = (c2 - a).normalized;
            var up = Vector3.Cross(normal, right);
            int k = v.Count;
            foreach (var p in new[] { a, b, c2 })
                Vertex(p, normal, Vector3.Dot(p - a, right) * texScale, Vector3.Dot(p - a, up) * texScale, layer, smooth, color);
            solid.Add(k); solid.Add(k + 1); solid.Add(k + 2);
        }

        public Mesh Build(string name)
        {
            var m = new Mesh { name = name };
            if (v.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            m.SetVertices(v);
            m.SetNormals(n);
            m.SetUVs(0, uv);
            m.SetUVs(1, uv2);
            m.SetColors(c);
            m.subMeshCount = 2;
            m.SetTriangles(solid, 0);
            m.SetTriangles(leaf, 1);
            m.RecalculateBounds();
            return m;
        }
    }
}
