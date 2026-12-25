namespace MobileIdleBuilder
{
    /// <summary>
    /// Player-facing notification copy, in the language set when the notification is scheduled.
    /// </summary>
    public static class NotificationTexts
    {
        public static (string title, string body) For(NotificationKind kind) => kind switch
        {
            NotificationKind.StorageFull        => (Loc.Ui("Idle storage is full"),
                                                    Loc.Ui("Your foundry has stopped banking entropy. Come back to collect and restart it.")),
            NotificationKind.ResearchDone       => (Loc.Ui("Research complete"),
                                                    Loc.Ui("A new discovery is ready. Pick your next research.")),
            NotificationKind.CraftDone          => (Loc.Ui("Crafting finished"),
                                                    Loc.Ui("Your craft queue is done. The items are in your inventory.")),
            NotificationKind.CyclotronReady     => (Loc.Ui("Cyclotron charged"),
                                                    Loc.Ui("The Cyclotron is ready for another kick.")),
            NotificationKind.BoostEnded         => (Loc.Ui("Boost ended"),
                                                    Loc.Ui("Your boost has run out. A new one is available.")),
            NotificationKind.DailyReward        => (Loc.Ui("Daily reward waiting"),
                                                    Loc.Ui("Your login reward is ready to claim.")),
            NotificationKind.RewardsExpiring    => (Loc.Ui("Rewards expiring soon"),
                                                    Loc.Ui("You have achievement rewards to claim before they reset.")),
            NotificationKind.Comeback24h        => (Loc.Ui("Your foundry misses you"),
                                                    Loc.Ui("The particles have been piling up. Come back and spend them.")),
            NotificationKind.Comeback72h        => (Loc.Ui("The lab is quiet"),
                                                    Loc.Ui("There is new physics waiting. Jump back in and keep building.")),
            NotificationKind.ProductionCombined => (Loc.Ui("Your foundry needs you"),
                                                    Loc.Ui("Research, crafting or storage is finished. Come back to keep it running.")),
            NotificationKind.SurgeReady         => (Loc.Ui("Entropy Surge is back"),
                                                    Loc.Ui("A fresh surge of automation income is waiting. Come back to claim it.")),
            NotificationKind.SeasonStart        => (Loc.Ui("A new season has started"),
                                                    Loc.Ui("New season tasks and rewards are waiting. Come and see what's on the track.")),
            NotificationKind.SeasonLastDay      => (Loc.Ui("Last day of the season"),
                                                    Loc.Ui("The season ends in 24 hours. Finish a few more tasks to reach the next tier.")),
            NotificationKind.SeasonReward       => (Loc.Ui("Season reward waiting"),
                                                    Loc.Ui("You reached a new tier on the season track. Come back to claim it.")),
            NotificationKind.DevTest            => ("Test notification",
                                                    "Local notifications are working on this device."),
            _                                   => ("Quantum Foundry", Loc.Ui("Something is ready.")),
        };

        public static string ChannelName(NotificationChannel c) => c switch
        {
            NotificationChannel.Production => Loc.Ui("Production"),
            NotificationChannel.Boosts     => Loc.Ui("Boosts"),
            NotificationChannel.Rewards    => Loc.Ui("Rewards"),
            NotificationChannel.Reminders  => Loc.Ui("Reminders"),
            NotificationChannel.Season     => Loc.Ui("Season"),
            _                              => Loc.Ui("General"),
        };

        public static string ChannelDescription(NotificationChannel c) => c switch
        {
            NotificationChannel.Production => Loc.Ui("Research, crafting, Cyclotron and idle storage"),
            NotificationChannel.Boosts     => Loc.Ui("When a timed boost ends or the Entropy Surge is back"),
            NotificationChannel.Rewards    => Loc.Ui("Daily login and achievement rewards"),
            NotificationChannel.Reminders  => Loc.Ui("Occasional reminders when you have been away"),
            NotificationChannel.Season     => Loc.Ui("Season start, its last day and rewards waiting on the track"),
            _                              => "",
        };

        public static string PromptTitle   => Loc.Ui("Stay in the loop?");
        public static string PromptMessage =>
            Loc.Ui("Your factory keeps earning while you are away. We can let you know when idle storage is full, " +
            "research finishes or a reward is waiting. " +
            "No spam: at most a few a day, never at night.");
        public static string PromptConfirm => Loc.Ui("Notify me");
        public static string PromptCancel  => Loc.Ui("Not now");
        public static string PromptNeverAsk => Loc.Ui("Don't ask again");

        // Android 12+ "Alarms & reminders" (exact alarms): asked once, right after notifications are allowed.
        public static string ExactTitle   => Loc.Ui("Reminders on time?");
        public static string ExactMessage =>
            Loc.Ui("Android can delay game reminders by up to 10 minutes to save battery. " +
            "To get them right on time, turn on \"Allow setting alarms and reminders\" on the next screen.");
        public static string ExactConfirm => Loc.Ui("Open settings");
        public static string ExactCancel  => Loc.Ui("Not now");
    }
}
