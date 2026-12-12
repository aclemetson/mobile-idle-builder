using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>#908: the Recipe tab's last row is padded so every card sits under a column.</summary>
    public class RecipeGridLayoutTests
    {
        [TestCase(0, 0)]
        [TestCase(1, 2)]
        [TestCase(2, 1)]
        [TestCase(3, 0)]
        [TestCase(4, 2)]
        [TestCase(7, 2)]
        [TestCase(9, 0)]
        public void FillersCompleteTheLastRow(int cards, int expected)
        {
            Assert.AreEqual(expected, RecipeGridLayout.Fillers(cards));
        }

        [Test]
        public void EveryRowEndsFull()
        {
            for (int cards = 1; cards <= 20; cards++)
                Assert.AreEqual(0, (cards + RecipeGridLayout.Fillers(cards)) % RecipeGridLayout.Columns, $"{cards} cards");
        }

        [Test]
        public void OneColumnNeedsNoFillers()
        {
            Assert.AreEqual(0, RecipeGridLayout.Fillers(5, 1));
        }
    }
}
