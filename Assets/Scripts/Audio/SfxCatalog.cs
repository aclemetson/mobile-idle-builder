using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>Every sound effect the game plays. Clips live in <c>Assets/Resources/Sfx/</c>.</summary>
    public enum SfxId
    {
        // Interface
        Tap, PanelOpen, PanelClose, Tab, Deny, ToggleOn, ToggleOff, Slider, DialogueLine,
        // Building and placement
        Snap, PlacePhysics, PlaceChemistry, PlaceBiology, PlaceInvalid, BeltPoint, BeltPlaced, Rotate, Remove,
        Upgrade, RecipeChange,
        // Production
        Fusion, Lattice, CrystalGrow, FullSell, Storm,
        // Economy and rewards
        BigPurchase, Crystals, OfflineEarnings, DailyReward, Achievement, AdBoostOn, AdBoostOff, Purchase,
        // Progression
        ResearchStart, ResearchDone, Discover, TutorialStep, FirstCarbon, CyclotronKick, Expand, DysonSegment,
        WorldUnlock, WorldSwitch,
        // Meta
        TournamentEnter, TournamentResult, Manager /* unused since C1 */,
    }

    /// <summary>Looping beds under the music (<see cref="SfxAmbience"/>).</summary>
    public enum SfxLoop { Field, Belts, Harvesters, Water, Furnace, Living, BuildMode }

    /// <summary>How one sound plays: its clip, level, how often it may repeat and how much its pitch varies.</summary>
    public readonly struct SfxDef
    {
        public readonly string Clip;
        public readonly float  Volume;
        /// <summary>Seconds before the same sound may play again (requests inside it are dropped).</summary>
        public readonly float  MinInterval;
        /// <summary>Random pitch spread, as a fraction (0.04 = +/-4%), so repeats don't sound identical.</summary>
        public readonly float  PitchJitter;

        public SfxDef(string clip, float volume, float minInterval = 0.05f, float pitchJitter = 0f)
        {
            Clip = clip; Volume = volume; MinInterval = minInterval; PitchJitter = pitchJitter;
        }
    }

    /// <summary>
    /// The sound table: clip, level, repeat limit and pitch variation for each <see cref="SfxId"/>. Pure, testable.
    /// The clips are rendered by <c>scripts/sfx/render_sfx.py</c> from <c>scripts/sfx/recipes.json</c>, the
    /// sketches kept in the owner's 2026-12-05 sound review. Every clip is normalised to the same peak, so the
    /// levels here are the whole mix: interface sounds sit low, milestones high.
    /// </summary>
    public static class SfxCatalog
    {
        public const string Folder = "Sfx/";

        static readonly Dictionary<SfxId, SfxDef> s_Defs = new()
        {
            [SfxId.Tap]             = new SfxDef("tap",            0.22f, 0.04f, 0.04f),
            [SfxId.PanelOpen]       = new SfxDef("open",           0.30f, 0.15f),
            [SfxId.PanelClose]      = new SfxDef("close",          0.26f, 0.15f),
            [SfxId.Tab]             = new SfxDef("tab",            0.26f, 0.06f),
            [SfxId.Deny]            = new SfxDef("deny",           0.40f, 0.25f),
            [SfxId.ToggleOn]        = new SfxDef("toggle_on",      0.30f, 0.05f),
            [SfxId.ToggleOff]       = new SfxDef("toggle_off",     0.30f, 0.05f),
            [SfxId.Slider]          = new SfxDef("slider",         0.16f, 0.09f),
            [SfxId.DialogueLine]    = new SfxDef("dialog",         0.28f, 0.10f),

            [SfxId.Snap]            = new SfxDef("snap",           0.14f, 0.05f, 0.03f),
            [SfxId.PlacePhysics]    = new SfxDef("place_phy",      0.55f, 0.10f, 0.03f),
            [SfxId.PlaceChemistry]  = new SfxDef("place_chem",     0.55f, 0.10f, 0.03f),
            [SfxId.PlaceBiology]    = new SfxDef("place_bio",      0.55f, 0.10f, 0.03f),
            [SfxId.PlaceInvalid]    = new SfxDef("deny_place",     0.25f, 0.30f),
            [SfxId.BeltPoint]       = new SfxDef("belt_point",     0.30f, 0.05f, 0.05f),
            [SfxId.BeltPlaced]      = new SfxDef("belt",           0.45f, 0.20f),
            [SfxId.Rotate]          = new SfxDef("rotate",         0.30f, 0.08f),
            [SfxId.Remove]          = new SfxDef("remove",         0.50f, 0.10f),
            [SfxId.Upgrade]         = new SfxDef("upgrade",        0.55f, 0.12f),
            [SfxId.RecipeChange]    = new SfxDef("recipe",         0.40f, 0.20f),

            // Production sounds follow the factory, so they are quiet and rate-limited hard.
            [SfxId.Fusion]          = new SfxDef("fusion",         0.45f, 2.00f),
            [SfxId.Lattice]         = new SfxDef("lattice",        0.18f, 4.00f, 0.06f),
            [SfxId.CrystalGrow]     = new SfxDef("crystal",        0.16f, 2.50f, 0.08f),
            [SfxId.FullSell]        = new SfxDef("fullsell",       0.18f, 6.00f, 0.05f),
            [SfxId.Storm]           = new SfxDef("storm",          0.22f, 20.0f, 0.10f),

            [SfxId.BigPurchase]     = new SfxDef("buy",            0.60f, 0.20f),
            [SfxId.Crystals]        = new SfxDef("crystals",       0.60f, 0.50f),
            [SfxId.OfflineEarnings] = new SfxDef("offline",        0.65f, 2.00f),
            [SfxId.DailyReward]     = new SfxDef("daily",          0.60f, 0.50f),
            [SfxId.Achievement]     = new SfxDef("achieve",        0.60f, 1.00f),
            [SfxId.AdBoostOn]       = new SfxDef("adboost_on",     0.60f, 1.00f),
            [SfxId.AdBoostOff]      = new SfxDef("adboost_off",    0.40f, 1.00f),
            [SfxId.Purchase]        = new SfxDef("iap",            0.70f, 1.00f),

            [SfxId.ResearchStart]   = new SfxDef("research_start", 0.40f, 0.20f),
            [SfxId.ResearchDone]    = new SfxDef("research_done",  0.60f, 0.80f),
            [SfxId.Discover]        = new SfxDef("discover",       0.60f, 1.50f),
            [SfxId.TutorialStep]    = new SfxDef("tut_step",       0.45f, 0.40f),
            [SfxId.FirstCarbon]     = new SfxDef("carbon",         0.75f, 3.00f),
            [SfxId.CyclotronKick]   = new SfxDef("kick",           0.65f, 1.00f),
            [SfxId.Expand]          = new SfxDef("expand",         0.60f, 1.00f),
            [SfxId.DysonSegment]    = new SfxDef("dyson",          0.70f, 1.00f),
            [SfxId.WorldUnlock]     = new SfxDef("world",          0.70f, 2.00f),
            [SfxId.WorldSwitch]     = new SfxDef("switch",         0.50f, 1.00f),

            [SfxId.TournamentEnter] = new SfxDef("tourney",        0.55f, 1.00f),
            [SfxId.TournamentResult]= new SfxDef("tourney_up",     0.65f, 1.00f),
            [SfxId.Manager]         = new SfxDef("manager",        0.55f, 0.30f),
        };

        static readonly Dictionary<SfxLoop, (string clip, float volume)> s_Loops = new()
        {
            [SfxLoop.Field]      = ("loop_field",     0.10f),
            [SfxLoop.Belts]      = ("loop_beltbed",   0.07f),
            [SfxLoop.Harvesters] = ("loop_harvester", 0.06f),
            [SfxLoop.Water]      = ("loop_water",     0.10f),
            [SfxLoop.Furnace]    = ("loop_furnace",   0.06f),
            [SfxLoop.Living]     = ("loop_living",    0.12f),
            [SfxLoop.BuildMode]  = ("loop_buildmode", 0.08f),
        };

        public static SfxDef Get(SfxId id) => s_Defs[id];

        public static bool Has(SfxId id) => s_Defs.ContainsKey(id);

        /// <summary>Resources path of a sound's clip.</summary>
        public static string ClipPath(SfxId id) => Folder + s_Defs[id].Clip;

        /// <summary>Resources path and full-mix level of a loop.</summary>
        public static (string path, float volume) Loop(SfxLoop loop)
        {
            var (clip, volume) = s_Loops[loop];
            return (Folder + clip, volume);
        }

        /// <summary>The placement sound for a world: energy bloom, crystal clink or wet bloop.</summary>
        public static SfxId PlaceFor(string worldId) => worldId switch
        {
            "world_chemistry" => SfxId.PlaceChemistry,
            "world_biology"   => SfxId.PlaceBiology,
            _                 => SfxId.PlacePhysics,
        };

        /// <summary>Pitch for one play: 1 +/- jitter, from a 0..1 random value.</summary>
        public static float Pitch(SfxDef def, float random01) => 1f + (random01 * 2f - 1f) * def.PitchJitter;
    }

    /// <summary>Drops a sound asked for again within its <see cref="SfxDef.MinInterval"/>. Pure, testable.</summary>
    public sealed class SfxRateLimiter
    {
        readonly Dictionary<SfxId, float> _last = new();

        public bool TryPlay(SfxId id, float now, float minInterval)
        {
            if (_last.TryGetValue(id, out float last) && now - last < minInterval) return false;
            _last[id] = now;
            return true;
        }
    }
}
