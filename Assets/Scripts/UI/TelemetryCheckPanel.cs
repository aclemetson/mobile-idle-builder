using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Telemetry: three buttons that show whether this phone's events can arrive (<see cref="TelemetryCheck"/>).
    /// Built in code and only added in dev and QA builds, so players never get the tab. English only, like the dev console.
    /// </summary>
    public sealed class TelemetryCheckPanel
    {
        internal const string Tab = "telemetry";

        readonly TelemetryCheck _check;
        readonly Label _connection, _block, _test;
        readonly Button _btnConnection, _btnBlock, _btnTest;

        /// <summary>Adds the tab and its page to the settings panel, once per panel.</summary>
        public static TelemetryCheckPanel AddTo(VisualElement root, TelemetryCheck check)
        {
            var bar   = root?.Q("settings-tabs");
            var panel = root?.Q("settings-panel");
            string pageName = MenuTabs.PageName(HUDSettingsSubController.TabPrefix, Tab);
            if (bar == null || panel == null || panel.Q(pageName) != null) return null;

            var button = new Button { name = MenuTabs.TabButtonName(HUDSettingsSubController.TabPrefix, Tab), text = "Telemetry" };   // loc:dev
            button.AddToClassList("research-tab");
            bar.Add(button);

            var page = new ScrollView
            {
                name = pageName,
                verticalScrollerVisibility   = ScrollerVisibility.Auto,
                horizontalScrollerVisibility = ScrollerVisibility.Hidden,
            };
            page.AddToClassList("recipe-list");
            page.AddToClassList(MenuTabs.PageClass);
            page.AddToClassList("hidden");
            panel.Add(page);
            return new TelemetryCheckPanel(page, check);
        }

        TelemetryCheckPanel(VisualElement page, TelemetryCheck check)
        {
            _check = check;
            (_btnConnection, _connection) = Row(page, "btn-telemetry-connection", "Check connection",
                "Shows what is switched on and which servers answer.");
            (_btnBlock, _block) = Row(page, "btn-telemetry-block", "Check for VPN blocking",
                "Looks for a VPN or ad blocker that stops analytics.");
            (_btnTest, _test) = Row(page, "btn-telemetry-test", "Send a test event",
                "Sends one event to our server and waits for its answer.");
            _btnConnection.clicked += CheckConnection;
            _btnBlock.clicked      += CheckBlock;
            _btnTest.clicked       += SendTest;
        }

        static (Button, Label) Row(VisualElement page, string name, string text, string hint)
        {
            var button = new Button { name = name, text = text };
            button.AddToClassList("drawer-nav-btn");
            button.AddToClassList("telemetry-check-btn");
            var result = new Label(hint) { name = name + "-result", enableRichText = false };
            result.AddToClassList("settings-account");
            page.Add(button);
            page.Add(result);
            return (button, result);
        }

        void CheckConnection()
        {
            Busy(_btnConnection, _connection, "Checking...");
            _check.Probe(r =>
            {
                var s = TelemetryCheck.Switches.Read();
                bool good = s.Consent && s.AnalyticsFlag && s.StudioFlag && s.SignedIn && r.UnityAnalytics && r.Studio;
                Show(_btnConnection, _connection, good ? TelemetryCheck.Level.Good : TelemetryCheck.Level.Bad,
                     ConnectionText(UgsEnvironment.Name, s, r));
            });
        }

        internal static string ConnectionText(string environment, TelemetryCheck.Switches s, TelemetryCheck.Reach r) =>
            $"Environment: {environment}\n" +
            $"Gameplay Analytics (your choice): {(s.Consent ? "on" : "OFF")}\n" +
            $"analytics.enabled: {(s.AnalyticsFlag ? "on" : "OFF")}\n" +
            $"analytics.studio.enabled: {(s.StudioFlag ? "on" : "OFF")}\n" +
            $"Signed in: {(s.SignedIn ? "yes" : "NO")}\n" +
            $"Our server: {(r.Studio ? "answers" : "NO ANSWER")}\n" +
            $"Unity Analytics: {(r.UnityAnalytics ? "answers" : "NO ANSWER")}";

        void CheckBlock()
        {
            Busy(_btnBlock, _block, "Checking...");
            _check.Probe(r =>
            {
                var (level, text) = TelemetryCheck.BlockVerdict(r);
                Show(_btnBlock, _block, level, text);
            });
        }

        void SendTest()
        {
            Busy(_btnTest, _test, "Sending...");
            _check.SendTest(TelemetryCheck.Switches.Read(), (level, text) => Show(_btnTest, _test, level, text));
        }

        static void Busy(Button button, Label result, string text)
        {
            button.SetEnabled(false);
            SetLevel(result, null);
            result.text = text;
        }

        static void Show(Button button, Label result, TelemetryCheck.Level level, string text)
        {
            button.SetEnabled(true);
            SetLevel(result, level);
            result.text = text;
        }

        static void SetLevel(Label label, TelemetryCheck.Level? level)
        {
            label.EnableInClassList("telemetry-result--good",    level == TelemetryCheck.Level.Good);
            label.EnableInClassList("telemetry-result--warning", level == TelemetryCheck.Level.Warning);
            label.EnableInClassList("telemetry-result--bad",     level == TelemetryCheck.Level.Bad);
        }
    }
}
