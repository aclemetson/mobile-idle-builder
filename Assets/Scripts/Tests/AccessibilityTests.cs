using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>p3 accessibility: text size, haptics, colour-blind mode (palette and item labels).</summary>
    public class AccessibilityTests
    {
        [TearDown]
        public void TearDown()
        {
            Haptics.ResetForTests();
            ColorBlindPalette.Enabled = false;
        }

        // ── Settings ─────────────────────────────────────────────────────────

        [Test]
        public void SettingsDefaults_NormalText_HapticsOn_ColorBlindOff()
        {
            var s = new SettingsData();
            Assert.AreEqual(TextSize.Normal, s.textSize);
            Assert.IsTrue(s.haptics);
            Assert.IsFalse(s.colorBlindMode);
        }

        [Test]
        public void OldSettingsFile_WithoutAccessibilityFields_LoadsDefaults()
        {
            var s = JsonUtility.FromJson<SettingsData>("{\"masterVolume\":0.5,\"invertTilt\":true}");
            Assert.AreEqual(0.5f, s.masterVolume);
            Assert.AreEqual(TextSize.Normal, s.textSize);
            Assert.IsTrue(s.haptics);
            Assert.IsFalse(s.colorBlindMode);
        }

        // ── Text size ────────────────────────────────────────────────────────

        [TestCase(-1, TextSize.Normal)]
        [TestCase(0, TextSize.Small)]
        [TestCase(3, TextSize.ExtraLarge)]
        [TestCase(9, TextSize.Normal)]
        public void TextSize_Clamp(int stored, int expected) => Assert.AreEqual(expected, TextSize.Clamp(stored));

        [Test]
        public void TextSize_Apply_LeavesExactlyOneClass()
        {
            var root = new VisualElement();
            TextSize.Apply(root, TextSize.Large);
            TextSize.Apply(root, TextSize.Small);
            Assert.AreEqual(TextSize.Small, TextSize.On(root));
            Assert.AreEqual(1, root.GetClasses().Count(c => c.StartsWith(TextSize.ClassPrefix)));
        }

        [Test]
        public void TokensUss_EveryStepScalesTheFourFontTokensInOrder()
        {
            string uss = File.ReadAllText("Assets/UI/tokens.uss");
            var normal = Tokens(Block(uss, ":root"));
            Assert.AreEqual(4, normal.Count, "tokens.uss :root should define --font-size-sm/md/lg/xl");
            float[] previous = null;
            for (int step = 0; step < TextSize.Steps; step++)
            {
                var sizes = step == TextSize.Normal ? normal : Tokens(Block(uss, "." + TextSize.ClassFor(step)));
                Assert.AreEqual(4, sizes.Count, $"step {step} must set all four font tokens");
                var values = new[] { sizes["sm"], sizes["md"], sizes["lg"], sizes["xl"] };
                for (int i = 0; i < 4; i++)
                {
                    float expected = new[] { normal["sm"], normal["md"], normal["lg"], normal["xl"] }[i] * TextSize.Factors[step];
                    Assert.AreEqual(expected, values[i], 1.01f, $"step {step} token {i}");
                    if (previous != null) Assert.Greater(values[i], previous[i], $"step {step} must be bigger than step {step - 1}");
                }
                previous = values;
            }
        }

        [Test]
        public void GameHud_HasTheAccessibilityControls()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            var panel = root.Q("settings-panel");
            Assert.IsNotNull(panel);
            for (int i = 0; i < TextSize.Steps; i++)
                Assert.IsNotNull(panel.Q<Button>("btn-text-size-" + i), $"btn-text-size-{i}");
            Assert.IsNotNull(panel.Q<Toggle>("toggle-haptics"));
            Assert.IsNotNull(panel.Q<Toggle>("toggle-color-blind"));
            Assert.IsNotNull(root.Q(className: "top-bar"), "the top bar keeps normal text sizes through its class");
        }

        static string Block(string uss, string selector)
        {
            var m = Regex.Match(uss, Regex.Escape(selector) + @"\s*\{([^}]*)\}");
            Assert.IsTrue(m.Success, $"no rule for {selector}");
            return m.Groups[1].Value;
        }

        static Dictionary<string, float> Tokens(string block)
        {
            var d = new Dictionary<string, float>();
            foreach (Match m in Regex.Matches(block, @"--font-size-(sm|md|lg|xl):\s*(\d+)px"))
                d[m.Groups[1].Value] = float.Parse(m.Groups[2].Value);
            return d;
        }

        // ── Haptics ──────────────────────────────────────────────────────────

        [Test]
        public void HapticMap_KeyMomentsOnly()
        {
            Assert.AreEqual(HapticKind.Light, HapticMap.For(SfxId.PlacePhysics));
            Assert.AreEqual(HapticKind.Light, HapticMap.For(SfxId.BeltPlaced));
            Assert.AreEqual(HapticKind.Medium, HapticMap.For(SfxId.ResearchDone));
            Assert.AreEqual(HapticKind.Medium, HapticMap.For(SfxId.Achievement));
            Assert.AreEqual(HapticKind.Success, HapticMap.For(SfxId.WorldUnlock));
            // Not every button (owner's choice), and never the factory's own sounds.
            foreach (var id in new[] { SfxId.Tap, SfxId.PanelOpen, SfxId.Tab, SfxId.ToggleOn, SfxId.Slider,
                                       SfxId.Fusion, SfxId.Lattice, SfxId.CrystalGrow, SfxId.FullSell, SfxId.Storm })
                Assert.AreEqual(HapticKind.None, HapticMap.For(id), id.ToString());
        }

        [Test]
        public void Haptics_OffSetting_PlaysNothing()
        {
            var played = new List<HapticKind>();
            Haptics.Sink = played.Add;
            Haptics.Clock = () => 10f;
            Assert.IsFalse(Haptics.Play(HapticKind.Medium, enabled: false));
            Assert.IsFalse(Haptics.Play(HapticKind.None, enabled: true));
            CollectionAssert.IsEmpty(played);
        }

        [Test]
        public void Haptics_SameStrengthInsideTheInterval_PlaysOnce()
        {
            var played = new List<HapticKind>();
            float now = 10f;
            Haptics.Sink = played.Add;
            Haptics.Clock = () => now;
            Assert.IsTrue(Haptics.Play(HapticKind.Medium, true));
            now += Haptics.MinInterval * 0.5f;
            Assert.IsFalse(Haptics.Play(HapticKind.Medium, true), "a burst of claims is one buzz");
            Assert.IsTrue(Haptics.Play(HapticKind.Light, true), "another strength is not held back");
            now += Haptics.MinInterval;
            Assert.IsTrue(Haptics.Play(HapticKind.Medium, true));
            CollectionAssert.AreEqual(new[] { HapticKind.Medium, HapticKind.Light, HapticKind.Medium }, played);
        }

        [Test]
        public void Haptics_ClockGoingBack_DoesNotBlock()
        {
            float now = 50f;
            Haptics.Sink = _ => { };
            Haptics.Clock = () => now;
            Assert.IsTrue(Haptics.Play(HapticKind.Heavy, true));
            now = 1f;   // Time.unscaledTime restarts with a new Play session in the editor
            Assert.IsTrue(Haptics.Play(HapticKind.Heavy, true));
        }

        // ── Colour-blind palette ─────────────────────────────────────────────

        // Machado, Oliveira & Fernandes (2009), severity 1.0, applied in linear RGB.
        static readonly Dictionary<string, float[,]> Cvd = new()
        {
            ["protanopia"] = new[,] { { 0.152286f, 1.052583f, -0.204868f }, { 0.114503f, 0.786281f, 0.099216f }, { -0.003882f, -0.048116f, 1.051998f } },
            ["deuteranopia"] = new[,] { { 0.367322f, 0.860646f, -0.227968f }, { 0.280085f, 0.672501f, 0.047413f }, { -0.011820f, 0.042940f, 0.968881f } },
            ["tritanopia"] = new[,] { { 1.255528f, -0.076749f, -0.178779f }, { -0.078411f, 0.930809f, 0.147602f }, { 0.004733f, 0.691367f, 0.303900f } },
            ["normal"] = new[,] { { 1f, 0f, 0f }, { 0f, 1f, 0f }, { 0f, 0f, 1f } },
        };

        static Vector3 Simulate(Color c, float[,] m)
        {
            var l = c.linear;
            var v = new[] { l.r, l.g, l.b };
            var o = new float[3];
            for (int r = 0; r < 3; r++)
                o[r] = Mathf.Clamp01(m[r, 0] * v[0] + m[r, 1] * v[1] + m[r, 2] * v[2]);
            return Lab(o[0], o[1], o[2]);
        }

        static Vector3 Lab(float r, float g, float b)
        {
            float x = (0.4124f * r + 0.3576f * g + 0.1805f * b) / 0.95047f;
            float y = 0.2126f * r + 0.7152f * g + 0.0722f * b;
            float z = (0.0193f * r + 0.1192f * g + 0.9505f * b) / 1.08883f;
            static float F(float t) => t > 0.008856f ? Mathf.Pow(t, 1f / 3f) : 7.787f * t + 16f / 116f;
            return new Vector3(116f * F(y) - 16f, 500f * (F(x) - F(y)), 200f * (F(y) - F(z)));
        }

        static (float distance, string where) Worst(IReadOnlyList<(string name, Color color)> set)
        {
            float worst = float.MaxValue;
            string where = "";
            foreach (var kv in Cvd)
                for (int i = 0; i < set.Count; i++)
                    for (int j = i + 1; j < set.Count; j++)
                    {
                        float d = Vector3.Distance(Simulate(set[i].color, kv.Value), Simulate(set[j].color, kv.Value));
                        if (d < worst) { worst = d; where = $"{set[i].name} vs {set[j].name} ({kv.Key})"; }
                    }
            return (worst, where);
        }

        static List<(string, Color)> Regimes(System.Func<int, Color> colour) => new()
        {
            ("genesis", colour(1)), ("fusion", colour(6)), ("fission", colour(40)),
            ("field", colour(90)), ("breeding", colour(95)), ("synthesis", colour(110)),
        };

        [Test]
        public void NormalRegimes_FusionAndFissionClash_WhichIsWhyTheModeExists()
        {
            var (d, where) = Worst(Regimes(AtomStructure.RegimeColor));
            Assert.Less(d, ColorBlindPalette.MinSimulatedDistance, where);
        }

        [Test]
        public void SafeRegimes_StayApartForEveryColourBlindness()
        {
            ColorBlindPalette.Enabled = true;
            var (d, where) = Worst(Regimes(ColorBlindPalette.Regime));
            Assert.GreaterOrEqual(d, ColorBlindPalette.MinSimulatedDistance, where);
        }

        [Test]
        public void SafeParticles_StayApartForEveryColourBlindness()
        {
            ColorBlindPalette.Enabled = true;
            var set = new List<(string, Color)>
            {
                ("up quark", BeltItemVisuals.UpQuark), ("down quark", BeltItemVisuals.DownQuark),
                ("electron", BeltItemVisuals.Electron), ("proton", BeltItemVisuals.Proton),
                ("neutron", ColorBlindPalette.Neutron(BeltItemVisuals.Neutron)),
            };
            var (d, where) = Worst(set);
            Assert.GreaterOrEqual(d, ColorBlindPalette.MinSimulatedDistance, where);
        }

        [Test]
        public void OkabeIto_StaysApartForEveryColourBlindness()
        {
            var set = ColorBlindPalette.OkabeIto.Select((c, i) => ($"okabe {i}", c)).ToList();
            var (d, where) = Worst(set);
            Assert.GreaterOrEqual(d, ColorBlindPalette.MinSimulatedDistance, where);
        }

        [Test]
        public void Palette_OffMode_KeepsTheApprovedColours()
        {
            ColorBlindPalette.Enabled = false;
            Assert.AreEqual(AtomStructure.RegimeColor(40), ColorBlindPalette.Regime(40));
            Assert.AreEqual(BeltItemVisuals.Neutron, ColorBlindPalette.Neutron(BeltItemVisuals.Neutron));
            Assert.AreEqual("", ColorBlindPalette.Key);
            ColorBlindPalette.Enabled = true;
            Assert.AreEqual("_cb", ColorBlindPalette.Key);
        }

        [Test]
        public void RegimeIndex_MatchesAtomStructureBands()
        {
            for (int z = 1; z <= 118; z++)
            {
                int i = ColorBlindPalette.RegimeIndex(z);
                // Two atoms share a regime index exactly when they share AtomStructure's colour.
                Assert.AreEqual(AtomStructure.RegimeColor(z), AtomStructure.RegimeColor(FirstZ(i)), $"Z={z}");
            }
        }

        static int FirstZ(int index) => new[] { 1, 2, 27, 81, 93, 101 }[index];

        [Test]
        public void ForItemId_IsStableAndNeverThrows()
        {
            Assert.AreEqual(ColorBlindPalette.ForItemId(3), ColorBlindPalette.ForItemId(3));
            Assert.DoesNotThrow(() => ColorBlindPalette.ForItemId(-5));
        }

        // ── Item labels ──────────────────────────────────────────────────────

        [TestCase("H", "H")]
        [TestCase("H₂O", "H<sub>2</sub>O")]
        [TestCase("C₁₆H₃₂O₂", "C<sub>16</sub>H<sub>32</sub>O<sub>2</sub>")]
        [TestCase("e⁻", "e<sup>-</sup>")]
        [TestCase("p⁺", "p<sup>+</sup>")]
        [TestCase("n⁰", "n<sup>0</sup>")]
        [TestCase("Al(OH)₃", "Al(OH)<sub>3</sub>")]
        [TestCase("U-235", "U-235")]
        [TestCase("a<b", "a<noparse><</noparse>b")]
        [TestCase("", "")]
        public void RichText_TurnsSubAndSuperscriptsIntoTags(string symbol, string expected)
            => Assert.AreEqual(expected, ItemLabels.RichText(symbol));

        [Test]
        public void FieldText_ShowsTheDropSymbols_MostLikelyFirst()
        {
            var up = Item("up_quark", "u");
            var down = Item("down_quark", "d");
            var field = ScriptableObject.CreateInstance<FieldSO>();
            field.drops = new List<FieldDropEntry>
            {
                new() { item = down, weight = 1f }, new() { item = up, weight = 2f }, new() { item = up, weight = 1f },
            };
            Assert.AreEqual("u d", ItemLabels.FieldText(field));

            field.drops = new List<FieldDropEntry> { new() { item = up, weight = 1f } };
            Assert.AreEqual("u", ItemLabels.FieldText(field));

            field.drops = new List<FieldDropEntry>();
            field.displayName = "Photon Field";
            Assert.AreEqual("Ph", ItemLabels.FieldText(field), "no drops: the first letters of the name");
            Assert.AreEqual("", ItemLabels.FieldText(null));
        }

        [Test]
        public void EveryItemSymbol_BecomesTextTheDefaultFontCanDraw()
        {
            // Sub/superscripts become tags over ASCII; what is left must be ASCII, the middle dot, or Greek (drawn by
            // the TMP font's dynamic Liberation Sans fallback).
            var items = Resources.LoadAll<ItemSO>("Items");
            Assume.That(items.Length, Is.GreaterThan(0), "no item assets imported");
            foreach (var item in items)
            {
                string text = Regex.Replace(ItemLabels.RichText(item.symbol), "</?(sub|sup|noparse)>", "");
                foreach (char c in text)
                    Assert.IsTrue(c < 128 || c == '·' || (c >= 'Α' && c <= 'ω'),
                        $"{item.id} symbol '{item.symbol}' has '{c}' (U+{(int)c:X4}) that the label font may not draw");
            }
        }

        static ItemSO Item(string id, string symbol)
        {
            var so = ScriptableObject.CreateInstance<ItemSO>();
            so.id = id;
            so.symbol = symbol;
            return so;
        }
    }
}
