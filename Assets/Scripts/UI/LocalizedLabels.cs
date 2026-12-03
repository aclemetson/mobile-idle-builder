using System.Collections.Generic;
using System.Linq;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Translates the text written in a UXML file (f7). Looked up by its English like game data (<see cref="Loc.Ui"/>),
    /// so the UXML needs no keys; scripts/localization/game_text.py collects it. Call <see cref="Bind"/> before any
    /// code writes to the tree. The labels follow a language change, except those code has written to since.
    /// </summary>
    public sealed class LocalizedLabels
    {
        sealed class Source { public TextElement Element; public string English, Shown; }

        readonly VisualElement _root;
        readonly List<Source> _labels = new();

        LocalizedLabels(VisualElement root)
        {
            _root = root;
            root.Query<TextElement>().ForEach(e =>
            {
                if (e.text != null && e.text.Count(char.IsLetter) > 1)
                    _labels.Add(new Source { Element = e, English = e.text, Shown = e.text });
            });
            Apply();
        }

        /// <summary>Translates <paramref name="root"/>'s labels now and after each language change while it is shown.</summary>
        public static LocalizedLabels Bind(VisualElement root)
        {
            if (root == null) return null;
            var labels = new LocalizedLabels(root);
            Loc.Changed += labels.OnLanguageChanged;
            return labels;
        }

        void OnLanguageChanged()
        {
            if (_root.panel == null) Loc.Changed -= OnLanguageChanged;   // its screen is gone
            else Apply();
        }

        internal void Apply()
        {
            foreach (var l in _labels)
                if (l.Element.text == l.Shown)
                    l.Element.text = l.Shown = Loc.Ui(l.English);
        }
    }
}
