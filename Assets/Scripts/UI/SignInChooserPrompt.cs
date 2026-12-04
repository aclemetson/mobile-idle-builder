using System.Threading.Tasks;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The first-launch sign-in window on the loading screen (<c>sign-in-chooser</c> in LoadingScreen.uxml): Sign in
    /// with Apple (iOS), Sign in with Google, or Play as guest, with the same buttons as Settings
    /// (<see cref="SignInButtonStyle"/>). UGSCloudSaveService shows it on a fresh install instead of opening the
    /// Google account picker by itself (docs/agents/save-system.md, "Cross-device saves").
    ///
    /// ECSLoadBridge keeps the load waiting while it is open (<see cref="IsOpen"/>), so a returning player's cloud
    /// save is the one that loads. If the loading screen goes away with a choice pending, the choice becomes guest,
    /// so the sign-in never hangs.
    /// </summary>
    public sealed class SignInChooserPrompt : IFirstSignInChooser
    {
        internal static string Message => Loc.Ui("Sign in to keep your progress safe and play on all your devices.");

        static SignInChooserPrompt s_loading;
        static readonly object s_modalOwner = new();

        readonly VisualElement _root, _buttons;
        readonly Label _message, _error;
        readonly Button _apple, _google, _guest;
        TaskCompletionSource<FirstSignInChoice> _pending;
        bool _open;

        /// <summary>True while the window is up on the loading screen (choosing or signing in).</summary>
        public static bool IsOpen => s_loading != null && s_loading._open;

        SignInChooserPrompt(VisualElement root)
        {
            _root    = root;
            _buttons = root.Q("sign-in-chooser__buttons");
            _message = root.Q<Label>("sign-in-chooser__message");
            _error   = root.Q<Label>("sign-in-chooser__error");
            _apple   = root.Q<Button>("sign-in-chooser__apple");
            _google  = root.Q<Button>("sign-in-chooser__google");
            _guest   = root.Q<Button>("sign-in-chooser__guest");
            SignInButtonStyle.Apply(_apple, AccountProvider.Apple);
            SignInButtonStyle.Apply(_google, AccountProvider.Google);
            if (_apple  != null) _apple.clicked  += () => Choose(FirstSignInChoice.Apple);
            if (_google != null) _google.clicked += () => Choose(FirstSignInChoice.Google);
            if (_guest  != null) _guest.clicked  += () => Choose(FirstSignInChoice.Guest);
            HUDController.SetElementVisible(_root, false);
        }

        /// <summary>Called by LoadingScreenController with its root; registers the window with the cloud service.</summary>
        public static void InitLoadingScreen(VisualElement loadingRoot)
        {
            var root = loadingRoot?.Q("sign-in-chooser");
            if (root == null) return;
            s_loading = new SignInChooserPrompt(root);
            UGSCloudSaveService.FirstSignInChooser = s_loading;
        }

        /// <summary>The loading screen is going away: a pending choice becomes guest.</summary>
        public static void ReleaseLoadingScreen()
        {
            var prompt = s_loading;
            if (prompt == null) return;
            s_loading = null;
            if (UGSCloudSaveService.FirstSignInChooser == prompt) UGSCloudSaveService.FirstSignInChooser = null;
            if (prompt._pending != null)
                GameLogger.Warning("[SignInChooser] Loading screen closed with the sign-in choice open; playing as a guest.");
            prompt.Choose(FirstSignInChoice.Guest);
            prompt.Close();
        }

        // Not once the game has loaded: the loading screen is about to fade, and the load no longer waits for it.
        public bool CanShow => s_loading == this && _root.panel != null &&
                               (ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.IsLoaded);

        public Task<FirstSignInChoice> ChooseAsync(bool appleAvailable, string error)
        {
            _pending = new TaskCompletionSource<FirstSignInChoice>(TaskCreationOptions.RunContinuationsAsynchronously);
            HUDController.SetElementVisible(_apple, appleAvailable);
            HUDController.SetElementVisible(_buttons, true);
            if (_message != null) _message.text = Message;
            SignInButtonStyle.SetText(_apple, SignInButtonStyle.Title(AccountProvider.Apple));
            SignInButtonStyle.SetText(_google, SignInButtonStyle.Title(AccountProvider.Google));
            if (_error != null) _error.text = error ?? "";
            HUDController.SetElementVisible(_error, !string.IsNullOrEmpty(error));

            if (!_open)
            {
                _open = true;
                HUDController.SetElementVisible(_root, true);
                UIInputBlocker.SetModal(s_modalOwner, true);
                GameLogger.Info($"[SignInChooser] Showing the first sign-in choice (Apple {(appleAvailable ? "on" : "off")}).");
            }
            return _pending.Task;
        }

        public void ShowBusy(string status)
        {
            HUDController.SetElementVisible(_buttons, false);
            HUDController.SetElementVisible(_error, false);
            if (_message != null) _message.text = status;
        }

        public void Close()
        {
            if (!_open) return;
            _open = false;
            HUDController.SetElementVisible(_root, false);
            UIInputBlocker.SetModal(s_modalOwner, false);
        }

        /// <summary>Answers the open choice (button taps; tests).</summary>
        internal void Choose(FirstSignInChoice choice)
        {
            var pending = _pending;
            _pending = null;
            pending?.TrySetResult(choice);
        }

        /// <summary>Test seam: the registered loading-screen window.</summary>
        internal static SignInChooserPrompt Current => s_loading;

        /// <summary>Test seam: forget the window.</summary>
        internal static void ResetForTests()
        {
            if (s_loading != null && UGSCloudSaveService.FirstSignInChooser == s_loading)
                UGSCloudSaveService.FirstSignInChooser = null;
            if (s_loading != null) UIInputBlocker.SetModal(s_modalOwner, false);
            s_loading = null;
        }
    }
}
