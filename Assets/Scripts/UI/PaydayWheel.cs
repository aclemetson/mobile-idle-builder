using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The crew world's payday timer (C2d): a ring that fills as payday nears, with the seconds left in its middle. After
    /// a payday that could not be paid in full it flashes red for a moment (<see cref="Flash"/>). Vector-drawn with
    /// Painter2D like <see cref="HoldProgressRing"/>; colours go through <c>.linear</c> (the project renders in linear
    /// space). <see cref="CrewPanelSubController"/> drives it; it ignores picking.
    /// </summary>
    [UxmlElement]
    public partial class PaydayWheel : VisualElement
    {
        public const float FlashSeconds = 1.5f;

        static readonly Color TrackColor = new Color(1f, 1f, 1f, 0.22f);
        static readonly Color FillColor  = new Color(1.00f, 0.85f, 0.30f, 0.95f);   // gold: money
        static readonly Color ShortColor = new Color(1.00f, 0.09f, 0.27f, 1.00f);   // --color-danger

        readonly Label _label = new Label();
        float _progress;     // 0..1 of the way to payday
        float _flash;        // seconds of red flash left
        int   _shownSeconds = -1;

        public PaydayWheel()
        {
            pickingMode = PickingMode.Ignore;
            _label.AddToClassList("payday-wheel__label");
            _label.pickingMode = PickingMode.Ignore;
            Add(_label);
            generateVisualContent += Draw;
        }

        /// <summary>True while the red flash runs.</summary>
        public bool Flashing => _flash > 0f;

        /// <summary>Sets the timer: <paramref name="secondsLeft"/> of <paramref name="period"/> seconds.</summary>
        public void SetTime(float secondsLeft, float period)
        {
            float p = period > 0f ? Mathf.Clamp01(1f - secondsLeft / period) : 0f;
            int s = Mathf.CeilToInt(Mathf.Max(0f, secondsLeft));
            if (s != _shownSeconds) { _shownSeconds = s; _label.text = s.ToString(); }
            if (!Mathf.Approximately(p, _progress)) { _progress = p; MarkDirtyRepaint(); }
        }

        /// <summary>A payday that was not paid in full: the wheel goes red for <see cref="FlashSeconds"/>.</summary>
        public void Flash()
        {
            _flash = FlashSeconds;
            AddToClassList("payday-wheel--short");
            MarkDirtyRepaint();
        }

        /// <summary>Advances the flash; call once a frame (unscaled time).</summary>
        public void Tick(float dt)
        {
            if (_flash <= 0f) return;
            _flash -= dt;
            if (_flash <= 0f) { _flash = 0f; RemoveFromClassList("payday-wheel--short"); }
            MarkDirtyRepaint();
        }

        void Draw(MeshGenerationContext ctx)
        {
            Rect r = contentRect;
            float size = Mathf.Min(r.width, r.height);
            if (size <= 0f) return;

            Vector2 c      = r.center;
            float   width  = size * 0.13f;
            float   radius = size * 0.5f - width;
            var     p      = ctx.painter2D;
            p.lineWidth = width;
            p.lineCap   = LineCap.Round;

            p.strokeColor = (Flashing ? ShortColor : TrackColor).linear;
            p.BeginPath();
            p.Arc(c, radius, new Angle(0f, AngleUnit.Degree), new Angle(360f, AngleUnit.Degree));
            p.Stroke();

            if (_progress <= 0f || Flashing) return;
            p.strokeColor = FillColor.linear;
            p.BeginPath();
            p.Arc(c, radius, new Angle(-90f, AngleUnit.Degree), new Angle(-90f + 360f * _progress, AngleUnit.Degree));
            p.Stroke();
        }
    }
}
