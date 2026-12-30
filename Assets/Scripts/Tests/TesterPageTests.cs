using System;
using NUnit.Framework;
using UnityEngine;

namespace MobileIdleBuilder.Tests
{
    public class TesterPageTests
    {
        [Test]
        public void Available_OnlyTestBuildsWithAnHttpsAddress()
        {
            Assert.IsTrue(TesterPage.Available(true, "https://clemteksoftworks.com/api/tester/link"));
            Assert.IsFalse(TesterPage.Available(false, "https://clemteksoftworks.com/api/tester/link"), "production builds");
            Assert.IsFalse(TesterPage.Available(true, ""), "blank Remote Config value hides it");
            Assert.IsFalse(TesterPage.Available(true, "http://clemteksoftworks.com/api/tester/link"), "plain http");
            Assert.IsFalse(TesterPage.Available(true, "not a url"));
        }

        [Test]
        public void RequestBody_CarriesBuildPlatformDeviceAndDays()
        {
            string json = TesterPage.RequestBody("0.8.83", "android", "Pixel 7 / Android 15", 4);
            StringAssert.Contains("\"app\":\"0.8.83\"", json);
            StringAssert.Contains("\"platform\":\"android\"", json);
            StringAssert.Contains("\"device\":\"Pixel 7 / Android 15\"", json);
            StringAssert.Contains("\"days\":4", json);
        }

        [Test]
        public void RequestBody_ClampsDaysAndCutsLongDevices()
        {
            StringAssert.Contains("\"days\":0", TesterPage.RequestBody("1", "ios", "x", -5));
            StringAssert.Contains("\"days\":3650", TesterPage.RequestBody("1", "ios", "x", 99999));
            string json = TesterPage.RequestBody("1", "ios", new string('d', 300), 1);
            StringAssert.Contains("\"device\":\"" + new string('d', 120) + "\"", json);
            StringAssert.DoesNotContain(new string('d', 121), json);
        }

        [Test]
        public void PageUrl_AddsTheSection()
        {
            const string answer = "{\"url\":\"https://clemteksoftworks.com/testers/?t=abc.def\"}";
            Assert.AreEqual("https://clemteksoftworks.com/testers/?t=abc.def#bug", TesterPage.PageUrl(answer, TesterPage.Bug));
            Assert.AreEqual("https://clemteksoftworks.com/testers/?t=abc.def", TesterPage.PageUrl(answer, null));
        }

        [Test]
        public void PageUrl_ReplacesAnAnchorTheSiteSent()
        {
            const string answer = "{\"url\":\"https://clemteksoftworks.com/testers/?t=x#top\"}";
            Assert.AreEqual("https://clemteksoftworks.com/testers/?t=x#checklist", TesterPage.PageUrl(answer, TesterPage.Checklist));
        }

        [Test]
        public void PageUrl_RejectsAnythingButAnHttpsLink()
        {
            Assert.IsNull(TesterPage.PageUrl("", "bug"));
            Assert.IsNull(TesterPage.PageUrl("not json", "bug"));
            Assert.IsNull(TesterPage.PageUrl("{\"error\":\"sign-in\"}", "bug"));
            Assert.IsNull(TesterPage.PageUrl("{\"url\":\"http://clemteksoftworks.com/testers/\"}", "bug"));
            Assert.IsNull(TesterPage.PageUrl("{\"url\":\"javascript:alert(1)\"}", "bug"));
        }

        [Test]
        public void DaysSince_CountsWholeDaysFromTheSaveStart()
        {
            var now = new DateTime(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
            Assert.AreEqual(3, TesterPage.DaysSince("2026-12-27T08:00:00Z", now));
            Assert.AreEqual(2, TesterPage.DaysSince("2026-12-27T13:00:00Z", now), "not a full third day yet");
            Assert.AreEqual(0, TesterPage.DaysSince("2026-12-31T00:00:00Z", now), "clock ahead");
            Assert.AreEqual(0, TesterPage.DaysSince(null, now));
            Assert.AreEqual(0, TesterPage.DaysSince("garbage", now));
        }

        [Test]
        public void PlatformName_MatchesTheSite()
        {
            Assert.AreEqual("android", TesterPage.PlatformName(RuntimePlatform.Android));
            Assert.AreEqual("ios", TesterPage.PlatformName(RuntimePlatform.IPhonePlayer));
            Assert.AreEqual("editor", TesterPage.PlatformName(RuntimePlatform.WindowsEditor));
            Assert.AreEqual("other", TesterPage.PlatformName(RuntimePlatform.WebGLPlayer));
        }
    }
}
