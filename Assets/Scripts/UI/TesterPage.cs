using System;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.Networking;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Settings > Tester page (test builds): asks the studio site for this player's tester page link
    /// (<c>POST links.testerLinkUrl</c>, site repo src/tester.js) and opens it in the browser. The page shows the build's
    /// checklist (docs/what-to-test.md at the build's tag) and the bug, idea and day-3 / day-14 survey forms.
    ///
    /// The player's UGS access token says who is asking (the site checks Unity's signature, like the telemetry store), so
    /// the link it returns can only send feedback as this player. The body adds what the page shows next to the answers:
    /// build version, platform, device and how many days old the save is (the surveys open on day 3 and day 14).
    /// When the site can't be reached the caller's fallback runs (the old email / Discord routes). Never throws.
    /// </summary>
    public static class TesterPage
    {
        const int TimeoutSeconds = 15;

        /// <summary>Page sections the game deep-links to.</summary>
        public const string Checklist = "checklist";
        public const string Bug = "bug";

        [Serializable]
        class LinkRequest
        {
            public string app;
            public string platform;
            public string device;
            public int days;
        }

        [Serializable]
        class LinkResponse
        {
            public string url;
        }

        /// <summary>True when Settings should show the Tester page button: a test build with a link address.</summary>
        public static bool Available(bool isTestBuild, string linkUrl) =>
            isTestBuild && IsHttps(linkUrl);

        /// <summary>The JSON body of the link request.</summary>
        public static string RequestBody(string app, string platform, string device, int days) =>
            JsonUtility.ToJson(new LinkRequest
            {
                app = app ?? "",
                platform = platform ?? "other",
                device = Trim(device, 120),
                days = Mathf.Clamp(days, 0, 3650),
            });

        /// <summary>The page link from the site's answer, with the section anchor; null unless it is an https link.</summary>
        public static string PageUrl(string responseJson, string section)
        {
            if (string.IsNullOrEmpty(responseJson)) return null;
            string url;
            try
            {
                url = JsonUtility.FromJson<LinkResponse>(responseJson)?.url;
            }
            catch (Exception)
            {
                return null;
            }
            if (!IsHttps(url)) return null;
            int hash = url.IndexOf('#');
            if (hash >= 0) url = url.Substring(0, hash);
            return string.IsNullOrEmpty(section) ? url : url + "#" + section;
        }

        /// <summary>Whole days since the save began (<see cref="SaveData.createdUtc"/>); 0 when unknown or in the future.</summary>
        public static int DaysSince(string createdUtc, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(createdUtc)) return 0;
            if (!DateTime.TryParse(createdUtc, CultureInfo.InvariantCulture,
                    DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var created)) return 0;
            double days = (nowUtc - created).TotalDays;
            return days <= 0 ? 0 : (int)Math.Min(3650, Math.Floor(days));
        }

        /// <summary>The platform name the site expects.</summary>
        public static string PlatformName(RuntimePlatform p) => p switch
        {
            RuntimePlatform.Android => "android",
            RuntimePlatform.IPhonePlayer => "ios",
            RuntimePlatform.WindowsEditor or RuntimePlatform.OSXEditor or RuntimePlatform.LinuxEditor => "editor",
            _ => "other",
        };

        /// <summary>
        /// Asks for the link and opens the page at <paramref name="section"/>; runs <paramref name="fallback"/> when there is
        /// no link address, no sign-in or no good answer.
        /// </summary>
        public static void Open(string section, string createdUtc, Action fallback)
        {
            string linkUrl = FeatureFlags.TesterLinkUrl;
            string token = TelemetryService.PlayerToken();
            if (!IsHttps(linkUrl) || string.IsNullOrEmpty(token))
            {
                GameLogger.Warning("[TesterPage] No link address or sign-in; using the fallback.");
                fallback?.Invoke();
                return;
            }

            string body = RequestBody(Application.version, PlatformName(Application.platform),
                $"{SystemInfo.deviceModel} / {SystemInfo.operatingSystem}", DaysSince(createdUtc, DateTime.UtcNow));
            UnityWebRequest req;
            try
            {
                req = new UnityWebRequest(linkUrl.Trim(), "POST")
                {
                    downloadHandler = new DownloadHandlerBuffer(),
                    uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)) { contentType = "application/json" },
                    timeout = TimeoutSeconds,
                };
                req.SetRequestHeader("Authorization", "Bearer " + token);
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[TesterPage] Request failed to start: {ex.Message}");
                fallback?.Invoke();
                return;
            }

            req.SendWebRequest().completed += _ =>
            {
                string page = req.result == UnityWebRequest.Result.Success ? PageUrl(req.downloadHandler.text, section) : null;
                if (page == null)
                    GameLogger.Warning($"[TesterPage] No link (HTTP {req.responseCode}, {req.error}); using the fallback.");
                req.Dispose();
                if (page != null) Application.OpenURL(page);
                else fallback?.Invoke();
            };
        }

        static bool IsHttps(string url) =>
            !string.IsNullOrWhiteSpace(url)
            && Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps;

        static string Trim(string s, int max) =>
            string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s.Substring(0, max));
    }
}
