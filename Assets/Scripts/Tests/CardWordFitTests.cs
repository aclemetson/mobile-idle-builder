using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Card text breaks between words: a word wider than its card shrinks the font just enough.</summary>
    [TestFixture]
    public class CardWordFitTests
    {
        [Test]
        public void WordThatFits_KeepsItsSize() =>
            Assert.AreEqual(24f, CardWordFit.TargetSize(24f, 24f, widestAtCurrent: 90f, width: 120f));

        [Test]
        public void WordTooWide_ShrinksUntilItFits()
        {
            float size = CardWordFit.TargetSize(24f, 24f, widestAtCurrent: 140f, width: 120f);
            Assert.Less(size, 24f);
            Assert.LessOrEqual(140f * size / 24f, 120f, "the word fits at the new size");
        }

        [Test]
        public void AlreadyShrunk_SettlesOnTheSameSize()
        {
            float first  = CardWordFit.TargetSize(24f, 24f, 140f, 120f);
            float second = CardWordFit.TargetSize(24f, first, 140f * first / 24f, 120f);
            Assert.AreEqual(first, second, "no shrink loop on the next layout pass");
        }

        [Test]
        public void VeryLongWord_StopsAtTheFloor() =>
            Assert.AreEqual(24f * CardWordFit.MinScale, CardWordFit.TargetSize(24f, 24f, 600f, 120f), 0.01f);
    }
}
