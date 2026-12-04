using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Sibling MonoBehaviour on the HUD GameObject. Shows one-shot notices on open: the game-data update notice
    /// (remote <c>gamedata.updatedUtc</c>), What's new (#502) and dev broadcasts (#661). Notices raised on the
    /// same launch queue up (<see cref="NoticeQueue"/>) and show one after another. Mirrors
    /// <see cref="IdleReturnSubController"/>: Init() is called by HUDController.OnEnable() after the
    /// UIDocument is ready; Show() is called via HudChromeSubController.MaybeShowGameUpdateNotice() from
    /// ECSLoadBridge after the save is applied.
    /// </summary>
    public class GameUpdateNoticeSubController : MonoBehaviour
    {
        private VisualElement _modal;
        private Label         _title;
        private Label         _message;
        private Button        _okBtn;
        private readonly NoticeQueue _queue = new NoticeQueue();

        public void Init(VisualElement root, HUDController hud)
        {
            _modal   = root.Q("game-update-modal");
            _title   = root.Q<Label>("game-update-title");
            _message = root.Q<Label>("game-update-message");
            _okBtn   = root.Q<Button>("btn-game-update-ok");

            if (_okBtn != null)
                _okBtn.clicked += Hide;
        }

        /// <param name="leftAligned">Release notes (#502) are bullet lists, which read better left-aligned.</param>
        /// <param name="onDismiss">Runs when the player dismisses this notice (e.g. to mark a broadcast seen).</param>
        public void Show(string title, string message, bool leftAligned = false, Action onDismiss = null)
        {
            if (_modal == null) return;
            if (_queue.Enqueue(new NoticeQueue.Notice(title, message, leftAligned, onDismiss)))
                Display(_queue.Current.Value);
        }

        private void Display(NoticeQueue.Notice n)
        {
            if (_title   != null) _title.text   = string.IsNullOrEmpty(n.Title) ? Loc.Ui("Game Updated") : n.Title;
            if (_message != null)
            {
                _message.text = n.Message ?? "";
                if (n.LeftAligned) _message.style.unityTextAlign = TextAnchor.UpperLeft;
                else               _message.style.unityTextAlign = StyleKeyword.Null;
            }
            var scroll = _modal.Q<ScrollView>("game-update-scroll");
            if (scroll != null) scroll.scrollOffset = Vector2.zero;   // a long note opens at its start
            _modal.RemoveFromClassList("hidden");
        }

        /// <summary>True while the update notice is on screen.</summary>
        public bool IsOpen => _modal != null && !_modal.ClassListContains("hidden");

        /// <summary>Back button: dismiss exactly as the OK button does.</summary>
        public void Close() => Hide();

        private void Hide()
        {
            var next = _queue.Dismiss();
            if (next.HasValue) Display(next.Value);
            else _modal?.AddToClassList("hidden");
        }
    }
}
