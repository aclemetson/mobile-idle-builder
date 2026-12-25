using System;
using MobileIdleBuilder.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The <c>perf</c> dev readout (#958 items 2 and 5): its player loop timers come out cleanly, and the building scripts it pauses
    /// have no OnEnable/OnDisable (switching them off must only stop their per-frame animation).
    /// </summary>
    public class PerfReadoutTests
    {
        PlayerLoopSystem _saved;

        [SetUp] public void SaveLoop() => _saved = PlayerLoop.GetCurrentPlayerLoop();
        [TearDown] public void RestoreLoop() => PlayerLoop.SetPlayerLoop(_saved);

        [Test]
        public void Timers_InstallOnce_AndRemoveCleanly()
        {
            int before = PerfReadout.CountOurs(PlayerLoop.GetCurrentPlayerLoop());
            Assert.AreEqual(0, before, "no readout timers before the test");

            PerfReadout.InstallTimersForTest();
            PerfReadout.InstallTimersForTest();   // a second install replaces, never doubles
            Assert.AreEqual(4, PerfReadout.CountOurs(PlayerLoop.GetCurrentPlayerLoop()));

            PerfReadout.RemoveTimersForTest();
            Assert.AreEqual(0, PerfReadout.CountOurs(PlayerLoop.GetCurrentPlayerLoop()));
        }

        [Test]
        public void Report_WithoutReadout_SaysSo_AndNamesTheDevice()
        {
            Assume.That(PerfReadout.Visible, Is.False);
            string r = PerfReadout.Report();
            StringAssert.Contains("readout off", r);
            StringAssert.Contains("device ", r);
            StringAssert.Contains("version " + Application.version, r);
        }

        [Test]
        public void HeapGrowth_CountsGrowthOnly()
        {
            Assert.AreEqual(0, PerfReadout.HeapGrowth(-1, 5000), "first frame has nothing to compare");
            Assert.AreEqual(300, PerfReadout.HeapGrowth(1000, 1300));
            Assert.AreEqual(0, PerfReadout.HeapGrowth(5000, 1200), "a collection shrank the heap: not an allocation");
        }

        [Test]
        public void InspectorFill_ScalesFromTheLeft_AndClamps()
        {
            var fill = new VisualElement();
            HUDBuildingInspectorSubController.SetFill(fill, 0.25f);
            Assert.AreEqual(0.25f, fill.style.scale.value.value.x, 1e-5f);
            HUDBuildingInspectorSubController.SetFill(fill, 1.7f);
            Assert.AreEqual(1f, fill.style.scale.value.value.x, 1e-5f);
            HUDBuildingInspectorSubController.SetFill(fill, -1f);
            Assert.AreEqual(0f, fill.style.scale.value.value.x, 1e-5f);
        }

        [Test]
        public void InspectorRebuild_RunsAtMostOnceASecond()
        {
            // #958 item 5: each full rebuild was a 3-5 ms frame on a Galaxy S25+. At 30 fps, twice a second put one frame
            // in 15 into the p95; once a second keeps them under 5%. Taps still rebuild at once.
            Assert.GreaterOrEqual(HUDBuildingInspectorSubController.RefreshSeconds, 1f);
        }

        [Test]
        public void PausedBuildingScripts_HaveNoEnableHooks()
        {
            const System.Reflection.BindingFlags all = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public
                                                     | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.DeclaredOnly;
            foreach (Type t in PerfReadout.AnimatedTypes)
            {
                Assert.IsTrue(typeof(Behaviour).IsAssignableFrom(t), $"{t.Name} is a Behaviour");
                Assert.IsNull(t.GetMethod("OnEnable", all), $"{t.Name}.OnEnable would run when 'perf anim on' switches it back");
                Assert.IsNull(t.GetMethod("OnDisable", all), $"{t.Name}.OnDisable would run when 'perf anim off' switches it off");
            }
        }
    }
}
