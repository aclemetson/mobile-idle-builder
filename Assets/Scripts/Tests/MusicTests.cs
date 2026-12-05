using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class MusicTests
    {
        // ── MusicTracks ──────────────────────────────────────────────────────

        [TestCase("world_physics",     MusicTracks.Physics)]
        [TestCase("world_chemistry",   MusicTracks.Chemistry)]
        [TestCase("world_biology",     MusicTracks.Biology)]
        [TestCase("world_metallurgy",  MusicTracks.Physics)]   // no own theme yet
        [TestCase("world_engineering", MusicTracks.Physics)]
        [TestCase(null,                MusicTracks.Physics)]
        [TestCase("",                  MusicTracks.Physics)]
        public void ForWorld_MapsEachWorldToItsTheme(string worldId, string expected)
        {
            Assert.AreEqual(expected, MusicTracks.ForWorld(worldId));
        }

        [Test]
        public void EveryTrack_ExistsAsAStreamingClip()
        {
            foreach (var path in MusicTracks.All)
            {
                var clip = Resources.Load<AudioClip>(path);
                Assert.IsNotNull(clip, $"Resources/{path} missing");
                Assert.Greater(clip.length, 60f, $"{path} too short for a loop");
                Assert.AreEqual(AudioClipLoadType.Streaming, clip.loadType, $"{path} should stream, not sit in memory");
            }
        }

        // ── MusicFader ───────────────────────────────────────────────────────

        static MusicFader Fader() => new MusicFader { FadeOutSeconds = 1f, FadeInSeconds = 2f };

        [Test]
        public void FromSilence_StartsAtOnce_ThenFadesIn()
        {
            var f = Fader();
            f.Target = "a";
            Assert.AreEqual(MusicFadeAction.Start, f.Tick(0.1f));
            Assert.AreEqual("a", f.Current);
            Assert.AreEqual(0f, f.Gain);

            Assert.AreEqual(MusicFadeAction.None, f.Tick(1f));
            Assert.AreEqual(0.5f, f.Gain, 1e-5f);
            f.Tick(5f);
            Assert.AreEqual(1f, f.Gain);
            Assert.AreEqual(1f, f.Volume, 1e-5f);
        }

        [Test]
        public void SameTarget_NeverRestarts()
        {
            var f = Fader();
            f.Target = "a";
            f.Tick(0f);
            f.Tick(10f);
            for (int i = 0; i < 100; i++)
                Assert.AreEqual(MusicFadeAction.None, f.Tick(0.016f));
            Assert.AreEqual(1f, f.Gain);
        }

        [Test]
        public void NewTarget_FadesOutFully_BeforeStartingTheNext()
        {
            var f = Fader();
            f.Target = "a";
            f.Tick(0f);
            f.Tick(10f);

            f.Target = "b";
            Assert.AreEqual(MusicFadeAction.None, f.Tick(0.5f));
            Assert.AreEqual("a", f.Current, "old track keeps playing while it fades out");
            Assert.AreEqual(0.5f, f.Gain, 1e-5f);

            Assert.AreEqual(MusicFadeAction.Start, f.Tick(0.5f));
            Assert.AreEqual("b", f.Current);
            Assert.AreEqual(0f, f.Gain);

            f.Tick(1f);
            Assert.AreEqual(0.5f, f.Gain, 1e-5f, "new track fades in");
        }

        [Test]
        public void SwitchingBackMidFade_FadesBackInWithoutRestart()
        {
            var f = Fader();
            f.Target = "a";
            f.Tick(0f);
            f.Tick(10f);

            f.Target = "b";
            f.Tick(0.5f);
            f.Target = "a";
            Assert.AreEqual(MusicFadeAction.None, f.Tick(0.5f));
            Assert.AreEqual("a", f.Current);
            Assert.AreEqual(0.75f, f.Gain, 1e-5f);
        }

        [Test]
        public void NullTarget_FadesOut_ThenStops()
        {
            var f = Fader();
            f.Target = "a";
            f.Tick(0f);
            f.Tick(10f);

            f.Target = null;
            Assert.AreEqual(MusicFadeAction.None, f.Tick(0.9f));
            Assert.AreEqual(MusicFadeAction.Stop, f.Tick(0.2f));
            Assert.IsNull(f.Current);
            Assert.AreEqual(MusicFadeAction.None, f.Tick(1f));
        }

        [Test]
        public void ZeroLengthFades_CutInstantly_WithoutNaN()
        {
            var f = new MusicFader { FadeOutSeconds = 0f, FadeInSeconds = 0f };
            f.Target = "a";
            f.Tick(0f);
            f.Tick(0f);
            Assert.IsFalse(float.IsNaN(f.Gain));
            f.Tick(0.016f);
            Assert.AreEqual(1f, f.Gain);
        }

        [Test]
        public void Volume_FollowsASmoothCurve()
        {
            var f = Fader();
            f.Target = "a";
            f.Tick(0f);
            f.Tick(1f);    // gain 0.5
            Assert.AreEqual(0.5f, f.Volume, 1e-5f);
            f.Tick(0.5f);  // gain 0.75
            Assert.Greater(f.Volume, 0.75f, "smoothstep rises faster than linear past the middle");
        }
    }
}
