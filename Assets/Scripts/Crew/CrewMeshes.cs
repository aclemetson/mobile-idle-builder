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

        /// <summary>Detail levels for the device test: 0 = the spike's 172-tri stand-in, 1 = concept A (~520 tris),
        /// 2 = concept A+ (~2.2k tris: round limbs, joints, a face, thumbs, rounded boots). Same size and facing.</summary>
        public const int DetailLevels = 3;
        public static readonly string[] DetailNames = { "stand-in", "A", "A+" };

        public static Mesh Worker(int detail)
        {
            if (detail <= 0) return Worker();
            bool hi = detail >= 2;
            int s = hi ? 10 : 6;          // limb sides
            int ts = hi ? 12 : 8;         // torso sides
            var b = new Builder();
            float footY = 0.05f, kneeY = 0.15f, hipY = 0.27f, chestY = 0.46f;
            var head = new Vector3(0f, 0.6f, 0f);
            const float hr = 0.13f;

            for (int side = -1; side <= 1; side += 2)
            {
                var hip   = new Vector3(side * 0.06f, hipY, 0f);
                var knee  = new Vector3(side * 0.065f, kneeY, 0.01f);
                var ankle = new Vector3(side * 0.065f, footY, 0f);
                b.Limb(hip, knee, 0.05f, 0.045f, s);
                b.Limb(knee, ankle, 0.045f, 0.04f, s);
                if (hi)
                {
                    b.Ellipsoid(knee, new Vector3(0.045f, 0.045f, 0.045f), s, 5);
                    b.Ellipsoid(new Vector3(side * 0.065f, 0.035f, 0.025f), new Vector3(0.05f, 0.035f, 0.075f), s, 5);
                }
                else b.Box(new Vector3(side * 0.065f, 0.025f, 0.02f), new Vector3(0.08f, 0.05f, 0.13f));

                var sh    = new Vector3(side * 0.14f, 0.45f, 0f);
                var elbow = new Vector3(side * 0.17f, 0.34f, 0.03f);
                var wrist = new Vector3(side * 0.16f, 0.25f, 0.06f);
                b.Limb(sh, elbow, 0.04f, 0.036f, s);
                b.Limb(elbow, wrist, 0.036f, 0.032f, s);
                var hand = wrist + new Vector3(0f, -0.03f, 0.01f);
                if (hi)
                {
                    b.Ellipsoid(sh, Vector3.one * 0.046f, s, 5);
                    b.Ellipsoid(elbow, Vector3.one * 0.036f, s, 5);
                    b.Ellipsoid(hand, Vector3.one * 0.045f, s, 5);
                    b.Ellipsoid(hand + new Vector3(-side * 0.02f, 0.01f, 0.035f), Vector3.one * 0.02f, 8, 5);   // thumb
                }
                else b.Ellipsoid(hand, Vector3.one * 0.045f, 6, 3);
            }

            // torso: pelvis -> chest, then a shoulder cap
            b.Limb(new Vector3(0f, hipY - 0.03f, 0f), new Vector3(0f, chestY, 0f), 0.11f, 0.14f, ts);
            b.Limb(new Vector3(0f, chestY, 0f), new Vector3(0f, chestY + 0.035f, 0f), 0.14f, 0.1f, ts);

            // head + hat (a hard hat: dome + brim)
            if (hi) b.Limb(new Vector3(0f, chestY, 0f), head, 0.045f, 0.045f, 8);
            b.Ellipsoid(head, new Vector3(hr, hr * 1.02f, hr * 0.95f), hi ? 16 : 8, hi ? 8 : 6);
            var hatBase = head + new Vector3(0f, hr * 0.3f, 0f);
            b.Ellipsoid(hatBase + new Vector3(0f, 0.005f, 0f), new Vector3(hr * 1.04f, hr * 0.95f, hr * 1.04f), hi ? 16 : 8, hi ? 7 : 4);
            b.Limb(hatBase - new Vector3(0f, 0.01f, 0f), hatBase + new Vector3(0f, 0.005f, 0f), hr * 1.2f, hr * 1.18f, hi ? 16 : 8);
            if (hi)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    b.Ellipsoid(head + new Vector3(side * hr * 0.36f, 0.005f, hr * 0.84f), new Vector3(0.016f, 0.02f, 0.01f), 8, 5);   // eye
                    b.Ellipsoid(head + new Vector3(side * hr * 0.98f, -0.005f, 0f), new Vector3(0.012f, 0.024f, 0.02f), 8, 5);         // ear
                }
                b.Ellipsoid(head + new Vector3(0f, -hr * 0.18f, hr * 0.92f), Vector3.one * 0.02f, 8, 5);                                 // nose
            }

            // tool in the right hand (a hammer)
            var grip = new Vector3(0.16f, 0.22f, 0.07f);
            b.Limb(grip - new Vector3(0f, 0.05f, 0f), grip + new Vector3(0f, 0.15f, 0.04f), 0.012f, 0.012f, hi ? 8 : 6);
            b.Box(grip + new Vector3(0f, 0.16f, 0.045f), new Vector3(0.1f, 0.05f, 0.05f));
            return b.ToMesh("CrewWorker_" + DetailNames[Mathf.Min(detail, DetailLevels - 1)]);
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

        internal sealed class Builder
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

            /// <summary>Capped tapered cylinder from a to b (radius r1 at a, r2 at b). 4 x sides triangles.</summary>
            public void Limb(Vector3 a, Vector3 b, float r1, float r2, int sides)
            {
                var axis = b - a;
                if (axis.sqrMagnitude < 1e-10f) return;
                var rot = Quaternion.FromToRotation(Vector3.up, axis.normalized);
                for (int i = 0; i < sides; i++)
                {
                    float a0 = i * Mathf.PI * 2f / sides, a1 = (i + 1) * Mathf.PI * 2f / sides;
                    var d0 = rot * new Vector3(Mathf.Sin(a0), 0, Mathf.Cos(a0));
                    var d1 = rot * new Vector3(Mathf.Sin(a1), 0, Mathf.Cos(a1));
                    var b0 = a + d0 * r1; var b1 = a + d1 * r1;
                    var t0 = b + d0 * r2; var t1 = b + d1 * r2;
                    QuadFace(b0, b1, t1, t0);
                    Tri(b, t0, t1);
                    Tri(a, b1, b0);
                }
            }

            /// <summary>Sphere scaled per axis. 2 x seg x (rings - 1) triangles.</summary>
            public void Ellipsoid(Vector3 centre, Vector3 radii, int seg, int rings)
            {
                for (int j = 0; j < rings; j++)
                {
                    float v0 = Mathf.PI * j / rings, v1 = Mathf.PI * (j + 1) / rings;
                    for (int i = 0; i < seg; i++)
                    {
                        float u0 = Mathf.PI * 2f * i / seg, u1 = Mathf.PI * 2f * (i + 1) / seg;
                        Vector3 S(float u, float v) => centre + Vector3.Scale(radii, new Vector3(Mathf.Sin(v) * Mathf.Sin(u), Mathf.Cos(v), Mathf.Sin(v) * Mathf.Cos(u)));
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
