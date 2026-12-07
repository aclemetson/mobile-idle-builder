#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// The dev console's <c>time button on</c>: a round clock button left of the Entropy Surge icon that switches
    /// the game between 20x and normal speed. Green while the game is sped up (also by a typed <c>time x</c>),
    /// blue otherwise. Lives on the persistent dev console object and puts the button back after every HUD reload
    /// (prestige). The choice to show it is kept across app restarts; the speed is not. Hidden while a menu or the
    /// building inspector is open (<see cref="HUDController.MenuOpen"/>), as the Surge icon is.
    /// </summary>
    public sealed class DevTimeButton : MonoBehaviour
    {
        public const string ButtonName = "dev-time-btn";
        public const string OnClass    = "dev-time-btn--on";

        const string PrefKey       = "dev_time_button";
        const float  RetrySeconds  = 0.5f;

        Button        _button;
        GlyphIcon     _icon;
        HUDController _hud;
        float         _nextTry;

        public static bool Shown
        {
            get => PlayerPrefs.GetInt(PrefKey, 0) == 1;
            private set { PlayerPrefs.SetInt(PrefKey, value ? 1 : 0); PlayerPrefs.Save(); }
        }

        /// <summary>The console command a tap runs: back to normal when sped up, else 20x.</summary>
        public static string CommandFor(float speed) => speed > 1f ? "time off" : "time 20";

        public void SetShown(bool shown)
        {
            Shown    = shown;
            enabled  = shown;
            _nextTry = 0f;
            if (!shown) Remove();
        }

        void Awake() => enabled = Shown;

        void OnDestroy() => Remove();

        void Update()
        {
            // A scene reload builds a new HUD tree, which leaves the old button without a panel.
            if (_button?.panel == null)
            {
                if (Time.unscaledTime < _nextTry) return;
                _nextTry = Time.unscaledTime + RetrySeconds;
                _hud = FindAnyObjectByType<HUDController>();
                var doc = _hud != null ? _hud.GetComponent<UIDocument>() : null;
                Remove();
                if (!Attach(doc != null ? doc.rootVisualElement : null)) return;
            }

            // Like the Surge icon beside it: hidden while a menu or the building inspector is open, whose header
            // it covered at 15% down the right edge. It comes straight back when the menu closes.
            HUDController.SetElementVisible(_button, _hud == null || !_hud.MenuOpen);

            bool on = DevTimeScale.Requested > 1f;
            if (_button.ClassListContains(OnClass) == on) return;
            _button.EnableInClassList(OnClass, on);
            _icon.MarkDirtyRepaint();   // the icon draws with the button's colour
        }

        /// <summary>Adds the button next to the Surge icon, so modals declared after it still cover it.</summary>
        bool Attach(VisualElement root)
        {
            var surge = root?.Q("surge-offer-btn");
            if (surge == null) return false;

            _button = new Button { name = ButtonName };
            _button.AddToClassList("dev-time-btn");
            _button.AddToClassList("blocks-world-input");
            _icon = GlyphIcon.SetOn(_button, GlyphIcon.Kind.Clock);
            // Through the console, so the save is marked exactly as for a typed command.
            _button.clicked += () => DevConsoleController.ExecuteCommand(CommandFor(DevTimeScale.Requested));
            surge.parent.Insert(surge.parent.IndexOf(surge), _button);
            return true;
        }

        void Remove()
        {
            _button?.RemoveFromHierarchy();
            _button = null;
            _icon   = null;
        }
    }
}
#endif
