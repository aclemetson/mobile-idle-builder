namespace MobileIdleBuilder
{
    /// <summary>
    /// The one question a card that opens by itself must ask first: is another centred card on screen?
    /// Each prompt used to keep its own list, and all of them missed What's new, the welcome-back card, the
    /// Surge offer and the Cyclotron, so three cards could stack at launch (2026-12-19). A new centred card
    /// goes in here.
    /// </summary>
    public static class HudCards
    {
        static HUDController s_hud;

        /// <summary>Set by HUDController; a destroyed HUD (scene reload) counts as no cards.</summary>
        internal static void Bind(HUDController hud) => s_hud = hud;

        public static bool AnyOpen =>
            ConfirmPrompt.IsOpen || SaveConflictPrompt.IsOpen || PlayerNamePromptController.IsOpen
            || CrewAssignPicker.IsOpen || (s_hud != null && s_hud.OwnCardOpen);

        /// <summary>The cards that live beside HUDController; any of them may be missing.</summary>
        internal static bool Open(GameUpdateNoticeSubController notice, IdleReturnSubController idleReturn,
                                  EntropySurgeOfferController surge, CyclotronController cyclotron) =>
            (notice != null && notice.IsOpen) || (idleReturn != null && idleReturn.IsOpen)
            || (surge != null && surge.IsOpen) || (cyclotron != null && cyclotron.IsOpen);
    }
}
