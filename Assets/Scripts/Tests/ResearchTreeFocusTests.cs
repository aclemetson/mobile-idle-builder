using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;
using State = MobileIdleBuilder.ResearchTreeView.NodeState;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// #811: the research tree centres on the same node on every open and tab switch (ResearchTreeView.PickFocus),
    /// it centres using the new tab's layout, and a swipe keeps gliding (PanGlide).
    /// </summary>
    [TestFixture]
    public class ResearchTreeFocusTests
    {
        readonly List<Object> _made = new();

        [TearDown]
        public void Clean()
        {
            foreach (var o in _made) Object.DestroyImmediate(o);
            _made.Clear();
        }

        ResearchSO R(string id, string block, long cost, params ResearchSO[] prereqs)
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            r.id = id; r.displayName = id; r.block = block; r.costBaseCurrency = cost; r.prerequisites = prereqs;
            _made.Add(r);
            return r;
        }

        static readonly ResearchBlock[] Blocks =
        {
            new() { id = "late",  displayName = "Late",  order = 2 },
            new() { id = "early", displayName = "Early", order = 1 },
        };

        static System.Func<ResearchSO, State> States(Dictionary<string, State> map) =>
            r => map.TryGetValue(r.id, out var s) ? s : State.Locked;

        // ── Focus target ─────────────────────────────────────────────────────

        [Test]
        public void TutorialTarget_WinsOverEverything()
        {
            var a = R("a", "early", 10); var b = R("b", "late", 500);
            var pick = ResearchTreeView.PickFocus(new[] { a, b }, Blocks,
                States(new() { ["a"] = State.Available, ["b"] = State.Locked }), "b");
            Assert.AreEqual("b", pick.id);
        }

        [Test]
        public void LowestAvailable_EarliestBlock_ThenLeftmostColumn_ThenCost()
        {
            var root = R("root", "early", 1);
            var deep = R("deep", "early", 5, root);         // column 1 of the early block, cheap
            var wide = R("wide", "early", 50);              // column 0, dearer
            var late = R("late1", "late", 2);               // later block, cheapest of all
            var states = States(new() { ["root"] = State.Done, ["deep"] = State.Available, ["wide"] = State.Available, ["late1"] = State.Available });

            var pick = ResearchTreeView.PickFocus(new[] { late, deep, wide, root }, Blocks, states, null);
            Assert.AreEqual("wide", pick.id, "earliest block first, then the leftmost column beats a cheaper node further right");
        }

        [Test]
        public void SameColumn_CheaperWins_ThenId()
        {
            var x = R("x", "early", 30); var y = R("y", "early", 20); var z = R("z", "early", 20);
            var states = States(new() { ["x"] = State.Available, ["y"] = State.Available, ["z"] = State.Available });
            Assert.AreEqual("y", ResearchTreeView.PickFocus(new[] { x, z, y }, Blocks, states, null).id);
        }

        [Test]
        public void AvailableBeatsInProgress_InProgressBeatsDone()
        {
            var a = R("a", "early", 1); var b = R("b", "early", 2); var c = R("c", "late", 3);
            Assert.AreEqual("c", ResearchTreeView.PickFocus(new[] { a, b, c }, Blocks,
                States(new() { ["a"] = State.Done, ["b"] = State.Active, ["c"] = State.Available }), null).id);
            Assert.AreEqual("b", ResearchTreeView.PickFocus(new[] { a, b, c }, Blocks,
                States(new() { ["a"] = State.Done, ["b"] = State.Active }), null).id);
        }

        [Test]
        public void NothingAvailable_FurthestDone_ElseFirstNode()
        {
            var a = R("a", "early", 1); var b = R("b", "early", 2, a); var c = R("c", "late", 3, b);
            Assert.AreEqual("b", ResearchTreeView.PickFocus(new[] { a, b, c }, Blocks,
                States(new() { ["a"] = State.Done, ["b"] = State.Done }), null).id, "furthest researched");
            Assert.AreEqual("a", ResearchTreeView.PickFocus(new[] { c, b, a }, Blocks, States(new()), null).id, "all locked: first node");
            Assert.IsNull(ResearchTreeView.PickFocus(new ResearchSO[0], Blocks, States(new()), null));
        }

        // ── Centring uses the new layout (the ordering bug) ──────────────────

        [Test]
        public void Rebuild_WithFocus_CentresOnTheNewTabsLayout()
        {
            var tree = new ResearchTreeView();
            var tabA = new[] { R("a1", "early", 1) };
            var b1 = R("b1", "early", 1); var b2 = R("b2", "early", 2, b1); var b3 = R("b3", "early", 3, b2);
            var tabB = new[] { b1, b2, b3 };

            tree.Rebuild(tabA, Blocks, _ => State.Available, _ => "", null);
            Assert.IsFalse(tree.TryCenterOffset("b3", new Vector2(800, 600), out _), "tab A has no b3");

            tree.Rebuild(tabB, Blocks, _ => State.Available, _ => "", "b3", focusId: "b3");
            Assert.AreEqual("b3", tree.PendingFocusId, "no layout yet: centres on b3 once the viewport has a size");
            Assert.IsTrue(tree.TryCenterOffset("b3", new Vector2(300, 200), out var off));
            Assert.IsTrue(tree.TryCenterOffset("b1", new Vector2(300, 200), out var offFirst));
            Assert.Less(off.x, offFirst.x, "b3 sits two columns right of b1, so centring it pans further left (a phone-narrow view, wider than the tree would pin it)");
        }

        // ── Glide maths ──────────────────────────────────────────────────────

        [Test]
        public void Velocity_IsAveragedOverTheRecentSamples()
        {
            var g = new PanGlide();
            g.ClearSamples();
            for (int i = 0; i <= 5; i++) g.AddSample(new Vector2(i * 10f, 0), 1.0 + i * 0.02);   // 500 px/s
            Assert.IsTrue(g.Release(1.1));
            Assert.AreEqual(500f, g.Velocity.x, 1f);
            Assert.AreEqual(0f, g.Velocity.y, 1e-3);
        }

        [Test]
        public void Velocity_IgnoresOldSamples_AndAPauseBeforeRelease()
        {
            var g = new PanGlide();
            g.AddSample(new Vector2(0, 0), 0.0);            // long before: outside the window
            g.AddSample(new Vector2(1000, 0), 0.95);
            g.AddSample(new Vector2(1010, 0), 0.97);
            g.AddSample(new Vector2(1020, 0), 0.99);
            Assert.IsTrue(g.Release(1.0));
            Assert.AreEqual(500f, g.Velocity.x, 1f, "only the last 100 ms count");

            g.ClearSamples();
            g.AddSample(new Vector2(0, 0), 2.0);
            g.AddSample(new Vector2(50, 0), 2.02);
            Assert.IsFalse(g.Release(2.5), "the finger held still before lifting: no glide");
        }

        [Test]
        public void SlowRelease_DoesNotGlide()
        {
            var g = new PanGlide();
            g.AddSample(Vector2.zero, 1.0);
            g.AddSample(new Vector2(0.5f, 0), 1.02);         // 25 px/s
            Assert.IsFalse(g.Release(1.03));
        }

        [Test]
        public void Glide_SlowsDown_AndStops()
        {
            var offset = Vector2.zero;
            var v = new Vector2(1000, 0);
            float travelled = 0, lastSpeed = v.magnitude;
            int frames = 0;
            while (v != Vector2.zero && frames < 2000)
            {
                var (o, nv) = PanGlide.Advance(offset, v, 1f / 60f);
                travelled += (o - offset).x;
                offset = o;
                Assert.LessOrEqual(nv.magnitude, lastSpeed);
                lastSpeed = nv.magnitude;
                v = nv;
                frames++;
            }
            Assert.Less(frames, 2000, "the glide ends");
            // Distance of v·rate^t integrated to the stop: v0 (1 - stop/v0) / -ln(rate) ≈ 495 px.
            Assert.AreEqual(495f, travelled, 15f);
        }

        [Test]
        public void HittingTheClamp_ZeroesThatAxisOnly()
        {
            var v = PanGlide.ZeroClampedAxes(new Vector2(300, -200), wanted: new Vector2(50, 10), clamped: new Vector2(8, 10));
            Assert.AreEqual(0f, v.x);
            Assert.AreEqual(-200f, v.y);
        }

        [Test]
        public void EaseOut_StartsFast_EndsAtOne()
        {
            Assert.AreEqual(0f, PanGlide.EaseOut(0f));
            Assert.AreEqual(1f, PanGlide.EaseOut(1f));
            Assert.Greater(PanGlide.EaseOut(0.5f), 0.5f);
            Assert.AreEqual(1f, PanGlide.EaseOut(2f));
        }
    }
}
