using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The "Sign in with Apple" and "Sign in with Google" buttons in their providers' styles, used by Settings and
    /// the first-launch sign-in window (SignInChooserPrompt) so both look the same:
    ///  - Apple (Human Interface Guidelines, Sign in with Apple): black button, white Apple logo left of the title.
    ///    The logo is Apple's logo-only asset (white mark centred on a black square with Apple's padding), drawn at
    ///    the button's height.
    ///  - Google (Sign in with Google branding guidelines, dark theme): #131314 fill, #8E918F outline, #E3E3E3
    ///    title, the full-colour "G" left of the title.
    /// Logos load from Resources (<see cref="AppleLogoResource"/>, <see cref="GoogleLogoResource"/>); a missing logo
    /// leaves the title only. Styles: SignInButtons.uss (<c>.sign-in-btn</c>, <c>.apple-sign-in-btn</c>,
    /// <c>.google-sign-in-btn</c>).
    /// </summary>
    public static class SignInButtonStyle
    {
        public const string AppleLogoResource  = "UI/apple_logo";
        public const string GoogleLogoResource = "UI/google_logo";

        internal const string LogoName  = "sign-in-btn-logo";
        internal const string LabelName = "sign-in-btn-label";

        /// <summary>The provider's button title.</summary>
        public static string Title(AccountProvider provider) =>
            provider == AccountProvider.Apple ? Loc.Ui("Sign in with Apple") : Loc.Ui("Sign in with Google");

        /// <summary>Builds the logo + title children once (idempotent).</summary>
        public static void Apply(Button button, AccountProvider provider)
        {
            if (button == null || button.Q<Label>(LabelName) != null) return;
            button.text = "";
            button.AddToClassList("sign-in-btn");
            button.AddToClassList(provider == AccountProvider.Apple ? "apple-sign-in-btn" : "google-sign-in-btn");

            var logo = Resources.Load<Texture2D>(provider == AccountProvider.Apple ? AppleLogoResource : GoogleLogoResource);
            if (logo != null)
            {
                var image = new VisualElement { name = LogoName, pickingMode = PickingMode.Ignore };
                image.AddToClassList(provider == AccountProvider.Apple ? "apple-sign-in-btn__logo" : "google-sign-in-btn__logo");
                image.style.backgroundImage = new StyleBackground(logo);
                button.Add(image);
            }

            var label = new Label(Title(provider)) { name = LabelName, pickingMode = PickingMode.Ignore };
            label.AddToClassList("sign-in-btn__label");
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
