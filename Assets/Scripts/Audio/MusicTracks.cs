namespace MobileIdleBuilder
{
    /// <summary>
    /// Which music plays in which world. Pure, testable. Tracks are OGG clips under
    /// <c>Assets/Resources/Music/</c>, made by <c>scripts/music/compose.py</c> (one theme per world).
    /// Worlds without their own theme yet (Metallurgy, Engineering) play the Physics theme.
    /// </summary>
    public static class MusicTracks
    {
        public const string DefaultWorldId = "world_physics";

        public const string Physics   = "Music/physics_theme";
        public const string Chemistry = "Music/chemistry_theme";
        public const string Biology   = "Music/biology_theme";

        /// <summary>Every track resource path, for checks that the clips exist.</summary>
        public static readonly string[] All = { Physics, Chemistry, Biology };

        /// <summary>Resources path of the theme for <paramref name="worldId"/>; Physics when unknown.</summary>
        public static string ForWorld(string worldId) => worldId switch
        {
            "world_chemistry" => Chemistry,
            "world_biology"   => Biology,
            _                 => Physics,
        };
    }
}
