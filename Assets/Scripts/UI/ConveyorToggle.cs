namespace MobileIdleBuilder
{
    /// <summary>
    /// Rules for the round belt-tool button on the HUD (#649). It replaced the Conveyor Belt card in the
    /// Builder: conveyors are what players place most, so the tool is one tap away instead of three.
    /// Tap enters conveyor mode, tap again (lit) leaves it. ModeBarsSubController shows and wires it.
    /// </summary>
    public static class ConveyorToggle
    {
        /// <summary>
        /// The button's name. It is the old Builder card's Place button name, so every tutorial step that
        /// pulses "btn-place-conveyor" now points straight at the button with no data change.
        /// </summary>
        public static readonly string ButtonName = TutorialPulseResolver.PlaceButtonName("conveyor");

        /// <summary>Lit while conveyor mode is on.</summary>
        public const string OnClass = "conveyor-toggle--on";

        /// <summary>Index of the first step that sends the player to the belt tool, or -1 when none does.</summary>
        public static int FirstBeltStep(TutorialStepDef[] steps)
        {
            if (steps == null) return -1;
            for (int i = 0; i < steps.Length; i++)
            {
                var s = steps[i];
                if (s == null) continue;
                if (s.onEnter?.pulseButtonId == ButtonName) return i;
                if (s.advanceCondition != null && s.advanceCondition.type == ConditionType.ConveyorLinked) return i;
            }
            return -1;
        }

        /// <summary>
        /// Belts are open to the player. Only the main (Physics) tutorial hides the button, until its first belt
        /// step, so a new player is not shown a tool before it is explained. World tutorials (Chemistry,
        /// Engineering) come after it, so the button stays.
        /// </summary>
        public static bool BeltsUnlocked(bool tutorialActive, bool mainFlow, int stepIndex, int firstBeltStep) =>
            !tutorialActive || !mainFlow || firstBeltStep < 0 || stepIndex >= firstBeltStep;

        /// <summary>Shown when belts are open and no other world mode (building placement, deconstruct) is on.</summary>
        public static bool Visible(bool beltsUnlocked, bool placingBuilding, bool deconstructing) =>
            beltsUnlocked && !placingBuilding && !deconstructing;

        /// <summary>The button's resting <c>bottom</c> (px, GameHUD.uss .conveyor-toggle).</summary>
        public const float RestingBottom = 12f;

        /// <summary>Space kept between the button and a tutorial hint under it (px).</summary>
        public const float HintGap = 8f;

        /// <summary>
        /// The button's <c>bottom</c> so it sits above the tutorial hint (banner or its "Show hint" pill) instead of on
        /// top of it: <paramref name="hintTop"/> is the hint's top edge measured up from the bottom of the button's
        /// parent, 0 or less when no hint shows. Never below <see cref="RestingBottom"/>.
        /// </summary>
        public static float BottomAbove(float hintTop) =>
            hintTop > 0f ? System.Math.Max(RestingBottom, hintTop + HintGap) : RestingBottom;

        /// <summary>Accessible name: the stream worlds draw channels with the same tool.</summary>
        public static string Tooltip(bool streams) => streams ? Loc.Ui("Channel") : Loc.Ui("Conveyor Belt");
    }
}
