using System.Linq;
using MobileIdleBuilder.Editor;
using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    public class BuildScenesTests
    {
        static readonly string[] Game =
        {
            "Assets/Scenes/SplashScene.unity", "Assets/Scenes/LoadingScreen.unity", "Assets/Scenes/GameScene.unity",
        };

        [TestCase(BuildVariant.Production)]
        [TestCase(BuildVariant.Qa)]
        public void PlayerBuilds_ShipOnlyTheGameScenes(BuildVariant variant) =>
            CollectionAssert.AreEqual(Game, BuildScript.ScenePaths(variant));

        [Test]
        public void DevelopmentBuilds_AlsoShipTheDevScenes()
        {
            var scenes = BuildScript.ScenePaths(BuildVariant.Development);
            CollectionAssert.AreEqual(Game, scenes.Take(3), "the splash scene must stay first");
            Assert.IsTrue(scenes.Any(s => s.StartsWith("Assets/Scenes/Dev/")), "the dev console opens these");
        }
    }
}
