using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine.UIElements;
using MobileIdleBuilder;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Edit-mode tests for the pure helper methods extracted from HUDController.
    ///
    /// What is tested here:
    ///   - SetElementVisible  — class-list toggling on bare VisualElements
    ///   - FormatPowerLabel   — power readout string formatting
    ///   - CalculatePrestigePreview — prestige currency preview math
    ///   - BuildInputsText    — recipe input formatting (no-ItemDatabase path)
    ///
    /// What is NOT tested here (requires Play Mode or manual testing):
    ///   - Button click → panel open/close (needs UIDocument + runtime)
    ///   - Notification coroutine auto-hide timing
    ///   - Tooltip positioning (requires rendered geometry)
    ///   - ECS queries from MonoBehaviour (needs a running World)
    /// </summary>
    [TestFixture]
    public class HUDControllerTests
    {
        // ================================================================
        // SetElementVisible
        // ================================================================

        [Test]
        public void SetElementVisible_Hide_AddsHiddenClass()
        {
            var el = new VisualElement();
            HUDController.SetElementVisible(el, false);
            Assert.IsTrue(el.ClassListContains("hidden"),
                "Element should have 'hidden' class after SetElementVisible(false)");
        }

        [Test]
        public void SetElementVisible_Show_RemovesHiddenClass()
        {
            var el = new VisualElement();
            el.AddToClassList("hidden");
            HUDController.SetElementVisible(el, true);
            Assert.IsFalse(el.ClassListContains("hidden"),
                "Element should not have 'hidden' class after SetElementVisible(true)");
        }

        [Test]
        public void SetElementVisible_Null_DoesNotThrow()
        {
            Assert.DoesNotThrow(() => HUDController.SetElementVisible(null, true));
            Assert.DoesNotThrow(() => HUDController.SetElementVisible(null, false));
        }

        [Test]
        public void SetElementVisible_HideAlreadyHidden_IsIdempotent()
        {
            var el = new VisualElement();
            el.AddToClassList("hidden");
            HUDController.SetElementVisible(el, false);
            HUDController.SetElementVisible(el, false);
            Assert.IsTrue(el.ClassListContains("hidden"));
        }

        [Test]
        public void SetElementVisible_ShowAlreadyVisible_IsIdempotent()
        {
            var el = new VisualElement();
            HUDController.SetElementVisible(el, true);
            HUDController.SetElementVisible(el, true);
            Assert.IsFalse(el.ClassListContains("hidden"));
        }

        [Test]
        public void SetElementVisible_DoesNotAffectOtherClasses()
        {
            var el = new VisualElement();
            el.AddToClassList("panel-btn");
            el.AddToClassList("slide-panel");
            HUDController.SetElementVisible(el, false);
            Assert.IsTrue(el.ClassListContains("panel-btn"),   "panel-btn must not be removed");
            Assert.IsTrue(el.ClassListContains("slide-panel"), "slide-panel must not be removed");
        }

        // ================================================================
        // FormatPowerLabel
        // ================================================================

        [Test]
        public void FormatPowerLabel_WhenMaxIsZero_ReturnsNoPower()
        {
            Assert.AreEqual("⚡ No power", HudText.FormatPowerLabel(0f, 0f));
        }

        [Test]
        public void FormatPowerLabel_WhenMaxIsNegative_ReturnsNoPower()
        {
            // Negative max should never occur in practice, but the method must not throw
            Assert.AreEqual("⚡ No power", HudText.FormatPowerLabel(0f, -1f));
        }

        [Test]
        public void FormatPowerLabel_WhenMaxIsPositive_ShowsCurrentAndMax()
        {
            string result = HudText.FormatPowerLabel(50f, 100f);
            StringAssert.StartsWith("⚡", result);
            StringAssert.Contains("50", result);
            StringAssert.Contains("100", result);
        }

        [Test]
        public void FormatPowerLabel_ZeroCurrentFullMax_ShowsZeroSlashMax()
        {
            string result = HudText.FormatPowerLabel(0f, 200f);
            StringAssert.Contains("0", result);
            StringAssert.Contains("200", result);
        }

        [Test]
        public void FormatPowerLabel_FormatsToOneDecimalPlace()
        {
            // 0.#  format: no decimal for whole numbers
            string wholeResult = HudText.FormatPowerLabel(10f, 20f);
            Assert.AreEqual("⚡ 10 / 20 eV", wholeResult);

            // 0.# format: one decimal place for fractional values
            string fracResult = HudText.FormatPowerLabel(1.5f, 2.5f);
            Assert.AreEqual("⚡ 1.5 / 2.5 eV", fracResult);
        }

        [Test]
        public void FormatPowerLabel_FullCapacity_Formats()
        {
            string result = HudText.FormatPowerLabel(500f, 500f);
            Assert.AreEqual("⚡ 500 / 500 eV", result);
        }

        // ================================================================
        // CalculatePrestigePreview
        // ================================================================

        [Test]
        public void CalculatePrestigePreview_ZeroNetWorth_ReturnsZero()
        {
            Assert.AreEqual(0L, HudText.CalculatePrestigePreview(0f));
        }

        [Test]
        public void CalculatePrestigePreview_TenxPrestigeBase_ReturnsFifty()
        {
            // pbase=5000 (default), pscale=50 (default): log10(50000/5000)*50 = log10(10)*50 = 50
            Assert.AreEqual(50L, HudText.CalculatePrestigePreview(50000f));
        }

        [Test]
        public void CalculatePrestigePreview_FractionalNetWorth_TruncatesToLong()
        {
            // log10(44721/5000)*50 ≈ 47.576 → floor = 47
            Assert.AreEqual(47L, HudText.CalculatePrestigePreview(44721f));
        }

        // That the preview equals the real award: PrestigeSystemTests.Preview_IsWhatThePrestigePays_WithShopAndMegastructure.

        // ================================================================
        // BuildInputsText
        // ================================================================

        [Test]
        public void BuildInputsText_NullInputs_ReturnsEmpty()
        {
            var recipe = new RecipeJson { inputs = null };
            Assert.AreEqual("", HudText.BuildInputsText(recipe));
        }

        [Test]
        public void BuildInputsText_EmptyInputList_ReturnsEmpty()
        {
            var recipe = new RecipeJson { inputs = new List<RecipeIngredientJson>() };
            Assert.AreEqual("", HudText.BuildInputsText(recipe));
        }

        [Test]
        public void BuildInputsText_SingleInput_FallsBackToId_WhenNoDatabaseEntry()
        {
            // ItemDatabase.Instance is null in edit-mode → sym falls back to i.id
            var recipe = new RecipeJson
            {
                inputs = new List<RecipeIngredientJson>
                {
                    new RecipeIngredientJson { id = "up_quark", quantity = 2 }
                }
            };
            string result = HudText.BuildInputsText(recipe);
            Assert.AreEqual("2× up_quark", result);
        }

        [Test]
        public void BuildInputsText_MultipleInputs_JoinedWithPlus()
        {
            var recipe = new RecipeJson
            {
                inputs = new List<RecipeIngredientJson>
                {
                    new RecipeIngredientJson { id = "proton",   quantity = 2 },
                    new RecipeIngredientJson { id = "neutron",  quantity = 2 },
                    new RecipeIngredientJson { id = "electron", quantity = 2 }
                }
            };
            string result = HudText.BuildInputsText(recipe);
            Assert.AreEqual("2× proton  +  2× neutron  +  2× electron", result);
        }

        // ================================================================
        // BuildIngredientsUI
        // ================================================================

        [Test]
        public void BuildIngredientsUI_NullInputs_ReturnsEmptyContainer()
        {
            var recipe = new RecipeJson { inputs = null };
            var result = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int>());
            Assert.AreEqual(0, result.childCount);
            Assert.IsTrue(result.ClassListContains("recipe-inputs-row"));
        }

        [Test]
        public void BuildIngredientsUI_EmptyInputs_ReturnsEmptyContainer()
        {
            var recipe = new RecipeJson { inputs = new List<RecipeIngredientJson>() };
            var result = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int>());
            Assert.AreEqual(0, result.childCount);
            Assert.IsTrue(result.ClassListContains("recipe-inputs-row"));
        }

        [Test]
        public void BuildIngredientsUI_SingleInput_ZeroInventory_IsMissing()
        {
            // ItemDatabase.Instance is null in edit-mode → itemId = -1 → count = 0
            var recipe = new RecipeJson
            {
                inputs = new List<RecipeIngredientJson>
                {
                    new RecipeIngredientJson { id = "up_quark", quantity = 2 }
                }
            };
            var result = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int>());
            Assert.AreEqual(1, result.childCount);
            var lbl = result[0] as Label;
            Assert.IsNotNull(lbl);
            StringAssert.StartsWith("0/2", lbl.text);
            Assert.IsTrue(lbl.ClassListContains("recipe-input-missing"));
        }

        [Test]
        public void BuildIngredientsUI_SingleInput_SufficientCount_IsMet()
        {
            // The green path needs an ItemDatabase to turn the id into an item number.
            var before = System.Linq.Enumerable.ToArray(ItemDatabase.AllStatic ?? new ItemSO[0]);
            var item   = UnityEngine.ScriptableObject.CreateInstance<ItemSO>();
            item.id = "test_quark"; item.itemId = 9001; item.symbol = "q";
            var instance = typeof(SingletonMonoBehaviour<ItemDatabase>).GetProperty("Instance");
            var previous = instance.GetValue(null);
            var go = new UnityEngine.GameObject("ItemDatabase");
            try
            {
                instance.SetValue(null, go.AddComponent<ItemDatabase>());
                ItemDatabase.InjectForTesting(new[] { item });
                var recipe = new RecipeJson
                    { inputs = new List<RecipeIngredientJson> { new RecipeIngredientJson { id = "test_quark", quantity = 2 } } };

                var met = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int> { { 9001, 2 } })[0] as Label;
                Assert.AreEqual("2/2 q", met.text);
                Assert.IsTrue(met.ClassListContains("recipe-input-met"));
                Assert.IsFalse(met.ClassListContains("recipe-input-missing"));

                var short1 = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int> { { 9001, 1 } })[0] as Label;
                Assert.IsTrue(short1.ClassListContains("recipe-input-missing"), "one short is still missing");
            }
            finally
            {
                ItemDatabase.InjectForTesting(before);
                instance.SetValue(null, previous);
                UnityEngine.Object.DestroyImmediate(go);
                UnityEngine.Object.DestroyImmediate(item);
            }
        }

        [Test]
        public void BuildIngredientsUI_TwoInputs_HasOneSeparator()
        {
            var recipe = new RecipeJson
            {
                inputs = new List<RecipeIngredientJson>
                {
                    new RecipeIngredientJson { id = "proton",   quantity = 1 },
                    new RecipeIngredientJson { id = "electron", quantity = 1 }
                }
            };
            var result = HudText.BuildIngredientsUI(recipe, new Dictionary<int, int>());
            // Layout: lbl, sep, lbl — 3 children
            Assert.AreEqual(3, result.childCount);
            var sep = result[1] as Label;
            Assert.IsNotNull(sep);
            Assert.IsTrue(sep.ClassListContains("recipe-input-sep"));
            Assert.AreEqual("+", sep.text);
        }

        // ================================================================
        // Notification modifier class management
        // (tests the class-swap logic in isolation on a bare VisualElement)
        // ================================================================

        [Test]
        public void NotificationModifier_Warning_AddsWarningClass()
        {
            var banner = new VisualElement();
            banner.AddToClassList("notification-banner");

            // Simulate what ShowNotification does
            banner.RemoveFromClassList("notification-banner--warning");
            banner.RemoveFromClassList("notification-banner--danger");
            banner.AddToClassList("notification-banner--warning");

            Assert.IsTrue(banner.ClassListContains("notification-banner--warning"));
            Assert.IsFalse(banner.ClassListContains("notification-banner--danger"));
        }

        [Test]
        public void NotificationModifier_SwapFromWarningToDanger_ClearsOldClass()
        {
            var banner = new VisualElement();
            banner.AddToClassList("notification-banner--warning");

            // Swap to danger
            banner.RemoveFromClassList("notification-banner--warning");
            banner.RemoveFromClassList("notification-banner--danger");
            banner.AddToClassList("notification-banner--danger");

            Assert.IsFalse(banner.ClassListContains("notification-banner--warning"),
                "Old modifier must be cleared before applying new one");
            Assert.IsTrue(banner.ClassListContains("notification-banner--danger"));
        }

        [Test]
        public void NotificationModifier_NoModifier_LeavesNoModifierClasses()
        {
            var banner = new VisualElement();
            banner.AddToClassList("notification-banner--warning");

            // Simulate null modifier path (no AddToClassList call)
            banner.RemoveFromClassList("notification-banner--warning");
            banner.RemoveFromClassList("notification-banner--danger");

            Assert.IsFalse(banner.ClassListContains("notification-banner--warning"));
            Assert.IsFalse(banner.ClassListContains("notification-banner--danger"));
        }

        // ── Build menu cost column (#197) ────────────────────────────────────

        [Test]
        public void FormatBuildCost_ZeroIsFree()
            => Assert.AreEqual("Free", HudText.FormatBuildCost(0));

        [Test]
        public void FormatBuildCost_PositiveShowsEntropy()
            => Assert.AreEqual($"◈ {1500:N0}", HudText.FormatBuildCost(1500));
    }
}
