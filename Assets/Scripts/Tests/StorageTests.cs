using System.Collections.Generic;
using NUnit.Framework;
using Unity.Core;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Storage building (Chemistry cycles, docs/agents/tasks/feature-chem-cycles.md; 2026-11-29 redesign): a 1x1
    /// building on a stream with one input, Loop out at 90 degrees and Overflow straight on. It keeps a set number of
    /// each element (or item) going round the loop that leaves Loop out and joins the stream again above it.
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
        public void ChemFormula_MultipliesGroups_RejectsBrokenOnes()
        {
            var slaked = ChemFormula.Atoms("Ca(OH)₂");
            Assert.AreEqual(1, slaked["Ca"]);
            Assert.AreEqual(2, slaked["O"]);
            Assert.AreEqual(2, slaked["H"]);

            var bone = ChemFormula.Atoms("Ca₃(PO₄)₂");
            Assert.AreEqual(3, bone["Ca"]);
            Assert.AreEqual(2, bone["P"]);
            Assert.AreEqual(8, bone["O"]);

            var nested = ChemFormula.Atoms("K4[Fe(CN)6]");
            Assert.AreEqual(4, nested["K"]);
            Assert.AreEqual(1, nested["Fe"]);
            Assert.AreEqual(6, nested["C"]);
            Assert.AreEqual(6, nested["N"]);

            Assert.IsNull(ChemFormula.Atoms("Ca(OH"), "unclosed group");
            Assert.IsNull(ChemFormula.Atoms("CaOH)2"), "stray close");
            Assert.IsNull(ChemFormula.Atoms("Ca()2"), "empty group");
            Assert.IsNull(ChemFormula.Atoms("e⁻"), "a charge mark is not a formula");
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

        [Test]
        public void ElementKeys_AreMinusTheAtomicNumber_SoSavesStayValid()
        {
            Assert.AreEqual(-1, StorageRules.ElementKey("H"));
            Assert.AreEqual(-6, StorageRules.ElementKey("C"));
            Assert.AreEqual(-8, StorageRules.ElementKey("O"));
            Assert.AreEqual("O", StorageRules.ElementSymbol(-8));
            Assert.IsNull(StorageRules.ElementSymbol(501), "an item key is not an element");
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
        static IReadOnlyList<(int, int)> ChemKeys(int id) => id < 0 ? new[] { (id, 1) } : Chem[id];
        static readonly int H = StorageRules.ElementKey("H"), C = StorageRules.ElementKey("C"), O = StorageRules.ElementKey("O");

        [Test]
        public void Setting_IsElements_ItemRowsBecomeTheirAtoms()
        {
            // A cycle's loop target (or a save from before the redesign) lists items: they become atoms.
            var rows = StorageRules.Normalize(new List<(int, int)> { (CH4, 1), (O2, 2) }, ChemKeys);
            CollectionAssert.AreEqual(new List<(int, int)> { (H, 4), (C, 1), (O, 4) }, rows, "H, C, O by atomic number");
            // Element rows stay as they are.
            CollectionAssert.AreEqual(new List<(int, int)> { (H, 10), (O, 5) },
                StorageRules.Normalize(new List<(int, int)> { (O, 5), (H, 10) }, ChemKeys));
        }

        [Test]
        public void Joins_OnlyWhenTheLoopIsShortOfEveryElementTheItemCarries()
        {
            var budget = new Dictionary<int, int> { [H] = 10, [O] = 5 };
            var held   = new Dictionary<int, int> { [H] = 8, [O] = 5 };
            Assert.IsTrue(StorageRules.Joins(budget, held, ChemKeys(H2)), "short of hydrogen: H2 joins");
            Assert.IsFalse(StorageRules.Joins(budget, held, ChemKeys(H2O)), "oxygen is full: water carries on");
            Assert.IsFalse(StorageRules.Joins(budget, held, ChemKeys(CH4)), "carbon is not in a water loop");
            Assert.IsFalse(StorageRules.Joins(new Dictionary<int, int>(), held, ChemKeys(H2)), "no setting: nothing joins");

            // A loop on its setting is short of whatever just came back, so it goes round again.
            var onSetting = new Dictionary<int, int> { [H] = 8, [O] = 4 };   // a water is out at the Storage
            Assert.IsTrue(StorageRules.Joins(budget, onSetting, ChemKeys(H2O)));
        }

        [Test]
        public void OverList_AllowsOneItemsWorthLessOne_ThenFlagsASource()
        {
            var budget = new Dictionary<int, int> { [H] = 10, [O] = 5 };
            var slack  = new Dictionary<int, int>();
            StorageRules.NoteSlack(slack, ChemKeys(H2O));   // H 1, O 0
            Assert.IsFalse(StorageRules.OverList(budget, slack, new Dictionary<int, int> { [H] = 11, [O] = 5 }));
            Assert.IsTrue(StorageRules.OverList(budget, slack, new Dictionary<int, int> { [H] = 12, [O] = 5 }));
            Assert.IsTrue(StorageRules.OverList(budget, slack, new Dictionary<int, int> { [H] = 10, [O] = 5, [C] = 1 }),
                "an element the setting does not name");
        }

        [Test]
        public void SetCount_CapsRowsAndCounts_ZeroRemoves_SaveRoundTrips()
        {
            var t = new List<(int, int)>();
            for (int i = 0; i < StorageRules.MaxTargets; i++) Assert.IsTrue(StorageRules.SetCount(t, -(1 + i), 1));
            Assert.IsFalse(StorageRules.SetCount(t, -20, 1), "no fifth row");
            Assert.IsTrue(StorageRules.SetCount(t, -1, 500));
            Assert.AreEqual(StorageRules.MaxCount, StorageRules.CountOf(t, -1));
            Assert.IsTrue(StorageRules.SetCount(t, -2, 0));
            Assert.AreEqual(0, StorageRules.CountOf(t, -2));

            CollectionAssert.AreEqual(t, StorageRules.Parse(StorageRules.Flatten(t)));
            Assert.IsNull(StorageRules.Flatten(new List<(int, int)>()));
            Assert.IsEmpty(StorageRules.Parse(null));
        }

        // ── Live: StorageSystem + ConveyorSystem ─────────────────────────────
        //
        // The Storage is at (0,0). The stream above it runs east along row 0 and ends at its input: (-2,0) -> (-1,0).
        // Loop out faces south: the loop runs (0,-1) west to (-1,-1), then north onto (-1,0), joining the stream above
        // the Storage. Overflow faces east, onto (1,0).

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
            TestSystemOrder.Apply(sim, typeof(StorageSystem), typeof(ConveyorSystem));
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

        Entity CreateStorage(params (int key, int count)[] targets)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new GridPosition { Cell = new int2(0, 0) });
            _em.AddComponentData(e, new BuildingInventoryConfig { InputCapacity = 20, OutputCapacity = 10 });
            _em.AddComponent<StorageTag>(e);
            _em.AddComponentData(e, new StorageStatus());
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddBuffer<StorageOverflowSlot>(e);
            _em.AddBuffer<StorageLoopCount>(e);
            _em.AddBuffer<StorageLoopRecipe>(e);
            _em.AddBuffer<FilterSeenItem>(e);
            _em.AddBuffer<StorageTarget>(e);
            var ports = _em.AddBuffer<PlacedPortData>(e);
            ports.Add(new PlacedPortData { PortType = (int)PortType.Input,  CellX = 0, CellY = 0, Facing = East });
            ports.Add(new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 0, Facing = South });
            ports.Add(new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 0, Facing = East });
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

        void Link(Entity from, Entity to)
        {
            var a = _em.GetComponentData<ConveyorSegmentData>(from); a.NextSegment = to; _em.SetComponentData(from, a);
            var b = _em.GetComponentData<ConveyorSegmentData>(to);
            if (b.PrevSegment == Entity.Null) { b.PrevSegment = from; _em.SetComponentData(to, b); }
        }

        struct Layout { public Entity Above, Tail, LoopHead, LoopCorner; public Entity[] Loop => new[] { LoopHead, LoopCorner, Tail }; }

        /// <summary>The stream above the Storage and its loop (see the layout note). Streams when <paramref name="stream"/>.</summary>
        Layout Build(bool stream, bool loop = true, bool above = true)
        {
            var l = new Layout();
            l.Tail = Segment(new int2(-1, 0), East, East, head: !above && !loop);
            if (above)
            {
                l.Above = Segment(new int2(-2, 0), East, East, head: true);
                Link(l.Above, l.Tail);
            }
            if (loop)
            {
                l.LoopHead   = Segment(new int2(0, -1), South, West, head: true);
                l.LoopCorner = Segment(new int2(-1, -1), West, North, head: false);
                Link(l.LoopHead, l.LoopCorner);
                Link(l.LoopCorner, l.Tail);
            }
            if (stream)
            {
                foreach (var s in new[] { l.Above, l.Tail, l.LoopHead, l.LoopCorner })
                    if (s != Entity.Null) _em.AddComponentData(s, new StreamSegment { Flow = 10f, HasSource = 1 });
                _em.AddComponentData(_em.CreateEntity(), new ActiveWorldRules { StreamTransport = 1 });
            }
            return l;
        }

        int OnBelt(params Entity[] segs)
        {
            int n = 0;
            foreach (var s in segs) if (s != Entity.Null) n += _em.GetBuffer<ConveyorItem>(s).Length;
            return n;
        }

        /// <summary>Everything going round: the loop's tiles, Loop out's queue and what is at the Storage's input.</summary>
        int Circulating(Entity storage, Layout l) =>
            OnBelt(l.Loop)
            + SlotBufferUtils.TotalInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage))
            + SlotBufferUtils.TotalInInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage));

        int Overflow(Entity storage)
        {
            var buf = _em.GetBuffer<StorageOverflowSlot>(storage);
            int n = 0;
            for (int i = 0; i < buf.Length; i++) n += buf[i].Quantity;
            return n;
        }

        StorageStatus Status(Entity storage) => _em.GetComponentData<StorageStatus>(storage);

        [Test]
        public void Belt_LoopKeepsItsCount_TheRestWaitsAtOverflow()
        {
            var storage = CreateStorage((ItemA, 2));
            var l = Build(stream: false);
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 6);

            Tick(60);

            Assert.AreEqual(1, Status(storage).Closed, "the loop comes back onto the belt above the Storage");
            Assert.AreEqual(2, Circulating(storage, l), "two go round and round");
            Assert.AreEqual(4, Overflow(storage), "the rest waits at Overflow (no belt there)");
        }

        [Test]
        public void Stream_LoopKeepsItsCount_OpenOverflowIsSold()
        {
            var storage = CreateStorage((ItemA, 2));
            var l = Build(stream: true);
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 6);

            Tick(60);

            Assert.AreEqual(1, Status(storage).Closed);
            Assert.AreEqual(2, Circulating(storage, l), "Loop out feeds the loop's head, the stream brings them back");
            Assert.AreEqual(0, Overflow(storage), "no stream at Overflow: sold at the surplus rate, never stuck");
        }

        [Test]
        public void Stream_FreshMaterialFromAbove_TopsUpTheLoop_OnlyAsFarAsItsSetting()
        {
            var storage = CreateStorage((ItemA, 3));
            var l = Build(stream: true);
            var items = _em.GetBuffer<ConveyorItem>(l.Above);
            for (int i = 0; i < 4; i++) items.Add(new ConveyorItem { ItemID = ItemA, Progress = 0.9f - i * 0.2f });
            var overflowHead = Segment(new int2(1, 0), East, East, head: true);
            // Dry, so what Overflow hands it stays there to be counted (a wet mouth would sell it).
            _em.AddComponentData(overflowHead, new StreamSegment { Flow = 0f, HasSource = 0 });

            Tick(80);

            // The Storage counts the loop's own channel; an item on the shared tile below the join is not counted, so
            // a fresh one arriving just then may join as well: the loop can run over by what that tile holds.
            int going = Circulating(storage, l), straightOn = OnBelt(overflowHead) + Overflow(storage);
            Assert.AreEqual(4, going + straightOn, "nothing is lost");
            Assert.That(going, Is.InRange(3, 4), "three join the loop (four if one arrived while another was on the shared tile)");
            Assert.LessOrEqual(_em.GetBuffer<StorageLoopCount>(storage)[0].Have, 3, "the loop's own channel never holds more than its setting");
        }

        [Test]
        public void Stream_ItemsInABankBuildingOnTheLoop_CountAsInTheLoop()
        {
            var storage = CreateStorage((ItemA, 2));
            var l = Build(stream: true);
            // A bank building below the loop's corner, its input facing it, already holding one.
            var bank = _em.CreateEntity();
            _em.AddComponentData(bank, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(bank, new GridPosition { Cell = new int2(-1, -2) });
            _em.AddBuffer<BuildingInputSlot>(bank);
            _em.AddBuffer<BuildingOutputSlot>(bank);
            _em.AddBuffer<PlacedPortData>(bank).Add(new PlacedPortData
                { PortType = (int)PortType.Input, CellX = -1, CellY = -2, Facing = South });
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(bank), ItemA, 1);

            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA, 5);
            Tick(60);

            Assert.AreEqual(1, Circulating(storage, l), "only one more joins: the bank holds the other");
            Assert.AreEqual(1, Status(storage).Buildings, "the bank is on the loop");
        }

        [Test]
        public void NoLoopChannel_SaysSo_AndAChannelThatEndsElsewhere_IsNotClosed()
        {
            var storage = CreateStorage((ItemA, 2));
            Build(stream: true, loop: false);
            Tick(2);
            Assert.AreEqual(0, Status(storage).Closed);
            Assert.AreEqual((byte)StorageRules.Break.NoChannel, Status(storage).Broken);

            // A channel from Loop out that runs off on its own and never comes back.
            var head = Segment(new int2(0, -1), South, South, head: true);
            _em.AddComponentData(head, new StreamSegment { Flow = 10f, HasSource = 1 });
            Tick(2);
            Assert.AreEqual(0, Status(storage).Closed);
            Assert.AreEqual((byte)StorageRules.Break.EndsElsewhere, Status(storage).Broken);
        }

        [Test]
        public void NoSetting_EverythingOverflows_OverflowFeedsItsBelt()
        {
            var storage = CreateStorage();
            var overflowBelt = Segment(new int2(1, 0), East, East, head: true);
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemB, 1);

            Tick(3);

            Assert.AreEqual(1, OnBelt(overflowBelt), "Overflow handed it to the belt in front of it");
            Assert.AreEqual(0, SlotBufferUtils.TotalInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage)), "Loop out gets nothing");
        }

        // ── Live: streams never stall at a Storage (#830) ────────────────────

        [Test]
        public void Census_FindsWhereTheLoopJoinsTheStream()
        {
            var storage = CreateStorage((ItemA, 2));
            var l = Build(stream: true);
            Tick(1);
            Assert.AreEqual(l.Tail, Status(storage).LoopJoin, "the loop rejoins on the tile above the Storage");
            Assert.AreEqual(l.LoopCorner, Status(storage).LoopFeeder, "its last tile hands into the join");
        }

        [Test]
        public void TheLoopHasRightOfWayAtItsJoin()
        {
            var storage = CreateStorage((ItemB, 2));
            var l = Build(stream: true);
            Tick(1);   // census: the join is known
            // Both sides ready at the join, and the turn order would pick the stream above (west) first.
            _em.GetBuffer<ConveyorItem>(l.Tail).Clear();
            _em.GetBuffer<ConveyorItem>(l.Above).Add(new ConveyorItem { ItemID = ItemA, Progress = 1f });
            _em.GetBuffer<ConveyorItem>(l.LoopCorner).Add(new ConveyorItem { ItemID = ItemB, Progress = 1f });
            var tail = _em.GetComponentData<ConveyorSegmentData>(l.Tail);
            tail.MergeCursor = West;
            _em.SetComponentData(l.Tail, tail);

            Tick(1);

            var joined = _em.GetBuffer<ConveyorItem>(l.Tail);
            Assert.AreEqual(1, joined.Length);
            Assert.AreEqual(ItemB, joined[0].ItemID, "the loop's item goes first");
            Assert.AreEqual(1, OnBelt(l.Above), "the stream waits for the gap behind it");
        }

        [Test]
        public void ABigStack_TheLoopsShortfallJoins_TheRestLeavesByOverflow()
        {
            var storage = CreateStorage((ItemA, 2));
            var cfg = _em.GetComponentData<BuildingInventoryConfig>(storage);
            cfg.InputCapacity = 3;   // smaller than the stack: it used to be sold at the mouth, loop and all
            _em.SetComponentData(storage, cfg);
            var l = Build(stream: true, above: false);
            _em.GetBuffer<ConveyorItem>(l.Tail).Add(new ConveyorItem { ItemID = ItemA, Progress = 0.95f, Stack = 5 });

            Tick(60);

            Assert.AreEqual(2, Circulating(storage, l), "two of the five join the loop");
            Assert.AreEqual(3, Status(storage).Overflowed, "the other three leave by Overflow");
        }

        [Test]
        public void AFullOverflow_SpillsAtTheSurplusRate_TheInputNeverWaits()
        {
            var storage = CreateStorage();   // no setting: everything leaves by Overflow
            Build(stream: true, loop: false);
            var overflowHead = Segment(new int2(1, 0), East, East, head: true);
            _em.AddComponentData(overflowHead, new StreamSegment { Flow = 0f, HasSource = 0 });   // dry: backs up
            SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemB, 30);

            Tick(5);

            Assert.AreEqual(0, SlotBufferUtils.TotalInInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage)),
                "nothing waits at the input");
            Assert.LessOrEqual(Overflow(storage), 10, "Overflow's queue stays within its capacity");
            Assert.AreEqual(30, Status(storage).Overflowed, "all thirty left: queued, on the channel or spilled");
        }

        // ── Live: cycles ─────────────────────────────────────────────────────

        Entity Bank(int2 cell, int facing, int recipeId)
        {
            var e = _em.CreateEntity();
            _em.AddComponentData(e, new BuildingData { IsActive = true, ProductionSpeed = 1f });
            _em.AddComponentData(e, new GridPosition { Cell = cell });
            _em.AddComponentData(e, new RecipeProcessData { RecipeID = recipeId, CraftTime = 1f });
            _em.AddBuffer<BuildingInputSlot>(e);
            _em.AddBuffer<BuildingOutputSlot>(e);
            _em.AddBuffer<PlacedPortData>(e).Add(new PlacedPortData
                { PortType = (int)PortType.Input, CellX = cell.x, CellY = cell.y, Facing = facing });
            return e;
        }

        byte OnLoop(Entity e) => _em.GetComponentData<RecipeProcessData>(e).OnLoop;

        static void TwoStepCycle() => Cycles.SetForTesting(new[]
        {
            new CycleDef { id = "w", steps = new[] { new CycleStep { recipeId = 901 }, new CycleStep { recipeId = 902 } } },
        });

        [Test]
        public void Cycle_OverItsSetting_PaysNothing()
        {
            TwoStepCycle();
            try
            {
                var storage = CreateStorage((ItemA, 1));
                Build(stream: true);
                var burn = Bank(new int2(0, -2), South, 901);   // below the loop's head
                Bank(new int2(-1, -2), South, 902);             // below its corner
                // Something on the loop adds material: the bank holds five against a setting of one.
                SlotBufferUtils.AddToInputBuffer(_em.GetBuffer<BuildingInputSlot>(burn), ItemA, 5);

                Tick(6);

                Assert.AreEqual(1, Status(storage).OverList);
                Assert.AreEqual(0, OnLoop(burn), "a fed loop is not a closed cycle");
            }
            finally { Cycles.SetForTesting(null); }
        }

        [Test]
        public void Cycle_CompleteOnAClosedLoop_FlagsItsSteps_AndAMissingStepUnflagsThem()
        {
            TwoStepCycle();
            try
            {
                var storage = CreateStorage((ItemA, 1));
                Build(stream: true);
                var burn  = Bank(new int2(0, -2), South, 901);
                var split = Bank(new int2(-1, -2), South, 902);

                Tick(6);
                Assert.AreEqual(1, Status(storage).Cycle, "the loop runs cycle 0 (+1)");
                Assert.AreEqual(1, OnLoop(burn));
                Assert.AreEqual(1, OnLoop(split));

                var rp = _em.GetComponentData<RecipeProcessData>(split);
                rp.RecipeID = 903;
                _em.SetComponentData(split, rp);
                Tick(6);

                var st = Status(storage);
                Assert.AreEqual(0, st.Cycle, "a step is missing");
                Assert.AreEqual(1, st.NearCycle, "but it is the nearest cycle");
                Assert.AreEqual(0, OnLoop(burn), "no complete cycle: no loop pay");
                Assert.AreEqual(0, OnLoop(split));
            }
            finally { Cycles.SetForTesting(null); }
        }

        [Test]
        public void Cycle_ABankOnlyOnTheStreamAboveTheJoin_IsNotOnTheLoop()
        {
            TwoStepCycle();
            try
            {
                var storage = CreateStorage((ItemA, 1));
                Build(stream: true);
                Bank(new int2(0, -2), South, 901);
                var above = Bank(new int2(-2, -1), North, 902);   // beside the stream above the Storage, not the loop

                Tick(6);
                Assert.AreEqual(0, Status(storage).Cycle, "the second step is not on the loop's own channel");
                Assert.AreEqual(0, OnLoop(above));
            }
            finally { Cycles.SetForTesting(null); }
        }

        static RecipeSO Recipe(int recipeId, ItemSO input, ItemSO output)
        {
            var r = ScriptableObject.CreateInstance<RecipeSO>();
            r.recipeId   = recipeId;
            r.inputs     = new[] { new RecipeIngredient { item = input, quantity = 1 } };
            r.outputItem = output;
            return r;
        }

        static ItemSO Item(int itemId)
        {
            var i = ScriptableObject.CreateInstance<ItemSO>();
            i.itemId = itemId;
            return i;
        }

        [Test]
        public void Cycle_ALoopRunningACycle_TakesOnlyThatCyclesItems()
        {
            // The list names A and B, but the cycle on the loop only makes and uses A: a stray B (graphite from a field
            // upstream, say) must not take B's place in the loop.
            var a = Item(ItemA);
            Cycles.SetForTesting(new[]
            {
                new CycleDef { id = "w", steps = new[] { new CycleStep { recipeId = 901 }, new CycleStep { recipeId = 902 } } },
            }, new[] { Recipe(901, a, a), Recipe(902, a, a) });
            try
            {
                var storage = CreateStorage((ItemA, 2), (ItemB, 2));
                var l = Build(stream: true);
                Bank(new int2(0, -2), South, 901);
                Bank(new int2(-1, -2), South, 902);
                Tick(2);
                Assert.AreEqual(1, Status(storage).Cycle, "the loop runs the cycle");

                var input = _em.GetBuffer<BuildingInputSlot>(storage);
                SlotBufferUtils.AddToInputBuffer(input, ItemB, 2);
                SlotBufferUtils.AddToInputBuffer(input, ItemA, 2);
                Tick(40);

                int b = 0, aOn = 0;
                foreach (var s in l.Loop)
                    foreach (var it in _em.GetBuffer<ConveyorItem>(s))
                    {
                        if (it.ItemID == ItemB) b++;
                        if (it.ItemID == ItemA) aOn++;
                    }
                b   += SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage), ItemB);
                aOn += SlotBufferUtils.CountInOutputBuffer(_em.GetBuffer<BuildingOutputSlot>(storage), ItemA)
                     + SlotBufferUtils.CountInInputBuffer(_em.GetBuffer<BuildingInputSlot>(storage), ItemA);
                Assert.AreEqual(0, b, "B is not the cycle's: it leaves by Overflow");
                Assert.AreEqual(2, aOn, "A, the cycle's own, still joins");
            }
            finally { Cycles.SetForTesting(null); }
        }

        [Test]
        public void Cycle_ItemsOf_ListsEveryStepsInputsOutputsAndByproducts_AndNullForNoCycle()
        {
            Cycles.SetForTesting(null);
            int methane = Cycles.IndexOf("methane_cycle");
            Assert.GreaterOrEqual(methane, 0, "the Methane Cycle exists");
            var items = Cycles.ItemsOf(methane);
            int Id(string id) => Resources.Load<ItemSO>("Items/" + id).itemId;
            foreach (var id in new[] { "methane", "oxygen_gas", "carbon_dioxide", "water", "hydrogen_gas" })
                Assert.IsTrue(items.Contains(Id(id)), id);
            Assert.IsFalse(items.Contains(Id("graphite")), "graphite carries carbon but is not the cycle's");
            Assert.IsNull(Cycles.ItemsOf(-1));
            Assert.IsTrue(StorageRules.CycleAdmits(null, Id("graphite")), "no cycle on the loop: elements decide");
        }

        // ── Live: water through a Storage (StreamFlowSystem) ─────────────────

        [Test]
        public void Flow_TheStoragePassesItsWaterOn_LoopFirst_TheRestStraightOn()
        {
            using var world = new World("StorageFlowTest");
            var em = world.EntityManager;
            var flow = world.CreateSystemManaged<StreamFlowSystem>();

            Entity Seg(int2 cell, int exitDir, bool head)
            {
                var e = em.CreateEntity();
                em.AddComponentData(e, new ConveyorSegmentData { Cell = cell, EntryDir = exitDir, ExitDir = exitDir, IsChainHead = head });
                em.AddComponentData(e, new StreamSegment());
                return e;
            }
            void Next(Entity a, Entity b) { var d = em.GetComponentData<ConveyorSegmentData>(a); d.NextSegment = b; em.SetComponentData(a, d); }
            Entity Building(int2 cell, params PlacedPortData[] ports)
            {
                var e = em.CreateEntity();
                em.AddComponentData(e, new BuildingData { IsActive = true });
                em.AddComponentData(e, new GridPosition { Cell = cell });
                var buf = em.AddBuffer<PlacedPortData>(e);
                foreach (var p in ports) buf.Add(p);
                return e;
            }

            // Spring at (-3,0) pours into (-2,0); the stream runs to (-1,0) at the Storage's input.
            var spring = Building(new int2(-3, 0), new PlacedPortData { PortType = (int)PortType.Output, CellX = -3, CellY = 0, Facing = East });
            em.AddComponentData(spring, new StreamSource { Flow = 10f });
            var above = Seg(new int2(-2, 0), East, head: true);
            var tail  = Seg(new int2(-1, 0), East, head: false);
            Next(above, tail);
            var storage = Building(new int2(0, 0),
                new PlacedPortData { PortType = (int)PortType.Input,  CellX = 0, CellY = 0, Facing = East },
                new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 0, Facing = South },
                new PlacedPortData { PortType = (int)PortType.Output, CellX = 0, CellY = 0, Facing = East });
            em.AddComponent<StorageTag>(storage);
            // The loop: (0,-1) -> (-1,-1) -> joins (-1,0). Overflow: (1,0).
            var loopHead   = Seg(new int2(0, -1), West, head: true);
            var loopCorner = Seg(new int2(-1, -1), North, head: false);
            Next(loopHead, loopCorner);
            Next(loopCorner, tail);
            var overflow = Seg(new int2(1, 0), East, head: true);
            // A building on the loop drawing 3 L/s.
            var bank = Building(new int2(-1, -2), new PlacedPortData { PortType = (int)PortType.Input, CellX = -1, CellY = -2, Facing = South });
            em.AddComponentData(bank, new StreamConsumer { Draw = 3f });
            em.AddComponentData(bank, new StreamStatus());

            flow.Update();

            Assert.AreEqual(1, em.GetComponentData<StreamSegment>(loopHead).HasSource, "the loop has water");
            Assert.AreEqual(1, em.GetComponentData<StreamSegment>(overflow).HasSource, "so does the stream straight on");
            Assert.AreEqual(7f, em.GetComponentData<StreamSegment>(overflow).Flow, 0.01f, "10 L/s less the loop's 3");
            Assert.AreEqual(1f, em.GetComponentData<StreamStatus>(bank).Ratio, 0.01f, "the loop's building runs in full");
            Assert.AreEqual(10f, em.GetComponentData<StreamSegment>(tail).Flow, 0.01f, "the loop's leftover is not counted twice");
        }
    }
}
