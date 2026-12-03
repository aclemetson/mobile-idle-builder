namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// Which UGS environment and tooling a player build is compiled for (#416).
    /// The value is also the last digit of the store version code (see <see cref="StoreVersion"/>),
    /// so never renumber an existing member.
    /// </summary>
    public enum BuildVariant
    {
        /// <summary>Internal testers: dev console + UGS development environment (DEVELOPMENT_BUILD, DEV_ENVIRONMENT).</summary>
        Development = 0,
        /// <summary>External testers (f6): store-like, no dev console, UGS qa environment (QA_ENVIRONMENT).</summary>
        Qa = 1,
        /// <summary>Store build: no dev tooling, UGS production environment.</summary>
        Production = 2,
    }

    /// <summary>
    /// Maps the committed version counter to the code a store sees (#416).
    /// <c>AndroidBundleVersionCode</c> in ProjectSettings stays the one monotonic counter the pre-commit
    /// hook bumps (N). A build uploads <c>N * 10 + variant</c> as the Android versionCode and the iOS
    /// CFBundleVersion, so the dev and production builds of one commit never share a code, and every
    /// build of a later commit is higher than every build of an earlier one.
    /// Mirrored by scripts/check-version-code.py and the "Read version" steps of the release workflows.
    /// </summary>
    public static class StoreVersion
    {
        public const int Multiplier = 10;

        public static int StoreCode(int committedCode, BuildVariant variant)
            => checked(committedCode * Multiplier + (int)variant);

        /// <summary>
        /// Compile symbols added for the build only (BuildPlayerOptions.extraScriptingDefines).
        /// DEV_ENVIRONMENT is never in ProjectSettings, so a build without these is a production build.
        /// </summary>
        public static string[] ExtraDefines(BuildVariant variant)
            => variant switch
            {
                BuildVariant.Development => new[] { "DEVELOPMENT_BUILD", "DEV_ENVIRONMENT" },
                BuildVariant.Qa          => new[] { "QA_ENVIRONMENT" },
                _                        => null,
            };
    }
}
