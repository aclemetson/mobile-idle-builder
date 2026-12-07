using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Momentum for a dragged view (#811): the research tree keeps gliding after the finger lifts and slows the way
    /// a ScrollView does. Pointer samples go into a small ring buffer, so one jittery frame can't spike the release
    /// speed. The speed then decays exponentially each frame. Fixed-size arrays only, so nothing allocates per
    /// frame. The maths is static and pure so the tests drive it without a panel.
    /// </summary>
    public sealed class PanGlide
    {
        /// <summary>Speed is measured over the last this many seconds of the drag.</summary>
        public const float SampleWindow = 0.1f;
        /// <summary>A release slower than this (px/s) doesn't glide; a glide stops below <see cref="StopSpeed"/>.</summary>
        public const float StartSpeed = 50f, StopSpeed = 10f;
        /// <summary>Fraction of the speed left after one second: UI Toolkit ScrollView's default decelerationRate.</summary>
        public const float Deceleration = 0.135f;

        const int Capacity = 8;
        readonly Vector2[] _pos = new Vector2[Capacity];
        readonly double[]  _time = new double[Capacity];
        int _count, _next;

        public Vector2 Velocity { get; private set; }
        public bool Gliding => Velocity != Vector2.zero;

        /// <summary>Forgets the samples of the last drag. Call on pointer down.</summary>
        public void ClearSamples() { _count = 0; _next = 0; }

        /// <summary>Records where the pointer is at <paramref name="time"/> (seconds, unscaled).</summary>
        public void AddSample(Vector2 position, double time)
        {
            _pos[_next] = position; _time[_next] = time;
            _next = (_next + 1) % Capacity;
            if (_count < Capacity) _count++;
        }

        /// <summary>
        /// Starts a glide from the samples, if the drag was still moving fast enough when released at
        /// <paramref name="now"/>. True when it glides.
        /// </summary>
        public bool Release(double now)
        {
            var v = VelocityFrom(_pos, _time, _count, _next, now);
            Velocity = v.magnitude >= StartSpeed ? v : Vector2.zero;
            return Gliding;
        }

        public void Stop() => Velocity = Vector2.zero;

        /// <summary>
        /// Moves <paramref name="offset"/> along the glide for <paramref name="dt"/> seconds and slows it down.
        /// Returns the unclamped offset; the caller clamps it and passes the result to <see cref="HitEdges"/>.
        /// </summary>
        public Vector2 Step(Vector2 offset, float dt)
        {
            if (!Gliding || dt <= 0f) return offset;
            var (next, v) = Advance(offset, Velocity, dt);
            Velocity = v;
            return next;
        }

        /// <summary>Zeroes the speed on any axis the clamp held back, so the view doesn't keep pushing an edge.</summary>
        public void HitEdges(Vector2 wanted, Vector2 clamped) => Velocity = ZeroClampedAxes(Velocity, wanted, clamped);

        // ── Pure maths (tested) ───────────────────────────────────────────────

        /// <summary>
        /// Average velocity over the samples taken in the last <see cref="SampleWindow"/> before <paramref name="now"/>:
        /// newest position minus the oldest one in the window, over the time between them. A drag that paused
        /// before the release has no recent samples and so no speed.
        /// </summary>
        public static Vector2 VelocityFrom(Vector2[] pos, double[] time, int count, int next, double now)
        {
            if (count < 2) return Vector2.zero;
            int cap = pos.Length;
            int newest = (next - 1 + cap) % cap;
            if (now - time[newest] > SampleWindow) return Vector2.zero;
            int oldest = newest;
            for (int i = 1; i < count; i++)
            {
                int k = (newest - i + cap) % cap;
                if (now - time[k] > SampleWindow) break;
                oldest = k;
            }
            double dt = time[newest] - time[oldest];
            if (oldest == newest || dt <= 1e-4) return Vector2.zero;
            return (pos[newest] - pos[oldest]) / (float)dt;
        }

        /// <summary>One frame of glide: move at the current speed, then decay it; below the stop speed it ends.</summary>
        public static (Vector2 offset, Vector2 velocity) Advance(Vector2 offset, Vector2 velocity, float dt)
        {
            offset += velocity * dt;
            velocity *= Mathf.Pow(Deceleration, dt);
            if (velocity.magnitude < StopSpeed) velocity = Vector2.zero;
            return (offset, velocity);
        }

        public static Vector2 ZeroClampedAxes(Vector2 velocity, Vector2 wanted, Vector2 clamped)
        {
            if (!Mathf.Approximately(wanted.x, clamped.x)) velocity.x = 0f;
            if (!Mathf.Approximately(wanted.y, clamped.y)) velocity.y = 0f;
            return velocity;
        }

        /// <summary>Ease-out for the 0.25 s glide to a focused node: fast at first, settling at the end.</summary>
        public static float EaseOut(float t)
        {
            t = Mathf.Clamp01(t);
            float u = 1f - t;
            return 1f - u * u * u;
        }
    }
}
