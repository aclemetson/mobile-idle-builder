using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The simulated ad (<c>ads.mode = simulated</c>, dev and QA builds only): a full-screen card with a countdown as
    /// long as a real rewarded ad. Closing before the end asks first and costs the reward; the countdown waits while
    /// it asks and while the app is in the background. Game audio is paused, as under a real ad. Registers itself as
    /// <see cref="SimulatedAdProvider.Presenter"/>.
    ///
    /// Added to the HUD GameObject by <see cref="HUDController"/> (GetComponent ?? AddComponent), so no scene wiring.
    /// The close question lives in this card because ConfirmPrompt draws below it.
    /// </summary>
    public class SimulatedAdOverlayController : MonoBehaviour
    {
        VisualElement _card, _fill, _askRow;
        Label  _count, _message;
        Button _close, _keep, _leave;
        SimulatedAdTimer _timer;
        Action<bool>     _onClosed;
        bool _shownFinished;
        int  _shownSeconds = -1;
        readonly object _modalOwner = new();

        public bool IsOpen => _onClosed != null;

        public void Init(VisualElement root)
        {
            Close(false);   // the HUD was rebuilt under an open ad
            _card = root?.Q("simulated-ad-modal");
            if (_card == null)
            {
                GameLogger.Warning("[Ads] simulated-ad-modal missing from GameHUD.uxml. Simulated ads can't be shown.");
                return;
            }
            _fill    = _card.Q("simulated-ad__fill");
            _askRow  = _card.Q("simulated-ad__ask");
            _count   = _card.Q<Label>("simulated-ad__count");
            _message = _card.Q<Label>("simulated-ad__message");
            _close   = _card.Q<Button>("simulated-ad__close");
            _keep    = _card.Q<Button>("simulated-ad__keep");
            _leave   = _card.Q<Button>("simulated-ad__leave");

            // Unhook first: a second Init on the same tree would otherwise ask and un-ask with one tap.
            _close.clicked -= RequestClose;  _close.clicked += RequestClose;
            _keep.clicked  -= KeepWatching;  _keep.clicked  += KeepWatching;
            _leave.clicked -= Leave;         _leave.clicked += Leave;
            HUDController.SetElementVisible(_card, false);
            SimulatedAdProvider.Presenter = Present;
        }

        void Present(int seconds, Action<bool> onClosed)
        {
            Close(false);   // a second show while one is open closes the first without a reward
            _timer         = new SimulatedAdTimer(seconds);
            _onClosed      = onClosed;
            _shownSeconds  = -1;
            _shownFinished = false;
            ShowQuestion(false);
            HUDController.SetElementVisible(_card, true);
            UIInputBlocker.SetModal(_modalOwner, true);
            AudioListener.pause = true;
            Redraw();
        }

        void Update() => Tick(Time.unscaledDeltaTime);

        internal void Tick(float deltaSeconds)
        {
            if (!IsOpen) return;
            _timer.Tick(deltaSeconds);
            Redraw();
        }

        void Redraw()
        {
            _fill.style.width = Length.Percent(_timer.Progress * 100f);
            if (_timer.SecondsLeft != _shownSeconds)
            {
                _shownSeconds = _timer.SecondsLeft;
                _count.text   = _shownSeconds.ToString();
            }
            if (_timer.Finished && !_shownFinished)
            {
                _shownFinished = true;
                _message.text  = Loc.Ui("Reward earned. Close the ad to collect it.");
            }
        }

        /// <summary>Close button / Android back: collects once finished, else asks first; back again keeps watching.</summary>
        public void RequestClose()
        {
            if (!IsOpen) return;
            if (_timer.Finished)    Close(true);
            else if (_timer.Paused) KeepWatching();
            else                    ShowQuestion(true);
        }

        internal void KeepWatching() { if (IsOpen) ShowQuestion(false); }

        internal void Leave() => Close(false);

        void ShowQuestion(bool asking)
        {
            _timer.Paused = asking;
            HUDController.SetElementVisible(_askRow, asking);
            HUDController.SetElementVisible(_close, !asking);
            _message.text = asking
                ? Loc.Ui("Close the ad? You'll lose the reward.")
                : Loc.Ui("This stands in for a real ad during testing. Your reward is ready when the countdown ends.");
        }

        void Close(bool earned)
        {
            var cb = _onClosed;
            if (cb == null) return;
            _onClosed = null;
            AudioListener.pause = false;   // before the callback: the reward plays a sound
            HUDController.SetElementVisible(_card, false);
            UIInputBlocker.SetModal(_modalOwner, false);
            cb(earned);
        }

        // Never leave AdService waiting, or the game muted, when the HUD goes away under an open ad.
        void OnDisable() => Close(false);

        void OnDestroy()
        {
            if (SimulatedAdProvider.Presenter == (Action<int, Action<bool>>)Present)
                SimulatedAdProvider.Presenter = null;
        }
    }
}
