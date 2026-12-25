using NUnit.Framework;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Settings used to show only "Exception of type 'Google.GoogleSignIn+SignInException' was thrown."</summary>
    [TestFixture]
    public class GoogleSignInErrorsTests
    {
        [Test]
        public void Android_SaysWhatToDo()
        {
            Assert.AreEqual("sign-in was canceled", GoogleSignInErrors.DescribeAndroid("canceled", "activity is cancelled by the user."));
            StringAssert.Contains("Add one", GoogleSignInErrors.DescribeAndroid("none", "No credentials available"));
            StringAssert.Contains("Google Play services", GoogleSignInErrors.DescribeAndroid("services", null));
        }

        [Test]
        public void Android_ASetupMistake_IsNeverShownAsACancel()
        {
            StringAssert.Contains("SHA-1", GoogleSignInErrors.DescribeAndroid("canceled", "[16] Account reauth failed."));
            StringAssert.Contains("SHA-1", GoogleSignInErrors.DescribeAndroid("unknown", "[28444] Developer console is not set up correctly."));
        }

        [Test]
        public void Android_UnknownError_KeepsGooglesMessage()
        {
            StringAssert.EndsWith("(boom 42)", GoogleSignInErrors.DescribeAndroid("unknown", "boom 42"));
            Assert.AreEqual("Google reported an error", GoogleSignInErrors.DescribeAndroid(null, null));
        }

        [Test]
        public void Ios_UsesThePluginEnum()
        {
            StringAssert.StartsWith("DeveloperError (6): ", GoogleSignInErrors.DescribeIos(6, "DeveloperError"));
            StringAssert.StartsWith("Canceled (2)", GoogleSignInErrors.DescribeIos(2, "Canceled"));
            Assert.AreEqual("Status (999)", GoogleSignInErrors.DescribeIos(999, null));
        }
    }
}
