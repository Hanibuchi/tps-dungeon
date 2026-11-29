using System.Collections.Generic;
using UnityEngine;

namespace TpsDungeon.Party.Editor
{
    /// <summary>
    /// メッシュを水平な面（y = 高さ）で 2 つに切る。面をまたぐ三角形は面で切り分け、切り口の頂点は位置・法線・UV・色を内分して作る。
    /// 切り口は塞がない（ふたと箱のように、もともと面で接している物を分けるのに使う）。サブメッシュは 1 つにまとめる。
    /// </summary>
    public static class MeshSlicer
    {
        private struct Vertex
        {
            public Vector3 Position;
            public Vector3 Normal;
            public Vector2 Uv;
            public Color Color;

            public static Vertex Lerp(Vertex a, Vertex b, float t) => new Vertex
            {
                Position = Vector3.Lerp(a.Position, b.Position, t),
                Normal = Vector3.Lerp(a.Normal, b.Normal, t).normalized,
                Uv = Vector2.Lerp(a.Uv, b.Uv, t),
                Color = Color.Lerp(a.Color, b.Color, t),
            };
        }

        private sealed class Builder
        {
            private readonly List<Vertex> vertices = new List<Vertex>();
            private readonly List<int> triangles = new List<int>();

            /// <summary>凸多角形を扇形に三角形へ分けて足す。</summary>
            public void AddPolygon(List<Vertex> polygon)
            {
                if (polygon.Count < 3) return;
                int start = vertices.Count;
                vertices.AddRange(polygon);
                for (int i = 1; i < polygon.Count - 1; i++)
                {
                    triangles.Add(start);
                    triangles.Add(start + i);
                    triangles.Add(start + i + 1);
                }
            }

            public Mesh Build(bool hasNormals, bool hasUv, bool hasColors)
            {
                var mesh = new Mesh();
                if (vertices.Count > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                var positions = new Vector3[vertices.Count];
                var normals = new Vector3[vertices.Count];
                var uvs = new Vector2[vertices.Count];
                var colors = new Color[vertices.Count];
                for (int i = 0; i < vertices.Count; i++)
                {
                    positions[i] = vertices[i].Position;
                    normals[i] = vertices[i].Normal;
                    uvs[i] = vertices[i].Uv;
                    colors[i] = vertices[i].Color;
                }
                mesh.vertices = positions;
                if (hasNormals) mesh.normals = normals;
                if (hasUv) mesh.uv = uvs;
                if (hasColors) mesh.colors = colors;
                mesh.triangles = triangles.ToArray();
                if (!hasNormals) mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                if (hasUv) mesh.RecalculateTangents();
                return mesh;
            }
        }

        /// <summary>source を y = height で切り、下の部分を below、上の部分を above に作る。</summary>
        public static void Split(Mesh source, float height, out Mesh below, out Mesh above)
        {
            Vector3[] positions = source.vertices;
            Vector3[] normals = source.normals;
            Vector2[] uvs = source.uv;
            Color[] colors = source.colors;
            bool hasNormals = normals != null && normals.Length == positions.Length;
            bool hasUv = uvs != null && uvs.Length == positions.Length;
            bool hasColors = colors != null && colors.Length == positions.Length;

            Vertex At(int i) => new Vertex
            {
                Position = positions[i],
                Normal = hasNormals ? normals[i] : Vector3.up,
                Uv = hasUv ? uvs[i] : Vector2.zero,
                Color = hasColors ? colors[i] : Color.white,
            };

            var low = new Builder();
            var high = new Builder();
            int[] triangles = source.triangles;
            var polygon = new List<Vertex>(3);
            for (int t = 0; t < triangles.Length; t += 3)
            {
                polygon.Clear();
                polygon.Add(At(triangles[t]));
                polygon.Add(At(triangles[t + 1]));
                polygon.Add(At(triangles[t + 2]));

                // 面にぴったり載った三角形（箱の上面・ふたの下面）は、向きで振り分ける。上向きは下側（箱）、下向きは上側（ふた）。
                if (OnPlane(polygon, height))
                {
                    Vector3 normal = Vector3.Cross(polygon[1].Position - polygon[0].Position, polygon[2].Position - polygon[0].Position);
                    (normal.y >= 0f ? low : high).AddPolygon(new List<Vertex>(polygon));
                    continue;
                }

                low.AddPolygon(Clip(polygon, height, keepAbove: false));
                high.AddPolygon(Clip(polygon, height, keepAbove: true));
            }

            below = low.Build(hasNormals, hasUv, hasColors);
            above = high.Build(hasNormals, hasUv, hasColors);
        }

        /// <summary>メッシュの頂点を offset だけずらす（原点を蝶番などへ移す）。</summary>
        public static void Offset(Mesh mesh, Vector3 offset)
        {
            Vector3[] positions = mesh.vertices;
            for (int i = 0; i < positions.Length; i++) positions[i] += offset;
            mesh.vertices = positions;
            mesh.RecalculateBounds();
        }

        private static bool OnPlane(List<Vertex> polygon, float height)
        {
            foreach (Vertex v in polygon)
            {
                if (Mathf.Abs(v.Position.y - height) > 1e-4f) return false;
            }
            return true;
        }

        /// <summary>多角形を y = height の面で切り、keepAbove なら上側、そうでなければ下側を返す（Sutherland–Hodgman）。</summary>
        private static List<Vertex> Clip(List<Vertex> polygon, float height, bool keepAbove)
        {
            var result = new List<Vertex>(polygon.Count + 2);
            for (int i = 0; i < polygon.Count; i++)
            {
                Vertex current = polygon[i];
                Vertex next = polygon[(i + 1) % polygon.Count];
                float dc = current.Position.y - height;
                float dn = next.Position.y - height;
                if (!keepAbove)
                {
                    dc = -dc;
                    dn = -dn;
                }

                bool currentIn = dc >= 0f;
                bool nextIn = dn >= 0f;
                if (currentIn) result.Add(current);
                if (currentIn != nextIn)
                {
                    float t = dc / (dc - dn);
                    result.Add(Vertex.Lerp(current, next, t));
                }
            }

            // 面の上にぴったり載っているだけの（面積の無い）切れ端は捨てる。
            if (result.Count >= 3)
            {
                bool flat = true;
                foreach (Vertex v in result)
                {
                    if (Mathf.Abs(v.Position.y - height) > 1e-5f) flat = false;
                }
                if (flat) result.Clear();
            }
            return result;
        }
    }
}
