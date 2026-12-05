using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The Evolution panel (evolution-panel, Biology only): each life form's generations and genes, and the mutations
    /// waiting for a choice. Also announces a form that has just evolved. Rules: <see cref="Evolution"/>.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class EvolutionSubController : MonoBehaviour
    {
        const float PollSeconds = 0.5f;

        HUDController _hud;
        VisualElement _panel;
        Button        _button;
        ScrollView    _list;
        float         _nextPoll;
        string        _shown;
        readonly List<(LifeForm form, Label label)> _progress = new();

        static SaveData Save => SaveManager.Instance != null ? SaveManager.Instance.Current : null;

        /// <summary>In Biology, once the first life form can be made.</summary>
        static bool Available => Save != null && WorldRules.LivingWorld(Save)
                                 && Evolution.Line.Count > 0 && RecipeAvailability.IsAvailable(Evolution.Line[0].Recipe);

        public void Init(VisualElement root, HUDController hud)
        {
            _hud    = hud;
            _panel  = root.Q("evolution-panel");
            _button = root.Q<Button>("btn-evolution");
            _list   = root.Q<ScrollView>("evolution-list");
            _shown  = null;
        }

        public static bool NeedsChoice() => Available && Evolution.AnyPending(Save);

        void Update()
        {
            if (_button == null || Time.unscaledTime < _nextPoll) return;
            _nextPoll = Time.unscaledTime + PollSeconds;
            if (ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.IsLoaded) return;

            bool available = Available;
            _button.EnableInClassList("hidden", !available);
            while (available && Evolution.Evolved.Count > 0)
            {
                var form = Evolution.Evolved.Dequeue();
                _hud.ShowNotification("★", RecipeAvailability.IsAvailable(form.Recipe)
                    ? Loc.Ui("{0} evolved into {1}!", form.Parent.Recipe.DisplayName, form.Recipe.DisplayName)
                    : Loc.Ui("{0} is ready to evolve. Research {1} next.", form.Parent.Recipe.DisplayName,
                             form.Recipe.requiredResearch.DisplayName));
            }

            if (_panel == null || _panel.ClassListContains("hidden")) return;
            if (Key() != _shown) { Refresh(); return; }
            // Generations tick in place: rebuilding the list would swallow a tap on a mutation.
            foreach (var (form, label) in _progress) label.text = Progress(form);
        }

        /// <summary>Everything that changes the panel's layout (not the generation counts).</summary>
        static string Key()
        {
            var key = new StringBuilder();
            foreach (var f in Evolution.Line)
                key.Append(Evolution.IsEvolved(Save, f) ? '1' : '0').Append(Evolution.Pending(Save, f))
                   .Append(RecipeAvailability.IsAvailable(f.Recipe) ? '1' : '0');
            return key.Append(Evolution.Revision).ToString();
        }

        public void Refresh()
        {
            if (_list == null || Save == null) return;
            _shown = Key();
            _list.Clear();
            _progress.Clear();

            foreach (var form in Evolution.Line)
            {
                bool evolved = Evolution.IsEvolved(Save, form);
                var row = new VisualElement();
                row.AddToClassList("upgrade-row");
                row.EnableInClassList("upgrade-row--locked", !evolved);

                var header = new VisualElement();
                header.AddToClassList("upgrade-row-header");
                header.Add(Text(form.Recipe.DisplayName, "upgrade-row-name"));
                var progress = Text(Progress(form), "upgrade-row-level");
                header.Add(progress);
                row.Add(header);
                _list.Add(row);

                if (!evolved)
                {
                    row.Add(Text(LockText(form), "upgrade-row-desc"));
                    break;   // what comes after is a surprise
                }
                _progress.Add((form, progress));
                if (!RecipeAvailability.IsAvailable(form.Recipe))
                {
                    row.Add(Text(Loc.Ui("Research {0} to unlock", form.Recipe.requiredResearch.DisplayName), "upgrade-row-desc"));
                    break;
                }

                string genes = Summary(Evolution.EffectsOf(Save, form));
                if (genes.Length > 0) row.Add(Text(genes, "upgrade-row-desc"));
                if (Evolution.Pending(Save, form) > 0) AddChoices(row, form);
            }
        }

        void AddChoices(VisualElement row, LifeForm form)
        {
            row.Add(Text(Loc.Ui("Choose a mutation. Later forms keep it, except Twins."), "upgrade-row-prereq"));
            foreach (var gene in Evolution.Options(Save, form))
            {
                var picked = gene;
                var button = new Button { text = Describe(gene) };
                button.AddToClassList("craft-btn");
                button.AddToClassList("evolution-choice");
                button.clicked += () =>
                {
                    if (Evolution.Pick(Save, form, picked)) SaveManager.Instance.SaveLocal();
                    Refresh();
                };
                row.Add(button);
            }
        }

        static Label Text(string text, string style)
        {
            var label = new Label(text);
            label.AddToClassList(style);
            return label;
        }

        static string Progress(LifeForm form)
        {
            if (!RecipeAvailability.IsAvailable(form.Recipe)) return "";
            int made = Evolution.Generations(Save, form);
            return form.Child == null || Evolution.IsEvolved(Save, form.Child)
                ? Loc.Ui("Generation {0}", made)
                : Loc.Ui("Generation {0} / {1}", made, Evolution.Needed(Save, form.Child));
        }

        /// <summary>"Evolves from Worm at generation 6."</summary>
        public static string LockText(LifeForm form) =>
            Loc.Ui("Evolves from {0} at generation {1}.", form.Parent.Recipe.DisplayName, Evolution.Needed(Save, form));

        static string Describe(Gene gene) => gene switch
        {
            Gene.Growth => Loc.Ui("Fast growth: {0:0}% faster", Evolution.GrowthStep * 100f),
            Gene.Thrift => Loc.Ui("Small appetite: {0:0}% less ATP", Evolution.ThriftStep * 100f),
            Gene.Reach  => Loc.Ui("Long reach: feeds from 1 tile further"),
            _           => Loc.Ui("Twins: {0:0}% more of this form", Evolution.TwinsStep * 100f),
        };

        static string Summary(GeneEffects fx)
        {
            var parts = new List<string>();
            if (fx.Speed > 1f)      parts.Add(Loc.Ui("{0:0}% faster", (fx.Speed - 1f) * 100f));
            if (fx.AtpSaving > 0f)  parts.Add(Loc.Ui("{0:0}% less ATP", fx.AtpSaving * 100f));
            if (fx.Reach > 0)       parts.Add(Loc.Ui("+{0} reach", fx.Reach));
            if (fx.Output > 1f)     parts.Add(Loc.Ui("{0:0}% more made", (fx.Output - 1f) * 100f));
            return string.Join(", ", parts);
        }
    }
}
