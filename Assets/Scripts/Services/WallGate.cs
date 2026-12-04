using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>One prestige shop level a research needs (game_data.json research "required_upgrades").</summary>
    [Serializable]
    public struct UpgradeRequirement
    {
        public string upgradeId;
        public int    level;
    }

    /// <summary>
    /// Upgrade-gated walls (P6, owner 2026-12-02). A wall's research also needs prestige shop levels: the Item
    /// Timeline's "breaks" column (docs/balance/item-timeline-plan.json walls), e.g. Hydrogen Cyanide needs Spring
    /// Pressure II. The player can't grind through a wall in one run; they prestige at it until the shop levels are
    /// bought. Shop levels survive prestige, so a gate stays open once passed. Pure, for ResearchService, the
    /// Research panel and tests.
    /// </summary>
    public static class WallGate
    {
        /// <summary>True when every level <paramref name="research"/> needs is owned (or it needs none).</summary>
        public static bool Met(ResearchSO research, Func<string, int> levelOf) => Missing(research, levelOf).Count == 0;

        /// <summary>The requirements not yet met, in data order.</summary>
        public static List<UpgradeRequirement> Missing(ResearchSO research, Func<string, int> levelOf)
        {
            var missing = new List<UpgradeRequirement>();
            if (research?.requiredUpgrades == null || levelOf == null) return missing;
            foreach (var req in research.requiredUpgrades)
                if (!string.IsNullOrEmpty(req.upgradeId) && req.level > 0 && levelOf(req.upgradeId) < req.level)
                    missing.Add(req);
            return missing;
        }

        /// <summary>"Needs Spring Pressure II, Catalysis III (prestige shop)" while a level is missing, else null.</summary>
        public static string LockText(ResearchSO research, Func<string, int> levelOf, Func<string, string> nameOf)
        {
            var missing = Missing(research, levelOf);
            if (missing.Count == 0) return null;
            var parts = new List<string>();
            foreach (var req in missing)
                parts.Add($"{nameOf?.Invoke(req.upgradeId) ?? req.upgradeId} {Roman(req.level)}");
            return Loc.Ui("Needs {0} (prestige shop)", string.Join(", ", parts));
        }

        static readonly string[] Numerals =
            { "", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X", "XI", "XII", "XIII", "XIV", "XV" };

        public static string Roman(int n) => n > 0 && n < Numerals.Length ? Numerals[n] : n.ToString();
    }
}
