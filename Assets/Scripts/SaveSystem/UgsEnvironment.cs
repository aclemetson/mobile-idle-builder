namespace MobileIdleBuilder
{
    /// <summary>
    /// Single source of truth for the Unity Gaming Services environment name. Both Cloud Save
    /// (<see cref="UGSCloudSaveService"/>) and the splash maintenance gate must initialize UGS with the
    /// same environment so Remote Config / Cloud Save resolve against the same dashboard environment.
    /// Editor + internal/dev builds use "development"; external-tester builds (QA_ENVIRONMENT, f6) use "qa";
    /// store builds use "production".
    /// </summary>
    public static class UgsEnvironment
    {
        public const string Development = "development";
        public const string Qa          = "qa";
        public const string Production  = "production";

        public static string Name => Resolve(
#if UNITY_EDITOR || DEV_ENVIRONMENT
            dev: true,
#else
            dev: false,
#endif
#if QA_ENVIRONMENT
            qa: true);
#else
            qa: false);
#endif

        /// <summary>Pure rule behind <see cref="Name"/>: the Editor and dev builds win over QA.</summary>
        public static string Resolve(bool dev, bool qa) => dev ? Development : qa ? Qa : Production;
    }
}
