using System.Collections.Generic;
using NUnit.Framework;
using MobileIdleBuilder.Crew;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Owner 2026-12-10: every building that works pulls a little power (harvesters, the dock, the lab, the quarters), an upgraded building
    /// draws more, a harvester or the dock with no power works by hand at half speed, and the map draws a wire from the pole that feeds
    /// each building (concept B, service poles).
    /// </summary>
    [TestFixture]
    public class CrewPowerEveryBuildingTests
    {
        static readonly CrewConfig Cfg = CrewConfig.Default;

        static CrewPowerNode Plant(int key, int x, int y, float supply = 400f) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x + 1, MaxY = y + 1, Influence = 5f, Link = 6f, IsPlant = true, Supply = supply };

        static CrewPowerNode Pole(int key, int x, int y) =>
            new CrewPowerNode { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Influence = 5f, Link = 6f };

        static CrewPowerUser User(int key, int x, int y, float draw = 25f, bool working = true) =>
            new CrewPowerUser { Key = key, MinX = x, MinY = y, MaxX = x, MaxY = y, Draw = draw, Working = working };

        [TestCase(CrewPower.Harvester, 25f)] [TestCase(CrewPower.Dock, 50f)] [TestCase(CrewPower.Lab, 50f)] [TestCase(CrewPower.Quarters, 10f)]
        public void Draw_EveryBuildingThatWorksPullsALittle(int powerClass, float ev) => Assert.AreEqual(ev, CrewPower.Draw(Cfg, powerClass));

        [TestCase(1f, 100f)] [TestCase(2f, 150f)] [TestCase(4f, 250f)] [TestCase(8f, 450f)]
        public void Draw_GrowsHalfAsFastAsTheUpgradesOutput(float speed, float ev) => Assert.AreEqual(ev, CrewPower.Draw(Cfg, 1, speed), 1e-4f);

        [Test]
        public void Draw_TheConfigComesFromGameData()
        {
            var so = ScriptableObject.CreateInstance<GameConfigSO>();
            so.crewDrawEvHarvester = 30f;
            so.crewDrawLevelShare = 0.25f;
            so.crewHandRatio = 0.4f;
            var c = CrewConfig.From(so);
            Assert.AreEqual(30f, c.DrawEvHarvester);
            Assert.AreEqual(0.25f, c.DrawLevelShare);
            Assert.AreEqual(0.4f, c.HandRatio);
            Object.DestroyImmediate(so);
        }

        [Test]
        public void Ratio_AHarvesterOrTheDockWorksByHand_WithoutPower()
        {
            Assert.AreEqual(0.5f, CrewPower.BuildingRatio(CrewPower.Harvester, null, Cfg.HandRatio), "no network: by hand, half speed");
            Assert.AreEqual(0.5f, CrewPower.BuildingRatio(CrewPower.Dock, null, Cfg.HandRatio));
            var dry = CrewPower.Solve(new[] { Plant(90005, 9, 5, 0f) }, new[] { User(10008, 10, 8) });
            Assert.AreEqual(0.5f, CrewPower.BuildingRatio(CrewPower.Harvester, dry.NetworkFor(10008), Cfg.HandRatio), "a network with no coal: by hand");
            var short_ = CrewPower.Solve(new[] { Plant(90005, 9, 5, 60f) }, new[] { User(10008, 10, 8, 100f) });
            Assert.AreEqual(0.6f, CrewPower.BuildingRatio(CrewPower.Harvester, short_.NetworkFor(10008), Cfg.HandRatio), 1e-5f, "power beats hand");
            Assert.AreEqual(0f, CrewPower.BuildingRatio(1, null, Cfg.HandRatio), "a production building still stops");
        }

        [Test]
        public void Ratio_TheLabAndQuartersOnlyDraw()
        {
            Assert.AreEqual(1f, CrewPower.BuildingRatio(CrewPower.Lab, null, Cfg.HandRatio));
            Assert.AreEqual(1f, CrewPower.BuildingRatio(CrewPower.Quarters, null, Cfg.HandRatio));
            Assert.IsTrue(CrewPower.DrawOnly(CrewPower.Lab));
            Assert.IsFalse(CrewPower.WorksByHand(CrewPower.Lab));
        }

        [Test]
        public void Wires_FromThePlant_ThroughAPole_ToEachBuildingInRange()
        {
            var nodes = new[] { Plant(90005, 9, 5), Pole(150005, 15, 5) };
            var users = new[] { User(10009, 10, 9), User(19005, 19, 5), User(40040, 40, 40) };
            var sol = CrewPower.Solve(nodes, users);
            var wires = CrewPower.Wires(nodes, users, sol);
            Assert.AreEqual(3, wires.Count, "plant -> pole, plant -> near building, pole -> far building; none to the one out of range");
            Assert.IsTrue(wires.Exists(w => w.From == 90005 && w.To == 150005 && !w.ToUser));
            Assert.IsTrue(wires.Exists(w => w.From == 90005 && w.To == 10009 && w.ToUser), "fed by the nearest node that covers it");
            Assert.IsTrue(wires.Exists(w => w.From == 150005 && w.To == 19005 && w.ToUser));
            Assert.IsFalse(wires.Exists(w => w.To == 40040));
        }

        [Test]
        public void Wires_APoleWithNoPlantHasNone()
        {
            var nodes = new[] { Pole(150005, 15, 5) };
            var users = new[] { User(16005, 16, 5) };
            Assert.AreEqual(0, CrewPower.Wires(nodes, users, CrewPower.Solve(nodes, users)).Count);
        }

        [Test]
        public void Text_ByHandSaysHowFast()
        {
            Assert.AreEqual("Power: none, by hand at 50% (draws 25 kW)", CrewText.BuildingPowerText(CrewPower.Harvester, false, 0f, 25f, 0.5f));
            Assert.AreEqual("Power: 30%, by hand at 50% (draws 25 kW)", CrewText.BuildingPowerText(CrewPower.Harvester, true, 0.3f, 25f, 0.5f));
            Assert.AreEqual("Power: 80% (draws 50 kW)", CrewText.BuildingPowerText(CrewPower.Dock, true, 0.8f, 50f, 0.5f));
            Assert.AreEqual("Power: no power (draws 100 kW)", CrewText.BuildingPowerText(1, false, 0f, 100f, 0.5f), "production still stops");
        }

        [Test]
        public void Dock_LoadsOnlyWithATruckParkedAndALoaderPosted()
        {
            var run = new CurrentRunData
            {
                crew = new List<CrewWorkerSaveData> { new CrewWorkerSaveData { id = 1, role = CrewRules.Loader, level = 1, postPosKey = 50 } },
                crewTrucks = new List<CrewTruckSaveData> { new CrewTruckSaveData { bay = 0, item = "steel", away = 0f } },
            };
            Assert.IsTrue(CrewService.DockLoading(Cfg, run, 50));
            run.crewTrucks[0].away = 30f;
            Assert.IsFalse(CrewService.DockLoading(Cfg, run, 50), "the truck is away");
            run.crewTrucks[0].away = 0f;
            run.crew[0].postPosKey = 51;
            Assert.IsFalse(CrewService.DockLoading(Cfg, run, 50), "no loader at the dock");
        }

        [Test]
        public void Map_PolesStandAtTheirCorners_AndWiresSag()
        {
            var svc = new CrewService.PowerPoleView { Kind = CrewService.PowerPoleView.Service, MinX = 4, MinY = 6, MaxX = 4, MaxY = 6 };
            var top = CrewPowerLines.TopCell(svc);
            Assert.AreEqual(4.5f - CrewPowerLines.ServiceInset, top.x, 1e-5f, "back-right corner");
            Assert.AreEqual(6.5f - CrewPowerLines.ServiceInset, top.z, 1e-5f);
            Assert.AreEqual(CrewPowerLines.ServiceTop, top.y);
            var main = new CrewService.PowerPoleView { Kind = CrewService.PowerPoleView.Main, MinX = 9, MinY = 5, MaxX = 10, MaxY = 6 };
            var mt = CrewPowerLines.TopCell(main);
            Assert.AreEqual(10.5f - CrewPowerLines.MainInset, mt.x, 1e-5f, "the plant's front-right corner");
            Assert.AreEqual(4.5f + CrewPowerLines.MainInset, mt.z, 1e-5f);

            var pts = CrewPowerLines.Catenary(new Vector3(0, 1, 0), new Vector3(10, 1, 0), 10, 0.06f);
            Assert.AreEqual(11, pts.Length);
            Assert.AreEqual(1f, pts[0].y, 1e-5f);
            Assert.AreEqual(1f, pts[10].y, 1e-5f);
            Assert.AreEqual(1f - 0.6f, pts[5].y, 1e-5f, "lowest mid-span: 0.06 x length");
        }
    }
}
