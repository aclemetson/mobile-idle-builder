using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Animated procedural sky behind the map, chosen per world through <see cref="WorldTheme.backdrop"/>:
    /// <c>"space"</c> (Physics: stars, nebulae, galaxies, a lensing black hole, shooting stars, drawn by
    /// <c>MobileIdleBuilder/SpaceSky</c>), <c>"chemistry"</c> (a primordial-Earth storm over a cloud sea,
    /// <c>MobileIdleBuilder/ChemSky</c>), <c>"biology"</c> (deep water, <c>MobileIdleBuilder/BioSky</c>) or <c>"quarry"</c>
    /// (Engineering: a red iron pit floor ringed by drawn hills and mountains, <c>MobileIdleBuilder/QuarrySky</c>, which
    /// traces from the real camera against the grid bounds given to <see cref="SetPit"/>). See <see cref="Skies"/>.
    /// <para>
    /// <see cref="Apply"/> is called by <see cref="GridRenderer.ApplyWorldTheme"/>, which adds this component to
    /// the camera on first use, so nothing is wired in the scene. An empty or unknown backdrop value turns it
    /// off and restores the theme's solid background colour.
    /// </para>
    /// Each frame it feeds the active sky its clock; for the space sky it also sends, every few seconds, a
    /// shooting star aimed inside the camera's current view (so the player actually sees them, whichever way
    /// the map is turned).
    /// </summary>
    [DisallowMultipleComponent]
    public class SpaceBackdrop : MonoBehaviour
    {
        public const string BackdropId = "space";
        public const string ShaderName = "MobileIdleBuilder/SpaceSky";
        public const string ChemistryBackdropId = "chemistry";
        public const string ChemistryShaderName = "MobileIdleBuilder/ChemSky";
        public const string BiologyBackdropId = "biology";
        public const string BiologyShaderName = "MobileIdleBuilder/BioSky";
        public const string QuarryBackdropId = "quarry";
        public const string QuarryShaderName = "MobileIdleBuilder/QuarrySky";

        /// <summary>
        /// Backdrop id to skybox shader. Every shader here must be in Always Included Shaders
        /// (ProjectSettings/GraphicsSettings.asset) or it renders magenta on device.
        /// </summary>
        public static readonly System.Collections.Generic.IReadOnlyDictionary<string, string> Skies =
            new System.Collections.Generic.Dictionary<string, string>(System.StringComparer.OrdinalIgnoreCase)
            {
                { BackdropId,          ShaderName },
                { ChemistryBackdropId, ChemistryShaderName },
                { BiologyBackdropId,   BiologyShaderName },
                { QuarryBackdropId,    QuarryShaderName },
            };

        static readonly int SkyTimeId = Shader.PropertyToID("_SkyTime");
        static readonly int[] MeteorIds  = { Shader.PropertyToID("_Meteor0"),  Shader.PropertyToID("_Meteor1")  };
        static readonly int[] MeteorVIds = { Shader.PropertyToID("_Meteor0V"), Shader.PropertyToID("_Meteor1V") };

        [SerializeField] private Vector2 meteorInterval = new(2.5f, 7f);   // seconds between shooting stars
        [SerializeField, Range(0f, 1f)] private float showerChance = 0.12f; // chance the next one follows at once

        static readonly System.Collections.Generic.Dictionary<string, Material> s_Materials =
            new(System.StringComparer.OrdinalIgnoreCase);
        Camera   _cam;
        Material _active;
        bool     _meteors;
        float    _nextMeteor;
        int      _slot;

        /// <summary>
        /// Shows the theme's sky on <paramref name="cam"/>, or hides it. Returns true when a sky is showing; false
        /// means the camera clears to <paramref name="theme"/>'s solid colour (no or unknown backdrop, or the
        /// shader is missing from the build).
        /// </summary>
        public static bool Apply(Camera cam, WorldTheme theme)
        {
            if (cam == null || theme == null) return false;
            var sky = cam.GetComponent<SpaceBackdrop>();

            string id = SkyIdOf(theme);
            var material = id != null ? MaterialFor(id) : null;
            if (material != null)
            {
                if (sky == null) sky = cam.gameObject.AddComponent<SpaceBackdrop>();
                sky._active  = material;
                sky._meteors = string.Equals(id, BackdropId, System.StringComparison.OrdinalIgnoreCase);
                sky.enabled  = true;
                RenderSettings.skybox = material;
                cam.clearFlags = CameraClearFlags.Skybox;
                return true;
            }

            if (sky != null) { sky.enabled = false; sky._active = null; }
            if (RenderSettings.skybox != null && s_Materials.ContainsValue(RenderSettings.skybox)) RenderSettings.skybox = null;
            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = theme.backgroundColor;
            return false;
        }

        static readonly int PitCenterId = Shader.PropertyToID("_PitCenter");
        static readonly int PitHalfId   = Shader.PropertyToID("_PitHalf");

        /// <summary>Extra floor around the grid before the quarry's first bench (world units).</summary>
        public const float PitMargin = 3f;

        /// <summary>
        /// Tells the quarry sky where the map is: it traces a pit around these bounds from the real camera (the other
        /// skies ignore them). <paramref name="center"/> and <paramref name="halfSize"/> are the grid's xz centre and
        /// half extents in world units; the pit floor reaches <see cref="PitMargin"/> past them.
        /// </summary>
        public static void SetPit(Vector2 center, Vector2 halfSize)
        {
            Shader.SetGlobalVector(PitCenterId, new Vector4(center.x, center.y, 0f, 0f));
            Shader.SetGlobalVector(PitHalfId,   new Vector4(halfSize.x + PitMargin, halfSize.y + PitMargin, 0f, 0f));
        }

        /// <summary>The theme's backdrop id when it names a known sky (trimmed, case-insensitive), else null.</summary>
        public static string SkyIdOf(WorldTheme theme)
        {
            string id = theme?.backdrop?.Trim();
            return !string.IsNullOrEmpty(id) && Skies.ContainsKey(id) ? id : null;
        }

        /// <summary>True when the theme asks for the space sky (case-insensitive).</summary>
        public static bool WantsSpace(WorldTheme theme)
            => string.Equals(SkyIdOf(theme), BackdropId, System.StringComparison.OrdinalIgnoreCase);

        /// <summary>The runtime material for sky <paramref name="id"/> (one per id, cached); null when the shader is missing.</summary>
        static Material MaterialFor(string id)
        {
            if (s_Materials.TryGetValue(id, out var m) && m != null) return m;
            string shaderName = Skies[id];
            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                GameLogger.Warning($"[SpaceBackdrop] Shader '{shaderName}' not found; is it in Always Included Shaders? Falling back to a solid background.");
                return null;
            }
            m = new Material(shader) { name = $"{id} sky (runtime)" };
            s_Materials[id] = m;
            return m;
        }

        void Awake() => _cam = GetComponent<Camera>();

        void OnEnable() => _nextMeteor = Time.time + Random.Range(1f, 3f);

        void Update()
        {
            if (_active == null) return;
            float now = Time.time;
            _active.SetFloat(SkyTimeId, now);

            if (!_meteors || now < _nextMeteor || _cam == null) return;
            var t = _cam.transform;
            var m = MakeMeteor(t.forward, t.right, t.up, Random.value, Random.value, Random.value, Random.value, Random.value);
            _active.SetVector(MeteorIds[_slot],  new Vector4(m.start.x, m.start.y, m.start.z, now));
            _active.SetVector(MeteorVIds[_slot], new Vector4(m.arc.x, m.arc.y, m.arc.z, m.duration));
            _slot = 1 - _slot;
            _nextMeteor = now + (Random.value < showerChance ? Random.Range(0.25f, 0.6f)
                                                             : Random.Range(meteorInterval.x, meteorInterval.y));
        }

        /// <summary>A shooting star: unit start direction, arc offset added over its life, and duration (s).</summary>
        public readonly struct Meteor
        {
            public readonly Vector3 start;
            public readonly Vector3 arc;
            public readonly float   duration;
            public Meteor(Vector3 start, Vector3 arc, float duration) { this.start = start; this.arc = arc; this.duration = duration; }
        }

        /// <summary>
        /// Builds a shooting star inside the view given by the camera basis. <paramref name="r0"/>..<paramref name="r4"/>
        /// are uniform randoms in [0,1] (passed in so this stays pure and testable). Starts in the upper part of
        /// the view and falls diagonally, travelling 0.25-0.5 rad over 0.6-1.3 s.
        /// </summary>
        public static Meteor MakeMeteor(Vector3 forward, Vector3 right, Vector3 up, float r0, float r1, float r2, float r3, float r4)
        {
            var start = (forward + right * Mathf.Lerp(-0.55f, 0.55f, r0) + up * Mathf.Lerp(0.05f, 0.45f, r1)).normalized;
            float side = r2 < 0.5f ? -1f : 1f;
            var dir = (right * side * Mathf.Lerp(0.4f, 1f, r3) - up * Mathf.Lerp(0.35f, 1f, r4)).normalized;
            dir = Vector3.ProjectOnPlane(dir, start).normalized;            // keep the arc tangent to the sky
            float length   = Mathf.Lerp(0.25f, 0.5f, r3);
            float duration = Mathf.Lerp(0.6f, 1.3f, r4);
            return new Meteor(start, dir * length, duration);
        }
    }
}
