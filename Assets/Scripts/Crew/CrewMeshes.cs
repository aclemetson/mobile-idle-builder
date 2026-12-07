using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Code-built placeholder meshes for the crew spike: a low-poly worker figure (well under 600
    /// triangles), a pixel "?" marker, a unit cube and a ground quad. Flat-shaded (split vertices).
    /// The worker stands on y = 0, about 0.8 cells tall, facing +Z.
    /// </summary>
    public static class CrewMeshes
    {
        public static Mesh Worker()
        {
            var b = new Builder();
            // legs
            b.Box(new Vector3(-0.07f, 0.16f, 0f), new Vector3(0.09f, 0.32f, 0.1f));
            b.Box(new Vector3( 0.07f, 0.16f, 0f), new Vector3(0.09f, 0.32f, 0.1f));
            // torso: 8-sided cylinder, slightly wider at the shoulders
            b.Cylinder(new Vector3(0f, 0.30f, 0f), 0.15f, 0.17f, 0.28f, 8);
            // arms
            b.Box(new Vector3(-0.21f, 0.44f, 0f), new Vector3(0.07f, 0.26f, 0.08f));
            b.Box(new Vector3( 0.21f, 0.44f, 0f), new Vector3(0.07f, 0.26f, 0.08f));
            // head: low-poly sphere
            b.Sphere(new Vector3(0f, 0.68f, 0f), 0.11f, 8, 6);
            // nose block so the facing reads from above
            b.Box(new Vector3(0f, 0.66f, 0.11f), new Vector3(0.04f, 0.04f, 0.04f));
            return b.ToMesh("CrewWorker");
        }

        /// <summary>A "?" made of square pixels in the XY plane, centred on the origin, about 0.4 tall, facing -Z.</summary>
        public static Mesh QuestionMark()
        {
            string[] rows =
            {
                ".###.",
                "#...#",
                "....#",
                "...#.",
                "..#..",
                ".....",
                "..#..",
            };
            const float px = 0.06f;
            var b = new Builder();
            for (int r = 0; r < rows.Length; r++)
            for (int c = 0; c < rows[r].Length; c++)
            {
                if (rows[r][c] != '#') continue;
                float x = (c - 2) * px;
                float y = (3 - r) * px;
                b.Box(new Vector3(x, y, 0f), new Vector3(px, px, px * 0.5f));
            }
            return b.ToMesh("CrewQuestionMark");
        }

        public static Mesh Cube()
        {
            var b = new Builder();
            b.Box(new Vector3(0f, 0.5f, 0f), Vector3.one); // base on y = 0
            return b.ToMesh("CrewCube");
        }

        public static Mesh Quad()
        {
            var m = new Mesh { name = "CrewGround" };
            m.vertices  = new[] { new Vector3(0, 0, 0), new Vector3(0, 0, 1), new Vector3(1, 0, 1), new Vector3(1, 0, 0) };
            m.normals   = new[] { Vector3.up, Vector3.up, Vector3.up, Vector3.up };
            m.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            m.RecalculateBounds();
            return m;
        }

        public static int TriangleCount(Mesh m) => (int)(m.GetIndexCount(0) / 3);

        sealed class Builder
        {
            readonly List<Vector3> _v = new List<Vector3>();
            readonly List<Vector3> _n = new List<Vector3>();
            readonly List<int> _t = new List<int>();

            void Tri(Vector3 a, Vector3 b, Vector3 c)
            {
                var n = Vector3.Cross(b - a, c - a).normalized;
                int i = _v.Count;
                _v.Add(a); _v.Add(b); _v.Add(c);
                _n.Add(n); _n.Add(n); _n.Add(n);
                _t.Add(i); _t.Add(i + 1); _t.Add(i + 2);
            }

            void QuadFace(Vector3 a, Vector3 b, Vector3 c, Vector3 d) { Tri(a, b, c); Tri(a, c, d); }

            public void Box(Vector3 centre, Vector3 size)
            {
                var e = size * 0.5f;
                Vector3 P(float x, float y, float z) => centre + new Vector3(x * e.x, y * e.y, z * e.z);
                QuadFace(P(-1, -1, -1), P(-1, 1, -1), P(1, 1, -1), P(1, -1, -1)); // -Z
                QuadFace(P(1, -1, 1), P(1, 1, 1), P(-1, 1, 1), P(-1, -1, 1));     // +Z
                QuadFace(P(-1, -1, 1), P(-1, 1, 1), P(-1, 1, -1), P(-1, -1, -1)); // -X
                QuadFace(P(1, -1, -1), P(1, 1, -1), P(1, 1, 1), P(1, -1, 1));     // +X
                QuadFace(P(-1, 1, -1), P(-1, 1, 1), P(1, 1, 1), P(1, 1, -1));     // +Y
                QuadFace(P(-1, -1, 1), P(-1, -1, -1), P(1, -1, -1), P(1, -1, 1)); // -Y
            }

            public void Cylinder(Vector3 baseCentre, float rBottom, float rTop, float height, int sides)
            {
                var top = baseCentre + Vector3.up * height;
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    var d0 = new Vector3(Mathf.Sin(a0), 0, Mathf.Cos(a0));
                    var d1 = new Vector3(Mathf.Sin(a1), 0, Mathf.Cos(a1));
                    var b0 = baseCentre + d0 * rBottom; var b1 = baseCentre + d1 * rBottom;
                    var t0 = top + d0 * rTop;           var t1 = top + d1 * rTop;
                    QuadFace(b0, b1, t1, t0);
                    Tri(top, t0, t1);
                    Tri(baseCentre, b1, b0);
                }
            }

            public void Sphere(Vector3 centre, float r, int seg, int rings)
            {
                for (int j = 0; j < rings; j++)
                {
                    float v0 = Mathf.PI * j / rings, v1 = Mathf.PI * (j + 1) / rings;
                    for (int i = 0; i < seg; i++)
                    {
                        float u0 = Mathf.PI * 2f * i / seg, u1 = Mathf.PI * 2f * (i + 1) / seg;
                        Vector3 S(float u, float v) => centre + r * new Vector3(Mathf.Sin(v) * Mathf.Sin(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Cos(u));
                        var a = S(u0, v0); var b = S(u1, v0); var c = S(u1, v1); var d = S(u0, v1);
                        if (j == 0) Tri(a, d, c);
                        else if (j == rings - 1) Tri(a, d, b);
                        else QuadFace(a, d, c, b);
                    }
                }
            }

            public Mesh ToMesh(string name)
            {
                var m = new Mesh { name = name };
                m.SetVertices(_v);
                m.SetNormals(_n);
                m.SetTriangles(_t, 0);
                m.RecalculateBounds();
                return m;
            }
        }
    }
}
