using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Builds meshes for the <c>MobileIdleBuilder/EnergyGlow</c> shader: the Physics "energy construct" look
    /// (approved 2026-11-29, Blender mockups in scripts/physics_energy/). Everything is light: soft ribbons along a
    /// path and glowing cards. The shader turns ribbons across the camera and cards toward it, so meshes are built
    /// once (and cached) and read from any camera orbit.
    /// <para>
    /// Mirrors the mockup helpers so shapes port one to one: <see cref="Path"/> = <c>path</c>, <see cref="Orb"/> =
    /// <c>orb</c>, <see cref="Ring"/> = <c>ring</c>, <see cref="Card"/> = <c>card</c>. Sizes are full widths /
    /// diameters in object units. Colours are sRGB as authored; <see cref="ToMesh"/> converts them for the shader.
    /// </para>
    /// </summary>
    public sealed class EnergyMeshBuilder
    {
        private readonly List<Vector3> _pos  = new();
        private readonly List<Vector3> _tan  = new();
        private readonly List<Color>   _col  = new();
        private readonly List<Vector4> _uv0  = new();
        private readonly List<Vector4> _uv1  = new();
        private readonly List<int>     _tris = new();

        public int VertexCount => _pos.Count;

        /// <summary>Blend a colour toward white-hot by <paramref name="h"/> (0..1), like the mockups' <c>heat</c>.</summary>
        public static Color Heat(Color c, float h) =>
            new Color(c.r + (1f - c.r) * h, c.g + (1f - c.g) * h, c.b + (1f - c.b) * h, c.a);

        public static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);

        /// <summary>
        /// A soft ribbon along <paramref name="points"/>. <paramref name="width"/> is the full width (tapered to
        /// 15% at the ends when <paramref name="taper"/>); colour heats from h0 to h1 and alpha runs a0 to a1.
        /// A non-zero <paramref name="flowSpeed"/> (cycles/s) runs bright pulses along it, <paramref name="flowWaves"/>
        /// pulses at a time.
        /// </summary>
        public void Path(IReadOnlyList<Vector3> points, float width, Color color, float h0 = 0.2f, float h1 = 0.2f,
                         float a0 = 0.9f, float a1 = 0.9f, bool taper = true, float flowSpeed = 0f,
                         float flowWaves = 1f, float flowPhase = 0f, float brightness = 1f)
        {
            int n = points.Count;
            if (n < 2) return;
            int baseIndex = _pos.Count;
            for (int i = 0; i < n; i++)
            {
                float s = i / (float)(n - 1);
                var prev = points[Mathf.Max(0, i - 1)];
                var next = points[Mathf.Min(n - 1, i + 1)];
                var tan = next - prev;
                if (tan.sqrMagnitude < 1e-12f) tan = Vector3.right;
                tan.Normalize();
                float w = (taper ? width * Mathf.Sin(Mathf.PI * s) : width) + width * 0.15f;
                var c = Heat(color, Mathf.Lerp(h0, h1, s));
                c.a = Mathf.Lerp(a0, a1, s);
                for (int side = -1; side <= 1; side += 2)
                {
                    _pos.Add(points[i]);
                    _tan.Add(tan);
                    _col.Add(c);
                    _uv0.Add(new Vector4(side, s, w * 0.5f, 0f));
                    _uv1.Add(new Vector4(flowSpeed, flowWaves, flowPhase, brightness));
                }
            }
            for (int i = 0; i < n - 1; i++)
            {
                int a = baseIndex + 2 * i, b = a + 1, c = a + 2, d = a + 3;
                _tris.Add(a); _tris.Add(c); _tris.Add(b);
                _tris.Add(b); _tris.Add(c); _tris.Add(d);
            }
        }

        /// <summary>A camera-facing glow of full diameter <paramref name="size"/>.</summary>
        public void Card(Vector3 centre, float size, Color color, float alpha = 1f, float brightness = 1f)
        {
            int b = _pos.Count;
            var c = color;
            c.a = alpha;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) == 0 ? -1f : 1f;
                float y = (k & 2) == 0 ? -1f : 1f;
                _pos.Add(centre);
                _tan.Add(Vector3.zero);
                _col.Add(c);
                _uv0.Add(new Vector4(x, y, size * 0.5f, 1f));
                _uv1.Add(new Vector4(0f, 1f, 0f, brightness));
            }
            _tris.Add(b); _tris.Add(b + 2); _tris.Add(b + 1);
            _tris.Add(b + 1); _tris.Add(b + 2); _tris.Add(b + 3);
        }

        /// <summary>A soft glow of full diameter <paramref name="size"/> lying flat on the object's XZ plane (a pool of light).</summary>
        public void GroundGlow(Vector3 centre, float size, Color color, float alpha = 1f, float brightness = 1f)
        {
            int b = _pos.Count;
            var c = color;
            c.a = alpha;
            for (int k = 0; k < 4; k++)
            {
                float x = (k & 1) == 0 ? -1f : 1f;
                float y = (k & 2) == 0 ? -1f : 1f;
                _pos.Add(centre);
                _tan.Add(Vector3.zero);
                _col.Add(c);
                _uv0.Add(new Vector4(x, y, size * 0.5f, 2f));
                _uv1.Add(new Vector4(0f, 1f, 0f, brightness));
            }
            _tris.Add(b); _tris.Add(b + 2); _tris.Add(b + 1);
            _tris.Add(b + 1); _tris.Add(b + 2); _tris.Add(b + 3);
        }

        /// <summary>A glowing particle: a wide faint halo plus a bright core (the mockups' <c>orb</c>).</summary>
        public void Orb(Vector3 centre, float size, Color color, float heat = 0.35f, float halo = 2.6f, float alpha = 1f)
        {
            Card(centre, size * halo, Heat(color, heat * 0.5f), 0.35f * alpha);
            Card(centre, size, Heat(color, heat), alpha);
        }

        /// <summary>
        /// A circle (or an arc from <paramref name="arcFrom"/> to <paramref name="arcTo"/> turns) of radius
        /// <paramref name="radius"/> around <paramref name="centre"/>, in the plane facing <paramref name="normal"/>.
        /// </summary>
        public void Ring(Vector3 centre, float radius, Vector3 normal, Color color, float width = 0.03f,
                         float heat = 0.25f, float alpha = 0.85f, int segments = 48, float arcFrom = 0f,
                         float arcTo = 1f, float wobble = 0f, float flowSpeed = 0f, float flowWaves = 1f)
        {
            Basis(normal, out var u, out var v);
            var pts = new List<Vector3>(segments + 1);
            for (int k = 0; k <= segments; k++)
            {
                float t = Mathf.Lerp(arcFrom, arcTo, k / (float)segments);
                float a = t * 2f * Mathf.PI;
                float r = radius * (1f + wobble * Mathf.Sin(a * 5f));
                pts.Add(centre + u * (r * Mathf.Cos(a)) + v * (r * Mathf.Sin(a)));
            }
            bool whole = Mathf.Approximately(arcFrom, 0f) && Mathf.Approximately(arcTo, 1f);
            Path(pts, width, color, heat, heat, alpha, alpha, taper: !whole, flowSpeed: flowSpeed, flowWaves: flowWaves);
        }

        /// <summary>Two unit vectors spanning the plane facing <paramref name="normal"/>.</summary>
        public static void Basis(Vector3 normal, out Vector3 u, out Vector3 v)
        {
            var n = normal.normalized;
            var helper = Mathf.Abs(Vector3.Dot(n, Vector3.up)) < 0.95f ? Vector3.up : Vector3.right;
            u = Vector3.Cross(helper, n).normalized;
            v = Vector3.Cross(n, u).normalized;
        }

        /// <summary>Points on a quadratic Bezier.</summary>
        public static List<Vector3> Bezier(Vector3 p0, Vector3 p1, Vector3 p2, int count = 30)
        {
            var pts = new List<Vector3>(count);
            for (int k = 0; k < count; k++)
            {
                float t = k / (float)(count - 1);
                pts.Add(p0 * ((1 - t) * (1 - t)) + p1 * (2 * (1 - t) * t) + p2 * (t * t));
            }
            return pts;
        }

        /// <summary>The finished mesh (colours converted to the project's colour space).</summary>
        public Mesh ToMesh(string name)
        {
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var cols = new List<Color>(_col.Count);
            foreach (var c in _col)
            {
                var lc = linear ? c.linear : c;
                lc.a = c.a;
                cols.Add(lc);
            }
            var mesh = new Mesh { name = name };
            if (_pos.Count > 65000) mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
            mesh.SetVertices(_pos);
            mesh.SetNormals(_tan);
            mesh.SetColors(cols);
            mesh.SetUVs(0, _uv0);
            mesh.SetUVs(1, _uv1);
            mesh.SetTriangles(_tris, 0);
            // Vertices sit on centrelines / card centres; the shader pushes them out, so pad the bounds.
            var bounds = mesh.bounds;
            float pad = 0f;
            foreach (var uv in _uv0) pad = Mathf.Max(pad, uv.z * 1.5f);
            bounds.Expand(pad * 2f);
            mesh.bounds = bounds;
            return mesh;
        }
    }
}
