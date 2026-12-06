using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Production sounds for elements, fed every craft by <see cref="ProductionAchievementBridge"/>:
    /// the first time this device ever makes an element, the "new element formed" ding; after that, heavier
    /// elements (fusing nuclei past helium) give the quiet burning-lattice crackle, rate-limited in
    /// <see cref="SfxCatalog"/>. The elements made are kept in PlayerPrefs (<see cref="PrefsKey"/>), so a
    /// prestige or a new session doesn't ding for Carbon again. A device with no record yet learns its
    /// elements silently for <see cref="SeedSeconds"/> first, so existing players don't hear a burst of dings.
    /// </summary>
    public static class ElementSfx
    {
        public const string PrefsKey    = "sfx_elements_made";
        public const float  SeedSeconds = 60f;

        static HashSet<int> s_made;
        static float        s_seedUntil = -1f;

        public static void Crafted(int itemId)
        {
            var item = ItemDatabase.GetStatic(itemId);
            if (item == null) return;
            Load();
            var sound = SoundFor(item.atomicNumber, s_made.Contains(itemId), Time.unscaledTime < s_seedUntil);
            if (item.atomicNumber > 0 && s_made.Add(itemId)) Save();
            if (sound.HasValue) Sfx.Play(sound.Value);
        }

        /// <summary>The sound for one craft, or null. Pure, testable.</summary>
        internal static SfxId? SoundFor(int atomicNumber, bool madeBefore, bool seeding)
        {
            if (atomicNumber <= 0) return null;               // not an element
            if (!madeBefore) return seeding ? null : SfxId.Fusion;
            return atomicNumber > 2 ? SfxId.Lattice : null;   // H and He are the feedstock, not the burning
        }

        static void Load()
        {
            if (s_made != null) return;
            s_made = new HashSet<int>();
            string stored = PlayerPrefs.GetString(PrefsKey, null);
            if (stored == null) { s_seedUntil = Time.unscaledTime + SeedSeconds; return; }
            foreach (var part in stored.Split(','))
                if (int.TryParse(part, out int id)) s_made.Add(id);
        }

        static void Save()
        {
            PlayerPrefs.SetString(PrefsKey, string.Join(",", s_made));
            PlayerPrefs.Save();
        }
    }
}
