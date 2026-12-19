using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Cards that open by themselves wait for the launch cards (<see cref="HudCards"/>).</summary>
    public class HudCardsTests
    {
        GameObject _go;

        [SetUp]    public void SetUp()    => _go = new GameObject("HudCardsTests");
        [TearDown] public void TearDown() => Object.DestroyImmediate(_go);

        [Test]
        public void WhatsNew_CountsAsOpen_UntilItsLastNoticeIsDismissed()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            var notice = _go.AddComponent<GameUpdateNoticeSubController>();
            notice.Init(root, null);
            Assert.IsFalse(HudCards.Open(notice, null, null, null));

            notice.Show("What's new", "a");
            notice.Show("Broadcast", "b");
            Assert.IsTrue(HudCards.Open(notice, null, null, null));
            notice.Close();
            Assert.IsTrue(HudCards.Open(notice, null, null, null), "the queued notice is still on screen");
            notice.Close();
            Assert.IsFalse(HudCards.Open(notice, null, null, null));
        }

        [Test]
        public void WelcomeBack_CountsAsOpen()
        {
            var root = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/UI/GameHUD.uxml").Instantiate();
            var idle = _go.AddComponent<IdleReturnSubController>();
            idle.Init(root, null);
            Assert.IsFalse(HudCards.Open(null, idle, null, null));
            root.Q("idle-return-modal").RemoveFromClassList("hidden");
            Assert.IsTrue(HudCards.Open(null, idle, null, null));
        }

        [Test]
        public void NoCards_IsNotOpen() => Assert.IsFalse(HudCards.Open(null, null, null, null));
    }
}
