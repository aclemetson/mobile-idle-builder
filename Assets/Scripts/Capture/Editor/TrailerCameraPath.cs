using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Capture.Editor
{
    /// <summary>
    /// A trailer shot's camera move: keyframes of an orbit around a ground point, eased between keys.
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

        /// <summary>The pose at <paramref name="t"/> seconds: holds the first/last key outside the range, eases (smoothstep) between keys.</summary>
        public Key Evaluate(float t)
        {
            if (Keys.Count == 0) return new Key { Pitch = 45f, Dist = 20f, Fov = 50f };
            if (t <= Keys[0].T) return Keys[0];
            for (int i = 0; i < Keys.Count - 1; i++)
            {
                var a = Keys[i];
                var b = Keys[i + 1];
                if (t > b.T) continue;
                float u = b.T > a.T ? Mathf.SmoothStep(0f, 1f, (t - a.T) / (b.T - a.T)) : 1f;
                return new Key
                {
                    T     = t,
                    At    = Vector2.Lerp(a.At, b.At, u),
                    Yaw   = Mathf.LerpAngle(a.Yaw, b.Yaw, u),
                    Pitch = Mathf.Lerp(a.Pitch, b.Pitch, u),
                    Dist  = Mathf.Lerp(a.Dist, b.Dist, u),
                    Fov   = Mathf.Lerp(a.Fov, b.Fov, u),
                };
            }
            return Keys[Keys.Count - 1];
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
