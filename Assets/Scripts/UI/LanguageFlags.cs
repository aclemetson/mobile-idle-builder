using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The language buttons shown in Settings and in the first-launch window (<see cref="LanguagePrompt"/>): one flag
    /// per <see cref="Loc.Available"/> language (Resources/Localization/Flags/&lt;code&gt;.png, owner's choice
    /// 2026-12-02). A new language with a flag appears in both.
    /// </summary>
    internal static class LanguageFlags
    {
        internal const float Width = 48f, Height = 32f;

        /// <summary>A button named <c>btn-language-&lt;code&gt;</c>, with the language's own name as its tooltip so a
        /// player who cannot read the current language still finds theirs. Without a flag it shows that name.</summary>
        internal static Button Create(Loc.LanguageInfo lang, Action onClick, float scale = 1f)
        {
            var btn = new Button(onClick) { name = "btn-language-" + lang.code, tooltip = lang.name };
            var flag = Resources.Load<Texture2D>("Localization/Flags/" + lang.code);
            if (flag == null) { btn.text = lang.name; btn.AddToClassList("quality-btn"); return btn; }

            btn.AddToClassList("language-flag");
            var s = btn.style;
            s.width = Width * scale; s.height = Height * scale;
            s.paddingLeft = s.paddingRight = s.paddingTop = s.paddingBottom = 0;
            s.marginRight = 10;
            s.backgroundImage = new StyleBackground(flag);
            s.backgroundColor = Color.clear;
            s.borderTopLeftRadius = s.borderTopRightRadius = s.borderBottomLeftRadius = s.borderBottomRightRadius = 4;
            s.borderLeftWidth = s.borderRightWidth = s.borderTopWidth = s.borderBottomWidth = 2;
            SetActive(btn, false);
            return btn;
        }

        /// <summary>The chosen flag gets an amber frame at full strength; the others are framed in dim grey.</summary>
        internal static void SetActive(Button btn, bool active)
        {
            var c = active ? new Color(1f, 0.75f, 0.2f) : new Color(1f, 1f, 1f, 0.15f);
            btn.style.borderLeftColor = btn.style.borderRightColor = btn.style.borderTopColor = btn.style.borderBottomColor = c;
            btn.style.opacity = active ? 1f : 0.55f;
            btn.EnableInClassList("language-flag--active", active);
        }
    }
}
