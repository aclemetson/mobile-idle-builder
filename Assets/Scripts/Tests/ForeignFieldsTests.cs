using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Signing in on the first screen replaces the new game while the map is already laid out: the new game's
    /// Physics fields must not stay on the cloud save's map, and saves that already hold them are repaired.
    /// </summary>
    [TestFixture]
    public class ForeignFieldsTests
    {
        private GameObject _go;

        [SetUp] public void SetUp() => FieldGenerator.ClearRegistryForTests();

        [TearDown]
        public void TearDown()
        {
            if (_go != null) Object.DestroyImmediate(_go);
            FieldGenerator.ClearRegistryForTests();
        }

        private static List<FieldSO> ShippedFields() =>
            Resources.Load<SiteDatabaseSO>("SiteDatabase").allSites
                .Where(s => s != null && s.fieldOverrides != null)
                .SelectMany(s => s.fieldOverrides).Select(o => o.field)
                .Where(f => f != null).Distinct().ToList();

        private static List<FieldSaveData> Saved(params string[] ids) =>
            ids.Select((id, i) => new FieldSaveData { fieldId = id, position = new[] { i, 5 } }).ToList();

        [Test]
        public void Biology_LosesPhysicsFields_KeepsItsPools()
        {
            var saved = Saved("quark_field", "sugar_field", "quark_field", "electron_field", "atp_field");
            Assert.AreEqual(3, GridSaveService.RemoveForeignFields(saved, WorldGate.Biology, ShippedFields()));
            CollectionAssert.AreEqual(new[] { "sugar_field", "atp_field" }, saved.Select(f => f.fieldId));
        }

        [Test]
        public void Physics_KeepsItsOwnFields()
        {
            var saved = Saved("quark_field", "electron_field", "photon_field");
            Assert.AreEqual(0, GridSaveService.RemoveForeignFields(saved, WorldGate.Physics, ShippedFields()));
            Assert.AreEqual(3, saved.Count);
        }

        [Test]
        public void UnknownFieldOrWorld_IsKept()
        {
            var saved = Saved("not_a_field", "quark_field");
            Assert.AreEqual(0, GridSaveService.RemoveForeignFields(saved, null, ShippedFields()), "world unknown");
            Assert.AreEqual(1, GridSaveService.RemoveForeignFields(saved, WorldGate.Biology, ShippedFields()));
            Assert.AreEqual("not_a_field", saved.Single().fieldId);
        }

        [Test]
        public void SaveReplacedDuringLoad_ClearsTheOldSavesFields()
        {
            var gen = Generator(layoutStarted: true);
            FieldGenerator.RegisterInstanceForTests(new Vector2Int(4, 4), null);
            gen.OnCurrentReplaced(new SaveData());
            Assert.AreEqual(0, FieldGenerator.GetAllFields().Count());
        }

        [Test]
        public void EnabledGenerator_ListensForTheReplacedSave()
        {
            var gen = Generator(layoutStarted: true);
            var evt = typeof(SaveManager).GetField("CurrentReplaced", BindingFlags.Static | BindingFlags.NonPublic);
            bool Listening() => ((System.Delegate)evt.GetValue(null))?.GetInvocationList().Any(d => ReferenceEquals(d.Target, gen)) == true;
            Call(gen, "OnEnable");
            Assert.IsTrue(Listening());
            Call(gen, "OnDisable");
            Assert.IsFalse(Listening());
        }

        private FieldGenerator Generator(bool layoutStarted)
        {
            _go = new GameObject("FieldGenerator");
            var gen = _go.AddComponent<FieldGenerator>();
            typeof(FieldGenerator).GetField("_layoutStarted", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(gen, layoutStarted);
            return gen;
        }

        private static void Call(FieldGenerator gen, string method) =>
            typeof(FieldGenerator).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(gen, null);
    }
}
