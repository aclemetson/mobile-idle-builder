using System;
using System.Collections;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The first-launch language window on the loading screen (<c>language-choice</c> in LoadingScreen.uxml, f7).
    /// Comes before every other first-launch window and before GameScene loads, so the tutorial starts in the
    /// player's language. One tap on a flag picks it and saves it as the Settings language.
    /// </summary>
    public sealed class LanguagePrompt
    {
        const float FlagScale = 2f;

        static LanguagePrompt s_loading;
        static readonly object s_modalOwner = new();

        /// <summary>Test seams: the real ones read and write this device's saved language.</summary>
        internal static Func<bool> HasChoice = () => Loc.HasChoice;
        internal static Action<string> SaveChoice = Loc.SetLanguage;

        readonly VisualElement _root, _flags;
        bool _open, _answered;

        LanguagePrompt(VisualElement root)
        {
            _root  = root;
            _flags = root.Q("language-choice__flags");
            HUDController.SetElementVisible(_root, false);
        }

        /// <summary>Called by LoadingScreenController with its root.</summary>
        public static void InitLoadingScreen(VisualElement loadingRoot)
        {
            var root = loadingRoot?.Q("language-choice");
            s_loading = root != null ? new LanguagePrompt(root) : null;
        }

        /// <summary>The loading screen is going away.</summary>
        public static void ReleaseLoadingScreen()
        {
            s_loading?.Close();
            s_loading = null;
        }

        /// <summary>Shows the window if no language was ever picked on this device, and waits for the pick.</summary>
        public static IEnumerator AskIfNeeded()
        {
            var prompt = s_loading;
            if (prompt?._flags == null || HasChoice()) yield break;
            prompt.Open();
            while (!prompt._answered && s_loading == prompt) yield return null;
            prompt.Close();
        }

        void Open()
        {
            _open = true;
            _answered = false;
            // Shown in the device's language when we have it; the flags and names need no reading.
            var title = _root.Q<Label>("language-choice__title");
            var hint  = _root.Q<Label>("language-choice__hint");
            if (title != null) title.text = Loc.T("language.choice.title");
            if (hint  != null) hint.text  = Loc.T("language.choice.hint");

            _flags.Clear();
            foreach (var lang in Loc.Available)
            {
                var item = new VisualElement();
                item.AddToClassList("ls-language__item");
                var btn = LanguageFlags.Create(lang, () => Pick(lang.code), FlagScale);
                btn.style.marginRight = 0;
                btn.style.opacity = 1f;   // nothing is picked yet, so no flag is dimmed
                item.Add(btn);
                if (btn.ClassListContains("language-flag"))
                {
                    var name = new Label(lang.name);
                    name.AddToClassList("ls-language__name");
                    item.Add(name);
                }
                _flags.Add(item);
            }
            HUDController.SetElementVisible(_root, true);
            UIInputBlocker.SetModal(s_modalOwner, true);
            GameLogger.Info("[Loc] Showing the language choice.");
        }

        internal void Pick(string code)
        {
            SaveChoice(code);
            _answered = true;
        }

        void Close()
        {
            if (!_open) return;
            _open = false;
            HUDController.SetElementVisible(_root, false);
            UIInputBlocker.SetModal(s_modalOwner, false);
        }

        /// <summary>Test seam: the registered window.</summary>
        internal static LanguagePrompt Current => s_loading;
    }
}
