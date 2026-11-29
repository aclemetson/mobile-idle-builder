using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Animated deep-space sky behind the map (stars, nebulae, galaxies, a lensing black hole,
    /// shooting stars), drawn by the procedural <c>MobileIdleBuilder/SpaceSky</c> skybox shader.
    /// <para>
    /// Chosen per world through <see cref="WorldTheme.backdrop"/> (<c>"space"</c>); <see cref="Apply"/>
    /// is called by <see cref="GridRenderer.ApplyWorldTheme"/>, which adds this component to the camera
    /// on first use, so nothing is wired in the scene. Any other backdrop value turns it off and restores
    /// the theme's solid background colour.
    /// </para>
    /// Each frame it feeds the shader its clock and, every few seconds, a shooting star aimed inside the
    /// camera's current view (so the player actually sees them, whichever way the map is turned).
    /// </summary>
    [DisallowMultipleComponent]
    public class SpaceBackdrop : MonoBehaviour
    {
        public const string BackdropId = "space";
        public const string ShaderName = "MobileIdleBuilder/SpaceSky";

        static readonly int SkyTimeId = Shader.PropertyToID("_SkyTime");
        static readonly int[] MeteorIds  = { Shader.PropertyToID("_Meteor0"),  Shader.PropertyToID("_Meteor1")  };
        static readonly int[] MeteorVIds = { Shader.PropertyToID("_Meteor0V"), Shader.PropertyToID("_Meteor1V") };

        [SerializeField] private Vector2 meteorInterval = new(2.5f, 7f);   // seconds between shooting stars
        [SerializeField, Range(0f, 1f)] private float showerChance = 0.12f; // chance the next one follows at once

        static Material _material;
        Camera _cam;
        float  _nextMeteor;
        int    _slot;

        /// <summary>
        /// Shows or hides the space sky on <paramref name="cam"/> for a world theme. Returns true when the
        /// space sky is showing; false means the camera clears to <paramref name="theme"/>'s solid colour
        /// (other backdrop, or the shader is missing from the build).
        /// </summary>
        public static bool Apply(Camera cam, WorldTheme theme)
        {
            if (cam == null || theme == null) return false;
            var sky = cam.GetComponent<SpaceBackdrop>();

            if (WantsSpace(theme) && EnsureMaterial())
            {
                if (sky == null) sky = cam.gameObject.AddComponent<SpaceBackdrop>();
                sky.enabled = true;
                RenderSettings.skybox = _material;
                cam.clearFlags = CameraClearFlags.Skybox;
                return true;
            }

            if (sky != null) sky.enabled = false;
            if (RenderSettings.skybox == _material && _material != null) RenderSettings.skybox = null;
            cam.clearFlags      = CameraClearFlags.SolidColor;
            cam.backgroundColor = theme.backgroundColor;
            return false;
        }

        /// <summary>True when the theme asks for the space sky (case-insensitive).</summary>
        public static bool WantsSpace(WorldTheme theme)
            => theme != null && string.Equals(theme.backdrop?.Trim(), BackdropId, System.StringComparison.OrdinalIgnoreCase);

        static bool EnsureMaterial()
        {
            if (_material != null) return true;
            var shader = Shader.Find(ShaderName);
            if (shader == null)
            {
                GameLogger.Warning($"[SpaceBackdrop] Shader '{ShaderName}' not found; is it in Always Included Shaders? Falling back to a solid background.");
                return false;
            }
            _material = new Material(shader) { name = "SpaceSky (runtime)" };
            return true;
        }

        void Awake() => _cam = GetComponent<Camera>();

        void OnEnable() => _nextMeteor = Time.time + Random.Range(1f, 3f);

        void Update()
        {
            if (_material == null) return;
            float now = Time.time;
            _material.SetFloat(SkyTimeId, now);

            if (now < _nextMeteor || _cam == null) return;
            var t = _cam.transform;
            var m = MakeMeteor(t.forward, t.right, t.up, Random.value, Random.value, Random.value, Random.value, Random.value);
            _material.SetVector(MeteorIds[_slot],  new Vector4(m.start.x, m.start.y, m.start.z, now));
            _material.SetVector(MeteorVIds[_slot], new Vector4(m.arc.x, m.arc.y, m.arc.z, m.duration));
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
