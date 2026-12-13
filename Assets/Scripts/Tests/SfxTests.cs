using System;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class SfxTests
    {
        // ── Catalog and clips ────────────────────────────────────────────────

        [Test]
        public void EverySound_HasADefinition_AndItsClipExists()
        {
            foreach (SfxId id in Enum.GetValues(typeof(SfxId)))
            {
                Assert.IsTrue(SfxCatalog.Has(id), $"{id} has no catalog entry");
                var def = SfxCatalog.Get(id);
                Assert.That(def.Volume, Is.InRange(0.05f, 1f), $"{id} volume");
                Assert.That(def.PitchJitter, Is.InRange(0f, 0.15f), $"{id} pitch jitter");
                var clip = Resources.Load<AudioClip>(SfxCatalog.ClipPath(id));
                Assert.IsNotNull(clip, $"Resources/{SfxCatalog.ClipPath(id)} missing (run scripts/sfx/render_sfx.py)");
                Assert.Less(clip.length, 3f, $"{id} is a one-shot, should be short");
            }
        }

        [Test]
        public void EveryLoop_ClipExists_AndIsQuiet()
        {
            foreach (SfxLoop loop in Enum.GetValues(typeof(SfxLoop)))
            {
                var (path, volume) = SfxCatalog.Loop(loop);
                Assert.IsNotNull(Resources.Load<AudioClip>(path), $"Resources/{path} missing");
                Assert.That(volume, Is.InRange(0.01f, 0.2f), $"{loop} sits under the music");
            }
        }

        [TestCase("world_physics",   SfxId.PlacePhysics)]
        [TestCase("world_chemistry", SfxId.PlaceChemistry)]
        [TestCase("world_biology",   SfxId.PlaceBiology)]
        [TestCase(null,              SfxId.PlacePhysics)]
        public void PlaceFor_GivesEachWorldItsOwnPlacementSound(string world, SfxId expected)
        {
            Assert.AreEqual(expected, SfxCatalog.PlaceFor(world));
        }

        [Test]
        public void Pitch_StaysWithinTheJitter()
        {
            var def = new SfxDef("x", 1f, 0f, 0.04f);
            Assert.AreEqual(0.96f, SfxCatalog.Pitch(def, 0f), 1e-5f);
            Assert.AreEqual(1.00f, SfxCatalog.Pitch(def, 0.5f), 1e-5f);
            Assert.AreEqual(1.04f, SfxCatalog.Pitch(def, 1f), 1e-5f);
            Assert.AreEqual(1f, SfxCatalog.Pitch(new SfxDef("y", 1f), 0.9f), "no jitter, no change");
        }

        // ── Repeat limit ─────────────────────────────────────────────────────

        [Test]
        public void RateLimiter_DropsRepeatsInsideTheInterval_PerSound()
        {
            var l = new SfxRateLimiter();
            Assert.IsTrue(l.TryPlay(SfxId.Tap, 0f, 0.5f));
            Assert.IsFalse(l.TryPlay(SfxId.Tap, 0.3f, 0.5f), "too soon");
            Assert.IsTrue(l.TryPlay(SfxId.Tab, 0.3f, 0.5f), "another sound is not limited");
            Assert.IsTrue(l.TryPlay(SfxId.Tap, 0.5f, 0.5f), "allowed again once the interval has passed");
        }

        [Test]
        public void RateLimiter_DroppedRequest_DoesNotRestartTheWait()
        {
            var l = new SfxRateLimiter();
            l.TryPlay(SfxId.Lattice, 0f, 4f);
            l.TryPlay(SfxId.Lattice, 3f, 4f);
            Assert.IsTrue(l.TryPlay(SfxId.Lattice, 4f, 4f));
        }

        // ── Interface ────────────────────────────────────────────────────────

        [TestCase("btn-research", false, SfxId.Tap)]
        [TestCase("",             true,  SfxId.Tab)]
        [TestCase(null,           false, SfxId.Tap)]
        public void ForButton_TapsOrTabs(string name, bool isTab, SfxId expected)
        {
            Assert.AreEqual(expected, UiSfx.ForButton(name, isTab));
        }

        [Test]
        public void ForButton_CloseButtons_LeaveItToThePanelSwoosh()
        {
            Assert.IsNull(UiSfx.ForButton("btn-close-settings", false));
        }

        [Test]
        public void PanelChange_OpenCloseSwap()
        {
            object a = new object(), b = new object();
            Assert.AreEqual(SfxId.PanelOpen,  UiSfx.PanelChange(null, a));
            Assert.AreEqual(SfxId.PanelOpen,  UiSfx.PanelChange(a, b), "swapping menus opens the new one");
            Assert.AreEqual(SfxId.PanelClose, UiSfx.PanelChange(a, null));
            Assert.IsNull(UiSfx.PanelChange(a, a));
            Assert.IsNull(UiSfx.PanelChange(null, null));
        }

        // ── Ambience ─────────────────────────────────────────────────────────

        [Test]
        public void Ambience_SilentUntilLoaded()
        {
            foreach (SfxLoop loop in Enum.GetValues(typeof(SfxLoop)))
                Assert.AreEqual(0f, AmbienceMix.Target(loop, false, "world_physics", 50, 10, true), loop.ToString());
        }

        [Test]
        public void Ambience_EachWorldHasItsOwnBeds()
        {
            Assert.AreEqual(1f, AmbienceMix.Target(SfxLoop.Field, true, "world_physics", 0, 0, false));
            Assert.AreEqual(0f, AmbienceMix.Target(SfxLoop.Water, true, "world_physics", 0, 0, false));
            Assert.Greater(AmbienceMix.Target(SfxLoop.Water,   true, "world_chemistry", 0, 0, false), 0f);
            Assert.Greater(AmbienceMix.Target(SfxLoop.Furnace, true, "world_chemistry", 0, 0, false), 0f);
            Assert.AreEqual(0f, AmbienceMix.Target(SfxLoop.Field, true, "world_chemistry", 0, 0, false));
            Assert.AreEqual(1f, AmbienceMix.Target(SfxLoop.Living, true, "world_biology", 0, 0, false));
            Assert.AreEqual(0f, AmbienceMix.Target(SfxLoop.Harvesters, true, "world_biology", 0, 5, false));
            Assert.AreEqual(1f, AmbienceMix.Target(SfxLoop.Field, true, "world_engineering", 0, 0, false),
                            "worlds without their own bed use Physics, like the music");
        }

        [Test]
        public void Ambience_BeltsGrowWithTheFactory()
        {
            Assert.AreEqual(0f, AmbienceMix.Target(SfxLoop.Belts, true, "world_physics", 0, 0, false));
            float one  = AmbienceMix.Target(SfxLoop.Belts, true, "world_physics", 1, 0, false);
            float many = AmbienceMix.Target(SfxLoop.Belts, true, "world_physics", 30, 0, false);
            float full = AmbienceMix.Target(SfxLoop.Belts, true, "world_physics", 500, 0, false);
            Assert.Greater(one, 0.3f);
            Assert.Greater(many, one);
            Assert.AreEqual(1f, full);
        }

        [Test]
        public void Ambience_BuildModeHum_OnlyWhilePlacing()
        {
            Assert.AreEqual(1f, AmbienceMix.Target(SfxLoop.BuildMode, true, "world_biology", 0, 0, true));
            Assert.AreEqual(0f, AmbienceMix.Target(SfxLoop.BuildMode, true, "world_biology", 0, 0, false));
        }

        // ── Elements ─────────────────────────────────────────────────────────

        [Test]
        public void Elements_FirstMade_Dings_ThenHeavyOnesCrackle()
        {
            Assert.AreEqual(SfxId.Fusion, ElementSfx.SoundFor(6, madeBefore: false, seeding: false));
            Assert.AreEqual(SfxId.Lattice, ElementSfx.SoundFor(6, madeBefore: true, seeding: false));
            Assert.IsNull(ElementSfx.SoundFor(1, madeBefore: true, seeding: false), "hydrogen is feedstock, no crackle");
            Assert.IsNull(ElementSfx.SoundFor(0, madeBefore: false, seeding: false), "not an element");
            Assert.IsNull(ElementSfx.SoundFor(8, madeBefore: false, seeding: true), "learned silently on a new device");
        }

        // ── Boosts ───────────────────────────────────────────────────────────

        [Test]
        public void BoostEnd_PlaysOnlyOnTheFall()
        {
            Assert.IsTrue(SfxWatchers.BoostEnded(true, false));
            Assert.IsFalse(SfxWatchers.BoostEnded(false, false));
            Assert.IsFalse(SfxWatchers.BoostEnded(true, true));
            Assert.IsFalse(SfxWatchers.BoostEnded(false, true));
        }

        [Test]
        public void AnyBoost_ReadsEveryTimedBoost()
        {
            var now = new DateTime(2026, 12, 5, 12, 0, 0, DateTimeKind.Utc);
            string later = now.AddMinutes(5).ToString("o"), earlier = now.AddMinutes(-5).ToString("o");
            Assert.IsFalse(SfxWatchers.AnyBoost(new SaveData(), now));
            Assert.IsTrue(SfxWatchers.AnyBoost(new SaveData { speedBoostExpiryUtc = later }, now));
            Assert.IsTrue(SfxWatchers.AnyBoost(new SaveData { adsIdleBoostExpiryUtc = later }, now));
            Assert.IsTrue(SfxWatchers.AnyBoost(new SaveData { cyclotronBoostExpiryUtc = later }, now));
            Assert.IsFalse(SfxWatchers.AnyBoost(new SaveData { adsIdleBoostExpiryUtc = earlier }, now));
            Assert.IsFalse(SfxWatchers.AnyBoost(new SaveData { speedBoostExpiryUtc = "not a date" }, now));
        }

        // ── Research and Cyclotron ───────────────────────────────────────────

        [Test]
        public void ResearchCompletion_Expand_ThenDiscovery_ThenChime()
        {
            Assert.AreEqual(SfxId.Expand,       ResearchService.CompletionSound(true, 3));
            Assert.AreEqual(SfxId.Discover,     ResearchService.CompletionSound(false, 1));
            Assert.AreEqual(SfxId.ResearchDone, ResearchService.CompletionSound(false, 0));
        }

        [Test]
        public void CyclotronKickPitch_RisesWithTheBoostTier()
        {
            Assert.AreEqual(0.9f, CyclotronController.CyclotronKickPitch(1.5f), 1e-5f);
            Assert.AreEqual(1.2f, CyclotronController.CyclotronKickPitch(3f), 1e-5f);
            Assert.AreEqual(0.9f, CyclotronController.CyclotronKickPitch(1f), 1e-5f, "below the lowest tier clamps");
            Assert.Greater(CyclotronController.CyclotronKickPitch(2.5f), CyclotronController.CyclotronKickPitch(2f));
        }
    }
}
