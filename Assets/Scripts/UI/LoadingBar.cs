using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The title screen's loading bar: a thin beam of energy with a glowing particle at its tip and a glint
    /// running along it, so it looks alive even while the progress stands still. Drawn with Painter2D.
    /// </summary>
    [UxmlElement]
    public partial class LoadingBar : VisualElement
    {
        private const float BeamWidth     = 4f;
        private const float GlintSeconds  = 1.8f;
        private const float GlintLength   = 36f;
        private const float EdgePadding   = 14f;   // room for the tip's glow at both ends
        private const int   GlowLayers    = 7;     // stacked faint strokes, so the glow fades out without edges

        private static readonly Color Track = new(0.55f, 0.85f, 1f, 0.16f);
        private static readonly Color Tail  = new(0.486f, 0.302f, 1f);    // --color-secondary
        private static readonly Color Tip   = new(0f, 0.898f, 1f);        // --color-primary

        private float _progress;

        /// <summary>0 to 1.</summary>
        public float Progress
        {
            get => _progress;
            set { _progress = Mathf.Clamp01(value); MarkDirtyRepaint(); }
        }

        public LoadingBar()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Draw;
            schedule.Execute(MarkDirtyRepaint).Every(33);
        }

        private void Draw(MeshGenerationContext ctx)
        {
            float length = contentRect.width - EdgePadding * 2f;
            if (!(length > 0f)) return;

            float time = Time.realtimeSinceStartup;
            float y    = contentRect.height * 0.5f;
            float x0   = EdgePadding;
            float x1   = x0 + length * _progress;

            var p = ctx.painter2D;
            p.lineCap = LineCap.Round;
            Line(p, x0, x0 + length, y, BeamWidth, Track);

            for (int i = GlowLayers; i > 0; i--)
                Beam(p, x0, x1, y, BeamWidth + i * 2.4f, 0.04f);
            Beam(p, x0, x1, y, BeamWidth, 1f);

            // The glint fades in and out at the beam's ends.
            float g = Mathf.Repeat(time / GlintSeconds, 1f);
            float gx = Mathf.Lerp(x0, x1, g);
            float half = Mathf.Min(GlintLength * 0.5f, (x1 - x0) * 0.2f);
            if (half > 1f)
                Line(p, Mathf.Max(x0, gx - half), Mathf.Min(x1, gx + half), y, BeamWidth * 0.6f,
                     new Color(1f, 1f, 1f, 0.6f * Mathf.Sin(g * Mathf.PI)));

            float pulse = 1f + 0.12f * Mathf.Sin(time * 5f);
            for (int i = GlowLayers; i > 0; i--)
                Dot(p, x1, y, (3.5f + i * 1.35f) * pulse, new Color(Tip.r, Tip.g, Tip.b, 0.09f));
            Dot(p, x1, y, 3.5f, Color.white);
        }

        private static void Beam(Painter2D p, float x0, float x1, float y, float width, float alpha)
        {
            // Unlike strokeColor, gradient colours are converted to linear by UI Toolkit itself.
            var gradient = new Gradient();
            gradient.SetKeys(
                new[] { new GradientColorKey(Tail, 0f), new GradientColorKey(Tip, 1f) },
                new[] { new GradientAlphaKey(alpha, 0f), new GradientAlphaKey(alpha, 1f) });
            p.strokeGradient = gradient;
            Stroke(p, x0, x1, y, width);
            p.strokeGradient = null;
        }

        private static void Line(Painter2D p, float x0, float x1, float y, float width, Color color)
        {
            p.strokeColor = color.linear;   // the project renders in linear colour space
            Stroke(p, x0, x1, y, width);
        }

        private static void Stroke(Painter2D p, float x0, float x1, float y, float width)
        {
            if (x1 - x0 < 0.5f) return;
            p.lineWidth = width;
            p.BeginPath();
            p.MoveTo(new Vector2(x0, y));
            p.LineTo(new Vector2(x1, y));
            p.Stroke();
        }

        private static void Dot(Painter2D p, float x, float y, float radius, Color color)
        {
            p.fillColor = color.linear;
            p.BeginPath();
            p.Arc(new Vector2(x, y), radius, 0f, 360f);
            p.Fill();
        }
    }
}
