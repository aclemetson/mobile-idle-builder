using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Letter-by-letter reveal of one line of text (#809), as a plain stepper so it runs without a scene.
    ///
    /// The whole line is laid out once and the part not shown yet is drawn transparent
    /// (<see cref="Markup"/> wraps it in <c>&lt;color=#00000000&gt;</c>; UI Toolkit 6000.3 has no
    /// <c>&lt;alpha&gt;</c> tag). So words never jump between lines, the box never grows, and the text engine
    /// still decides where every glyph goes: right-to-left and mixed-direction text appear in reading order
    /// without reversing anything here.
    ///
    /// Steps are grapheme clusters (<see cref="ClusterLength"/>), never <c>char</c>s: an accent written as a
    /// combining mark, an emoji (ZWJ families, skin tones, flags), a surrogate pair, a Hindi conjunct or a Thai
    /// vowel mark is one step and is never cut. Rich-text tags are skipped and never counted. In scripts whose
    /// letters join (Arabic, Syriac, N'Ko, Mongolian) a letter's shape depends on the next one, so the hidden
    /// part only ever starts at a word break there: those lines appear word by word and shaping never breaks.
    ///
    /// Optional pauses after sentence and clause punctuation come from one table (<see cref="PauseFor"/>).
    /// Reusable for hints, toasts or the codex later; <see cref="DialogueController"/> drives it on unscaled time.
    /// </summary>
    public sealed class TextReveal
    {
        /// <summary>The hidden part: fully transparent, so it keeps its place in the layout.</summary>
        public const string HideTag = "<color=#00000000>";

        /// <summary>Extra steps of wait after a sentence end / a clause break (so they scale with the speed).</summary>
        public const float SentencePause = 8f, ClausePause = 3f;

        string _text = string.Empty;
        readonly List<int>   _starts = new();   // source index where each visible cluster starts
        readonly List<int>   _cuts   = new();   // _cuts[k]: where the hidden part starts with k clusters shown
        readonly List<float> _cost   = new();   // steps it takes to show cluster k (1 + any pause before it)
        int   _visible;
        float _budget;

        /// <summary>The full line (tokens already resolved).</summary>
        public string Text => _text;
        /// <summary>Visible grapheme clusters in the line (tags not counted).</summary>
        public int Count => _starts.Count;
        /// <summary>Clusters shown so far.</summary>
        public int Visible => _visible;
        public bool IsComplete => _visible >= _starts.Count;
        /// <summary>Index in <see cref="Text"/> where the hidden part starts (<c>Text.Length</c> when complete).</summary>
        public int CutIndex => IsComplete ? _text.Length : _cuts[_visible];

        public TextReveal() { }
        public TextReveal(string text) => Reset(text);

        /// <summary>Starts a new line with nothing shown.</summary>
        public void Reset(string text)
        {
            _text = text ?? string.Empty;
            _starts.Clear(); _cuts.Clear(); _cost.Clear();
            _visible = 0; _budget = 0f;
            Split(_text, _starts);

            for (int k = 0; k < _starts.Count; k++)
            {
                _cuts.Add(SnapToWord(k));
                _cost.Add(1f + (k > 0 ? PauseAfter(_text, _starts[k - 1], _starts[k]) : 0f));
            }
        }

        /// <summary>
        /// Moves on by <paramref name="dt"/> seconds at <paramref name="clustersPerSecond"/>. 0 or less means
        /// Instant: everything at once. A big <paramref name="dt"/> (a hitch) just shows more; zero, negative or
        /// NaN shows nothing new. Returns the clusters now shown.
        /// </summary>
        public int Advance(float dt, float clustersPerSecond)
        {
            if (IsComplete) return _visible;
            if (!(clustersPerSecond > 0f)) { Complete(); return _visible; }
            if (!(dt > 0f)) return _visible;

            _budget += dt * clustersPerSecond;
            while (_visible < _starts.Count && _budget >= _cost[_visible])
            {
                _budget -= _cost[_visible];
                _visible++;
            }
            if (IsComplete) _budget = 0f;
            return _visible;
        }

        /// <summary>Shows the whole line now (a tap during the reveal).</summary>
        public void Complete() { _visible = _starts.Count; _budget = 0f; }

        /// <summary>Tests: exactly <paramref name="k"/> clusters shown.</summary>
        internal void ShowUpTo(int k) { _visible = k < 0 ? 0 : k > _starts.Count ? _starts.Count : k; _budget = 0f; }

        /// <summary>
        /// The line with the not-yet-shown part made transparent, or the plain line once complete. Builds a new
        /// string, so call it only when <see cref="Visible"/> changed. Colour and mark tags in the hidden part are
        /// dropped (they change no layout): a <c>&lt;/color&gt;</c> there would close the hiding colour and show
        /// the rest of the line early.
        /// </summary>
        public string Markup()
        {
            int cut = CutIndex;
            if (cut >= _text.Length) return _text;
            string hidden = _text.Substring(cut);
            if (hidden.IndexOf('<') >= 0) hidden = ColorTags.Replace(hidden, string.Empty);
            return string.Concat(_text.Substring(0, cut), HideTag, hidden);
        }

        static readonly Regex ColorTags = new(@"</?(color|mark|alpha)(=[^>]*)?>", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // ── Splitting ──────────────────────────────────────────────────────────

        /// <summary>Start index of every visible grapheme cluster in <paramref name="text"/>, skipping tags.</summary>
        internal static void Split(string text, List<int> starts)
        {
            int i = 0;
            while (i < text.Length)
            {
                int tagEnd = TagEnd(text, i);
                if (tagEnd > i) { i = tagEnd; continue; }
                starts.Add(i);
                i += ClusterLength(text, i);
            }
        }

        /// <summary>
        /// Length of the grapheme cluster at <paramref name="i"/>. Unity's Mono <see cref="StringInfo"/> only keeps
        /// combining marks and surrogate pairs together (pre-.NET 5 rules), so the extended-cluster cases a reader
        /// still sees as one letter are added here: emoji ZWJ sequences, skin-tone modifiers, flag pairs and Indic
        /// conjuncts (a virama joins the next consonant). A cluster never runs into a tag.
        /// </summary>
        internal static int ClusterLength(string text, int i)
        {
            int end = i + Element(text, i);
            while (end < text.Length && text[end] != '<')
            {
                if (text[end] == Zwj)                                   // ZWJ: keep it and what it joins
                {
                    end++;
                    if (end < text.Length && text[end] != '<') end += Element(text, end);
                    continue;
                }
                bool flagHalf = end - i == 2 && IsRegionalIndicator(text, i) && IsRegionalIndicator(text, end);
                if (IsVirama(text[end - 1]) || IsEmojiModifier(text, end) || flagHalf)
                {
                    end += Element(text, end);
                    continue;
                }
                break;
            }
            return end - i;
        }

        const char Zwj = '‍';

        static int Element(string text, int i) => StringInfo.GetNextTextElement(text, i).Length;

        /// <summary>Viramas of the Indic scripts, Sinhala and Myanmar: they join the next consonant.</summary>
        static bool IsVirama(char c) => c == '्' || c == '্' || c == '੍' || c == '્' || c == '୍' ||
                                        c == '்' || c == '్' || c == '್' || c == '്' || c == '්' ||
                                        c == '္';

        /// <summary>A skin-tone modifier (U+1F3FB..U+1F3FF) starts at <paramref name="i"/>.</summary>
        static bool IsEmojiModifier(string text, int i) =>
            i + 1 < text.Length && text[i] == '\uD83C' && text[i + 1] >= '\uDFFB' && text[i + 1] <= '\uDFFF';

        /// <summary>A regional indicator (U+1F1E6..U+1F1FF, half of a flag) starts at <paramref name="i"/>.</summary>
        static bool IsRegionalIndicator(string text, int i) =>
            i >= 0 && i + 1 < text.Length && text[i] == '\uD83C' && text[i + 1] >= '\uDDE6' && text[i + 1] <= '\uDDFF';

        /// <summary>Index just past a rich-text tag starting at <paramref name="i"/>, or <paramref name="i"/> when there is none.</summary>
        internal static int TagEnd(string text, int i)
        {
            if (text[i] != '<' || i + 1 >= text.Length) return i;
            char first = text[i + 1];
            if (!(first == '/' || first == '#' || char.IsLetter(first))) return i;   // "<3", "< 5" stay text
            for (int j = i + 1; j < text.Length && j - i <= 128; j++)
            {
                char c = text[j];
                if (c == '>') return j + 1;
                if (c == '<' || c == '\n') return i;
            }
            return i;
        }

        /// <summary>
        /// Where the hidden part starts with <paramref name="k"/> clusters shown. In joining scripts it moves back
        /// to the start of the word, so the shaping of a half-shown word never changes as it appears.
        /// </summary>
        int SnapToWord(int k)
        {
            int w = k;
            while (w > 0 && Joins(_text, _starts[w - 1], _starts[w]) && Joins(_text, _starts[w], End(w)))
                w--;
            return _starts[w];
        }

        int End(int k) => k + 1 < _starts.Count ? _starts[k + 1] : _text.Length;

        /// <summary>True when the cluster in [<paramref name="from"/>, <paramref name="to"/>) is in a script whose letters join.</summary>
        static bool Joins(string text, int from, int to)
        {
            for (int i = from; i < to && i < text.Length; i++)
                if (IsJoiningScript(text[i])) return true;
            return false;
        }

        /// <summary>Arabic (with its supplements and presentation forms), Syriac, N'Ko, Mongolian.</summary>
        internal static bool IsJoiningScript(char c) =>
            (c >= '؀' && c <= 'ۿ') || (c >= '܀' && c <= 'ݏ') || (c >= 'ݐ' && c <= 'ݿ') ||
            (c >= '߀' && c <= '߿') || (c >= 'ࡠ' && c <= 'ࣿ') || (c >= '᠀' && c <= '᢯') ||
            (c >= 'ﭐ' && c <= '﷿') || (c >= 'ﹰ' && c <= '﻿');

        // ── Pauses ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Extra steps to wait after the cluster starting at <paramref name="from"/>, before the one starting at
        /// <paramref name="next"/>. Spaced punctuation only pauses before a space or line break, so "7.5" and
        /// "3:00" don't stall; CJK full-width marks pause on their own.
        /// </summary>
        internal static float PauseAfter(string text, int from, int next)
        {
            if (ClusterLength(text, from) != 1) return 0f;
            float pause = PauseFor(text[from], out bool needsSpace);
            if (pause <= 0f) return 0f;
            if (!needsSpace) return pause;
            return next < text.Length && char.IsWhiteSpace(text[next]) ? pause : 0f;
        }

        /// <summary>
        /// The pause table, every language in one place. Sentence ends: <c>. ! ? …</c>, Arabic <c>؟</c>, Devanagari
        /// <c>। ॥</c>, CJK <c>。！？</c>. Clause breaks: <c>, ; :</c>, Arabic <c>، ؛</c>, CJK <c>、，；：</c>.
        /// Spanish <c>¿ ¡</c> open a sentence and never pause.
        /// </summary>
        internal static float PauseFor(char c, out bool needsSpace)
        {
            needsSpace = true;
            switch (c)
            {
                case '.': case '!': case '?': case '…': case '؟': case '।': case '॥':
                    return SentencePause;
                case ',': case ';': case ':': case '،': case '؛':
                    return ClausePause;
            }
            needsSpace = false;
            switch (c)
            {
                case '。': case '！': case '？':
                    return SentencePause;
                case '、': case '，': case '；': case '：':
                    return ClausePause;
            }
            return 0f;
        }
    }
}
