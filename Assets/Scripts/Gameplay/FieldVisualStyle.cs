using System;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// How a resource field's tile overlay is drawn. <see cref="WireGrid"/> is the shipped look;
    /// the others are "flowing energy" concepts being evaluated in-game (mocked up first in
    /// <c>scripts/field_concepts/mockup_fields.py</c>). Each concept has an idle motion and a pop
    /// when the field yields a particle (<see cref="FieldWireMesh.TriggerBounce"/>).
    /// </summary>
    public enum FieldVisualStyle
    {
        WireGrid    = 0,
        Vortex      = 1,
        Fountain    = 2,
        Updraft     = 3,
        CrackleSea  = 4,
        FlowLattice = 5,
    }

    /// <summary>
    /// Dev setting that picks the field style (Editor menu MobileIdleBuilder > Field Style).
    /// Stored in PlayerPrefs so it survives Play sessions; defaults to <see cref="FieldVisualStyle.WireGrid"/>,
    /// so players are unaffected. <see cref="Mixed"/> spreads the five concepts across the map
    /// by grid position so they can be compared side by side.
    /// </summary>
    public static class FieldVisualStyleSetting
    {
        public const int Mixed = -1;
        public const int ConceptCount = 5;
        private const string PrefKey = "dev.field_visual_style";

        private static int? _selected;

        /// <summary>Raised after <see cref="Selected"/> changes; live fields rebuild their overlay.</summary>
        public static event Action Changed;

        /// <summary>A <see cref="FieldVisualStyle"/> value, or <see cref="Mixed"/>.</summary>
        public static int Selected
        {
            get
            {
                _selected ??= PlayerPrefs.GetInt(PrefKey, (int)FieldVisualStyle.WireGrid);
                return _selected.Value;
            }
            set
            {
                _selected = value;
                PlayerPrefs.SetInt(PrefKey, value);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        /// <summary>The style a field with this <paramref name="variant"/> (from its grid cell) should use.</summary>
        public static FieldVisualStyle Resolve(int variant) => Resolve(Selected, variant);

        /// <summary>Pure form of <see cref="Resolve(int)"/> for tests.</summary>
        public static FieldVisualStyle Resolve(int selected, int variant)
        {
            if (selected == Mixed)
            {
                int m = ((variant % ConceptCount) + ConceptCount) % ConceptCount;
                return (FieldVisualStyle)(1 + m);
            }
            if (selected < 0 || selected > ConceptCount) return FieldVisualStyle.WireGrid;
            return (FieldVisualStyle)selected;
        }
    }
}
