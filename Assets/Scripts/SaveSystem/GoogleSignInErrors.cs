namespace MobileIdleBuilder
{
    /// <summary>
    /// Turns a failed Google sign-in into the line Settings shows. The raw code or message always stays visible so
    /// a tester's report can be looked up.
    /// </summary>
    public static class GoogleSignInErrors
    {
        /// <summary>The player closed Google's dialog or sheet (GoogleCredentialSignIn.java's error kinds).</summary>
        public const string Canceled = "canceled";

        /// <summary>
        /// Android, Credential Manager. <paramref name="kind"/> is the Java side's error kind. Setup mistakes arrive
        /// under any kind, even as a cancel, so the message is checked first: 28444 and "[16] Account reauth failed"
        /// both mean Google doesn't know this build's package name + signing key.
        /// </summary>
        public static string DescribeAndroid(string kind, string message)
        {
            message = message ?? "";
            if (message.Contains("28444") || message.Contains("reauth failed"))
                return WithDetail(Loc.Ui("this build's signing key isn't registered with Google (check the SHA-1 on the Android OAuth client)"), message);
            return kind switch
            {
                Canceled      => Loc.Ui("sign-in was canceled"),
                "interrupted" => Loc.Ui("sign-in was interrupted"),
                "none"        => Loc.Ui("no Google account found. Add one in this phone's settings, then try again"),
                "services"    => WithDetail(Loc.Ui("update Google Play services, then try again"), message),
                _             => WithDetail(Loc.Ui("Google reported an error"), message),
            };
        }

        static string WithDetail(string text, string message) =>
            string.IsNullOrEmpty(message) ? text : $"{text} ({message})";

        /// <summary>iOS: the plugin's SignInException has only a <c>Google.GoogleSignInStatusCode</c>, no message.</summary>
        public static string DescribeIos(int code, string enumName)
        {
            (string label, string hint) = code switch
            {
                1 => ("ApiNotConnected", Loc.Ui("Google sign-in is not connected")),
                2 => ("Canceled", Loc.Ui("sign-in was canceled")),
                3 => ("Interrupted", Loc.Ui("sign-in was interrupted")),
                4 => ("InvalidAccount", Loc.Ui("that Google account can't be used")),
                5 => ("Timeout", Loc.Ui("Google took too long to answer")),
                6 => ("DeveloperError", Loc.Ui("the app's Google sign-in setup is wrong")),
                7 => ("InternalError", Loc.Ui("Google had an internal error, try again")),
                8 => ("NetworkError", Loc.Ui("no network connection")),
                9 => ("Error", Loc.Ui("Google reported an error")),
                _ => (string.IsNullOrEmpty(enumName) ? "Status" : enumName, null),
            };
            return hint == null ? $"{label} ({code})" : $"{label} ({code}): {hint}";
        }
    }
}
