using System;
using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Research deliveries (Physics lattice L5, owner 2026-12-05): some research also needs a pack of side elements
    /// delivered to Maxwell's Demon before it can start (<see cref="ResearchSO.deliveries"/>; scripts/physics_lattice_l5.py).
    /// Pure rules over <see cref="SaveData.researchDeliveryKeys"/> / <c>researchDeliveryValues</c>, which survive prestige
    /// like the world delivery tasks, so a pack is delivered once per save (Ascension starts them over). The crew world's research
    /// goods (C5b, hauled to the lab) are the exception: that research is run-scoped, so <see cref="ResetCrew"/> clears them on prestige.
    /// <list type="bullet">
    /// <item>An item counts toward the first research, in data order, that is not researched, still needs it and
    /// belongs to the world the Demon is in. Anything past the quantity is ignored (it still sold for entropy).</item>
    /// <item>The live path (<see cref="WorldTaskService"/>) and the offline path (<see cref="OfflineCollectionService"/>)
    /// credit the same numbers.</item>
    /// </list>
    /// </summary>
    public static class ResearchDeliveries
    {
        static ResearchSO[] _all;

        /// <summary>Every research (Resources/ResearchDatabase), so offline credit works before ResearchService exists.</summary>
        public static ResearchSO[] All
        {
            get
            {
                if (_all != null) return _all;
                var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
                return _all = db != null && db.allResearch != null ? db.allResearch : Array.Empty<ResearchSO>();
            }
            internal set => _all = value;   // tests
        }

        /// <summary>Bumped on every credit, so the Research panel knows to redraw.</summary>
        public static int Revision { get; private set; }

        /// <summary>Research finished delivering since the last read, for the service to announce.</summary>
        public static readonly List<ResearchSO> PendingAnnouncements = new();

        public static bool Needs(ResearchSO r) => r?.deliveries != null && r.deliveries.Length > 0;

        static string Key(ResearchSO r, int itemId) => r.id + "|" + itemId;

        /// <summary>How many of <paramref name="itemId"/> <paramref name="r"/> asks for (0 if none).</summary>
        public static int Required(ResearchSO r, int itemId)
        {
            if (!Needs(r)) return 0;
            int total = 0;
            foreach (var d in r.deliveries)
                if (d.item != null && d.item.itemId == itemId) total += Math.Max(0, d.quantity);
            return total;
        }

        /// <summary>How many of <paramref name="itemId"/> have been delivered toward <paramref name="r"/>.</summary>
        public static int Delivered(SaveData save, ResearchSO r, int itemId)
        {
            if (save?.researchDeliveryKeys == null || save.researchDeliveryValues == null || r == null) return 0;
            string key = Key(r, itemId);
            for (int i = 0; i < save.researchDeliveryKeys.Count && i < save.researchDeliveryValues.Count; i++)
                if (save.researchDeliveryKeys[i] == key) return Math.Max(0, save.researchDeliveryValues[i]);
            return 0;
        }

        /// <summary>True when <paramref name="r"/> needs no deliveries or has all of them.</summary>
        public static bool IsDone(SaveData save, ResearchSO r)
        {
            if (!Needs(r)) return true;
            foreach (var d in r.deliveries)
                if (d.item != null && Delivered(save, r, d.item.itemId) < Required(r, d.item.itemId)) return false;
            return true;
        }

        /// <summary>Delivered over required, 0..1.</summary>
        public static float Fraction(SaveData save, ResearchSO r)
        {
            if (!Needs(r)) return 1f;
            long need = 0, have = 0;
            var seen = new HashSet<int>();
            foreach (var d in r.deliveries)
            {
                if (d.item == null || !seen.Add(d.item.itemId)) continue;
                int req = Required(r, d.item.itemId);
                need += req;
                have += Math.Min(req, Delivered(save, r, d.item.itemId));
            }
            return need <= 0 ? 1f : (float)have / need;
        }

        /// <summary>
        /// "Deliver to the Demon: Lithium 3/20, Boron 0/20" while a delivery is missing, else null. A crew research's goods go to the lab
        /// instead (C5b): "Deliver to the lab: Hematite 40/168".
        /// </summary>
        public static string LockText(SaveData save, ResearchSO r)
        {
            if (IsDone(save, r)) return null;
            var parts = new List<string>();
            foreach (var d in r.deliveries)
            {
                if (d.item == null) continue;
                int req = Required(r, d.item.itemId);
                parts.Add($"{d.item.DisplayName} {Math.Min(req, Delivered(save, r, d.item.itemId))}/{req}");
            }
            return ResearchService.IsCrewResearch(r) ? Loc.Ui("Deliver to the lab: {0}", string.Join(", ", parts))
                                                     : Loc.Ui("Deliver to the Demon: {0}", string.Join(", ", parts));
        }

        static bool InWorld(ResearchSO r, string worldId)
        {
            string home = string.IsNullOrEmpty(r.world) ? WorldGate.Physics : r.world;
            return home == (string.IsNullOrEmpty(worldId) ? WorldGate.Physics : worldId);
        }

        /// <summary>
        /// Credits <paramref name="quantity"/> of <paramref name="itemId"/> reaching the Demon in
        /// <paramref name="worldId"/>. <paramref name="isResearched"/> says which research is already done this run.
        /// Returns how many counted; research whose pack this completed is queued on <see cref="PendingAnnouncements"/>.
        /// </summary>
        public static long Credit(SaveData save, IEnumerable<ResearchSO> research, Func<string, bool> isResearched,
                                  string worldId, int itemId, long quantity)
        {
            if (save == null || research == null || quantity <= 0) return 0;
            long counted = 0;
            foreach (var r in research)
            {
                if (quantity <= 0) break;
                if (!Needs(r) || !InWorld(r, worldId) || (isResearched?.Invoke(r.id) ?? false) || IsDone(save, r)) continue;
                int need = Required(r, itemId) - Delivered(save, r, itemId);
                if (need <= 0) continue;
                int add = (int)Math.Min(need, quantity);
                Set(save, r, itemId, Delivered(save, r, itemId) + add);
                quantity -= add;
                counted  += add;
                Revision++;
                if (IsDone(save, r)) PendingAnnouncements.Add(r);
            }
            return counted;
        }

        /// <summary>Credits a batch (item id -> count), e.g. an offline return. Returns how many counted.</summary>
        public static long CreditAll(SaveData save, IEnumerable<ResearchSO> research, Func<string, bool> isResearched,
                                     string worldId, IEnumerable<KeyValuePair<int, long>> deliveries)
        {
            long counted = 0;
            if (deliveries == null) return 0;
            foreach (var kv in deliveries)
                counted += Credit(save, research, isResearched, worldId, kv.Key, kv.Value);
            return counted;
        }

        /// <summary>The run's researched set from the save (for paths that run before ResearchService).</summary>
        public static Func<string, bool> ResearchedIn(SaveData save)
        {
            var ids = save?.unlockedResearch;
            return id => ids != null && ids.Contains(id);
        }

        /// <summary>
        /// A prestige starts the crew world's research over (it is run-scoped, like its money), so the goods hauled toward it start over
        /// too (C5b). Only crew research is touched: the Physics packs keep their progress, as they always have. Returns how many entries went.
        /// </summary>
        public static int ResetCrew(SaveData save)
        {
            if (save?.researchDeliveryKeys == null || save.researchDeliveryKeys.Count == 0) return 0;
            var crew = new HashSet<string>();
            foreach (var r in All) if (r != null && ResearchService.IsCrewResearch(r)) crew.Add(r.id);
            int removed = 0;
            for (int i = save.researchDeliveryKeys.Count - 1; i >= 0; i--)
            {
                string key = save.researchDeliveryKeys[i] ?? "";
                int bar = key.LastIndexOf('|');
                if (bar < 0 || !crew.Contains(key.Substring(0, bar))) continue;
                save.researchDeliveryKeys.RemoveAt(i);
                if (save.researchDeliveryValues != null && i < save.researchDeliveryValues.Count) save.researchDeliveryValues.RemoveAt(i);
                removed++;
            }
            if (removed > 0) Revision++;
            return removed;
        }

        /// <summary>Dev / tests: marks <paramref name="r"/>'s pack delivered.</summary>
        public static void Complete(SaveData save, ResearchSO r)
        {
            if (save == null || !Needs(r)) return;
            foreach (var d in r.deliveries)
                if (d.item != null) Set(save, r, d.item.itemId, Required(r, d.item.itemId));
            Revision++;
        }

        static void Set(SaveData save, ResearchSO r, int itemId, int value)
        {
            save.researchDeliveryKeys   ??= new List<string>();
            save.researchDeliveryValues ??= new List<int>();
            string key = Key(r, itemId);
            int i = save.researchDeliveryKeys.IndexOf(key);
            if (i < 0)
            {
                save.researchDeliveryKeys.Add(key);
                while (save.researchDeliveryValues.Count < save.researchDeliveryKeys.Count) save.researchDeliveryValues.Add(0);
                i = save.researchDeliveryKeys.Count - 1;
            }
            while (save.researchDeliveryValues.Count <= i) save.researchDeliveryValues.Add(0);
            save.researchDeliveryValues[i] = value;
        }
    }
}
