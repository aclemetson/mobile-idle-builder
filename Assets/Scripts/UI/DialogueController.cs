using System;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Drives the bottom-bar dialogue box in GameHUD.
    /// Call PlayDialogue(DialogueSO) to begin a sequence; subscribe to OnDialogueComplete
    /// to be notified when the last line is dismissed.
    ///
    /// Attach to any scene GameObject; wire the UIDocument reference in the Inspector
    /// (or it will auto-find one in the scene on Start).
    ///
    /// Lines appear letter by letter at the player's Text speed (#809, <see cref="TextReveal"/>, unscaled time so
    /// a pausing dialogue and DevTimeScale don't change it). A tap on ▶ / ✓ or on the box while a line is still
    /// appearing shows the whole line; the next tap on ▶ / ✓ moves on, so no line is skipped unseen. Instant shows
    /// the line at once, as before. Highlight, action and sound still fire when the line starts.
    /// </summary>
    public class DialogueController : MonoBehaviour
    {
        [SerializeField] private UIDocument _uiDocument;

        public event Action OnDialogueComplete;
        /// <summary>
        /// Fired each time a new line is shown. Passes the highlight_target string
        /// (empty string = clear any existing highlight).
        /// </summary>
        public event Action<string> OnHighlightRequested;
        /// <summary>
        /// Fired each time a new line is shown and that line has a non-empty action string.
        /// Routed to TutorialOverlayController for one-shot directives.
        /// </summary>
        public event Action<string> OnActionTriggered;

        private VisualElement _box;
        private VisualElement _blocker;
        private VisualElement _portrait;
        private Label         _speaker;
        private Label         _text;
        private Button        _nextBtn;

        private DialogueSO _current;
        private int        _lineIndex;

        private readonly TextReveal _reveal = new();
        private int _shownVisible = -1;   // clusters in the label's text, so it is rebuilt only when that changes

        /// <summary>True while a dialogue is on screen.</summary>
        public bool IsPlaying => _current != null;

        /// <summary>True while the dialogue on screen holds Time.timeScale at 0.</summary>
        public bool IsPausingGame => _current != null && PausesGame(_current);

        void Start()
        {
            if (_uiDocument == null)
                _uiDocument = FindAnyObjectByType<UIDocument>();
            if (_uiDocument == null) return;

            var root = _uiDocument.rootVisualElement;
            _box     = root.Q("dialogue-box");
            _blocker = root.Q("dialogue-blocker");
            _portrait = root.Q("dialogue-portrait");
            _speaker = root.Q<Label>("dialogue-speaker");
            _text    = root.Q<Label>("dialogue-text");
            _nextBtn = root.Q<Button>("btn-dialogue-next");

            if (_nextBtn != null)
                _nextBtn.clicked += AdvanceLine;
            _box?.RegisterCallback<ClickEvent>(OnBoxClicked);

            if (_box != null)
                _box.AddToClassList("hidden");

            if (_blocker != null)
                _blocker.AddToClassList("hidden");
        }

        void OnDisable()
        {
            if (_nextBtn != null)
                _nextBtn.clicked -= AdvanceLine;
            _box?.UnregisterCallback<ClickEvent>(OnBoxClicked);
        }

        void Update()
        {
            if (_current == null || _reveal.IsComplete) return;
            _reveal.Advance(Time.unscaledDeltaTime, RevealSpeed());
            ShowRevealed();
        }

        /// <summary>True while the line on screen is still appearing.</summary>
        public bool IsRevealing => _current != null && !_reveal.IsComplete;

        /// <summary>Clusters per second from the Text speed setting and the language (0 = Instant).</summary>
        static float RevealSpeed() =>
            TextSpeed.For(SettingsService.Instance?.Current?.textSpeed ?? TextSpeed.Normal, Loc.RevealScale);

        /// <summary>Puts the revealed part in the label, rebuilding the string only when more is shown.</summary>
        private void ShowRevealed()
        {
            if (_text == null || _reveal.Visible == _shownVisible) return;
            _shownVisible = _reveal.Visible;
            _text.text = _reveal.Markup();
        }

        /// <summary>Shows the rest of a line still appearing. Returns false when it was already whole.</summary>
        private bool FinishReveal()
        {
            if (_reveal.IsComplete) return false;
            _reveal.Complete();
            ShowRevealed();
            return true;
        }

        // A tap on the box (not on ▶ / ✓, which has its own click) only finishes the reveal; it never advances.
        private void OnBoxClicked(ClickEvent evt)
        {
            if (_current == null) return;
            if (_nextBtn != null && evt.target is VisualElement t && (t == _nextBtn || _nextBtn.Contains(t))) return;
            FinishReveal();
        }

        /// <summary>Begins playing a dialogue sequence from the first line.</summary>
        public void PlayDialogue(DialogueSO dialogue)
        {
            if (dialogue == null || dialogue.lines == null || dialogue.lines.Length == 0)
            {
                OnDialogueComplete?.Invoke();
                return;
            }

            _current   = dialogue;
            _lineIndex = 0;
            // Pause is decided once for the whole sequence so paging through it never starts and
            // stops the world (#235). SetBoxVisible(false) restores time when it closes.
            Time.timeScale = PausesGame(dialogue) ? 0f : 1f;
            ShowLine(_lineIndex);
            SetBoxVisible(true);
        }

        /// <summary>True when any line of <paramref name="dialogue"/> asks to pause: the whole sequence pauses.</summary>
        internal static bool PausesGame(DialogueSO dialogue)
        {
            if (dialogue?.lines == null) return false;
            foreach (var line in dialogue.lines)
                if (line.pauseGame) return true;
            return false;
        }

        /// <summary>Hides the dialogue box immediately.</summary>
        public void HideDialogue()
        {
            _reveal.Complete();
            SetBoxVisible(false);
            _current = null;
        }

        private void AdvanceLine()
        {
            if (_current != null && FinishReveal()) return;   // first tap shows the whole line
            _lineIndex++;
            if (_current == null || _lineIndex >= _current.lines.Length)
            {
                SetBoxVisible(false);
                _current = null;
                OnDialogueComplete?.Invoke();
                return;
            }
            ShowLine(_lineIndex);
        }

        private void ShowLine(int index)
        {
            var line = _current.lines[index];
            Sfx.Play(SfxId.DialogueLine);

            if (_speaker != null)
                _speaker.text = Loc.Data(line.speakerName) ?? string.Empty;

            // Tokens are resolved first, so "$helium_4.value" appears as "40", letter by letter.
            _reveal.Reset(DialogueTokens.Resolve(Loc.Data(line.text) ?? string.Empty));
            _shownVisible = -1;
            if (RevealSpeed() <= 0f) _reveal.Complete();   // Instant: the whole line on the first frame
            ShowRevealed();

            if (_portrait != null)
            {
                if (line.portrait != null)
                {
                    _portrait.style.backgroundImage = new StyleBackground(line.portrait);
                    _portrait.style.display = DisplayStyle.Flex;
                }
                else
                {
                    _portrait.style.display = DisplayStyle.None;
                }
            }

            bool isLast = _current == null || _lineIndex >= _current.lines.Length - 1;
            if (_nextBtn != null)
            {
                if (isLast)
                {
                    GlyphIcon.SetOn(_nextBtn, GlyphIcon.Kind.Check);
                }
                else
                {
                    GlyphIcon.ClearFrom(_nextBtn);
                    _nextBtn.text = "▶";
                }
            }

            // Broadcast highlight target (empty string = clear)
            OnHighlightRequested?.Invoke(line.highlightTarget ?? "");

            if (!string.IsNullOrEmpty(line.action))
                OnActionTriggered?.Invoke(line.action);
        }

        private void SetBoxVisible(bool visible)
        {
            if (_box == null) return;
            if (visible)
            {
                _box.RemoveFromClassList("hidden");
                if (_blocker != null)
                {
                    bool wasHidden = _blocker.ClassListContains("hidden");
                    _blocker.RemoveFromClassList("hidden");
                    if (wasHidden)
                    {
                        // Let a tap already on its way (e.g. closing Research) reach the button underneath.
                        _blocker.pickingMode = PickingMode.Ignore;
                        var blocker = _blocker;
                        blocker.schedule.Execute(() => blocker.pickingMode = PickingMode.Position).StartingIn(300);
                    }
                }
            }
            else
            {
                _box.AddToClassList("hidden");
                _blocker?.AddToClassList("hidden");

                // Always restore time and clear highlights when dialogue closes
                Time.timeScale = 1f;
                OnHighlightRequested?.Invoke("");
            }
        }
    }
}
