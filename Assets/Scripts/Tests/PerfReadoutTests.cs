using System;
using MobileIdleBuilder.Dev;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.LowLevel;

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
