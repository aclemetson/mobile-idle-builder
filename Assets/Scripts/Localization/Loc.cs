using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Player-facing text by key, in the player's language (f7, docs/agents/tasks/archive/feature-localization.md).
    ///
    /// Tables: Resources/Localization/&lt;code&gt;.json ({"entries":[{"key","text","src"}]}); en is the source of
    /// truth, other languages store the English they were translated from in <c>src</c>. A missing entry, or one
    /// whose src no longer matches the English (stale), falls back to English. <see cref="Pseudo"/> is a test
    /// language built from English at runtime: accented, about a third longer, bracketed, so clipped text and
    /// strings that skip the tables stand out (editor and development builds only).
    ///
    /// Game data (names, descriptions, dialogue, hints) has no keys: <see cref="Data"/> looks a text up by its
    /// English, in Resources/Localization/Data/&lt;code&gt;.json. game_data.json stays the only English source, and a
    /// text whose English changed (an edit, a remote override) shows in English until it is retranslated.
    ///
    /// Text: <c>{0}</c> arguments (formatted in the language's culture) and plurals <c>{0|# String|# Strings}</c>,
    /// where <c>#</c> is the number. Language: the saved choice (per device, PlayerPrefs), else the device language
    /// when we have it, else English. Outside Play mode (EditMode tests) it is English unless set.
    /// </summary>
    public static class Loc
    {
        public const string English = "en";
        public const string Pseudo  = "qps";
        const string PrefKey = "loc.language";

        [Serializable] public class Entry { public string key; public string text; public string src; }
        [Serializable] public class Table { public List<Entry> entries = new(); }
        [Serializable] public class LanguageInfo
        {
            public string code; public string name; public string culture;
            /// <summary>Dialogue reveal speed multiplier (#809): below 1 for dense scripts such as Chinese. 0 or missing = 1.</summary>
            public float revealScale = 1f;
        }
        [Serializable] class LanguageList { public List<LanguageInfo> languages = new(); }

        /// <summary>Raised after the language changes, so open UI can refresh its text.</summary>
        public static event Action Changed;

        static string _language;
        static Dictionary<string, string> _en;
        static Dictionary<string, Entry> _current;
        static Dictionary<string, string> _data;   // English game-data text -> translation
        static List<LanguageInfo> _languages;
        static CultureInfo _culture;

        /// <summary>The language in use ("en", "es", ...).</summary>
        public static string Language { get { EnsureLanguage(); return _language; } }

        /// <summary>Culture for numbers in the current language ("7,5" in Spanish).</summary>
        public static CultureInfo Culture
        {
            get
            {
                EnsureLanguage();
                return _culture ??= CultureFor(_language);
            }
        }

        /// <summary>Reveal speed multiplier of the current language (<c>revealScale</c> in languages.json, default 1).</summary>
        public static float RevealScale
        {
            get
            {
                string code = Language;
                foreach (var l in Available)
                    if (l.code == code) return l.revealScale > 0f ? l.revealScale : 1f;
                return 1f;
            }
        }

        /// <summary>Languages a player can pick: every shipped table, plus the test language in dev builds.</summary>
        public static IReadOnlyList<LanguageInfo> Available
        {
            get
            {
                if (_languages != null) return _languages;
                var asset = Resources.Load<TextAsset>("Localization/languages");
                var list = asset != null ? JsonUtility.FromJson<LanguageList>(asset.text)?.languages : null;
                _languages = new List<LanguageInfo>();
                foreach (var l in list ?? new List<LanguageInfo>())
                    if (l != null && (l.code == English || Resources.Load<TextAsset>("Localization/" + l.code) != null))
                        _languages.Add(l);
                if (!_languages.Exists(l => l.code == English))
                    _languages.Insert(0, new LanguageInfo { code = English, name = "English", culture = "en-US" });
#if UNITY_EDITOR || DEVELOPMENT_BUILD
                _languages.Add(new LanguageInfo { code = Pseudo, name = "[Ƥşéûδô]", culture = "en-US" });
#endif
                return _languages;
            }
        }

        /// <summary>Switches language, remembers it on this device and raises <see cref="Changed"/>.</summary>
        public static void SetLanguage(string code)
        {
            code = string.IsNullOrEmpty(code) ? English : code;
            bool changed = _language != code || _en == null;
            if (changed) Use(code);
            // Saved even when unchanged: picking the language already in use is still the player's choice.
            try { PlayerPrefs.SetString(PrefKey, code); PlayerPrefs.Save(); } catch (Exception) { /* edit-mode tests */ }
            if (changed) Changed?.Invoke();
        }

        /// <summary>True once the player has picked a language on this device (<see cref="LanguagePrompt"/>).</summary>
        public static bool HasChoice => !string.IsNullOrEmpty(PlayerPrefs.GetString(PrefKey, ""));

        /// <summary>Back to a first launch: the device language, until the player picks again.</summary>
        public static void ForgetChoice()
        {
            PlayerPrefs.DeleteKey(PrefKey);
            _en = null;
        }

        /// <summary>The text for <paramref name="key"/>; the key itself when even English has none.</summary>
        public static string T(string key)
        {
            EnsureLanguage();
            if (string.IsNullOrEmpty(key)) return string.Empty;
            _en.TryGetValue(key, out var en);
            if (_language == Pseudo) return en != null ? PseudoText(en) : key;
            if (_current != null && en != null && _current.TryGetValue(key, out var e)
                && !string.IsNullOrEmpty(e.text) && (string.IsNullOrEmpty(e.src) || e.src == en))
                return e.text;
            return en ?? key;
        }

        /// <summary><see cref="T(string)"/> with <c>{0}</c> arguments and plurals filled in.</summary>
        public static string T(string key, params object[] args) => Format(T(key), args);

        /// <summary>True when English has <paramref name="key"/>.</summary>
        public static bool Has(string key) { EnsureLanguage(); return key != null && _en.ContainsKey(key); }

        /// <summary>True when the current language has an up-to-date translation of <paramref name="key"/>.</summary>
        public static bool IsTranslated(string key)
        {
            EnsureLanguage();
            if (_language == English || _language == Pseudo) return true;
            return _en.TryGetValue(key ?? "", out var en) && _current != null && _current.TryGetValue(key, out var e)
                   && !string.IsNullOrEmpty(e.text) && (string.IsNullOrEmpty(e.src) || e.src == en);
        }

        /// <summary>Game-data text in the player's language; the English itself when it has no current translation.
        /// ScriptableObjects expose it as DisplayName, Description, ... next to the raw English fields.</summary>
        public static string Data(string english)
        {
            if (string.IsNullOrEmpty(english)) return english;
            EnsureLanguage();
            if (_language == English) return english;
            if (_language == Pseudo) return PseudoText(english);
            return _data != null && _data.TryGetValue(english, out var t) ? t : english;
        }

        /// <summary>UI text written in code or UXML, looked up by its English like <see cref="Data"/>. Pass a literal:
        /// scripts/localization/game_text.py collects the text of every call.</summary>
        public static string Ui(string english) => Data(english);

        /// <summary><see cref="Ui(string)"/> with <c>{0}</c> arguments and plurals filled in.</summary>
        public static string Ui(string english, params object[] args) => Format(Data(english), args);

        // ── Formatting ────────────────────────────────────────────────────────

        static readonly Regex PluralRe = new(@"\{(\d+)\|([^|{}]*)\|([^|{}]*)\}", RegexOptions.Compiled);

        /// <summary>Fills plurals then <c>{0}</c> arguments in the current culture. Bad patterns return the text
        /// unchanged rather than throw.</summary>
        public static string Format(string text, params object[] args)
        {
            if (string.IsNullOrEmpty(text) || args == null || args.Length == 0) return text;
            var culture = Culture;
            if (text.IndexOf('|') >= 0) text = PluralRe.Replace(text, m =>
            {
                int i = int.Parse(m.Groups[1].Value);
                if (i >= args.Length) return m.Value;
                double n = Convert.ToDouble(args[i], CultureInfo.InvariantCulture);
                string form = IsOne(n, _language) ? m.Groups[2].Value : m.Groups[3].Value;
                string num = args[i] is IFormattable f
                    ? f.ToString(Math.Abs(n - Math.Round(n)) < 1e-9 ? "N0" : "0.##", culture)
                    : Convert.ToString(args[i], culture);
                return form.Replace("#", num);
            });
            try { return string.Format(culture, text, args); }
            catch (FormatException) { return text; }
        }

        /// <summary>CLDR "one" for the languages we ship: French counts 0 and 1 as one, the rest only 1.</summary>
        public static bool IsOne(double n, string language) =>
            language == "fr" ? n >= 0 && n < 2 : Math.Abs(n - 1) < 1e-9;

        // ── Pseudo-localization ───────────────────────────────────────────────

        const string Plain   = "aceinoruyACEINORUY";
        const string Accents = "àçéîñôŕûýÀÇÉÎÑÔŔÛÝ";
        static readonly Regex Protected = new(@"\{[^{}]*\}|\$[a-z_.0-9]+|<[^<>]+>", RegexOptions.Compiled);

        /// <summary>Accents letters, pads by about a third and brackets the text; leaves {0} arguments, $references
        /// and rich-text tags alone.</summary>
        public static string PseudoText(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            var sb = new StringBuilder("[");
            int last = 0, letters = 0;
            foreach (Match m in Protected.Matches(text))
            {
                letters += AppendAccented(sb, text, last, m.Index);
                sb.Append(m.Value);
                last = m.Index + m.Length;
            }
            letters += AppendAccented(sb, text, last, text.Length);
            sb.Append(' ').Append('~', Math.Max(1, letters / 3)).Append(']');
            return sb.ToString();
        }

        static int AppendAccented(StringBuilder sb, string s, int from, int to)
        {
            int n = 0;
            for (int i = from; i < to; i++)
            {
                char c = s[i];
                int k = Plain.IndexOf(c);
                sb.Append(k >= 0 ? Accents[k] : c);
                if (char.IsLetter(c)) n++;
            }
            return n;
        }

        // ── Loading ───────────────────────────────────────────────────────────

        static void EnsureLanguage()
        {
            if (_en != null) return;
            Use(Application.isPlaying ? ChooseStartLanguage() : English);
        }

        static string ChooseStartLanguage()
        {
            string saved = null;
            try { saved = PlayerPrefs.GetString(PrefKey, ""); } catch (Exception) { }
            if (!string.IsNullOrEmpty(saved) && Offers(saved))
                return saved;
            string device = DeviceLanguage(Application.systemLanguage);
            return device != null && Offers(device) ? device : English;
        }

        static bool Offers(string code)
        {
            foreach (var l in Available) if (l.code == code) return true;
            return false;
        }

        /// <summary>Our language code for a device language; null when we don't ship it.</summary>
        public static string DeviceLanguage(SystemLanguage l) => l switch
        {
            SystemLanguage.English    => English,
            SystemLanguage.Spanish    => "es",
            SystemLanguage.Portuguese => "pt-BR",
            SystemLanguage.German     => "de",
            SystemLanguage.French     => "fr",
            _ => null,
        };

        static void Use(string code)
        {
            _en = ToMap(Load(English));
            _current = code == English || code == Pseudo ? null : ToEntryMap(Load(code));
            _language = code == English || code == Pseudo || _current != null ? code : English;
            _data = _language == English || _language == Pseudo ? null : ToSourceMap(Load("Data/" + _language));
            _culture = null;
        }

        static Table Load(string code)
        {
            var asset = Resources.Load<TextAsset>("Localization/" + code);
            if (asset == null) return null;
            try { return JsonUtility.FromJson<Table>(asset.text); }
            catch (Exception ex) { GameLogger.Warning($"[Loc] {code}.json does not parse: {ex.Message}"); return null; }
        }

        static Dictionary<string, string> ToMap(Table t)
        {
            var d = new Dictionary<string, string>();
            if (t?.entries != null)
                foreach (var e in t.entries)
                    if (e != null && !string.IsNullOrEmpty(e.key)) d[e.key] = e.text ?? "";
            return d;
        }

        static Dictionary<string, Entry> ToEntryMap(Table t)
        {
            if (t?.entries == null) return null;
            var d = new Dictionary<string, Entry>();
            foreach (var e in t.entries)
                if (e != null && !string.IsNullOrEmpty(e.key)) d[e.key] = e;
            return d;
        }

        static Dictionary<string, string> ToSourceMap(Table t)
        {
            if (t?.entries == null) return null;
            var d = new Dictionary<string, string>();
            foreach (var e in t.entries)
                if (e != null && !string.IsNullOrEmpty(e.src) && !string.IsNullOrEmpty(e.text)) d.TryAdd(e.src, e.text);
            return d;
        }

        static CultureInfo CultureFor(string code)
        {
            string name = "en-US";
            foreach (var l in Available)
                if (l.code == code && !string.IsNullOrEmpty(l.culture)) name = l.culture;
            try { return CultureInfo.GetCultureInfo(name); }
            catch (CultureNotFoundException) { return CultureInfo.InvariantCulture; }
        }

#if UNITY_EDITOR
        /// <summary>Tests: use these tables instead of Resources (null language table = English only).</summary>
        internal static void UseTablesForTesting(string code, Table english, Table language, string culture = "en-US",
                                                 Table data = null)
        {
            _en = ToMap(english);
            _current = language != null ? ToEntryMap(language) : null;
            _data = ToSourceMap(data);
            _language = code;
            _culture = CultureInfo.GetCultureInfo(culture);
        }

        /// <summary>Tests: forget everything so the next call loads from Resources again (English).</summary>
        internal static void ResetForTesting()
        {
            _en = null; _current = null; _data = null; _language = null; _culture = null; _languages = null;
        }
#endif
    }
}
