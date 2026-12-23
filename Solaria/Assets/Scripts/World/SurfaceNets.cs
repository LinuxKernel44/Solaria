using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace Solaria
{
    /// <summary>
    /// Maillage lisse (surface nets) d'un bloc de 32³ cellules. L'entrée contient les points -1..32 sur chaque axe,
    /// pour que deux blocs voisins se raccordent exactement.
    /// </summary>
    [BurstCompile]
    public struct SurfaceNetsJob : IJob
    {
        public const int S = EditChunk.N + 2;          // points par axe
        const int C = S - 1;                           // cellules par axe

        [ReadOnly] public NativeArray<float> density;
        [ReadOnly] public NativeArray<byte> refilled;
        public float voxel;
        public NativeList<float3> vertices, normals;
        public NativeList<float4> colors;
        public NativeList<int> indices;

        static int P(int i, int j, int k) => i + S * (j + S * k);

        public void Execute()
        {
            var cellVertex = new NativeArray<int>(C * C * C, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var d = new NativeArray<float>(8, Allocator.Temp);

            for (int k = 0; k < C; k++)
            for (int j = 0; j < C; j++)
            for (int i = 0; i < C; i++)
            {
                int cell = i + C * (j + C * k);
                cellVertex[cell] = -1;
                int solid = 0;
                float fill = 0;
                for (int n = 0; n < 8; n++)
                {
                    int p = P(i + (n & 1), j + ((n >> 1) & 1), k + ((n >> 2) & 1));
                    d[n] = density[p];
                    if (d[n] > 0) solid++;
                    fill = math.max(fill, refilled[p]);
                }
                if (solid == 0 || solid == 8) continue;

                float3 sum = 0;
                int count = 0;
                for (int n = 0; n < 8; n++)
                for (int axis = 1; axis <= 4; axis <<= 1)
                {
                    if ((n & axis) != 0) continue;
                    int m = n | axis;
                    if ((d[n] > 0) == (d[m] > 0)) continue;
                    float t = d[n] / (d[n] - d[m]);
                    var a = new float3(n & 1, (n >> 1) & 1, (n >> 2) & 1);
                    var b = new float3(m & 1, (m >> 1) & 1, (m >> 2) & 1);
                    sum += math.lerp(a, b, t);
                    count++;
                }
                var gradient = new float3(
                    d[1] + d[3] + d[5] + d[7] - d[0] - d[2] - d[4] - d[6],
                    d[2] + d[3] + d[6] + d[7] - d[0] - d[1] - d[4] - d[5],
                    d[4] + d[5] + d[6] + d[7] - d[0] - d[1] - d[2] - d[3]);
                cellVertex[cell] = vertices.Length;
                // les points commencent à -1 par rapport à l'origine du bloc
                vertices.Add((new float3(i - 1, j - 1, k - 1) + sum / count) * voxel);
                normals.Add(math.normalizesafe(-gradient, new float3(0, 1, 0)));
                colors.Add(new float4(fill, 0, 0, 1));
            }

            for (int k = 1; k <= EditChunk.N; k++)
            for (int j = 1; j <= EditChunk.N; j++)
            for (int i = 1; i <= EditChunk.N; i++)
            {
                bool s = density[P(i, j, k)] > 0;
                if (s != density[P(i + 1, j, k)] > 0)
                    Quad(cellVertex, s, Cell(i, j - 1, k - 1), Cell(i, j, k - 1), Cell(i, j, k), Cell(i, j - 1, k));
                if (s != density[P(i, j + 1, k)] > 0)
                    Quad(cellVertex, s, Cell(i - 1, j, k - 1), Cell(i - 1, j, k), Cell(i, j, k), Cell(i, j, k - 1));
                if (s != density[P(i, j, k + 1)] > 0)
                    Quad(cellVertex, s, Cell(i - 1, j - 1, k), Cell(i, j - 1, k), Cell(i, j, k), Cell(i - 1, j, k));
            }
        }

        static int Cell(int i, int j, int k) => i + C * (j + C * k);

        void Quad(NativeArray<int> cellVertex, bool forward, int c0, int c1, int c2, int c3)
        {
            int a = cellVertex[c0], b = cellVertex[c1], c = cellVertex[c2], e = cellVertex[c3];
            if (a < 0 || b < 0 || c < 0 || e < 0) return;
            if (forward)
            {
                indices.Add(a); indices.Add(b); indices.Add(c);
                indices.Add(a); indices.Add(c); indices.Add(e);
            }
            else
            {
                indices.Add(a); indices.Add(c); indices.Add(b);
                indices.Add(a); indices.Add(e); indices.Add(c);
            }
        }
    }
}
