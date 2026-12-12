using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>
    /// Menus must not be dragged past their content (owner 2026-12-12). A list shorter than its window gets a
    /// negative scroller range from Unity, which its touch code lets a finger pull into; <see cref="ScrollEnds"/>
    /// lifts that to 0. These pin the fix and that every ScrollView the game builds goes through it.
    /// </summary>
    public class ScrollClampTests
    {
        [Test]
        public void AShortList_HasNoRangeLeftToPull()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.verticalScroller.highValue = -65f;     // content 65 px shorter than the window
            scroll.horizontalScroller.highValue = -12f;
            ScrollEnds.Fix(scroll);
            Assert.AreEqual(0f, scroll.verticalScroller.highValue);
            Assert.AreEqual(0f, scroll.horizontalScroller.highValue);
        }

        [Test]
        public void ALongList_KeepsItsRange()
        {
            var scroll = new ScrollView(ScrollViewMode.Vertical);
            scroll.verticalScroller.highValue = 4820f;
            ScrollEnds.Fix(scroll);
            Assert.AreEqual(4820f, scroll.verticalScroller.highValue);
        }

        [Test]
        public void ClampingTwice_AndNull_AreHarmless()
        {
            var scroll = new ScrollView();
            Assert.DoesNotThrow(() => { ScrollEnds.Clamp(scroll); ScrollEnds.Clamp(scroll); ScrollEnds.Clamp(null); ScrollEnds.ClampAll(null); });
        }

        /// <summary>The HUD and dev console clamp their whole tree; any ScrollView built in code must clamp itself.</summary>
        [Test]
        public void EveryScrollViewTheGameBuilds_GoesThroughScrollEnds()
        {
            StringAssert.Contains("ScrollEnds.ClampAll(root)", File.ReadAllText("Assets/Scripts/UI/HUDController.cs"));
            StringAssert.Contains("ScrollEnds.Clamp(_logView)", File.ReadAllText("Assets/Scripts/DevConsole/DevConsoleController.cs"));
            var missing = Directory.GetFiles("Assets/Scripts", "*.cs", SearchOption.AllDirectories)
                .Select(p => p.Replace('\\', '/'))
                .Where(p => !p.Contains("/Tests/") && !p.Contains("/PlayModeTests/") && !p.Contains("/Editor/"))
                .Where(p => { var s = File.ReadAllText(p); return s.Contains("new ScrollView(") && !s.Contains("ScrollEnds.Clamp("); })
                .ToList();
            Assert.IsEmpty(missing, "call ScrollEnds.Clamp on the ScrollView these build: " + string.Join(", ", missing));
        }
    }
}
