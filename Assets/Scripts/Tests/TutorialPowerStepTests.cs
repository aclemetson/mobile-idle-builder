using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// The tutorial's power steps after each Fusion Reactor (owner, 2026-12-02): a second generator or an upgrade of
    /// the one you own both do. The step waits until generators make at least the draw and every building that needs
    /// power is in range (ConditionType.PowerSatisfied), not for a generator count.
    /// </summary>
    [TestFixture]
    public class TutorialPowerStepTests
    {
        [TestCase(50f, 80f, 0, false, TestName = "Power_OneGeneratorShortOfTheReactor_Waits")]
        [TestCase(100f, 80f, 0, true, TestName = "Power_SecondGeneratorOrLv2_Advances")]
        [TestCase(80f, 80f, 0, true, TestName = "Power_ExactlyTheDraw_Advances")]
        [TestCase(150f, 120f, 1, false, TestName = "Power_EnoughEvButAReactorOutOfRange_Waits")]
        [TestCase(0f, 0f, 0, false, TestName = "Power_NoGenerator_Waits")]
        public void PowerSatisfied(float supply, float draw, int disconnected, bool expected) =>
            Assert.AreEqual(expected, TutorialSystem.PowerSatisfied(supply, draw, disconnected));

        [Serializable] class Cond { public string type; }
        [Serializable] class Step { public string id; public string hint; public Cond advance_condition; }
        [Serializable] class Level { public int level; public float output_ev; }
        [Serializable] class Bld { public string id; public float base_output_ev; public float base_power_cost_ev; public List<Level> upgrade_levels; }
        [Serializable] class Root { public List<Step> tutorial_steps; public List<Bld> buildings; }

        static Root Data() => JsonUtility.FromJson<Root>(File.ReadAllText(Path.Combine(Application.dataPath, "Data/game_data.json")));

        [TestCase("power_for_fusion")]
        [TestCase("power_for_carbon_reactor")]
        public void PowerStep_AdvancesOnPower_AndOffersTheUpgrade(string id)
        {
            var step = Data().tutorial_steps.FirstOrDefault(s => s.id == id);
            Assert.IsNotNull(step, id);
            Assert.AreEqual("PowerSatisfied", step.advance_condition.type, $"{id}: counting generators ignores an upgrade");
            StringAssert.Contains("upgrade", step.hint, $"{id}: the hint offers the upgrade");
        }

        [Test]
        public void Lv2Generator_CoversTheFirstReactorsDraw()
        {
            // 2 Combiners + Atom Generator + Fusion Reactor: the upgrade must be a real way through the step.
            var b = Data().buildings.ToDictionary(x => x.id);
            float draw = 2 * b["strong_force_combiner"].base_power_cost_ev + b["atomic_assembler"].base_power_cost_ev
                         + b["fusion_reactor"].base_power_cost_ev;
            var gen = b["basic_generator"];
            Assert.Less(gen.base_output_ev, draw, "one Lv1 generator must fall short, or the step is skipped");
            Assert.GreaterOrEqual(gen.upgrade_levels.First(l => l.level == 2).output_ev, draw);
        }
    }
}
