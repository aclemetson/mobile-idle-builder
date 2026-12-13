using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Accessibility > Colour-blind mode (p3). While on: belt items and fields show their symbol
    /// (<see cref="ItemLabels"/>), and the item colours that only colour told apart switch to a palette checked under
    /// protanopia, deuteranopia and tritanopia (<c>ColorBlindPaletteTests</c> simulates all three and asks for a
    /// CIELAB distance of at least <see cref="MinSimulatedDistance"/> between every pair).
    ///
    /// What changes (2026-12-05, from that simulation): the atom nucleus regime colours (fusion green and fission
    /// orange were 7.7 apart for protanopia) become an Okabe-Ito set; the neutron becomes near-white (it was 9.7 from
    /// the electron's teal); the fallback sphere colour (<see cref="ItemColors"/>) cycles the Okabe-Ito colours.
    /// Fields keep their colours (the field colour runs through dozens of visuals) and rely on their labels.
    /// </summary>
    public static class ColorBlindPalette
    {
        /// <summary>Smallest simulated CIELAB distance the tests accept between two colours of one set.</summary>
        public const float MinSimulatedDistance = 15f;

        /// <summary>Mirrors <c>SettingsData.colorBlindMode</c>; set by <see cref="SettingsService"/>.</summary>
        public static bool Enabled { get; internal set; }

        /// <summary>Suffix for cached belt meshes whose colours depend on the mode, so both looks can be cached.</summary>
        public static string Key => Enabled ? "_cb" : "";

        // Okabe & Ito (2008), "Color Universal Design", without black and grey.
        public static readonly Color[] OkabeIto =
        {
            Hex(0xE69F00), Hex(0x56B4E9), Hex(0x009E73), Hex(0xF0E442), Hex(0x0072B2), Hex(0xD55E00), Hex(0xCC79A7),
        };

        /// <summary>Regime colours in colour-blind mode, in <see cref="AtomStructure.RegimeColor"/>'s order.</summary>
        public static readonly Color[] SafeRegimes =
        {
            Hex(0xEEEEEE),   // genesis
            Hex(0x56B4E9),   // fusion
            Hex(0xE69F00),   // fission
            Hex(0x0072B2),   // field
            Hex(0xCC79A7),   // breeding
            Hex(0xF0E442),   // synthesis
        };

        public static readonly Color SafeNeutron = Hex(0xF2F2F2);

        /// <summary>The regime index of <paramref name="z"/> (0 genesis .. 5 synthesis), as AtomStructure bands it.</summary>
        public static int RegimeIndex(int z)
        {
            if (z <= 1)   return 0;
            if (z <= 26)  return 1;
            if (z <= 80)  return 2;
            if (z <= 92)  return 3;
            if (z <= 100) return 4;
            return 5;
        }

        /// <summary>The atom nucleus colour for <paramref name="z"/> in the current mode.</summary>
        public static Color Regime(int z) => Enabled ? SafeRegimes[RegimeIndex(z)] : AtomStructure.RegimeColor(z);

        /// <summary>The neutron colour in the current mode (<paramref name="normal"/> when the mode is off).</summary>
        public static Color Neutron(Color normal) => Enabled ? SafeNeutron : normal;

        /// <summary>A stable Okabe-Ito colour for an item id (the fallback sphere).</summary>
        public static Color ForItemId(int itemId) => OkabeIto[((itemId % OkabeIto.Length) + OkabeIto.Length) % OkabeIto.Length];

        static Color Hex(int rgb) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, 1f);
    }
}
