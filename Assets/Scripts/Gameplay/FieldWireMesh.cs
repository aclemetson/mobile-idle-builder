using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Draws a resource field's tile overlay and makes it react when the field yields a particle.
    ///
    /// The shipped look (<see cref="FieldVisualStyle.WireGrid"/>) is a noise-fluctuating wire mesh built by
    /// <see cref="FieldWireMeshBuilder"/> and animated in the <c>MobileIdleBuilder/FieldWireMesh</c> shader;
    /// a tap writes a decaying <c>_BounceAmp</c> envelope (see <see cref="WireBounce"/>).
    ///
    /// The "flowing energy" concepts (Vortex..FlowLattice, picked with <see cref="FieldVisualStyleSetting"/>)
    /// use a shared static mesh from <see cref="FieldEnergyMeshBuilder"/> and the
    /// <c>MobileIdleBuilder/FieldEnergy</c> shader. Here we only advance a flow clock (sped up briefly by a
    /// pop) and write the pop envelope; all motion is on the GPU.
    ///
    /// Added in <see cref="FieldGenerator.OccupyAndSpawn"/>. Both shaders are force-included via
    /// GraphicsSettings' Always Included Shaders, so the in-code materials are safe in device builds.
    /// </summary>
    public class FieldWireMesh : MonoBehaviour
    {
        private const int   Resolution      = 10;     // cells per side -> 11x11 grid points
        private const float InitialBounce   = 0.18f;  // peak Y displacement on tap (world units)
        private const float DecayRate       = 5f;     // how fast the bounce settles
        private const float SettleThreshold = 0.001f; // below this we stop writing and idle
        private const float SurfaceYOffset  = -0.47f; // field GO sits at y=0.5; lift mesh just above the tile

        private const float PopDecayRate   = 3.2f;   // concept pop envelope decay (slower than the wire bounce)
        private const float PopSpeedBoost  = 2.5f;   // flow runs this much faster at the peak of a pop

        private static readonly int BounceAmpId = Shader.PropertyToID("_BounceAmp");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int StyleId     = Shader.PropertyToID("_Style");
        private static readonly int FlowTimeId  = Shader.PropertyToID("_FlowTime");
        private static readonly int PulseId     = Shader.PropertyToID("_Pulse");
        private static readonly int PulseAgeId  = Shader.PropertyToID("_PulseAge");

        private Color      _fieldColor;
        private float      _cellSize;
        private int        _variant;
        private bool       _initialized;

        private FieldVisualStyle _style;
        private GameObject _meshGO;
        private Material   _material;
        private float      _bounceElapsed = Mathf.Infinity; // Infinity == not bouncing
        private float      _flowTime;

        /// <summary>The style this field is currently drawn with.</summary>
        public FieldVisualStyle Style => _style;

        /// <summary>
        /// Builds the overlay, sizes it to the cell, and tints it with the field colour.
        /// <paramref name="variant"/> (from the grid cell) picks the concept when the setting is Mixed.
        /// The renderer lives on a child GameObject because the field GO already carries a
        /// ParticleSystemRenderer (FieldEffect), and Unity forbids two renderers on one object.
        /// </summary>
        public void Initialize(Color fieldColor, float cellSize, int variant = 0)
        {
            _fieldColor  = fieldColor;
            _cellSize    = cellSize;
            _variant     = variant;
            _initialized = true;
            _flowTime    = (variant & 0xFF) * 0.37f;   // neighbours don't move in lockstep
            Build();
        }

        void OnEnable()  => FieldVisualStyleSetting.Changed += Rebuild;
        void OnDisable() => FieldVisualStyleSetting.Changed -= Rebuild;

        private void Rebuild()
        {
            if (!_initialized) return;
            if (_meshGO != null) Destroy(_meshGO);
            if (_material != null) Destroy(_material);
            _meshGO = null;
            _material = null;
            Build();
        }

        private void Build()
        {
            _style = FieldVisualStyleSetting.Resolve(_variant);

            _meshGO = new GameObject(_style == FieldVisualStyle.WireGrid ? "WireMesh" : "FieldEnergy");
            _meshGO.transform.SetParent(transform, worldPositionStays: false);
            _meshGO.transform.localPosition = new Vector3(0f, SurfaceYOffset, 0f);

            var filter   = _meshGO.AddComponent<MeshFilter>();
            var renderer = _meshGO.AddComponent<MeshRenderer>();
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows    = false;
            renderer.lightProbeUsage   = LightProbeUsage.Off;

            string shaderName;
            if (_style == FieldVisualStyle.WireGrid)
            {
                filter.sharedMesh = FieldWireMeshBuilder.Build(Resolution, _cellSize);
                shaderName = "MobileIdleBuilder/FieldWireMesh";
            }
            else
            {
                // concept meshes are in unit-tile space and shared between fields
                filter.sharedMesh = FieldEnergyMeshBuilder.GetShared(_style);
                _meshGO.transform.localScale = Vector3.one * _cellSize;
                shaderName = "MobileIdleBuilder/FieldEnergy";
            }

            var shader = Shader.Find(shaderName);
            if (shader == null)
            {
                GameLogger.Warning($"[FieldWireMesh] Shader '{shaderName}' not found — field overlay disabled.");
                return;
            }

            _material = new Material(shader);
            _material.SetColor(BaseColorId, new Color(_fieldColor.r, _fieldColor.g, _fieldColor.b, 1f));
            if (_style == FieldVisualStyle.WireGrid)
            {
                _material.SetFloat(BounceAmpId, 0f);
            }
            else
            {
                _material.SetFloat(StyleId, (float)_style);
                _material.SetFloat(FlowTimeId, _flowTime);
                _material.SetFloat(PulseId, 0f);
                _material.SetFloat(PulseAgeId, 10f);
            }
            renderer.material = _material;
        }

        /// <summary>Kicks off a bounce / pop (called when the field yields a particle).</summary>
        public void TriggerBounce() => _bounceElapsed = 0f;

        void Update()
        {
            if (_material == null) return;

            if (_style != FieldVisualStyle.WireGrid)
            {
                float pulse = 0f;
                if (!float.IsInfinity(_bounceElapsed))
                {
                    _bounceElapsed += Time.deltaTime;
                    pulse = WireBounce.Amplitude(_bounceElapsed, 1f, PopDecayRate);
                    if (pulse <= SettleThreshold)
                    {
                        pulse = 0f;
                        _bounceElapsed = Mathf.Infinity;
                    }
                }
                _flowTime += Time.deltaTime * (1f + PopSpeedBoost * pulse);
                _material.SetFloat(FlowTimeId, _flowTime);
                _material.SetFloat(PulseId, pulse);
                _material.SetFloat(PulseAgeId, float.IsInfinity(_bounceElapsed) ? 10f : _bounceElapsed);
                return;
            }

            if (float.IsInfinity(_bounceElapsed)) return;

            _bounceElapsed += Time.deltaTime;
            float amp = WireBounce.Amplitude(_bounceElapsed, InitialBounce, DecayRate);
            if (amp <= SettleThreshold)
            {
                amp            = 0f;
                _bounceElapsed = Mathf.Infinity; // settle and stop writing
            }
            _material.SetFloat(BounceAmpId, amp);
        }

        void OnDestroy()
        {
            if (_material != null) Destroy(_material);
        }
    }
}
