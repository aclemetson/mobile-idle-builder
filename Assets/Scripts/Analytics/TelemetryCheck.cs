using System;
using System.Collections.Generic;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The checks behind Settings > Telemetry (dev and QA builds only, <see cref="FeatureFlags.IsTestBuild"/>): can this
    /// phone reach the places events go to, does something block only the analytics address, and does our own store take
    /// an event right now. QA builds have no dev console, so this is their 'analytics status'. No UI in here:
    /// <see cref="TelemetryCheckPanel"/> draws it.
    /// </summary>
    public sealed class TelemetryCheck
    {
        // Sign-in, Cloud Save and Remote Config. Filters that block the analytics host leave this one alone, so the
        // pair tells a filter from a dead connection.
        internal const string UnityServicesUrl  = "https://services.api.unity.com";
        internal const string UnityAnalyticsUrl = "https://collect.analytics.unity3d.com";

        /// <summary><c>source</c> of the test event. An existing event name, so the site's allow-list already takes it.</summary>
        internal const string TestSource = "telemetry_test";

        public enum Level { Good, Warning, Bad }

        /// <summary>Which hosts answered.</summary>
        public struct Reach
        {
            public bool UnityServices, UnityAnalytics, Studio;
        }

        /// <summary>What has to be on before the game sends anything by itself.</summary>
        public struct Switches
        {
            public bool Consent, AnalyticsFlag, StudioFlag, SignedIn;

            public static Switches Read() => new()
            {
                Consent       = PrivacyConsent.Analytics,
                AnalyticsFlag = FeatureFlags.AnalyticsEnabled,
                StudioFlag    = FeatureFlags.AnalyticsStudioEnabled,
                SignedIn      = !string.IsNullOrEmpty(TelemetryService.PlayerToken()),
            };
        }

        readonly IStudioTransport _transport;
        readonly string _studioUrl;
        readonly Func<string> _token;

        public TelemetryCheck(IStudioTransport transport, string studioUrl, Func<string> token)
        {
            _transport = transport;
            _studioUrl = studioUrl;
            _token     = token;
        }

        /// <summary>Asks all three hosts at once. Any HTTP answer counts: 404 and 405 still prove the address was reached.</summary>
        public void Probe(Action<Reach> done)
        {
            var reach = new Reach();
            int waiting = 3;
            void Finish() { if (--waiting == 0) done(reach); }
            Ask(UnityServicesUrl,  ok => { reach.UnityServices  = ok; Finish(); });
            Ask(UnityAnalyticsUrl, ok => { reach.UnityAnalytics = ok; Finish(); });
            Ask(_studioUrl,        ok => { reach.Studio         = ok; Finish(); });
        }

        void Ask(string url, Action<bool> done)
        {
            if (string.IsNullOrEmpty(url)) { done(false); return; }
            _transport.Send("HEAD", url, null, null, (status, _) => done(status != 0));
        }

        /// <summary>
        /// Sends one event straight to our store, past the queue and its retry wait, so the answer is about this moment.
        /// Never without the player's consent. The remote flags don't stop it: telling "flag off" from "can't connect"
        /// is the point.
        /// </summary>
        public void SendTest(Switches s, Action<Level, string> done)
        {
            if (!s.Consent)
            {
                done(Level.Bad, "Not sent: Gameplay Analytics is off. Turn it on under Account > Privacy, then try again.");
                return;
            }
            if (string.IsNullOrEmpty(_studioUrl))
            {
                done(Level.Bad, "Not sent: analytics.studio.url is blank.");
                return;
            }
            string token = _token?.Invoke();
            if (string.IsNullOrEmpty(token))
            {
                done(Level.Bad, "Not sent: this device is not signed in to Unity yet. Check the connection and restart the game.");
                return;
            }

            var line = StudioSink.EventLine(Guid.NewGuid().ToString("N"), GameClock.UtcNow, "feedback_opened",
                                            new Dictionary<string, object> { ["source"] = TestSource });
            _transport.Send("POST", _studioUrl, token, StudioSink.SingleEventBody(line), (status, error) =>
            {
                var (level, text) = TestResult(status, error, s);
                done(level, text);
            });
        }

        /// <summary>The site's answer to the test event, in words.</summary>
        internal static (Level, string) TestResult(long status, string error, Switches s)
        {
            if (status >= 200 && status < 300)
            {
                string off = SwitchedOff(s);
                return off == null
                    ? (Level.Good, "Received by our server. Reload the telemetry page to see it: feedback_opened, source telemetry_test.")
                    : (Level.Warning, $"Received by our server, but the game is not sending its own events: {off}.");
            }
            return status switch
            {
                0   => (Level.Bad, $"No answer from our server ({error ?? "no connection"}). Check the connection, VPN or ad blocker."),
                401 => (Level.Bad, "Our server refused the sign-in (401). Restart the game and try again."),
                429 => (Level.Warning, "Too many sends in the last minute (429). Wait a minute and try again."),
                _   => (Level.Bad, $"Our server answered with an error (HTTP {status})."),
            };
        }

        /// <summary>The remote flags that keep our store from getting normal events, or null when both are on.</summary>
        static string SwitchedOff(Switches s)
        {
            if (!s.AnalyticsFlag && !s.StudioFlag) return "analytics.enabled and analytics.studio.enabled are off";
            if (!s.AnalyticsFlag) return "analytics.enabled is off";
            return s.StudioFlag ? null : "analytics.studio.enabled is off";
        }

        /// <summary>
        /// What the three answers say about a VPN or ad blocker. It names the likely cause, not a certain one: the game
        /// sees that an address is unreachable, not who blocks it.
        /// </summary>
        internal static (Level, string) BlockVerdict(Reach r)
        {
            if (r.UnityServices && r.UnityAnalytics && r.Studio)
                return (Level.Good, "No block found. Every address answered.");
            if (!r.UnityServices && !r.UnityAnalytics && !r.Studio)
                return (Level.Bad, "Nothing answered. This phone looks offline, or a VPN is blocking everything.");
            if (r.UnityServices && !r.UnityAnalytics)
                return (Level.Bad, "Likely blocked: Unity Analytics can't be reached but other Unity services can. " +
                                   "Turn off the VPN, ad blocker or private DNS, then check again." +
                                   (r.Studio ? " Our own server still works." : " Our own server is unreachable too."));
            if (r.UnityServices)
                return (Level.Bad, "Our server can't be reached but Unity can. It may be down, or a VPN or ad blocker is blocking it.");
            return (Level.Warning, "Some Unity services didn't answer. Check again, and try without a VPN.");
        }
    }
}
