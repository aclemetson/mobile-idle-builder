using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Flat-faced crystals for the <c>MobileIdleBuilder/Crystal</c> shader (see it for the vertex layout), built from the
    /// shapes in scripts/chem_matter/mockup_chem_crystal.py. Colours are 0xRRGGBB, from the foot to the tip. One seed
    /// always gives the same mesh.
    /// </summary>
    public sealed class CrystalMeshBuilder
    {
        readonly List<Vector3> _pos = new(), _nrm = new();
        readonly List<Color>   _col = new();
        readonly List<Vector4> _edges = new(), _foot = new();
        readonly List<int>     _tris = new();
        readonly System.Random _rng;

        // the crystal being added
        Vector3 _base, _axis, _centre;
        float   _length, _phase;
        Color   _low, _high;

        /// <summary>Crystals added while this is off never grow, sway or rise (the crust round a building).</summary>
        public bool Moving = true;

        /// <summary>Crystals added while this is on are left out, with every other crystal staying exactly as it was.</summary>
        public bool Hidden;

        public CrystalMeshBuilder(int seed) => _rng = new System.Random(seed);

        public float Range(float a, float b) => a + (b - a) * (float)_rng.NextDouble();

        public static Vector3[] Ring(float radius, float y, int count, float turn = 0f)
        {
            var ring = new Vector3[count];
            for (int i = 0; i < count; i++)
            {
                float a = i / (float)count * 2f * Mathf.PI + turn;
                ring[i] = new Vector3(radius * Mathf.Cos(a), y, radius * Mathf.Sin(a));
            }
            return ring;
        }

        void Begin(Vector3 foot, Vector3 axis, float length, Vector3 centre, int low, int high)
        {
            _base = foot; _axis = axis; _length = length; _centre = centre;
            _phase = Moving ? Range(0f, 1f) : -1f;
            _low = Linear(low);
            _high = Linear(high);
            _high = new Color(Mathf.Pow(_high.r, 1.7f), Mathf.Pow(_high.g, 1.7f), Mathf.Pow(_high.b, 1.7f));   // deeper than on a swatch
        }

        static Color Linear(int rgb) => EnergyMeshBuilder.Hex(rgb).linear;

        /// <summary>A prism with a pointed end (or a flat one).</summary>
        public void Shard(Vector3 foot, Vector3 dir, float length, float radius, int low, int high, int sides = 6, float tip = 0.3f, bool flat = false)
        {
            dir.Normalize();
            var u = Vector3.Cross(dir, new Vector3(0.13f, 0.3f, 1f)).normalized;
            var w = Vector3.Cross(dir, u);
            Begin(foot, dir, length, foot + dir * length * 0.4f, low, high);
            float turn = flat ? Mathf.PI / 6f : Range(0f, 1f);
            var bottom = new Vector3[sides];
            var top = new Vector3[sides];
            for (int k = 0; k < sides; k++)
            {
                float a = (k + turn) / sides * 2f * Mathf.PI;
                var e = (u * Mathf.Cos(a) + w * Mathf.Sin(a)) * (radius * (flat ? 1f : Range(0.88f, 1.08f)));
                bottom[k] = foot + e * (flat ? 1f : 0.78f);
                top[k] = foot + dir * (length * (flat ? 1f : 1f - tip + Range(-0.05f, 0.05f))) + e;
            }
            var point = foot + dir * length + (u * Range(-1f, 1f) + w * Range(-1f, 1f)) * (radius * 0.2f);
            for (int k = 0; k < sides; k++)
            {
                int m = (k + 1) % sides;
                Face(bottom[k], bottom[m], top[m], top[k]);
                if (!flat) Face(top[k], top[m], point);
            }
            if (flat) Face(top);
        }

        public void Cube(Vector3 centre, float half, Quaternion rotation, int low, int high)
        {
            Begin(centre - Vector3.up * half * 1.4f, Vector3.up, half * 2.8f, centre, low, high);
            for (int axis = 0; axis < 3; axis++)
            for (int side = -1; side <= 1; side += 2)
            {
                var n = Vector3.zero; n[axis] = side;
                var a = Vector3.zero; a[(axis + 1) % 3] = 1f;
                var b = Vector3.zero; b[(axis + 2) % 3] = 1f;
                Face(centre + rotation * (n - a - b) * half, centre + rotation * (n + a - b) * half,
                     centre + rotation * (n + a + b) * half, centre + rotation * (n - a + b) * half);
            }
        }

        /// <summary>Pointed at both ends, widest in the middle.</summary>
        public void Gem(Vector3 centre, float radius, float halfHeight, int low, int high, int sides = 6)
        {
            Begin(centre - Vector3.up * halfHeight, Vector3.up, halfHeight * 2f, centre, low, high);
            var belt = Ring(radius, 0f, sides, 0.2f);
            for (int k = 0; k < sides; k++)
            for (int end = -1; end <= 1; end += 2)
                Face(centre + belt[k], centre + belt[(k + 1) % sides], centre + Vector3.up * (halfHeight * end));
        }

        /// <summary>The ground it grows from: a dark crust of little crystals with bigger ones round the rim.
        /// <paramref name="gap"/>: an angle (radians) left open, with no crust in the middle.</summary>
        public void Bed(int low, int high, float radius = 0.36f, int count = 11, float? gap = null, float size = 1f)
        {
            bool moving = Moving;
            Moving = false;
            int dark = Mix(0, low, 0.55f), mid = Mix(low, high, 0.6f);
            if (gap == null)
                for (int i = 0; i < 34; i++)   // a sunflower spread never lines up
                {
                    float a = i * 2.4f, q = radius * 0.86f * Mathf.Sqrt((i + 0.5f) / 34f);
                    var p = new Vector3(q * Mathf.Cos(a), 0f, q * Mathf.Sin(a));
                    Shard(p, new Vector3(p.x * 1.2f + Range(-0.2f, 0.2f), 0.8f, p.z * 1.2f + Range(-0.2f, 0.2f)), Range(0.08f, 0.15f),
                          Range(0.045f, 0.065f), dark, mid, 5, 0.5f);
                }
            for (int i = 0; i < count; i++)
            {
                float a = (i + Range(-0.25f, 0.25f)) / count * 2f * Mathf.PI;
                if (gap != null && Mathf.Abs(Mathf.DeltaAngle(a * Mathf.Rad2Deg, gap.Value * Mathf.Rad2Deg)) < 40f) continue;
                float s = new[] { 0.6f, 0.85f, 1.25f }[_rng.Next(3)] * size;
                var p = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * (radius * 0.9f);
                Shard(p, new Vector3(p.x * 1.7f, 0.6f, p.z * 1.7f), 0.17f * s, 0.058f * Mathf.Pow(s, 0.6f), low, high);
            }
            Moving = moving;
        }

        public static int Mix(int a, int b, float t)
        {
            int c = 0;
            for (int shift = 0; shift <= 16; shift += 8)
                c |= Mathf.RoundToInt(Mathf.Lerp((a >> shift) & 0xFF, (b >> shift) & 0xFF, t)) << shift;
            return c;
        }

        void Face(params Vector3[] p)
        {
            if (Hidden) return;
            var middle = Vector3.zero;
            foreach (var q in p) middle += q / p.Length;
            var normal = Vector3.Cross(p[1] - p[0], p[p.Length - 1] - p[0]).normalized;
            if (Vector3.Dot(normal, middle - _centre) < 0f) { System.Array.Reverse(p); normal = -normal; }

            float tone = Range(0.72f, 1.22f);
            if (p.Length <= 4) { Polygon(p, normal, tone, 0, p.Length); return; }
            for (int i = 0; i < p.Length; i++)   // a fan whose inner edges don't shine
                Polygon(new[] { p[i], p[(i + 1) % p.Length], middle }, normal, tone, 0, 1);
        }

        void Polygon(Vector3[] p, Vector3 normal, float tone, int firstEdge, int edgeCount)
        {
            int start = _pos.Count;
            foreach (var q in p)
            {
                var d = new Vector4(1f, 1f, 1f, 1f);
                for (int e = firstEdge; e < firstEdge + edgeCount; e++)
                {
                    var a = p[e];
                    var along = (p[(e + 1) % p.Length] - a).normalized;
                    d[e] = Vector3.Cross(along, q - a).magnitude;
                }
                float t = Mathf.Clamp01(Vector3.Dot(q - _base, _axis) / _length);
                var c = Color.Lerp(_low, _high, Mathf.Pow(t, 1.5f)) * (tone * Range(0.6f, 1.45f));   // each corner its own tone: light in the stone
                c.a = _phase;
                _pos.Add(q);
                _nrm.Add(normal);
                _col.Add(c);
                _edges.Add(d);
                _foot.Add(new Vector4(_base.x, _base.y, _base.z, t));
            }
            for (int i = 2; i < p.Length; i++) { _tris.Add(start); _tris.Add(start + i - 1); _tris.Add(start + i); }
        }

        public Mesh ToMesh(string name)
        {
            var mesh = new Mesh { name = name };
            mesh.SetVertices(_pos);
            mesh.SetNormals(_nrm);
            mesh.SetColors(_col);
            mesh.SetUVs(0, _edges);
            mesh.SetUVs(1, _foot);
            mesh.SetTriangles(_tris, 0);
            var b = mesh.bounds;
            b.Expand(0.15f);   // the shader moves crystals
            mesh.bounds = b;
            return mesh;
        }
    }
}
