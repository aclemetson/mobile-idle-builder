using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Capture.Editor
{
    /// <summary>
    /// A trailer shot's camera move: keyframes of an orbit around a ground point, at a constant rate so the camera never stops
    /// (except a <see cref="Settle"/> shot, which eases to a stop on its last key).
    /// Pure data and maths (tested); <see cref="TrailerCapture"/> applies it to the game camera.
    /// </summary>
    public sealed class TrailerCameraPath
    {
        /// <summary>One camera pose: an orbit of <see cref="Dist"/> world units around <see cref="At"/> (grid cells).</summary>
        public struct Key
        {
            public float   T;       // seconds from the start of the shot
            public Vector2 At;      // ground point looked at, in grid cells (x, y)
            public float   Yaw;     // degrees; 0 = camera south of the point looking north
            public float   Pitch;   // degrees above the ground
            public float   Dist;    // world units from the point
            public float   Fov;     // vertical field of view for the portrait (v) format
        }

        public readonly List<Key> Keys = new();

        /// <summary>Vertical FOV scale for the landscape (h) format: the same scene width reads at a smaller vertical angle.</summary>
        public float LandscapeFovScale = 0.62f;

        /// <summary>
        /// Optional sky target ("black_hole"): the keys' yaw and pitch are then offsets from where it is on screen
        /// now (0, 0 = centred), since the sky turns slowly and a fixed angle drifts off it.
        /// </summary>
        public string Aim;

        /// <summary>
        /// For a closing shot: the last leg eases out (cubic) to a full stop on the last key, and the pose holds there
        /// after it. Before the leg it still extrapolates at the leg's starting rate, so the cut into it is moving.
        /// </summary>
        public bool Settle;

        /// <summary>Yaw and pitch (degrees, this class's convention) of a camera looking along <paramref name="dir"/>.</summary>
        public static (float yaw, float pitch) AnglesOf(Vector3 dir)
        {
            dir.Normalize();
            return (Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg, Mathf.Asin(Mathf.Clamp(-dir.y, -1f, 1f)) * Mathf.Rad2Deg);
        }

        /// <summary>
        /// Where a direction <paramref name="skyDir"/> of a sky spun by <paramref name="angle"/> radians about
        /// <paramref name="axis"/> appears in the world: the inverse of SpaceSky.shader's rotateAxis (Rodrigues).
        /// </summary>
        public static Vector3 UnspinSky(Vector3 skyDir, Vector3 axis, float angle)
        {
            axis.Normalize();
            float s = Mathf.Sin(-angle), c = Mathf.Cos(-angle);
            return skyDir * c + Vector3.Cross(axis, skyDir) * s + axis * Vector3.Dot(axis, skyDir) * (1f - c);
        }

        /// <summary>
        /// The pose at <paramref name="t"/> seconds. The camera never stops: it moves at a constant rate between keys
        /// and keeps the first/last leg's rate outside the keys (the preroll before a take, the tail a crossfade
        /// overlaps), so a cut always joins two moving shots. Yaw turns the short way round.
        /// </summary>
        public Key Evaluate(float t)
        {
            if (Keys.Count == 0) return new Key { Pitch = 45f, Dist = 20f, Fov = 50f };
            if (Keys.Count == 1) return Keys[0];
            int i = 0;
            while (i < Keys.Count - 2 && t > Keys[i + 1].T) i++;
            var a = Keys[i];
            var b = Keys[i + 1];
            float u = b.T > a.T ? (t - a.T) / (b.T - a.T) : 1f;   // below 0 or above 1 outside the keys: extrapolates
            if (Settle && i == Keys.Count - 2) u = SettleCurve(u);
            return new Key
            {
                T     = t,
                At    = Vector2.LerpUnclamped(a.At, b.At, u),
                Yaw   = a.Yaw + Mathf.DeltaAngle(a.Yaw, b.Yaw) * u,
                Pitch = Mathf.Clamp(Mathf.LerpUnclamped(a.Pitch, b.Pitch, u), -89f, 89f),
                Dist  = Mathf.Max(0.5f, Mathf.LerpUnclamped(a.Dist, b.Dist, u)),
                Fov   = Mathf.Clamp(Mathf.LerpUnclamped(a.Fov, b.Fov, u), 10f, 120f),
            };
        }

        /// <summary>
        /// Ease-out cubic on [0, 1] (rate 3 at the start, 0 at the end), linear at that starting rate below 0 and held
        /// at 1 above it.
        /// </summary>
        public static float SettleCurve(float u)
        {
            if (u <= 0f) return 3f * u;
            if (u >= 1f) return 1f;
            float r = 1f - u;
            return 1f - r * r * r;
        }

        /// <summary>World camera position and rotation for a pose, with <paramref name="cellSize"/> world units per grid cell.</summary>
        public static (Vector3 position, Quaternion rotation) Place(Key k, float cellSize)
        {
            var target = new Vector3(k.At.x * cellSize, 0f, k.At.y * cellSize);
            var rotation = Quaternion.Euler(k.Pitch, k.Yaw, 0f);
            return (target - rotation * Vector3.forward * k.Dist, rotation);
        }

        /// <summary>The vertical FOV to use for <paramref name="format"/> ("v" portrait, "h" landscape).</summary>
        public float FovFor(Key k, string format) => format == "h" ? k.Fov * LandscapeFovScale : k.Fov;
    }
}
