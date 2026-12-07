using UnityEditor;

namespace MobileIdleBuilder.Editor
{
    /// <summary>
    /// MobileIdleBuilder/Dev/Local Save Only: turns the cloud save off for Play sessions on this machine
    /// (<see cref="FeatureFlags.LocalOnlySaveInEditor"/>), so a hand-edited local save can be tested without pulling
    /// or overwriting the account's cloud save. A tick shows when it is on.
    /// </summary>
    static class LocalOnlySaveMenu
    {
        const string Path = "MobileIdleBuilder/Dev/Local Save Only (no cloud)";

        [MenuItem(Path)]
        static void Toggle()
        {
            bool on = !EditorPrefs.GetBool(FeatureFlags.LocalOnlySavePref, false);
            EditorPrefs.SetBool(FeatureFlags.LocalOnlySavePref, on);
            GameLogger.Info(on ? "[Save] Local save only: Play sessions will not touch the cloud save."
                               : "[Save] Cloud save back on for Play sessions.");
        }

        [MenuItem(Path, true)]
        static bool Validate()
        {
            Menu.SetChecked(Path, EditorPrefs.GetBool(FeatureFlags.LocalOnlySavePref, false));
            return true;
        }
    }
}
