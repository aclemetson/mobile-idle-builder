using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Builds the "flowing energy" field concepts (<see cref="FieldVisualStyle"/> Vortex..FlowLattice)
    /// as one static mesh per style, in unit-tile space (tile spans -0.5..0.5 in X/Z, Y up). All motion
    /// happens in the <c>MobileIdleBuilder/FieldEnergy</c> shader, so the mesh is built once and shared.
    ///
    /// Elements are soft ribbons (three vertices across: transparent edge, opaque centre, transparent
    /// edge) and round glow cards. Per-vertex data the shader reads:
    ///   COLOR     = (heat 0..1 toward white, alpha, occlusion 0..1, brightness)
    ///   TEXCOORD0 = (t along the element 0..1, phase seed 0..1, kind, index)
    ///   TEXCOORD1 = kind-specific parameters (see each Build* method)
    /// Particle cards store their corner offset (camera plane X/Y) in POSITION; the shader places
    /// the card centre from TEXCOORD1.
    /// </summary>
    public static class FieldEnergyMeshBuilder
    {
        public const int KindRibbon   = 0;  // style-driven ribbon (arms, column streaks)
        public const int KindParticle = 1;  // card on a phase path (flecks, droplets, embers)
        public const int KindCrack    = 2;  // floor crack with outward surges
        public const int KindSurface  = 3;  // rippling crackle-sea surface (Voronoi web in the fragment)
        public const int KindDark     = 4;  // occluding disc (vortex eye)
        public const int KindFloor    = 5;  // soft breathing floor glow
        public const int KindRiser    = 6;  // streak that rises and burns out
        public const int KindSpray    = 7;  // spray spike that grows from a base point
        public const int KindLattice  = 8;  // grid line warped into a swirl
        public const int KindBead     = 9;  // bead riding the lattice inward

        private const float Tau = Mathf.PI * 2f;

        private static readonly Dictionary<FieldVisualStyle, Mesh> Cache = new();

        /// <summary>Shared mesh for a concept style (built on first use). Not for <see cref="FieldVisualStyle.WireGrid"/>.</summary>
        public static Mesh GetShared(FieldVisualStyle style)
        {
            if (Cache.TryGetValue(style, out var m) && m != null) return m;
            m = Build(style);
            m.hideFlags = HideFlags.DontSave;
            Cache[style] = m;
            return m;
        }

        /// <summary>Builds a fresh mesh for a concept style. Deterministic for a given <paramref name="seed"/>.</summary>
        public static Mesh Build(FieldVisualStyle style, int seed = 7)
        {
            var b = new Batch(new System.Random(seed));
            switch (style)
            {
                case FieldVisualStyle.Vortex:      BuildVortex(b);      break;
                case FieldVisualStyle.Fountain:    BuildFountain(b);    break;
                case FieldVisualStyle.Updraft:     BuildUpdraft(b);     break;
                case FieldVisualStyle.CrackleSea:  BuildCrackleSea(b);  break;
                case FieldVisualStyle.FlowLattice: BuildFlowLattice(b); break;
                default: throw new ArgumentOutOfRangeException(nameof(style), style, "WireGrid uses FieldWireMeshBuilder");
            }
            return b.ToMesh("FieldEnergy_" + style);
        }

        // ------------------------------------------------------------------ concepts

        /// <summary>A: five spiral arms into a dark eye. Shader turns the spiral (reads as inflow).
        /// Particle params = (start angle, start radius, height, 0).</summary>
        private static void BuildVortex(Batch b)
        {
            const int arms = 5;
            for (int a = 0; a < arms; a++)
            {
                float a0 = a * Tau / arms;
                for (int layer = 0; layer < 2; layer++)
                {
                    float wmul  = layer == 0 ? 1f : 0.35f;
                    float hot   = layer == 0 ? 0.15f : 0.75f;
                    float alpha = layer == 0 ? 0.85f : 1f;
                    var r = b.NewRibbon();
                    const int steps = 48;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = i / (float)steps;
                        Spiral(a0, t, out float rad, out float ang, out float dip);
                        float e = Env(t, 0.25f, 0.35f);
                        float w = (0.03f + 0.13f * Mathf.Pow(Mathf.Sin(Mathf.PI * t), 0.8f)) * wmul;
                        r.Add(new Vector3(rad * Mathf.Cos(ang), 0.06f + dip + layer * 0.004f, rad * Mathf.Sin(ang)),
                              w, hot * e, alpha * e);
                    }
                    b.Ribbon(r, KindRibbon, 0f, a, Vector4.zero);
                }
            }
            // thin streaks between the arms; params.x = 1 -> fade in and out on their own phase
            for (int k = 0; k < 10; k++)
            {
                float a0 = b.Range(0f, Tau);
                float t0 = b.Range(0f, 0.3f), t1 = b.Range(0.6f, 0.9f);
                var r = b.NewRibbon();
                for (int i = 0; i <= 24; i++)
                {
                    float t = Mathf.Lerp(t0, t1, i / 24f);
                    Spiral(a0, t, out float rad, out float ang, out float dip);
                    float e = Env(i / 24f, 0.3f, 0.3f);
                    r.Add(new Vector3(rad * Mathf.Cos(ang), 0.065f + dip, rad * Mathf.Sin(ang)), 0.012f, 0.5f * e, 0.8f * e);
                }
                b.Ribbon(r, KindRibbon, b.Value(), -1, new Vector4(1f, 0f, 0f, 0f));
            }
            for (int k = 0; k < 18; k++)
                b.Card(new Vector4(b.Range(0f, Tau), b.Range(0.34f, 0.46f), b.Range(0.06f, 0.1f), 0f),
                       b.Range(0.025f, 0.05f), 0.6f, 1f, KindParticle, b.Value(), k);
            b.Disc(0.045f, 0.16f, 0f, 1f, KindDark, occlusion: 1f, brightness: 0f);   // the eye, drawn last
        }

        /// <summary>
        /// The Calorimeter's chimney plume: the Vortex language turned upward, four arms spiralling out of a
        /// chimney mouth (at the origin) and widening as they rise to <paramref name="height"/>, with embers
        /// drifting up and out and a white-hot disc in the mouth. Draw with <c>FieldEnergy</c> at <c>_Style</c> 1:
        /// the shader turns the arms about Y and runs their brightness toward t = 0, so each arm is laid out
        /// from its outer tip (t = 0) down to the mouth (t = 1) and the light reads as leaving the chimney.
        /// </summary>
        public static Mesh BuildChimneyVortex(float height = 0.6f, float topRadius = 0.42f, int seed = 11)
        {
            var b = new Batch(new System.Random(seed));
            const int arms = 4;
            for (int a = 0; a < arms; a++)
            {
                float a0 = a * Tau / arms;
                for (int layer = 0; layer < 2; layer++)
                {
                    float wmul  = layer == 0 ? 1f : 0.35f;
                    float hot   = layer == 0 ? 0.2f : 0.8f;
                    float alpha = layer == 0 ? 0.8f : 1f;
                    var r = b.NewRibbon();
                    const int steps = 40;
                    for (int i = 0; i <= steps; i++)
                    {
                        float t = i / (float)steps;          // 0 = outer tip, 1 = mouth
                        float s = 1f - t;                    // rise fraction
                        float rad = 0.05f + (topRadius - 0.05f) * s;
                        float ang = a0 + s * Tau * 1.4f;
                        float e = Env(t, 0.35f, 0.08f);
                        float w = (0.025f + 0.07f * Mathf.Sin(Mathf.PI * Mathf.Clamp01(s * 1.1f))) * wmul;
                        r.Add(new Vector3(rad * Mathf.Cos(ang), height * s + layer * 0.004f, rad * Mathf.Sin(ang)),
                              w, hot * (0.4f + 0.6f * t) + 0.2f * t, alpha * e);
                    }
                    b.Ribbon(r, KindRibbon, 0f, a, Vector4.zero);
                }
            }
            for (int k = 0; k < 12; k++)
                b.Card(new Vector4(b.Range(0f, Tau), b.Range(0.08f, topRadius * 0.8f), b.Range(0.1f, height * 0.9f), 0f),
                       b.Range(0.025f, 0.045f), 0.6f, 1f, KindParticle, b.Value(), k);
            b.Disc(0.005f, 0.09f, 0.95f, 1f, KindFloor);   // white-hot mouth (static under style 1)
            return b.ToMesh("FieldEnergy_ChimneyVortex");
        }

        private static void Spiral(float a0, float t, out float r, out float ang, out float dip)
        {
            r   = 0.47f * (1f - t) + 0.07f;
            ang = a0 + 2.6f * Mathf.Log(0.54f / r) * 1.15f;
            float d = 1f - Mathf.Min(1f, r / 0.5f);
            dip = -0.10f * d * d;
        }

        /// <summary>B: energy column, branching floor cracks, arcing droplets.
        /// Particle params = (angle, reach, lift, 0).</summary>
        private static void BuildFountain(Batch b)
        {
            b.Disc(0.012f, 0.3f, 0.3f, 0.6f, KindFloor);
            for (int k = 0; k < 22; k++)
            {
                float ang = k / 22f * Tau + b.Range(-0.1f, 0.1f);
                float rad = 0.11f + b.Range(-0.015f, 0.015f);
                float h   = b.Range(0.42f, 0.62f);
                float front = 0.55f + 0.45f * Mathf.Max(0f, -Mathf.Sin(ang));   // camera is at -Z
                var r = b.NewRibbon();
                for (int i = 0; i <= 20; i++)
                {
                    float t = i / 20f;
                    float rr = rad * (1f + 0.25f * t);
                    float e = Smooth01((1f - t) / 0.55f);
                    r.Add(new Vector3(rr * Mathf.Cos(ang), 0.02f + h * t, rr * Mathf.Sin(ang)),
                          0.028f * (1f - 0.5f * t), 0.55f * e * front, 0.9f * e * front);
                }
                b.Ribbon(r, KindRibbon, b.Value(), k, Vector4.zero, side: new Vector3(-Mathf.Sin(ang), 0f, Mathf.Cos(ang)));
            }
            for (int k = 0; k < 9; k++)
            {
                float ang = k / 9f * Tau + b.Range(-0.25f, 0.25f);
                Crack(b, new Vector3(0.12f * Mathf.Cos(ang), 0.025f, 0.12f * Mathf.Sin(ang)), ang,
                      b.Range(0.26f, 0.36f), 0.022f, 0, b.Value());
            }
            for (int k = 0; k < 16; k++)
                b.Card(new Vector4(b.Range(0f, Tau), b.Range(0.18f, 0.42f), b.Range(0.6f, 1.2f), 0f),
                       b.Range(0.02f, 0.04f), 0.7f, 1f, KindParticle, b.Value(), k);
        }

        private static void Crack(Batch b, Vector3 start, float ang, float length, float width, int depth, float seed)
        {
            var r = b.NewRibbon();
            var p = start;
            r.Add(p, width, 0.8f, 1f);
            const int steps = 10;
            for (int i = 1; i <= steps; i++)
            {
                ang += b.Range(-0.6f, 0.6f);
                p += new Vector3(Mathf.Cos(ang), 0f, Mathf.Sin(ang)) * (length / steps);
                float t = i / (float)steps;
                float w = width * (1f - t) + 0.004f;
                r.Add(p, w, 0.8f * (1f - t), 1f - t * 0.9f);
                if (depth < 2 && b.Value() < 0.18f)
                    Crack(b, p, ang + (b.Value() < 0.5f ? -1f : 1f) * b.Range(0.5f, 1f),
                          length * (1f - t) * 0.6f, w * 0.8f, depth + 1, seed);
            }
            b.Ribbon(r, KindCrack, seed, depth, Vector4.zero);
        }

        /// <summary>C: streaks rise off the tile and burn out; embers drift up.
        /// Riser params = (speed 1|2, rise, lean, 0). Particle params = (x, z, 0, 0).</summary>
        private static void BuildUpdraft(Batch b)
        {
            b.FloorSquare(0.22f);
            for (int k = 0; k < 18; k++)
            {
                float x = b.Range(-0.4f, 0.4f), z = b.Range(-0.4f, 0.4f);
                float h = b.Range(0.25f, 0.55f), lean = b.Range(0.05f, 0.14f);
                float speed = b.Value() < 0.5f ? 1f : 2f;
                var r = b.NewRibbon();
                for (int i = 0; i <= 20; i++)
                {
                    float t = i / 20f;
                    float e = Smooth01(t / 0.12f) * Smooth01((1f - t) / 0.7f);
                    r.Add(new Vector3(x + lean * t * t * 0.5f, 0.02f + h * t, z),
                          0.035f * Mathf.Pow(1f - t, 0.7f) + 0.003f, 0.65f * (1f - t), 0.95f * e);
                }
                b.Ribbon(r, KindRiser, b.Value(), k, new Vector4(speed, 0.45f, lean, 0f), side: Vector3.right);
            }
            for (int k = 0; k < 24; k++)
                b.Card(new Vector4(b.Range(-0.45f, 0.45f), b.Range(-0.45f, 0.45f), 0f, 0f),
                       b.Range(0.02f, 0.04f), 0.7f, 1f, KindParticle, b.Value(), k);
        }

        /// <summary>D: rippling surface (waves + Voronoi web in the shader) with spray spikes.
        /// Spray params = (base x, base y, base z, 0).</summary>
        private static void BuildCrackleSea(Batch b)
        {
            const int n = 40;
            int baseIdx = b.VertexCount;
            for (int j = 0; j <= n; j++)
            for (int i = 0; i <= n; i++)
            {
                float x = -0.48f + 0.96f * i / n, z = -0.48f + 0.96f * j / n;
                float edge = Smooth01((0.48f - Mathf.Abs(x)) / 0.12f) * Smooth01((0.48f - Mathf.Abs(z)) / 0.12f);
                b.Vertex(new Vector3(x, 0.06f, z), 0f, edge, 0f, 1f, 0f, 0f, KindSurface, 0f, Vector4.zero);
            }
            for (int j = 0; j < n; j++)
            for (int i = 0; i < n; i++)
            {
                int a = baseIdx + j * (n + 1) + i;
                b.Quad(a, a + 1, a + n + 2, a + n + 1);
            }
            for (int k = 0; k < 7; k++)
            {
                float x = b.Range(-0.35f, 0.35f), z = b.Range(-0.35f, 0.35f);
                float seed = b.Value();
                for (int s = 0; s < 4; s++)
                {
                    float ang = b.Range(0f, Tau), h = b.Range(0.08f, 0.22f);
                    var r = b.NewRibbon();
                    for (int i = 0; i <= 8; i++)
                    {
                        float t = i / 8f;
                        r.Add(new Vector3(x + 0.06f * t * Mathf.Cos(ang), 0.08f + h * t, z + 0.06f * t * Mathf.Sin(ang)),
                              0.016f * (1f - t) + 0.002f, 0.8f, 1f - t);
                    }
                    b.Ribbon(r, KindSpray, seed, k, new Vector4(x, 0.08f, z, 0f), side: Vector3.right);
                }
            }
        }

        /// <summary>E: today's grid, warped into a breathing swirl in the shader; beads ride inward.
        /// Bead params = (angle, 0, 0, 0).</summary>
        private static void BuildFlowLattice(Batch b)
        {
            const int res = 8;
            const float size = 0.96f;
            for (int axis = 0; axis < 2; axis++)
            for (int i = 0; i <= res; i++)
            {
                float k = -size / 2f + size * i / res;
                var r = b.NewRibbon();
                for (int j = 0; j <= 48; j++)
                {
                    float m = -size / 2f + size * j / 48f;
                    float x = axis == 0 ? m : k, z = axis == 0 ? k : m;
                    float edge = Smooth01((0.48f - Mathf.Max(Mathf.Abs(x), Mathf.Abs(z))) / 0.1f) * 0.7f + 0.3f;
                    r.Add(new Vector3(x, 0.03f, z), 0.022f, 0f, 0.95f * edge);
                }
                b.Ribbon(r, KindLattice, 0f, i, Vector4.zero);
            }
            for (int k = 0; k < 12; k++)
                b.Card(new Vector4(b.Range(0f, Tau), 0f, 0f, 0f), 0.05f, 0.8f, 1f, KindBead, b.Value(), k);
        }

        // ------------------------------------------------------------------ helpers

        public static float Smooth01(float x)
        {
            x = Mathf.Clamp01(x);
            return x * x * (3f - 2f * x);
        }

        /// <summary>0 at both ends of 0..1, 1 in the middle.</summary>
        public static float Env(float t, float fadeIn, float fadeOut) =>
            Smooth01(t / fadeIn) * Smooth01((1f - t) / fadeOut);

        private sealed class RibbonPoints
        {
            public readonly List<Vector3> P = new();
            public readonly List<float> W = new(), Heat = new(), Alpha = new();

            public void Add(Vector3 p, float w, float heat, float alpha)
            {
                P.Add(p); W.Add(w); Heat.Add(heat); Alpha.Add(alpha);
            }
        }

        private sealed class Batch
        {
            private readonly System.Random _rng;
            private readonly List<Vector3> _v = new();
            private readonly List<Color> _c = new();
            private readonly List<Vector4> _uv0 = new(), _uv1 = new();
            private readonly List<int> _tri = new();

            public Batch(System.Random rng) { _rng = rng; }

            public int VertexCount => _v.Count;
            public float Value() => (float)_rng.NextDouble();
            public float Range(float a, float b) => a + (b - a) * Value();
            public RibbonPoints NewRibbon() => new();

            public void Vertex(Vector3 p, float heat, float alpha, float occlusion, float brightness,
                               float t, float seed, int kind, float index, Vector4 prm)
            {
                _v.Add(p);
                _c.Add(new Color(heat, alpha, occlusion, brightness));
                _uv0.Add(new Vector4(t, seed, kind, index));
                _uv1.Add(prm);
            }

            public void Quad(int a, int b, int c, int d)
            {
                _tri.Add(a); _tri.Add(b); _tri.Add(c);
                _tri.Add(a); _tri.Add(c); _tri.Add(d);
            }

            /// <summary>Soft strip: each point gives left/right edge vertices (alpha 0) and a centre vertex.
            /// <paramref name="side"/> fixes the width direction; otherwise it lies flat (perpendicular to the tangent and up).</summary>
            public void Ribbon(RibbonPoints r, int kind, float seed, float index, Vector4 prm, Vector3? side = null)
            {
                int n = r.P.Count;
                int b0 = _v.Count;
                for (int i = 0; i < n; i++)
                {
                    Vector3 tan = (r.P[Mathf.Min(i + 1, n - 1)] - r.P[Mathf.Max(i - 1, 0)]).normalized;
                    Vector3 s;
                    if (side.HasValue)
                        s = (side.Value - tan * Vector3.Dot(side.Value, tan)).normalized;
                    else
                    {
                        s = Vector3.Cross(tan, Vector3.up);
                        s = s.sqrMagnitude < 1e-8f ? Vector3.right : s.normalized;
                    }
                    float t = n > 1 ? i / (float)(n - 1) : 0f;
                    Vector3 half = s * (r.W[i] * 0.5f);
                    Vertex(r.P[i] - half, r.Heat[i], 0f, 0f, 1f, t, seed, kind, index, prm);
                    Vertex(r.P[i] + half, r.Heat[i], 0f, 0f, 1f, t, seed, kind, index, prm);
                    Vertex(r.P[i],        r.Heat[i], r.Alpha[i], 0f, 1f, t, seed, kind, index, prm);
                }
                for (int i = 0; i < n - 1; i++)
                {
                    int l0 = b0 + 3 * i, r0 = l0 + 1, m0 = l0 + 2;
                    int l1 = l0 + 3, r1 = l1 + 1, m1 = l1 + 2;
                    Quad(l0, m0, m1, l1);
                    Quad(m0, r0, r1, m1);
                }
            }

            /// <summary>Round glow card. POSITION holds the corner offset in the camera plane (X right, Y up);
            /// the shader computes the centre from <paramref name="prm"/>.</summary>
            public void Card(Vector4 prm, float size, float heat, float alpha, int kind, float seed, float index)
            {
                const int seg = 10;
                int c = _v.Count;
                Vertex(Vector3.zero, heat, alpha, 0f, 1f, 0f, seed, kind, index, prm);
                for (int i = 0; i < seg; i++)
                {
                    float a = i / (float)seg * Tau;
                    Vertex(new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * (size * 0.5f), heat, 0f, 0f, 1f, 1f, seed, kind, index, prm);
                }
                for (int i = 0; i < seg; i++)
                {
                    _tri.Add(c); _tri.Add(c + 1 + i); _tri.Add(c + 1 + (i + 1) % seg);
                }
            }

            public void Disc(float y, float radius, float heat, float alpha, int kind, float occlusion = 0f, float brightness = 1f)
            {
                const int seg = 32;
                int c = _v.Count;
                Vertex(new Vector3(0f, y, 0f), heat, alpha, occlusion, brightness, 0f, 0f, kind, 0f, Vector4.zero);
                for (int i = 0; i < seg; i++)
                {
                    float a = i / (float)seg * Tau;
                    Vertex(new Vector3(radius * Mathf.Cos(a), y, radius * Mathf.Sin(a)), heat, 0f, occlusion, brightness,
                           1f, 0f, kind, 0f, Vector4.zero);
                }
                for (int i = 0; i < seg; i++)
                {
                    _tri.Add(c); _tri.Add(c + 1 + i); _tri.Add(c + 1 + (i + 1) % seg);
                }
            }

            /// <summary>Soft square floor glow that fades toward the tile edge.</summary>
            public void FloorSquare(float alpha)
            {
                const int n = 8;
                int b0 = _v.Count;
                for (int j = 0; j <= n; j++)
                for (int i = 0; i <= n; i++)
                {
                    float x = -0.5f + i / (float)n, z = -0.5f + j / (float)n;
                    float e = Smooth01((0.5f - Mathf.Abs(x)) / 0.35f) * Smooth01((0.5f - Mathf.Abs(z)) / 0.35f);
                    Vertex(new Vector3(x, 0.012f, z), 0f, alpha * e, 0f, 1f, 0f, 0f, KindFloor, 0f, Vector4.zero);
                }
                for (int j = 0; j < n; j++)
                for (int i = 0; i < n; i++)
                {
                    int a = b0 + j * (n + 1) + i;
                    Quad(a, a + 1, a + n + 2, a + n + 1);
                }
            }

            public Mesh ToMesh(string name)
            {
                var mesh = new Mesh { name = name };
                if (_v.Count > 65535) mesh.indexFormat = IndexFormat.UInt32;
                mesh.SetVertices(_v);
                mesh.SetColors(_c);
                mesh.SetUVs(0, _uv0);
                mesh.SetUVs(1, _uv1);
                mesh.SetTriangles(_tri, 0);
                // the shader moves vertices (rising streaks, pops), so the bounds cover the whole column
                mesh.bounds = new Bounds(new Vector3(0f, 0.6f, 0f), new Vector3(1.8f, 1.6f, 1.8f));
                return mesh;
            }
        }
    }
}
