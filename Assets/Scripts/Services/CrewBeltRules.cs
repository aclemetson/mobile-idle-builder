namespace MobileIdleBuilder
{
    /// <summary>
    /// C4b: the crew world has no belts. Transporters carry every item (<see cref="CrewHauler"/>), so the build menu hides the
    /// belt tool there and placement refuses a belt with a toast. Everywhere else belts are as before.
    /// </summary>
    public static class CrewBeltRules
    {
        /// <summary>True when belts are refused in the world with this id (the crew world, Engineering).</summary>
        public static bool RefusedIn(string worldId) => worldId == WorldGate.Engineering;

        /// <summary>True when the live world refuses belts.</summary>
        public static bool Refused => RefusedIn(WorldGate.ActiveWorldId());

        /// <summary>The toast shown when a belt is refused.</summary>
        public static string Message => Loc.Ui("Workers carry everything here");
    }
}
