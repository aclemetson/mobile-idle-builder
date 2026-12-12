using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The item list a side box opens (Belt Filters, 2026-12-08): "Anything" (the empty box) first, then the items
    /// this side is most likely to want (a building's products, what reached a Filter, what the belt carries), then
    /// every other item on the map. Picking one closes it and calls back with the item, or 0 for anything.
    /// Built in code on the HUD root, with the confirm-prompt card styles, like <see cref="BeltSplitCard"/>.
    /// </summary>
    public sealed class SideItemPicker
    {
        readonly VisualElement _root;
        readonly object _modalOwner = new();
        readonly Action<int> _pick;
        VisualElement _modal;

        static SideItemPicker s_open;

        /// <summary>True while a picker is open.</summary>
        public static bool IsOpen => s_open != null;

        SideItemPicker(VisualElement root, Action<int> pick) { _root = root; _pick = pick; }

        /// <summary>The HUD's root element (where modal cards go), or null outside the game scene.</summary>
        public static VisualElement HudRoot()
        {
            var hud = UnityEngine.Object.FindAnyObjectByType<HUDController>();
            return hud != null ? hud.GetComponent<UIDocument>()?.rootVisualElement : null;
        }

        /// <summary>
        /// Opens the picker. <paramref name="suggested"/> and <paramref name="onMap"/> are item IDs (either may be
        /// null; duplicates are shown once, suggestions first). <paramref name="current"/> is lit (0 = anything).
        /// </summary>
        public static bool Show(VisualElement root, string title, IReadOnlyList<int> suggested, IReadOnlyList<int> onMap,
                                int current, Action<int> pick)
        {
            if (root == null || pick == null) return false;
            s_open?.Close();
            var picker = new SideItemPicker(root, pick);
            picker.Build(title, suggested, onMap, current);
            s_open = picker;
            return true;
        }

        /// <summary>Closes the open picker without picking.</summary>
        public static void CloseOpen() => s_open?.Close();

        void Build(string title, IReadOnlyList<int> suggested, IReadOnlyList<int> onMap, int current)
        {
            _modal = new VisualElement { name = "side-item-picker" };
            _modal.AddToClassList("idle-return-modal");
            _modal.AddToClassList("blocks-world-input");
            _modal.style.position = Position.Absolute;
            _modal.style.left = 0; _modal.style.right = 0; _modal.style.top = 0; _modal.style.bottom = 0;

            var backdrop = new VisualElement();
            backdrop.AddToClassList("idle-return-backdrop");
            backdrop.RegisterCallback<ClickEvent>(_ => Close());
            _modal.Add(backdrop);

            var card = new VisualElement();
            card.AddToClassList("idle-return-card");
            card.AddToClassList("side-picker-card");

            var header = new VisualElement();
            header.AddToClassList("panel-header");
            var titleLabel = new Label(title);
            titleLabel.AddToClassList("panel-title");
            header.Add(titleLabel);
            card.Add(header);

            var list = new ScrollView(ScrollViewMode.Vertical);
            list.AddToClassList("side-picker-list");
            ScrollEnds.Clamp(list);
            card.Add(list);

            var anyGrid = Grid(list, null);
            anyGrid.Add(ItemButton(0, current == 0));

            var shown = new HashSet<int> { 0 };
            var first = SideBoxText.Distinct(suggested, shown);
            if (first.Count > 0)
            {
                var g = Grid(list, Loc.Ui("Suggested"));
                foreach (int id in first) g.Add(ItemButton(id, id == current));
            }
            var rest = SideBoxText.Distinct(onMap, shown);
            if (rest.Count > 0)
            {
                var g = Grid(list, Loc.Ui("On this map"));
                foreach (int id in rest) g.Add(ItemButton(id, id == current));
            }
            if (first.Count == 0 && rest.Count == 0)
            {
                var none = new Label(Loc.Ui("No items on this map yet. Items that are made or carried here show up in this list."));
                none.AddToClassList("game-update-message");
                list.Add(none);
            }

            var buttons = new VisualElement();
            buttons.AddToClassList("confirm-prompt__buttons");
            var cancel = new Button(Close) { text = Loc.Ui("Cancel") };
            cancel.AddToClassList("craft-btn");
            cancel.AddToClassList("confirm-prompt__btn");
            cancel.AddToClassList("surge-offer__decline");
            buttons.Add(cancel);
            card.Add(buttons);

            _modal.Add(card);
            _root.Add(_modal);
            UIInputBlocker.SetModal(_modalOwner, true);
        }

        static VisualElement Grid(VisualElement parent, string heading)
        {
            if (heading != null)
            {
                var h = new Label(heading);
                h.AddToClassList("side-picker-heading");
                parent.Add(h);
            }
            var grid = new VisualElement();
            grid.AddToClassList("side-picker-grid");
            parent.Add(grid);
            return grid;
        }

        Button ItemButton(int itemId, bool on)
        {
            var btn = new Button(() => Choose(itemId));
            btn.AddToClassList("craft-btn");
            btn.AddToClassList("side-picker-item");
            if (on) btn.AddToClassList("side-picker-item--on");
            var icon = itemId > 0 ? ItemDatabase.Instance?.Get(itemId)?.icon : null;
            if (icon != null)
            {
                var img = new VisualElement();
                img.AddToClassList("side-picker-item__icon");
                img.style.backgroundImage = new StyleBackground(icon);
                img.pickingMode = PickingMode.Ignore;
                btn.Add(img);
            }
            var name = new Label(itemId > 0 ? SideBoxText.ItemName(itemId) : Loc.Ui("Anything"));
            name.AddToClassList("side-picker-item__name");
            name.pickingMode = PickingMode.Ignore;
            btn.Add(name);
            return btn;
        }

        void Choose(int itemId)
        {
            Close();
            _pick(itemId);
        }

        void Close()
        {
            _modal?.RemoveFromHierarchy();
            _modal = null;
            UIInputBlocker.SetModal(_modalOwner, false);
            if (s_open == this) s_open = null;
        }

        /// <summary>
        /// Every item on the live map, in the order found: what belts carry, what buildings hold ready to leave,
        /// and what their recipes make. The picker's "On this map" list.
        /// </summary>
        public static List<int> ItemsOnMap(EntityManager em)
        {
            var ids  = new List<int>();
            var seen = new HashSet<int>();
            void Add(int id) { if (id > 0 && seen.Add(id)) ids.Add(id); }

            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<ConveyorItem>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    var buf = em.GetBuffer<ConveyorItem>(e, isReadOnly: true);
                    for (int i = 0; i < buf.Length; i++) Add(buf[i].ItemID);
                }
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<RecipeOutputSlot>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    var buf = em.GetBuffer<RecipeOutputSlot>(e, isReadOnly: true);
                    for (int i = 0; i < buf.Length; i++) Add(buf[i].ItemID);
                }
            using (var q = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingOutputSlot>()))
            using (var es = q.ToEntityArray(Allocator.Temp))
                foreach (var e in es)
                {
                    var buf = em.GetBuffer<BuildingOutputSlot>(e, isReadOnly: true);
                    for (int i = 0; i < buf.Length; i++) Add(buf[i].ItemID);
                }
            return ids;
        }
    }

    /// <summary>Pure texts and helpers for side boxes (belt split card, building inspector, picker).</summary>
    public static class SideBoxText
    {
        /// <summary>An item's name for a box or the picker.</summary>
        public static string ItemName(int itemId)
        {
            var item = ItemDatabase.Instance?.Get(itemId);
            return item?.DisplayName ?? item?.symbol ?? Loc.Ui("Item {0}", itemId);
        }

        /// <summary>The short text inside a box: the item's symbol (or name), "Any" when empty.</summary>
        public static string BoxLabel(int itemId)
        {
            if (itemId <= 0) return Loc.Ui("Any");
            var item = ItemDatabase.Instance?.Get(itemId);
            if (item != null && !string.IsNullOrEmpty(item.symbol)) return item.symbol;
            return item?.DisplayName ?? itemId.ToString();
        }

        /// <summary>The items in <paramref name="ids"/> not in <paramref name="shown"/> (which it adds them to), in order.</summary>
        public static List<int> Distinct(IReadOnlyList<int> ids, HashSet<int> shown)
        {
            var list = new List<int>();
            if (ids == null) return list;
            foreach (int id in ids) if (id > 0 && shown.Add(id)) list.Add(id);
            return list;
        }

        /// <summary>The picker's title for a side: "North: which item?".</summary>
        public static string PickerTitle(string side) => Loc.Ui("{0}: which item goes this way?", side);

        /// <summary>
        /// True when every output side names an item, so an item no box names has nowhere to go and waits.
        /// <paramref name="filters"/> is per direction (0 = anything).
        /// </summary>
        public static bool NoEmptyBox(int outputMask, IReadOnlyList<int> filters)
        {
            bool any = false;
            for (int d = 0; d < 4; d++)
            {
                if ((outputMask & (1 << d)) == 0) continue;
                any = true;
                if (filters == null || d >= filters.Count || filters[d] <= 0) return false;
            }
            return any;
        }

        /// <summary>Shown when <see cref="NoEmptyBox"/>: what happens to the rest.</summary>
        public static string AllNamedWarning =>
            Loc.Ui("Every side names an item: anything else waits here. Leave a box on Any to let the rest through.");
    }
}
