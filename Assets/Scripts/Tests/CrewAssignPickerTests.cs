using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// An empty crew slot's Assign picker (owner 2026-12-10): who it lists, in what order, and what it says each one does.
    /// </summary>
    public class CrewAssignPickerTests
    {
        const int Here = 30010, There = 40020;

        static CrewWorkerSaveData W(int id, string role, int post, int level = 1) =>
            new CrewWorkerSaveData { id = id, role = role, postPosKey = post, level = level };

        [Test]
        public void Lists_TheRole_NotAlreadyHere_IdleFirst()
        {
            var roster = new List<CrewWorkerSaveData>
            {
                W(1, "miner", There, 3),
                W(2, "miner", Here),
                W(3, "smelter", -1),
                W(4, "miner", -1, 1),
                W(5, "miner", -1, 2),
            };
            var ids = CrewAssignPicker.Candidates(roster, "miner", Here).ConvertAll(w => w.id);
            CollectionAssert.AreEqual(new[] { 5, 4, 1 }, ids, "idle first (highest level), then the one posted elsewhere");
        }

        [Test]
        public void NoRole_ListsNoOne()
        {
            var roster = new List<CrewWorkerSaveData> { W(1, "miner", -1) };
            Assert.IsEmpty(CrewAssignPicker.Candidates(roster, null, Here));
            Assert.IsEmpty(CrewAssignPicker.Candidates(null, "miner", Here));
        }

        [Test]
        public void Status_IsIdle_OrTheBuilding()
        {
            Assert.AreEqual("Idle", CrewText.WorkStatus(null, -1, false));
            Assert.AreEqual("Metal Harvester 2", CrewText.WorkStatus("Metal Harvester 2", There, false));
            Assert.AreEqual("Posted elsewhere", CrewText.WorkStatus(null, There, false));
            StringAssert.Contains("on strike", CrewText.WorkStatus("Metal Harvester 2", There, true));
        }

        [Test]
        public void TwoWorkersOfARole_HaveDifferentNumbers()
        {
            var roster = new List<CrewWorkerSaveData> { W(1, "miner", -1), W(2, "smelter", -1), W(4, "miner", There) };
            Assert.AreEqual("Miner #1 L1", CrewText.WorkerName(roster, roster[0]));
            Assert.AreEqual("Miner #2 L1", CrewText.WorkerName(roster, roster[2]));
            Assert.AreEqual(1, CrewText.NumberInRole(roster, roster[1]), "numbered within its own role");
            Assert.AreEqual("Miner #2 L1", CrewText.SlotText(roster[2], roster));
        }

        [Test]
        public void TheHud_HasThePicker()
        {
            var tree = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml");
            Assert.IsNotNull(tree);
            var root = tree.Instantiate();
            Assert.IsNotNull(root.Q("crew-picker"));
            Assert.IsNotNull(root.Q("crew-picker__backdrop"));
            Assert.IsNotNull(root.Q<Label>("crew-picker__title"));
            Assert.IsNotNull(root.Q<ScrollView>("crew-picker__list"));
            Assert.IsNotNull(root.Q<Button>("crew-picker__cancel"));
        }
    }
}
