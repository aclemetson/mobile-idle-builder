using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Research tree picture tiles (p15): the default icon rule, every research's picture, the line levels and the
    /// tile itself (same size whatever the research, no text but the level).
    /// </summary>
    [TestFixture]
    public class ResearchIconTests
    {
        // Research that ends up with no sprite and draws its fallback glyph until the Blender icons land
        // (docs/agents/tasks/feature-research-tree-icons.md). Lines, by id prefix.
        static readonly string[] GlyphLines =
        {
            "transportation_", "overpasses", "belt_filters", "grid_expansion_", "preventive_maintenance_",
        };

        [Test]
        public void DefaultSource_PrefersTheLastRenderedItem()
        {
            var rendered = new HashSet<string> { "helium_4", "carbon" };
            var (kind, id) = ResearchIcons.DefaultSource(new[] { "helium_4", "beryllium_8", "carbon", "oxygen" }, rendered.Contains,
                                                         new[] { "fusion_reactor" }, _ => true);
            Assert.AreEqual(ResearchIcons.SourceKind.Item, kind);
            Assert.AreEqual("carbon", id);
        }

        [Test]
        public void DefaultSource_FallsBackToTheFirstBuildingWithAnIcon()
        {
            var icons = new HashSet<string> { "storage", "spring" };
            var (kind, id) = ResearchIcons.DefaultSource(new[] { "placeholder_item" }, _ => false,
                                                         new[] { "deuterium_extractor", "spring", "storage" }, icons.Contains);
            Assert.AreEqual(ResearchIcons.SourceKind.Building, kind);
            Assert.AreEqual("spring", id);
        }

        [Test]
        public void DefaultSource_NothingFits_IsNone()
        {
            var (kind, id) = ResearchIcons.DefaultSource(new string[0], _ => true, null, _ => true);
            Assert.AreEqual(ResearchIcons.SourceKind.None, kind);
            Assert.IsNull(id);
        }

        [TestCase("transportation_3", 3)]
        [TestCase("appraisal_10", 10)]
        [TestCase("surplus_containment_iii", 3)]
        [TestCase("surplus_containment", 1)]
        [TestCase("gas_compression", 0)]
        [TestCase("belt_filters", 0)]
        public void LineLevel_ReadsTheId(string id, int level)
        {
            var all = new HashSet<string> { "surplus_containment", "surplus_containment_ii", "surplus_containment_iii", "gas_compression", "belt_filters" };
            Assert.AreEqual(level, ResearchIcons.LineLevel(id, all));
        }

        [Test]
        public void Roman_CoversTheLongestLine()
        {
            Assert.AreEqual("I", ResearchIcons.Roman(1));
            Assert.AreEqual("IV", ResearchIcons.Roman(4));
            Assert.AreEqual("X", ResearchIcons.Roman(10));
            Assert.AreEqual("", ResearchIcons.Roman(0));
        }

        [Test]
        public void EveryResearch_HasASprite_OrIsADocumentedGlyphLine()
        {
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            Assert.IsNotNull(db, "ResearchDatabase missing: run Import Game Data");
            var missing = db.allResearch.Where(r => r != null && r.icon == null && !GlyphLines.Any(p => r.id.StartsWith(p)))
                            .Select(r => r.id).ToList();
            Assert.IsEmpty(missing, "research with no picture (add an \"icon\" in game_data.json or art in " +
                                    ResearchIcons.Dir + "): " + string.Join(", ", missing));
        }

        [Test]
        public void EveryMainResearch_HasASprite()
        {
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            Assert.IsNotNull(db, "ResearchDatabase missing: run Import Game Data");
            var missing = db.allResearch.Where(r => r != null && r.track == ResearchTrack.Main && r.icon == null).Select(r => r.id).ToList();
            Assert.IsEmpty(missing, "main research with no picture: " + string.Join(", ", missing));
        }

        [Test]
        public void FallbackGlyph_FollowsTheEffect()
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            try
            {
                r.effects = new[] { new ResearchEffect { type = ResearchEffectType.ConveyorSpeed, value = 0.2f } };
                Assert.AreEqual(GlyphIcon.Kind.Belt, ResearchIcons.FallbackGlyph(r));
                r.effects = new[] { new ResearchEffect { type = ResearchEffectType.BuildArea, value = 1f } };
                Assert.AreEqual(GlyphIcon.Kind.Build, ResearchIcons.FallbackGlyph(r));
                r.effects = null;
                Assert.AreEqual(GlyphIcon.Kind.Research, ResearchIcons.FallbackGlyph(r));
            }
            finally { Object.DestroyImmediate(r); }
        }

        [Test]
        public void Tiles_AreSquare_AndTheSameSize()
        {
            Assert.AreEqual(ResearchTreeView.NodeW, ResearchTreeView.NodeH);
            Assert.That(ResearchTreeView.NodeSize, Is.InRange(96f, 104f), "tile size for phones (owner: 96-104 px)");
            Assert.Greater(ResearchTreeView.ColW - ResearchTreeView.NodeW, 60f, "column gap for routed lines");
            Assert.Greater(ResearchTreeView.RowH - ResearchTreeView.NodeH, 30f, "row gutter for routed lines");
        }

        [Test]
        public void Tile_ShowsNoNameText_BadgeForState_AndLevel()
        {
            var r = ScriptableObject.CreateInstance<ResearchSO>();
            try
            {
                r.id = "appraisal_4"; r.displayName = "Appraisal IV";
                var tile = ResearchTreeView.MakeTile(r, ResearchTreeView.NodeState.Locked, 4, selected: true);
                Assert.AreEqual(ResearchTreeView.NodeSize, tile.style.width.value.value);
                Assert.AreEqual(ResearchTreeView.NodeSize, tile.style.height.value.value);
                Assert.IsTrue(tile.ClassListContains("rt-node--selected"));
                Assert.AreEqual(GlyphIcon.Kind.Lock, tile.Q("rt-node-badge").Q<GlyphIcon>().Icon);
                var texts = tile.Query<Label>().ToList().Select(l => l.text).ToList();
                CollectionAssert.AreEqual(new[] { "IV" }, texts, "a tile writes only the level");
                Assert.IsNotNull(tile.Q("rt-node-icon").Q<GlyphIcon>(), "no sprite: the fallback glyph");

                var available = ResearchTreeView.MakeTile(r, ResearchTreeView.NodeState.Available, 0, selected: false);
                Assert.IsNull(available.Q("rt-node-badge"), "a research that can start has no badge");
                Assert.IsNull(available.Q<Label>("rt-node-level"));
            }
            finally { Object.DestroyImmediate(r); }
        }
    }
}
