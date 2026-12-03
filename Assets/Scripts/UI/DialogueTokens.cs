using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Game-data references inside dialogue lines and tutorial hints, so the text never drifts from the numbers.
    ///
    ///   $helium_4.value          item sell value          "40"
    ///   $helium_4.time           craft time of recipe helium_4 (items have no time, so the recipe answers)   "20s"
    ///   $nucleosynthesis.cost    research cost            "500"
    ///   $atomic_assembler.power  building power draw (eV) "20"
    ///   $quark_field.growth      field price multiplier per purchase "3"
    ///   $craft_first_helium.reward  entropy a tutorial step grants      "6,500"
    ///   $recipe.electrolysis.time  kind prefix when an id is shared (research electrolysis would answer first)
    ///
    /// Properties: item name|value; research name|cost|time; building name|cost|power|output; recipe name|time;
    /// field name|cost|growth; step reward. The short form asks item, research, building, recipe, field, step in
    /// that order and takes the first that has the id and the property. Numbers use FormatNumber (exact below
    /// 10,000, then the HUD's NumberFormat.Compact), times FormatDuration. Values are read live
    /// from the ScriptableObjects, so remote game-data overrides show up too. An unknown reference stays as typed
    /// (and logs a warning); DialogueTokensTests fails the build on any in game_data.json.
    /// scripts/dialogue_tokens.py mirrors this for the dialogue editor; keep the two in step.
    /// </summary>
    public static class DialogueTokens
    {
        public static readonly Regex Pattern =
            new(@"\$(?:(item|recipe|research|building|field|step)\.)?([a-z0-9_]+)\.([a-z]+)", RegexOptions.Compiled);

        public static readonly string[] KindOrder = { "item", "research", "building", "recipe", "field", "step" };

        /// <summary>Looks up (kind, id, property) and returns the formatted text, or null when there is none.</summary>
        public delegate string Lookup(string kind, string id, string property);

        /// <summary>Replaces every reference in <paramref name="text"/> using the game's loaded data.</summary>
        public static string Resolve(string text) => Resolve(text, RuntimeLookup);

        public static string Resolve(string text, Lookup lookup)
        {
            if (string.IsNullOrEmpty(text) || text.IndexOf('$') < 0) return text;
            return Pattern.Replace(text, m =>
            {
                string v = ResolveOne(m, lookup);
                if (v != null) return v;
                GameLogger.Warning($"[DialogueTokens] Unknown reference '{m.Value}'");
                return m.Value;
            });
        }

        /// <summary>The references in <paramref name="text"/> that resolve to nothing.</summary>
        public static List<string> Unresolved(string text, Lookup lookup)
        {
            var bad = new List<string>();
            if (string.IsNullOrEmpty(text)) return bad;
            foreach (Match m in Pattern.Matches(text))
                if (ResolveOne(m, lookup) == null) bad.Add(m.Value);
            return bad;
        }

        static string ResolveOne(Match m, Lookup lookup)
        {
            string kind = m.Groups[1].Success ? m.Groups[1].Value : null;
            string id = m.Groups[2].Value, prop = m.Groups[3].Value;
            if (kind != null) return lookup(kind, id, prop);
            foreach (var k in KindOrder)
            {
                string v = lookup(k, id, prop);
                if (v != null) return v;
            }
            return null;
        }

        /// <summary>Numbers as dialogue text: "7.5", "12.5", "6,500", then the HUD's compact form ("12.3K") from 10,000.</summary>
        public static string FormatNumber(double v)
        {
            if (double.IsNaN(v) || v < 0) v = 0;
            if (v >= 10_000d) return NumberFormat.Compact(v);
            double r = Math.Round(v, 1, MidpointRounding.AwayFromZero);
            return Math.Abs(r - Math.Round(r)) < 1e-9 ? Math.Round(r).ToString("N0", CultureInfo.InvariantCulture)
                                                      : r.ToString("#,##0.0", CultureInfo.InvariantCulture);
        }

        /// <summary>Seconds as dialogue text: "2.5s", "10s", "1m 30s", "2m", "1h 05m", "2h".</summary>
        public static string FormatDuration(double seconds)
        {
            if (seconds < 0) seconds = 0;
            if (seconds < 60)
            {
                double r = Math.Round(seconds, 1);
                return (Math.Abs(r - Math.Round(r)) < 1e-9 ? Math.Round(r).ToString("0") : r.ToString("0.0")) + "s";
            }
            long s = (long)Math.Round(seconds);
            if (s < 3600) return s % 60 == 0 ? $"{s / 60}m" : $"{s / 60}m {s % 60:00}s";
            long m = (s + 30) / 60;
            return m % 60 == 0 ? $"{m / 60}h" : $"{m / 60}h {m % 60:00}m";
        }

        // ── Runtime data ─────────────────────────────────────────

        static Dictionary<string, ItemSO>     _items;
        static Dictionary<string, ResearchSO> _research;
        static Dictionary<string, BuildingSO> _buildings;
        static Dictionary<string, RecipeSO>   _recipes;
        static Dictionary<string, FieldSO>    _fields;
        static Dictionary<string, TutorialStepDef> _steps;

        /// <summary>Drops the cached lookups (tests, or after an import).</summary>
        public static void ClearCache() { _items = null; _research = null; _buildings = null; _recipes = null; _fields = null; _steps = null; }

        // Fields and tutorial flows have no Resources database; the scene (FieldGenerator, sites, worlds) holds
        // references to every one the player can meet, so they are loaded whenever dialogue can play.
        static Dictionary<string, FieldSO> Fields()
        {
            if (_fields == null || _fields.Count == 0) _fields = Index(Resources.FindObjectsOfTypeAll<FieldSO>(), x => x.id);
            return _fields;
        }

        static Dictionary<string, TutorialStepDef> Steps()
        {
            if (_steps != null && _steps.Count > 0) return _steps;
            _steps = new Dictionary<string, TutorialStepDef>();
            foreach (var flow in Resources.FindObjectsOfTypeAll<TutorialFlowSO>())
                if (flow?.steps != null)
                    foreach (var s in flow.steps)
                        if (s != null && !string.IsNullOrEmpty(s.id)) _steps.TryAdd(s.id, s);
            return _steps;
        }

        static Dictionary<string, T> Index<T>(IEnumerable<T> all, Func<T, string> id) where T : UnityEngine.Object
        {
            var d = new Dictionary<string, T>();
            if (all == null) return d;
            foreach (var x in all)
                if (x != null && !string.IsNullOrEmpty(id(x))) d[id(x)] = x;
            return d;
        }

        public static string RuntimeLookup(string kind, string id, string prop)
        {
            switch (kind)
            {
                case "item":
                    // The live database first (same SO instances, overrides applied); the imported assets when it
                    // has not loaded yet or holds test fakes.
                    var it = ItemDatabase.GetStatic(id);
                    if (it == null)
                    {
                        _items ??= Index(Resources.LoadAll<ItemSO>("Items"), x => x.id);
                        _items.TryGetValue(id, out it);
                    }
                    return it != null ? ItemProp(it, prop) : null;
                case "research":
                    _research ??= Index(Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch, x => x.id);
                    return _research.TryGetValue(id, out var r) ? ResearchProp(r, prop) : null;
                case "building":
                    _buildings ??= Index(Resources.Load<BuildingDatabaseSO>("BuildingDatabase")?.allBuildings, x => x.id);
                    return _buildings.TryGetValue(id, out var b) ? BuildingProp(b, prop) : null;
                case "recipe":
                    _recipes ??= Index(Resources.Load<RecipeDatabaseSO>("RecipeDatabase")?.allRecipes, x => x.id);
                    return _recipes.TryGetValue(id, out var rc) ? RecipeProp(rc, prop) : null;
                case "field":
                    return Fields().TryGetValue(id, out var f) ? FieldProp(f, prop) : null;
                case "step":
                    return prop == "reward" && Steps().TryGetValue(id, out var st) ? FormatNumber(st.rewardEntropy) : null;
            }
            return null;
        }

        static string ItemProp(ItemSO x, string p) => p switch
        {
            "name"  => x.displayName,
            "value" => FormatNumber(x.baseSellValue),
            _       => null,
        };

        static string ResearchProp(ResearchSO x, string p) => p switch
        {
            "name" => x.displayName,
            "cost" => FormatNumber(x.costBaseCurrency),
            "time" => FormatDuration(x.durationSeconds),
            _      => null,
        };

        static string BuildingProp(BuildingSO x, string p) => p switch
        {
            "name"   => x.displayName,
            "cost"   => FormatNumber(x.entropyCost),
            "power"  => FormatNumber(x.basePowerCostEV),
            "output" => FormatNumber(x.baseOutputEV),
            _        => null,
        };

        static string FieldProp(FieldSO x, string p) => p switch
        {
            "name"   => x.displayName,
            "cost"   => FormatNumber(x.purchaseCostBase),
            "growth" => FormatNumber(x.purchaseCostMultiplier),
            _        => null,
        };

        static string RecipeProp(RecipeSO x, string p) => p switch
        {
            "name" => x.displayName,
            "time" => FormatDuration(x.baseCraftTime),
            _      => null,
        };
    }
}
