using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Builds the trucks' road (<see cref="CrewTruckRoute"/>) as one mesh in the MetalForge vertex layout (colour rgb +
    /// metallic, uv0 emission, uv1 roughness / heat / part): asphalt lanes from the dock down to the shore, a concrete turning
    /// pad on piles, an arched bridge with rust-red rails over the water ring, and a stone tunnel portal set into the near
    /// hills with a black mouth and two lamps. The portal's headwall is real geometry, so it hides a truck that has driven
    /// past it (the hills behind it are only the sky).
    /// </summary>
    public static class CrewRoadMesh
    {
        static readonly Color Asphalt  = new Color(0.10f, 0.095f, 0.095f);
        static readonly Color Paint    = new Color(0.92f, 0.90f, 0.84f);
        static readonly Color Yellow   = new Color(0.86f, 0.62f, 0.10f);
        static readonly Color Concrete = new Color(0.40f, 0.38f, 0.35f);
        static readonly Color Rust     = new Color(0.50f, 0.13f, 0.06f);
        static readonly Color Stone    = new Color(0.36f, 0.27f, 0.21f);
        static readonly Color StoneDk  = new Color(0.22f, 0.16f, 0.12f);
        static readonly Color Mouth    = new Color(0f, 0f, 0f);
        static readonly Color Lamp     = new Color(1.0f, 0.72f, 0.35f);

        sealed class Builder
        {
            public readonly List<Vector3> Pos = new();
            public readonly List<Vector3> Nrm = new();
            public readonly List<Color32> Col = new();
            public readonly List<Vector4> Emit = new();
            public readonly List<Vector4> Data = new();
            public readonly List<int> Tris = new();

            public void Box(Vector3 centre, Vector3 size, Quaternion rot, Color c, float metal = 0f, float rough = 0.85f, Color emit = default)
            {
                var h = size * 0.5f;
                for (int f = 0; f < 6; f++)
                {
                    var lin = c.linear;   // the colours here are sRGB; vertex colours reach the shader as they are (linear project)
                int axis = f / 2;
                    float sign = (f % 2 == 0) ? 1f : -1f;
                    var n = Vector3.zero; n[axis] = sign;
                    var u = Vector3.zero; u[(axis + 1) % 3] = 1f;
                    var v = Vector3.zero; v[(axis + 2) % 3] = 1f;
                    int start = Pos.Count;
                    for (int k = 0; k < 4; k++)
                    {
                        float su = (k == 0 || k == 3) ? -1f : 1f;
                        float sv = (k < 2) ? -1f : 1f;
                        var local = Vector3.Scale(n, h) + Vector3.Scale(u * su, h) + Vector3.Scale(v * sv, h);
                        Pos.Add(centre + rot * local);
                        Nrm.Add(rot * n);
                        Col.Add(new Color(lin.r, lin.g, lin.b, metal));
                        Emit.Add(new Vector4(emit.r, emit.g, emit.b, 0f));
                        Data.Add(new Vector4(rough, 0f, 0f, 0f));
                    }
                    // u x v = n for the +sign faces; flip the winding for the - faces (clockwise front faces in Unity)
                    if (sign > 0f) { Tris.Add(start); Tris.Add(start + 2); Tris.Add(start + 1); Tris.Add(start); Tris.Add(start + 3); Tris.Add(start + 2); }
                    else           { Tris.Add(start); Tris.Add(start + 1); Tris.Add(start + 2); Tris.Add(start); Tris.Add(start + 2); Tris.Add(start + 3); }
                }
            }

            public void Box(Vector3 min, Vector3 max, Color c, float metal = 0f, float rough = 0.85f, Color emit = default) =>
                Box((min + max) * 0.5f, max - min, Quaternion.identity, c, metal, rough, emit);

            public Mesh ToMesh()
            {
                var m = new Mesh { name = "CrewRoad", hideFlags = HideFlags.DontSave };
                if (Pos.Count > 65000) m.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                m.SetVertices(Pos);
                m.SetNormals(Nrm);
                m.SetColors(Col);
                m.SetUVs(0, Emit);
                m.SetUVs(1, Data);
                m.SetTriangles(Tris, 0);
                m.RecalculateBounds();
                return m;
            }
        }

        public static Mesh Build(CrewTruckRoute r)
        {
            var b = new Builder();
            float top = CrewTruckRoute.RoadY;
            const float paintH = 0.006f;

            // the road in front of the dock: asphalt across the dock's columns, from its front down to the shore
            b.Box(new Vector3(r.RoadMinX, top - 0.06f, r.ShoreZ - 0.05f), new Vector3(r.RoadMaxX, top, r.DockFrontZ), Asphalt, 0f, 0.95f);
            for (int s = 0; s < 2; s++)   // yellow edge lines
            {
                float x = s == 0 ? r.RoadMinX + 0.08f : r.RoadMaxX - 0.08f;
                b.Box(new Vector3(x - 0.03f, top, r.ShoreZ), new Vector3(x + 0.03f, top + paintH, r.DockFrontZ - 0.05f), Yellow, 0f, 0.6f);
            }
            // dashed white lines between the four bay lanes
            float pitch = (r.RoadMaxX - r.RoadMinX) / 4f;
            for (int k = 1; k < 4; k++)
            {
                float x = r.RoadMinX + k * pitch;
                for (float z = r.DockFrontZ - 0.3f; z > r.ShoreZ + 0.2f; z -= 0.75f)
                    b.Box(new Vector3(x - 0.025f, top, z - 0.4f), new Vector3(x + 0.025f, top + paintH, z), Paint, 0f, 0.6f);
            }

            // the turning pad: concrete on piles at the shore
            b.Box(new Vector3(r.PadMinX, top - 0.25f, r.PadEndZ), new Vector3(r.PadMaxX, top, r.ShoreZ), Concrete, 0f, 0.9f);
            for (int ix = 0; ix < 4; ix++)
            {
                float x = Mathf.Lerp(r.PadMinX + 0.3f, r.PadMaxX - 0.3f, ix / 3f);
                b.Box(new Vector3(x - 0.12f, -0.6f, r.PadEndZ + 0.1f), new Vector3(x + 0.12f, top - 0.2f, r.PadEndZ + 0.34f), StoneDk, 0f, 0.9f);
            }
            foreach (float x in new[] { r.PadMinX + 0.2f, r.PadMaxX - 0.2f })   // bollards on the pad's outer corners
                b.Box(new Vector3(x - 0.06f, top, r.PadEndZ + 0.14f), new Vector3(x + 0.06f, top + 0.32f, r.PadEndZ + 0.26f), Yellow, 0f, 0.5f);
            // a yellow centre line from the pad onto the bridge
            b.Box(new Vector3(r.MiddleX - 0.025f, top + 0.004f, r.PadEndZ), new Vector3(r.MiddleX + 0.025f, top + 0.004f + paintH, r.PadEndZ + 1.2f), Yellow, 0f, 0.6f);

            // the bridge: an arched deck in short slabs, rust-red rails and two piers
            const int Slabs = 16;
            float half = 0.95f;
            for (int i = 0; i < Slabs; i++)
            {
                float z0 = Mathf.Lerp(r.PadEndZ, r.HillZ, i / (float)Slabs);
                float z1 = Mathf.Lerp(r.PadEndZ, r.HillZ, (i + 1) / (float)Slabs);
                float y0 = r.Height(z0), y1 = r.Height(z1);
                var mid = new Vector3(r.MiddleX, (y0 + y1) * 0.5f - 0.05f, (z0 + z1) * 0.5f);
                float len = Mathf.Sqrt((z1 - z0) * (z1 - z0) + (y1 - y0) * (y1 - y0)) + 0.02f;
                var rot = Quaternion.Euler(Mathf.Atan2(y1 - y0, z0 - z1) * Mathf.Rad2Deg, 0f, 0f);
                b.Box(mid, new Vector3(2f * half, 0.1f, len), rot, Asphalt, 0f, 0.95f);
                b.Box(mid + rot * new Vector3(0f, -0.09f, 0f), new Vector3(2f * half + 0.1f, 0.08f, len), rot, Rust, 0.6f, 0.5f);
                if (i % 2 == 0)
                    b.Box(mid + rot * new Vector3(0f, 0.052f, 0f), new Vector3(0.05f, 0.004f, len * 0.6f), rot, Yellow, 0f, 0.6f);
                foreach (float s in new[] { -1f, 1f })
                {
                    var rail = mid + new Vector3(s * (half - 0.03f), 0.30f, 0f);
                    b.Box(rail, new Vector3(0.05f, 0.05f, len), rot, Rust, 0.6f, 0.45f);
                    b.Box(new Vector3(rail.x - 0.025f, mid.y + 0.05f, z0 - 0.025f), new Vector3(rail.x + 0.025f, rail.y, z0 + 0.025f), Rust, 0.6f, 0.45f);
                }
            }
            foreach (float u in new[] { 0.33f, 0.67f })
            {
                float z = Mathf.Lerp(r.PadEndZ, r.HillZ, u);
                b.Box(new Vector3(r.MiddleX - half + 0.1f, -0.6f, z - 0.18f), new Vector3(r.MiddleX + half - 0.1f, r.Height(z) - 0.12f, z + 0.18f), StoneDk, 0f, 0.9f);
            }

            // the tunnel: a stone headwall with a black mouth, set into the near hills
            float hz = r.HillZ;
            const float wallHalf = 2.6f, wallTop = 2.1f, open = 0.92f, openTop = 1.15f, thick = 0.5f;
            float zf = hz + thick * 0.5f, zb = hz - thick * 0.5f;
            b.Box(new Vector3(r.MiddleX - wallHalf, -0.1f, zb), new Vector3(r.MiddleX - open, wallTop, zf), Stone, 0f, 0.95f);
            b.Box(new Vector3(r.MiddleX + open, -0.1f, zb), new Vector3(r.MiddleX + wallHalf, wallTop, zf), Stone, 0f, 0.95f);
            b.Box(new Vector3(r.MiddleX - open, openTop, zb), new Vector3(r.MiddleX + open, wallTop, zf), Stone, 0f, 0.95f);
            // a darker arch ring and a coping along the top
            b.Box(new Vector3(r.MiddleX - open - 0.14f, openTop, zf), new Vector3(r.MiddleX + open + 0.14f, openTop + 0.16f, zf + 0.05f), StoneDk, 0f, 0.9f);
            foreach (float s in new[] { -1f, 1f })
                b.Box(new Vector3(r.MiddleX + s * open - 0.07f, -0.05f, zf), new Vector3(r.MiddleX + s * open + 0.07f, openTop, zf + 0.05f), StoneDk, 0f, 0.9f);
            b.Box(new Vector3(r.MiddleX - wallHalf - 0.05f, wallTop, zb - 0.05f), new Vector3(r.MiddleX + wallHalf + 0.05f, wallTop + 0.12f, zf + 0.08f), StoneDk, 0f, 0.9f);
            // stepped wing walls down into the hillside
            foreach (float s in new[] { -1f, 1f })
                for (int k = 0; k < 3; k++)
                {
                    float x0 = r.MiddleX + s * (wallHalf + k * 0.5f), x1 = x0 + s * 0.5f;
                    float h = wallTop * (0.72f - 0.22f * k);
                    b.Box(new Vector3(Mathf.Min(x0, x1), -0.1f, zb), new Vector3(Mathf.Max(x0, x1), h, zf - 0.05f), Stone, 0f, 0.95f);
                }
            // the mouth: a black box behind the opening (floor, walls, roof, back)
            float back = hz - MouthDepth;
            b.Box(new Vector3(r.MiddleX - open, -0.1f, back), new Vector3(r.MiddleX + open, top, zb), Mouth, 0f, 1f);
            b.Box(new Vector3(r.MiddleX - open - 0.1f, top, back), new Vector3(r.MiddleX - open, openTop, zb), Mouth, 0f, 1f);
            b.Box(new Vector3(r.MiddleX + open, top, back), new Vector3(r.MiddleX + open + 0.1f, openTop, zb), Mouth, 0f, 1f);
            b.Box(new Vector3(r.MiddleX - open - 0.1f, openTop, back), new Vector3(r.MiddleX + open + 0.1f, openTop + 0.1f, zb), Mouth, 0f, 1f);
            b.Box(new Vector3(r.MiddleX - open - 0.1f, -0.1f, back - 0.1f), new Vector3(r.MiddleX + open + 0.1f, openTop + 0.1f, back), Mouth, 0f, 1f);
            // two lamps over the mouth
            foreach (float s in new[] { -0.55f, 0.55f })
                b.Box(new Vector3(r.MiddleX + s - 0.07f, openTop + 0.25f, zf), new Vector3(r.MiddleX + s + 0.07f, openTop + 0.37f, zf + 0.1f), Lamp, 0f, 0.3f, Lamp * 3f);

            return b.ToMesh();
        }

        const float MouthDepth = 2.0f;
    }
}
