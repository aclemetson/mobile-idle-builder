using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>A mutation a life form can take. Saved as a number: append only.</summary>
    public enum Gene { Growth, Thrift, Reach, Twins }

    /// <summary>What a life form's genes do to the buildings making it.</summary>
    public struct GeneEffects
    {
        public float Speed;       // craft speed multiplier
        public float Output;      // output multiplier
        public float AtpSaving;   // share of each craft's ATP it gets back, 0..1
        public int   Reach;       // extra tiles
        public static GeneEffects None => new() { Speed = 1f, Output = 1f };
    }

    /// <summary>One life form in the line from bacteria to early humans.</summary>
    public sealed class LifeForm
    {
        public string   Id;
        public int      ItemId, RecipeId;
        public RecipeSO Recipe;
        public LifeForm Parent, Child;
        /// <summary>Generations of <see cref="Parent"/> it takes to evolve into this form.</summary>
        public int      Needs;
    }

    /// <summary>
    /// Evolving (Biology, c4 step 3). A life form gains a generation for each one made. On the way to the next form it
    /// earns <see cref="PicksPerForm"/> mutations, each a choice of three, and later forms keep their ancestors' genes.
    /// A form can be made once it is researched and its parent has enough generations (<see cref="RecipeAvailability"/>).
    /// Run state is <c>currentRun.evolution</c>; the forms ever made (<c>evolvedForms</c>) survive prestige and need half
    /// the generations to reach again. The line itself comes from game_data <c>evolves_from</c>.
    /// </summary>
    public static class Evolution
    {
        public const int   PicksPerForm = 3;
        public const int   Choices      = 3;
        public const int   MaxReach     = 3;     // Reach genes along one line
        public const float GrowthStep   = 0.10f;
        public const float ThriftStep   = 0.10f;
        public const float TwinsStep    = 0.05f;

        /// <summary>Forms whose parent just reached enough generations, for the HUD to announce.</summary>
        public static readonly Queue<LifeForm> Evolved = new();

        static List<LifeForm> _line;
        static int _revision;
        static int _cachedRevision = -1;
        static EvolutionSaveData _cachedState;
        static readonly Dictionary<int, GeneEffects> _effects = new();   // by recipe id

        /// <summary>Changes whenever a gene is picked.</summary>
        public static int Revision => _revision;

        static SaveData Save => SaveManager.Instance != null ? SaveManager.Instance.Current : null;

        /// <summary>Every life form, first to last.</summary>
        public static IReadOnlyList<LifeForm> Line =>
            _line ??= BuildLine(Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes);

        /// <summary>Forgets the line so the next read takes the recipes' current numbers (a live-ops data pack, #765).</summary>
        internal static void ReloadLine() => _line = null;

        internal static List<LifeForm> BuildLine(RecipeSO[] recipes)
        {
            var forms = new Dictionary<string, LifeForm>();
            LifeForm Get(RecipeSO r)
            {
                if (!forms.TryGetValue(r.id, out var f))
                    forms[r.id] = f = new LifeForm
                    {
                        Id = r.id, Recipe = r, RecipeId = r.recipeId, ItemId = r.outputItem != null ? r.outputItem.itemId : -1,
                    };
                return f;
            }
            foreach (var r in recipes ?? Array.Empty<RecipeSO>())
            {
                if (r == null || string.IsNullOrEmpty(r.evolvesFrom)) continue;
                var parent = Array.Find(recipes, x => x != null && x.id == r.evolvesFrom);
                if (parent == null) continue;
                var f = Get(r);
                f.Parent = Get(parent);
                f.Parent.Child = f;
                f.Needs = Mathf.Max(1, r.evolveGenerations);
            }
            var line = new List<LifeForm>();
            foreach (var f in forms.Values)
                if (f.Parent == null)
                    for (var next = f; next != null; next = next.Child) line.Add(next);
            return line;
        }

        static LifeForm Find(string id)
        {
            foreach (var f in Line) if (f.Id == id) return f;
            return null;
        }

        public static bool IsLifeForm(int itemId)
        {
            foreach (var f in Line) if (f.ItemId == itemId) return true;
            return false;
        }

        // ── Generations ──────────────────────────────────────────────────────

        static LifeFormSaveData State(SaveData save, string id, bool create = false)
        {
            var run = save?.currentRun;
            if (run == null) return null;
            run.evolution ??= new EvolutionSaveData();
            run.evolution.forms ??= new List<LifeFormSaveData>();
            foreach (var s in run.evolution.forms) if (s.id == id) return s;
            if (!create) return null;
            var made = new LifeFormSaveData { id = id };
            run.evolution.forms.Add(made);
            return made;
        }

        public static int Generations(SaveData save, LifeForm form) => State(save, form.Id)?.generations ?? 0;

        /// <summary>Generations of its parent <paramref name="form"/> takes: half once it has been made in any run.</summary>
        public static int Needed(SaveData save, LifeForm form) =>
            save?.evolvedForms != null && save.evolvedForms.Contains(form.Id) ? (form.Needs + 1) / 2 : form.Needs;

        /// <summary>True when its parent has enough generations. A form already made this run stays open.</summary>
        public static bool IsEvolved(SaveData save, LifeForm form) =>
            form.Parent == null || Generations(save, form) > 0 || Generations(save, form.Parent) >= Needed(save, form);

        /// <summary>False only for a life form that has not evolved yet.</summary>
        public static bool IsOpen(RecipeSO recipe)
        {
            if (recipe == null || string.IsNullOrEmpty(recipe.evolvesFrom) || Save == null) return true;
            var form = Find(recipe.id);
            return form == null || IsEvolved(Save, form);
        }

        public static LifeForm FormOf(RecipeSO recipe) => recipe == null ? null : Find(recipe.id);

        /// <summary>Counts newly made items; anything but a life form is ignored.</summary>
        public static void Made(SaveData save, int itemId, long quantity)
        {
            if (save?.currentRun == null || quantity <= 0) return;
            LifeForm form = null;
            foreach (var f in Line) if (f.ItemId == itemId) { form = f; break; }
            if (form == null) return;

            bool childWasOpen = form.Child == null || IsEvolved(save, form.Child);
            var state = State(save, form.Id, create: true);
            state.generations = (int)Math.Min(int.MaxValue, state.generations + quantity);
            save.evolvedForms ??= new List<string>();
            if (!save.evolvedForms.Contains(form.Id)) save.evolvedForms.Add(form.Id);
            if (!childWasOpen && IsEvolved(save, form.Child)) Evolved.Enqueue(form.Child);
        }

        // ── Mutations ────────────────────────────────────────────────────────

        /// <summary>Generations at which <paramref name="form"/> earns its mutation number <paramref name="n"/> (1-based).</summary>
        public static int PickAt(SaveData save, LifeForm form, int n) =>
            Mathf.CeilToInt(Needed(save, form.Child) * n / (float)PicksPerForm);

        /// <summary>Mutations waiting for a choice. They wait as long as the player likes.</summary>
        public static int Pending(SaveData save, LifeForm form)
        {
            if (form.Child == null) return 0;
            var state = State(save, form.Id);
            if (state == null) return 0;
            int earned = 0;
            while (earned < PicksPerForm && state.generations >= PickAt(save, form, earned + 1)) earned++;
            return Mathf.Max(0, earned - (state.genes?.Count ?? 0));
        }

        public static bool AnyPending(SaveData save)
        {
            foreach (var f in Line) if (Pending(save, f) > 0) return true;
            return false;
        }

        /// <summary>This form's genes: its ancestors' first, then its own.</summary>
        public static List<Gene> Genes(SaveData save, LifeForm form)
        {
            var genes = form.Parent != null ? Genes(save, form.Parent) : new List<Gene>();
            var own = State(save, form.Id)?.genes;
            if (own != null) foreach (int g in own) genes.Add((Gene)g);
            return genes;
        }

        /// <summary>The choices for the next mutation: the same ones every time it is asked, until one is picked.</summary>
        public static List<Gene> Options(SaveData save, LifeForm form)
        {
            var left = new List<Gene> { Gene.Growth, Gene.Thrift, Gene.Reach, Gene.Twins };
            if (Genes(save, form).FindAll(g => g == Gene.Reach).Count >= MaxReach) left.Remove(Gene.Reach);

            var run = save.currentRun.evolution;
            if (run.seed == 0) run.seed = UnityEngine.Random.Range(1, int.MaxValue);
            uint hash = 2166136261u ^ (uint)run.seed;
            foreach (char c in form.Id) hash = (hash ^ c) * 16777619u;
            hash = (hash ^ (uint)(State(save, form.Id)?.genes?.Count ?? 0)) * 16777619u;
            var random = new Unity.Mathematics.Random(hash == 0 ? 1u : hash);
            random.NextUInt();   // the first value follows the seed too closely
            while (left.Count > Choices) left.RemoveAt(random.NextInt(left.Count));
            return left;
        }

        public static bool Pick(SaveData save, LifeForm form, Gene gene)
        {
            if (Pending(save, form) <= 0 || !Options(save, form).Contains(gene)) return false;
            var state = State(save, form.Id);
            state.genes ??= new List<int>();
            state.genes.Add((int)gene);
            _revision++;
            return true;
        }

        /// <summary>
        /// What <paramref name="form"/>'s genes do. Growth, Thrift and Reach count its ancestors' genes too; Twins counts only
        /// its own mutations, because each animal is made from the one before and inherited Twins would multiply up the
        /// line (always picking Twins turned one Worm into about 11 Mammals).
        /// </summary>
        public static GeneEffects EffectsOf(SaveData save, LifeForm form)
        {
            var fx = Effects(Genes(save, form));
            int twins = 0;
            var own = State(save, form.Id)?.genes;
            if (own != null) foreach (int g in own) if ((Gene)g == Gene.Twins) twins++;
            fx.Output = 1f + TwinsStep * twins;
            return fx;
        }

        public static GeneEffects Effects(IEnumerable<Gene> genes)
        {
            var fx = GeneEffects.None;
            float atp = 1f;
            foreach (var g in genes)
                switch (g)
                {
                    case Gene.Growth: fx.Speed  += GrowthStep;     break;
                    case Gene.Twins:  fx.Output += TwinsStep;      break;
                    case Gene.Thrift: atp       *= 1f - ThriftStep; break;
                    case Gene.Reach:  fx.Reach++;                  break;
                }
            fx.AtpSaving = 1f - atp;
            return fx;
        }

        /// <summary>What the live save's genes do to buildings on this recipe (nothing for one that isn't a life form).</summary>
        public static GeneEffects EffectsFor(int recipeId)
        {
            var save = Save;
            if (save?.currentRun == null) return GeneEffects.None;
            if (_cachedRevision != _revision || _cachedState != save.currentRun.evolution)
            {
                _effects.Clear();
                foreach (var f in Line) _effects[f.RecipeId] = EffectsOf(save, f);
                _cachedRevision = _revision;
                _cachedState    = save.currentRun.evolution;
            }
            return _effects.TryGetValue(recipeId, out var fx) ? fx : GeneEffects.None;
        }
    }
}
