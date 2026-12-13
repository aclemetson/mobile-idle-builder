using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Interface sounds for a whole UI document from one place: a tap for every button, a tab sound for tab
    /// buttons, on/off clicks for toggles, ticks for sliders (pitch follows the value). Close buttons stay
    /// silent here because the panel-close swoosh plays for them (<see cref="PanelChange"/>).
    /// </summary>
    public static class UiSfx
    {
        /// <summary>Registers the listeners on <paramref name="root"/> (trickle-down, so every child is covered).</summary>
        public static void Attach(VisualElement root)
        {
            if (root == null) return;
            root.RegisterCallback<ClickEvent>(OnClick, TrickleDown.TrickleDown);
            root.RegisterCallback<ChangeEvent<bool>>(OnToggle, TrickleDown.TrickleDown);
            root.RegisterCallback<ChangeEvent<float>>(OnSlider, TrickleDown.TrickleDown);
        }

        static void OnClick(ClickEvent evt)
        {
            var button = Find<Button>(evt.target as VisualElement);
            if (button == null || !button.enabledInHierarchy) return;
            var sound = ForButton(button.name, IsTab(button));
            if (sound.HasValue) Sfx.Play(sound.Value);
        }

        static void OnToggle(ChangeEvent<bool> evt)
        {
            if (evt.target is Toggle) Sfx.Play(evt.newValue ? SfxId.ToggleOn : SfxId.ToggleOff);
        }

        static void OnSlider(ChangeEvent<float> evt)
        {
            if (evt.target is not Slider s) return;
            float range = s.highValue - s.lowValue;
            float t = range > 0f ? (evt.newValue - s.lowValue) / range : 0.5f;
            Sfx.Play(SfxId.Slider, pitch: 0.8f + 0.6f * t);
        }

        /// <summary>The sound for a button press, or null for none. Pure, testable.</summary>
        internal static SfxId? ForButton(string name, bool isTab)
        {
            if (name != null && name.StartsWith("btn-close")) return null;   // the panel-close swoosh plays
            return isTab ? SfxId.Tab : SfxId.Tap;
        }

        /// <summary>
        /// The sound when the open menu changes from <paramref name="before"/> to <paramref name="after"/> (each a
        /// panel, or null for none): opening or swapping plays the open swoosh, closing the close swoosh. Pure.
        /// </summary>
        internal static SfxId? PanelChange(object before, object after)
        {
            if (ReferenceEquals(before, after)) return null;
            return after != null ? SfxId.PanelOpen : SfxId.PanelClose;
        }

        static bool IsTab(VisualElement e) =>
            e.ClassListContains("research-tab") || e.ClassListContains("shop-tab")
            || (e.parent != null && (e.parent.ClassListContains("menu-tabs") || e.parent.ClassListContains("research-tabs")));

        static T Find<T>(VisualElement e) where T : VisualElement
        {
            for (; e != null; e = e.parent)
                if (e is T t) return t;
            return null;
        }
    }
}
