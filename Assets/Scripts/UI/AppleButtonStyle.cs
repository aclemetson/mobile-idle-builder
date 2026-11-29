using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Settings "Sign in with Apple" button in Apple's style (Human Interface Guidelines, Sign in with Apple:
    /// black button, white Apple logo left of the title, the title "Sign in with Apple"). The logo is Apple's
    /// official logo-only asset at <see cref="LogoResource"/> (Resources): the white mark centred on a black square
    /// with Apple's padding, drawn at the button's height so only the mark shows on the black button. From
    /// developer.apple.com/design/resources; until it is there the button shows the title only.
    /// Styles: <c>.apple-sign-in-btn</c> in GameHUD.uss.
    /// </summary>
    public static class AppleButtonStyle
    {
        public const string LogoResource = "UI/apple_logo";

        const string LogoName  = "apple-sign-in-logo";
        const string LabelName = "apple-sign-in-label";

        /// <summary>Builds the logo + title children once (idempotent).</summary>
        public static void Apply(Button button)
        {
            if (button == null || button.Q<Label>(LabelName) != null) return;
            button.text = "";

            var logo = Resources.Load<Texture2D>(LogoResource);
            if (logo != null)
            {
                var image = new VisualElement { name = LogoName, pickingMode = PickingMode.Ignore };
                image.AddToClassList("apple-sign-in-btn__logo");
                image.style.backgroundImage = new StyleBackground(logo);
                button.Add(image);
            }

            var label = new Label("Sign in with Apple") { name = LabelName, pickingMode = PickingMode.Ignore };
            label.AddToClassList("apple-sign-in-btn__label");
            button.Add(label);
        }

        /// <summary>Sets the title (e.g. "Signing in...").</summary>
        public static void SetText(Button button, string text)
        {
            var label = button?.Q<Label>(LabelName);
            if (label == null) { if (button != null) button.text = text; return; }
            if (label.text != text) label.text = text;
        }
    }
}
