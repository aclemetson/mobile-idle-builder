using System.Collections.Generic;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Storage building (Chemistry cycles phase 1, docs/agents/tasks/feature-chem-cycles.md): keeps a loop on a
    /// budget, holds one budget in reserve, sends the rest out of Overflow and refills a loop that loses something.
    /// </summary>
    [TestFixture]
    public class StorageTests
    {
        const int North = 0, East = 1, South = 2, West = 3;
        const int ItemA = 501, ItemB = 502;

        // ── Formulas and keys ────────────────────────────────────────────────

        [Test]
        public void ChemFormula_ReadsSubscriptsAndPlainDigits_RejectsNonFormulas()
        {
            var glucose = ChemFormula.Atoms("C₆H₁₂O₆");
            Assert.AreEqual(6, glucose["C"]);
            Assert.AreEqual(12, glucose["H"]);
            Assert.AreEqual(6, glucose["O"]);
            Assert.AreEqual(2, ChemFormula.Atoms("H2O")["H"]);
            Assert.IsNull(ChemFormula.Atoms("u"), "a quark symbol is not a formula");
            Assert.IsNull(ChemFormula.Atoms(""));
        }

        [Test]
        public void Keys_MoleculesCountByAtoms_PhysicsItemsCountAsThemselves()
        {
            var methane = StorageRules.KeysFor(34, "CH₄", ItemCategory.Molecule);
            Assert.AreEqual(2, methane.Count);
            var helium = StorageRules.KeysFor(7, "He", ItemCategory.Element);
            Assert.AreEqual(1, helium.Count);
            Assert.AreEqual((7, 1), helium[0], "an element of Physics is the item itself");
        }

        // A tiny chemistry: methane, oxygen, CO2, water, hydrogen.
        const int CH4 = 1, O2 = 2, CO2 = 3, H2O = 4, H2 = 5;
        static readonly Dictionary<int, IReadOnlyList<(int, int)>> Chem = new()
        {
            [CH4] = StorageRules.KeysFor(CH4, "CH4", ItemCategory.Molecule),
            [O2]  = StorageRules.KeysFor(O2,  "O2",  ItemCategory.RawResource),
            [CO2] = StorageRules.KeysFor(CO2, "CO2", ItemCategory.Molecule),
            [H2O] = StorageRules.KeysFor(H2O, "H2O", ItemCategory.Molecule),
            [H2]  = StorageRules.KeysFor(H2,  "H2",  ItemCategory.RawResource),
        };
        static IReadOnlyList<(int, int)> ChemKeys(int id) => Chem[id];

        [Test]
        public void Budget_IsElements_SoABurnedMethaneIsNotReplaced()
        {
            var targets = new List<(int, int)> { (CH4, 1), (O2, 2) };
            var budget  = StorageRules.Budget(targets, ChemKeys);
            Assert.AreEqual(1, budget[StorageRules.ElementKey("C")]);
            Assert.AreEqual(4, budget[StorageRules.ElementKey("H")]);
            Assert.AreEqual(4, budget[StorageRules.ElementKey("O")]);

            // The methane burned: the loop now holds CO2 + 2 H2O, the same atoms.
            var held = new Dictionary<int, int>();
            StorageRules.Add(held, ChemKeys(CO2));
            StorageRules.Add(held, ChemKeys(H2O), 2);
            Assert.IsEmpty(StorageRules.Shortfall(budget, held), "nothing is missing, so nothing is added");
        }

        [Test]
        public void TopUp_PrefersAListedItem_ElseAnyThatFits_NeverOvershoots()
        {
            var targets = new List<(int, int)> { (CH4, 1), (O2, 2) };
            var budget  = StorageRules.Budget(targets, ChemKeys);

            // A water was lost: the loop holds CO2 + 1 H2O. Short of H2 + O.
            var held = new Dictionary<int, int>();
            StorageRules.Add(held, ChemKeys(CO2));
            StorageRules.Add(held, ChemKeys(H2O));
            var shortfall = StorageRules.Shortfall(budget, held);

            var stock = new List<(int, int)> { (CH4, 1), (O2, 2), (H2O, 1) };
            Assert.AreEqual(H2O, StorageRules.PickTopUp(stock, targets, shortfall, ChemKeys),
                "methane and oxygen would overshoot (C, O), water fits exactly");

            var onlyMethane = new List<(int, int)> { (CH4, 1) };
            Assert.AreEqual(-1, StorageRules.PickTopUp(onlyMethane, targets, shortfall, ChemKeys), "nothing fits: wait");

            var empty = StorageRules.Shortfall(budget, new Dictionary<int, int>());
            Assert.AreEqual(CH4, StorageRules.PickTopUp(stock, targets, empty, ChemKeys), "an empty loop gets the list in order");
        }

        [Test]
        public void TopUp_ShortOfCarbonButFullOfHydrogen_StillReleasesMethane_WithinTolerance()
        {
            // The Editor demo (2026-11-29): a methane loop lost a CO2, so it was short of C1 O2 with hydrogen full,
            // and the reserve's methane (C1 H4) never fit: the loop stayed half-empty for good.
            var targets = new List<(int, int)> { (CH4, 4), (O2, 8) };
            var budget  = StorageRules.Budget(targets, ChemKeys);
            var held = new Dictionary<int, int>(budget);
            held[StorageRules.ElementKey("C")] -= 1;
            held[StorageRules.ElementKey("O")] -= 2;
            var shortfall = StorageRules.Shortfall(budget, held);
            var tol = StorageRules.Tolerance(targets, ChemKeys);
            var stock = new List<(int, int)> { (CH4, 4), (O2, 8) };

            Assert.AreEqual(O2, StorageRules.PickTopUp(stock, targets, shortfall, ChemKeys), "the oxygen fits exactly");
            StorageRules.Take(shortfall, ChemKeys(O2));
            StorageRules.Add(held, ChemKeys(O2));
            Assert.AreEqual(-1, StorageRules.PickTopUp(stock, targets, shortfall, ChemKeys), "only carbon short: no exact fit");
            Assert.AreEqual(CH4, StorageRules.PickTopUp(stock, targets, shortfall, ChemKeys,
                StorageRules.Headroom(budget, tol, held)), "one methane may overshoot hydrogen by its own 4");

            StorageRules.Add(held, ChemKeys(CH4));
            Assert.IsFalse(StorageRules.OverList(budget, tol, held), "within tolerance: still a closed cycle");
            StorageRules.Add(held, ChemKeys(H2));
            Assert.IsTrue(StorageRules.OverList(budget, tol, held), "beyond it: something feeds the loop");
        }

        [Test]
        public void RouteArrival_LoopFirst_ThenReserve_ThenOverflow()
        {
            var budget = StorageRules.Budget(new List<(int, int)> { (ItemA, 2) }, id => new[] { (id, 1) });
            IReadOnlyList<(int, int)> a = new[] { (ItemA, 1) };
            var shortfall = new Dictionary<int, int>(budget);
            var reserve   = new Dictionary<int, int>(budget);

            Assert.AreEqual(StorageRules.Route.Loop, StorageRules.RouteArrival(shortfall, reserve, a));
            StorageRules.Take(shortfall, a);
            StorageRules.Take(shortfall, a);
            Assert.AreEqual(StorageRules.Route.Stock, StorageRules.RouteArrival(shortfall, reserve, a), "loop full: reserve");
            StorageRules.Take(reserve, a);
            StorageRules.Take(reserve, a);
            Assert.AreEqual(StorageRules.Route.Overflow, StorageRules.RouteArrival(shortfall, reserve, a), "both full");
            Assert.AreEqual(StorageRules.Route.Overflow,
                StorageRules.RouteArrival(shortfall, reserve, new[] { (ItemB, 1) }), "an unlisted item always overflows");
        }

        [Test]
        public void RouteFeed_OnlyListedItemsJoin_EvenWhenAnotherFitsTheElements()
        {
            // A methane loop (C1 H4 O4 per set) is short of everything. Raw H2 fits the H budget,
            // but it is not on the list, so it overflows; methane, which is, joins the loop.
            var budget = StorageRules.Budget(new List<(int, int)> { (CH4, 1), (O2, 2) }, ChemKeys);
            var shortfall = new Dictionary<int, int>(budget);
            var reserve   = new Dictionary<int, int>(budget);
            Assert.AreEqual(StorageRules.Route.Overflow, StorageRules.RouteFeed(false, shortfall, reserve, ChemKeys(H2)));
            Assert.AreEqual(StorageRules.Route.Loop,     StorageRules.RouteFeed(true,  shortfall, reserve, ChemKeys(CH4)));
        }

        [Test]
        public void SetCount_CapsRowsAndCounts_ZeroRemoves_SaveRoundTrips()
        {
            var t = new List<(int, int)>();
            for (int i = 0; i < StorageRules.MaxTargets; i++) Assert.IsTrue(StorageRules.SetCount(t, 100 + i, 1));
            Assert.IsFalse(StorageRules.SetCount(t, 999, 1), "no fifth row");
            Assert.IsTrue(StorageRules.SetCount(t, 100, 500));
            Assert.AreEqual(StorageRules.MaxCount, StorageRules.CountOf(t, 100));
            Assert.IsTrue(StorageRules.SetCount(t, 101, 0));
            Assert.AreEqual(0, StorageRules.CountOf(t, 101));

            CollectionAssert.AreEqual(t, StorageRules.Parse(StorageRules.Flatten(t)));
            Assert.IsNull(StorageRules.Flatten(new List<(int, int)>()));
            Assert.IsEmpty(StorageRules.Parse(null));
        }

        // ── Live: StorageSystem + ConveyorSystem on a belt loop ──────────────

        World _world;
        EntityManager _em;

        [SetUp]
        public void SetUp()
        {
            _world = new World("StorageTest");
            _em    = _world.EntityManager;
            var sim = _world.CreateSystemManaged<SimulationSystemGroup>();
            sim.AddSystemToUpdateList(_world.CreateSystemManaged<StorageSystem>());
            sim.AddSystemToUpdateList(_world.CreateSystem<ConveyorSystem>());
            sim.SortSystems();
        }

        [TearDown]
        public void TearDown()
        {
            if (_world.IsCreated) _world.Dispose();
        }

        void Tick(int n = 1)
        {
            for (int i = 0; i < n; i++)
            {
                _world.SetTime(new TimeData(0, 0.1f));
                _world.Update();
            }
        }

        /// <summary>A 2x2 Storage at (0,0): Loop in (0,0) from the west, Loop out (0,1) to the west, Overflow (1,1) east.</summary>
        Entity CreateStorage(params (int item, int count)[] targets)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new GridPosition { Cell = new int2(0, 0) });
            _em.AddComponentData(e, new BuildingFootprint { Width = 2, Height = 2 });
            _em.AddComponentData(e, new BuildingInventoryConfig { InputCapacity = 20, OutputCapacity = 10 });
            _em.AddComponent<StorageTag>(e);
            _em.AddComponentData(e, new StorageStatus());
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddBuffer<StorageStock>(e);
            _em.AddBuffer<StorageOverflowSlot>(e);
            _em.AddBuffer<StorageLoopCount>(e);
            _em.AddBuffer<FilterSeenItem>(e);
            _em.AddBuffer<StorageTarget>(e);
            var ports = _em.AddBuffer<PlacedPortData>(e);
            ports.Add(new PlacedPortData { PortType = (int)PortType.Input,  CellX = 0, CellY = 0, Facing = East });
            ports.Add(new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 1, Facing = West });
            ports.Add(new PlacedPortData { PortType = (int)PortType.Output, CellX = 1, CellY = 1, Facing = East });
            StorageSystem.WriteTargets(_em.GetBuffer<StorageTarget>(e), new List<(int, int)>(targets));
            return e;
        }

        Entity Segment(int2 cell, int entry, int exit, bool head)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new ConveyorSegmentData
            {
                Cell = cell, EntryDir = entry, ExitDir = exit, TransportTime = 1f, IsChainHead = head,
                NextSegment = Entity.Null, PrevSegment = Entity.Null
            });
            _em.AddBuffer<ConveyorItem>(e);
            return e;
        }

        /// <summary>The loop belt: (-1,1) heading south, then (-1,0) heading east into Loop in.</summary>
        (Entity head, Entity tail) LoopBelt()
        {
            var head = Segment(new int2(-1, 1), South, South, head: true);
            var tail = Segment(new int2(-1, 0), South, East, head: false);
            var h = _em.GetComponentData<ConveyorSegmentData>(head); h.NextSegment = tail; _em.SetComponentData(head, h);
            var t = _em.GetComponentData<ConveyorSegmentData>(tail); t.PrevSegment = head; _em.SetComponentData(tail, t);
            return (head, tail);
        }

        int OnBelt(params Entity[] segs)
        {
            int n = 0;
            foreach (var s in segs) n += _em.GetBuffer<ConveyorItem>(s).Length;
            return n;
        }

        int InLoop(Entity storage, Entity head, Entity tail) =>
            OnBelt(head, tail)
            + SlotBufferUtils.TotalInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage))
            + SlotBufferUtils.TotalInInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage));

        int Stock(Entity storage, int item)
        {
            var buf = _em.GetBuffer<StorageStock>(storage);
            for (int i = 0; i < buf.Length; i++) if (buf[i].ItemID == item) return buf[i].Quantity;
            return 0;
        }

        int Overflow(Entity storage)
        {
            var buf = _em.GetBuffer<StorageOverflowSlot>(storage);
            int n = 0;
            for (int i = 0; i < buf.Length; i++) n += buf[i].Quantity;
            return n;
        }

        [Test]
        public void Loop_FillsToItsCount_KeepsAReserve_OverflowsTheRest()
        {
            var storage = CreateStorage((ItemA, 2));
            var (head, tail) = LoopBelt();
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 6);

            Tick(40);

            Assert.AreEqual(1, _em.GetComponentData<StorageStatus>(storage).Closed, "Loop out leads back to Loop in");
            Assert.AreEqual(2, InLoop(storage, head, tail), "two go round");
            Assert.AreEqual(2, Stock(storage, ItemA), "two held in reserve");
            Assert.AreEqual(2, Overflow(storage), "the rest waits at Overflow (no belt there)");
        }

        [Test]
        public void Loop_LosesAnItem_ReserveRefillsIt()
        {
            var storage = CreateStorage((ItemA, 2));
            var (head, tail) = LoopBelt();
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 4);
            Tick(40);
            Assert.AreEqual(2, InLoop(storage, head, tail));
            Assert.AreEqual(2, Stock(storage, ItemA));

            // Something takes an item off the loop (a misrouted belt, a sink).
            var items = _em.GetBuffer<ConveyorItem>(OnBelt(head) > 0 ? head : tail);
            Assume.That(items.Length, Is.GreaterThan(0));
            items.RemoveAt(0);

            Tick(20);
            Assert.AreEqual(2, InLoop(storage, head, tail), "the loss was topped up");
            Assert.AreEqual(1, Stock(storage, ItemA), "from the reserve");
        }

        // ── Live: a stream loop (Chemistry, phase 2) ─────────────────────────

        /// <summary>The same loop as a stream: (-1,1) beside Loop out flows south to its mouth (-1,0) at Loop in.</summary>
        (Entity head, Entity tail) LoopStream()
        {
            var (head, tail) = LoopBelt();
            foreach (var s in new[] { head, tail })
                _em.AddComponentData(s, new StreamSegment { Flow = 10f, HasSource = 1 });
            var rules = _em.CreateEntity();
            _em.AddComponentData(rules, new ActiveWorldRules { StreamTransport = 1 });
            return (head, tail);
        }

        [Test]
        public void Stream_StorageAtTheMouth_ClosesTheLoop_OpenOverflowIsSold()
        {
            var storage = CreateStorage((ItemA, 2));
            var (head, tail) = LoopStream();
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 6);

            Tick(40);

            Assert.AreEqual(1, _em.GetComponentData<StorageStatus>(storage).Closed, "the stream's mouth is this Storage");
            Assert.AreEqual(2, InLoop(storage, head, tail), "Loop out drops beside the head, the mouth brings them back");
            Assert.AreEqual(2, Stock(storage, ItemA));
            Assert.AreEqual(0, Overflow(storage), "no stream at Overflow: sold at the surplus rate, never stuck");
        }

        [Test]
        public void Stream_ItemsInABankBuilding_CountAsInTheLoop()
        {
            var storage = CreateStorage((ItemA, 2));
            var (head, tail) = LoopStream();

            // A bank building beside the head, its input facing the stream, already holding one.
            var bank = _em.CreateEntity();
            _em.AddComponentData(bank, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(bank, new GridPosition { Cell = new int2(-2, 1) });
            _em.AddBuffer<BuildingInputSlot>(bank);
            _em.AddBuffer<BuildingOutputSlot>(bank);
            _em.AddBuffer<PlacedPortData>(bank).Add(new PlacedPortData
                { PortType = (int)PortType.Input, CellX = -2, CellY = 1, Facing = West });
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(bank), ItemA, 1);

            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 5);
            Tick(40);

            Assert.AreEqual(1, InLoop(storage, head, tail), "only one more is released: the bank holds the other");
            Assert.AreEqual(2, Stock(storage, ItemA));
            Assert.AreEqual(1, _em.GetComponentData<StorageStatus>(storage).Buildings, "the bank is on the loop");
        }

        // ── Live: Feed in (phase 3) ──────────────────────────────────────────

        [Test]
        public void FeedIn_FromAPassingStream_IgnoresItemsOffTheList()
        {
            var storage = CreateStorage((ItemA, 2));
            _em.AddBuffer<StorageFeedSlot>(storage);
            _em.AddBuffer<StorageRoom>(storage);
            var ports = _em.GetBuffer<PlacedPortData>(storage);
            ports.Insert(1, new PlacedPortData { PortType = (int)PortType.Input, CellX = 1, CellY = 0, Facing = North });

            var passing = Segment(new int2(1, -1), East, East, head: true);
            _em.AddComponentData(passing, new StreamSegment { Flow = 0f, HasSource = 0 });
            var items = _em.GetBuffer<ConveyorItem>(passing);
            for (int i = 0; i < 4; i++) items.Add(new ConveyorItem { ItemID = ItemB, Progress = 0.9f - i * 0.1f });
            var rules = _em.CreateEntity();
            _em.AddComponentData(rules, new ActiveWorldRules { StreamTransport = 1 });

            Tick(20);

            Assert.AreEqual(4, _em.GetBuffer<ConveyorItem>(passing).Length, "an unlisted item floats past Feed in");
            Assert.AreEqual(0, Stock(storage, ItemB));
        }

        [Test]
        public void FeedIn_FromAPassingStream_TakesOnlyWhatTheLoopAndReserveNeed()
        {
            var storage = CreateStorage((ItemA, 2));
            _em.AddBuffer<StorageFeedSlot>(storage);
            _em.AddBuffer<StorageRoom>(storage);
            // Feed in: the second input port, on the bottom-right cell, fed from below.
            var ports = _em.GetBuffer<PlacedPortData>(storage);
            ports.Insert(1, new PlacedPortData { PortType = (int)PortType.Input, CellX = 1, CellY = 0, Facing = North });

            // A dry stream tile below it (items stay put) carrying six.
            var passing = Segment(new int2(1, -1), East, East, head: true);
            _em.AddComponentData(passing, new StreamSegment { Flow = 0f, HasSource = 0 });
            var items = _em.GetBuffer<ConveyorItem>(passing);
            for (int i = 0; i < 6; i++) items.Add(new ConveyorItem { ItemID = ItemA, Progress = 0.9f - i * 0.1f });
            var rules = _em.CreateEntity();
            _em.AddComponentData(rules, new ActiveWorldRules { StreamTransport = 1 });

            Tick(20);

            Assert.AreEqual(2, _em.GetBuffer<ConveyorItem>(passing).Length, "two loop + two reserve taken, two float on");
            Assert.AreEqual(2, Stock(storage, ItemA), "the reserve");
            Assert.AreEqual(2, SlotBufferUtils.TotalInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage)),
                "the short loop's share waits at Loop out (no loop drawn)");
            Assert.AreEqual(0, _em.GetComponentData<StorageStatus>(storage).Closed, "Feed in never closes a loop");
        }

        // ── Live: cycles (phase 3) ───────────────────────────────────────────

        Entity Bank(int2 cell, int recipeId)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new GridPosition { Cell = cell });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = recipeId, CraftTime = 1f });
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddBuffer<PlacedPortData>(e).Add(new PlacedPortData
                { PortType = (int)PortType.Input, CellX = cell.x, CellY = cell.y, Facing = West });
            return e;
        }

        byte OnLoop(Entity e) => _em.GetComponentData<RecipeProcessData>(e).OnLoop;

        [Test]
        public void Cycle_OverItsList_PaysNothing()
        {
            Cycles.SetForTesting(new[]
            {
                new CycleDef { id = "w", steps = new[] { new CycleStep { recipeId = 901 }, new CycleStep { recipeId = 902 } } },
            });
            try
            {
                var storage = CreateStorage((ItemA, 1));
                LoopStream();
                var burn = Bank(new int2(-2, 1), 901);
                Bank(new int2(-2, 0), 902);
                // Something on the loop adds material: the bank holds five against a list of one.
                SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(burn), ItemA, 5);

                Tick(6);

                var st = _em.GetComponentData<StorageStatus>(storage);
                Assert.AreEqual(1, st.OverList);
                Assert.AreEqual(0, OnLoop(burn), "a fed loop is not a closed cycle");
            }
            finally { Cycles.SetForTesting(null); }
        }

        [Test]
        public void Cycle_CompleteOnAClosedLoop_FlagsItsSteps_AndAMissingStepUnflagsThem()
        {
            Cycles.SetForTesting(new[]
            {
                new CycleDef { id = "w", steps = new[] { new CycleStep { recipeId = 901 }, new CycleStep { recipeId = 902 } } },
            });
            try
            {
                var storage = CreateStorage((ItemA, 1));
                LoopStream();
                var burn  = Bank(new int2(-2, 1), 901);
                var split = Bank(new int2(-2, 0), 902);

                Tick(6);
                Assert.AreEqual(1, _em.GetComponentData<StorageStatus>(storage).Cycle, "the loop runs cycle 0 (+1)");
                Assert.AreEqual(1, OnLoop(burn));
                Assert.AreEqual(1, OnLoop(split));

                var rp = _em.GetComponentData<RecipeProcessData>(split);
                rp.RecipeID = 903;
                _em.SetComponentData(split, rp);
                Tick(6);

                var st = _em.GetComponentData<StorageStatus>(storage);
                Assert.AreEqual(0, st.Cycle, "a step is missing");
                Assert.AreEqual(1, st.NearCycle, "but it is the nearest cycle");
                Assert.AreEqual(0, OnLoop(burn), "no complete cycle: no loop pay");
                Assert.AreEqual(0, OnLoop(split));
            }
            finally { Cycles.SetForTesting(null); }
        }

        [Test]
        public void NoLoopList_EverythingOverflows_OverflowFeedsItsBelt()
        {
            var storage = CreateStorage();
            var overflowBelt = Segment(new int2(2, 1), East, East, head: true);
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemB, 1);

            Tick(3);

            Assert.AreEqual(1, OnBelt(overflowBelt) + Overflow(storage), "nothing is lost");
            Assert.AreEqual(1, OnBelt(overflowBelt), "Overflow handed it to the belt in front of it");
            Assert.AreEqual(0, SlotBufferUtils.TotalInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage)), "Loop out gets nothing");
        }
    }
}
