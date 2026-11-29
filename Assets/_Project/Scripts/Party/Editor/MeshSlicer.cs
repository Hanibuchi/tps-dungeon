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

        /// <summary>
        /// 裏側にも面を張る（三角形を逆回りに、法線を反対にした写しを足す）。
        /// 外側の殻しかない部品（宝箱のふた）を開いて内側から見たとき、裏面が描かれず透けて見えないように。
        /// </summary>
        public static void MakeDoubleSided(Mesh mesh)
        {
            Vector3[] positions = mesh.vertices;
            Vector3[] normals = mesh.normals;
            Vector2[] uvs = mesh.uv;
            Color[] colors = mesh.colors;
            int[] triangles = mesh.triangles;
            int n = positions.Length;
            bool hasNormals = normals != null && normals.Length == n;
            bool hasUv = uvs != null && uvs.Length == n;
            bool hasColors = colors != null && colors.Length == n;

            var newPositions = new Vector3[n * 2];
            var newNormals = new Vector3[n * 2];
            var newUvs = new Vector2[n * 2];
            var newColors = new Color[n * 2];
            for (int i = 0; i < n; i++)
            {
                newPositions[i] = newPositions[i + n] = positions[i];
                Vector3 normal = hasNormals ? normals[i] : Vector3.up;
                newNormals[i] = normal;
                newNormals[i + n] = -normal;
                newUvs[i] = newUvs[i + n] = hasUv ? uvs[i] : Vector2.zero;
                newColors[i] = newColors[i + n] = hasColors ? colors[i] : Color.white;
            }

            var newTriangles = new int[triangles.Length * 2];
            for (int t = 0; t < triangles.Length; t += 3)
            {
                newTriangles[t] = triangles[t];
                newTriangles[t + 1] = triangles[t + 1];
                newTriangles[t + 2] = triangles[t + 2];
                // 裏側は逆回り。
                newTriangles[triangles.Length + t] = triangles[t] + n;
                newTriangles[triangles.Length + t + 1] = triangles[t + 2] + n;
                newTriangles[triangles.Length + t + 2] = triangles[t + 1] + n;
            }

            mesh.Clear();
            if (newPositions.Length > 65535) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.vertices = newPositions;
            mesh.normals = newNormals;
            if (hasUv) mesh.uv = newUvs;
            if (hasColors) mesh.colors = newColors;
            mesh.triangles = newTriangles;
            mesh.RecalculateBounds();
            if (hasUv) mesh.RecalculateTangents();
        }

        /// <summary>src の中身を dst へ写す（アセットの guid を変えずに中身だけ差し替えるため）。</summary>
        public static void CopyInto(Mesh src, Mesh dst)
        {
            dst.Clear();
            dst.indexFormat = src.indexFormat;
            dst.vertices = src.vertices;
            dst.normals = src.normals;
            if (src.uv != null && src.uv.Length == src.vertexCount) dst.uv = src.uv;
            if (src.colors != null && src.colors.Length == src.vertexCount) dst.colors = src.colors;
            if (src.tangents != null && src.tangents.Length == src.vertexCount) dst.tangents = src.tangents;
            dst.triangles = src.triangles;
            dst.RecalculateBounds();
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
