namespace MobileIdleBuilder
{
    /// <summary>What the music player must do after a <see cref="MusicFader.Tick"/>.</summary>
    public enum MusicFadeAction { None, Start, Stop }

    /// <summary>
    /// Fade-out-then-fade-in between music tracks. Pure, testable (no Unity calls).
    /// Set <see cref="Target"/> to the track that should play (null = silence) and call
    /// <see cref="Tick"/> every frame. When the target changes, the playing track fades out; at
    /// silence the new one starts (<see cref="MusicFadeAction.Start"/>) and fades in. If the target
    /// switches back to the playing track mid fade-out, that track fades back in without restarting.
    /// The same target never restarts a track, so music runs on through scene loads.
    /// </summary>
    public sealed class MusicFader
    {
        public float FadeOutSeconds = 1.5f;
        public float FadeInSeconds  = 2.5f;

        /// <summary>The track the player should be playing (or fading out). Null = nothing.</summary>
        public string Current { get; private set; }

        /// <summary>The track that should be heard.</summary>
        public string Target { get; set; }

        /// <summary>Linear fade position, 0 (silent) to 1 (full).</summary>
        public float Gain { get; private set; }

        /// <summary>Fade gain with a smoothstep curve, so the ends of a fade are gentle.</summary>
        public float Volume => Gain * Gain * (3f - 2f * Gain);

        public MusicFadeAction Tick(float dt)
        {
            if (dt < 0f) dt = 0f;

            if (Current == Target)
            {
                if (Current != null && Gain < 1f)
                    Gain = Step(Gain, dt / Seconds(FadeInSeconds));
                return MusicFadeAction.None;
            }

            // Fade the current track out first (nothing to fade if it is already silent).
            if (Current != null && Gain > 0f)
            {
                Gain = Step(Gain, -dt / Seconds(FadeOutSeconds));
                if (Gain > 0f) return MusicFadeAction.None;
            }

            Current = Target;
            Gain    = 0f;
            return Current != null ? MusicFadeAction.Start : MusicFadeAction.Stop;
        }

        static float Seconds(float s) => s > 0.0001f ? s : 0.0001f;   // a 0 s fade is an instant cut

        static float Step(float g, float delta)
        {
            g += delta;
            return g < 0f ? 0f : g > 1f ? 1f : g;
        }
    }
}
