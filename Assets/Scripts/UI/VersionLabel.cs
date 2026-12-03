using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Single formatting point for the build version shown to players (loading screen, Settings, the QA badge).
    /// Test builds name their UGS environment, so screenshots and bug reports say which backend they hit (f6).
    /// </summary>
    public static class VersionLabel
    {
        public static string Format() => Format(Application.version, UgsEnvironment.Name);

        public static string Format(string version)
            => string.IsNullOrEmpty(version) ? "" : $"v{version}";

        /// <summary>"v0.6.250 QA" / "v0.6.250 DEV"; production shows the version alone.</summary>
        public static string Format(string version, string environment)
        {
            string v = Format(version);
            string tag = EnvironmentTag(environment);
            return v.Length == 0 || tag.Length == 0 ? v : $"{v} {tag}";
        }

        public static string EnvironmentTag(string environment) => environment switch
        {
            UgsEnvironment.Qa          => "QA",
            UgsEnvironment.Development => "DEV",
            _                          => "",
        };
    }
}
