using Unity.Cinemachine;
using Unity.Cinemachine.TargetTracking;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using ETouch = UnityEngine.InputSystem.EnhancedTouch.Touch;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Map camera: input layer and facade over a Cinemachine 3 orbit rig. The camera orbits a ground
    /// pivot. It pans with a one-finger swipe, and a two-finger gesture zooms (pinch), rotates (twist)
    /// or tilts (vertical drag). On desktop the scroll wheel zooms and a middle-mouse drag orbits.
    ///
    /// Rig (built at runtime in Awake, so no scene wiring is needed): a "CameraPivot" transform on the
    /// Y=0 plane, and a CinemachineCamera with CinemachineOrbitalFollow (Sphere orbit) plus
    /// CinemachineHardLookAt, both targeting the pivot. The Main Camera gets a CinemachineBrain in
    /// ManualUpdate mode, which this class updates at the end of its LateUpdate so input and camera
    /// stay on the same frame. Tracking damping is zero so the ground stays under the finger; the
    /// pan glide below is our own.
    ///
    /// Two-finger gestures lock to one component (<see cref="ClassifyTwoFingerGesture"/>): the first
    /// component to pass the slop wins until the fingers lift, so pinch, twist and tilt never fight.
    ///
    /// <see cref="ResetView"/> (the HUD compass) returns to the launch view: Cinemachine's axis
    /// recentering brings yaw and pitch back, while the pivot and FOV are eased here.
    ///
    /// Public API (used by the tutorial, placement controllers, Maxwell's Demon and playtests):
    ///   PanTo(worldPos) / ResumeFollow()  smoothly pan to a world point / clear it
    ///   SetPanLocked(bool)                freeze all camera input (and the compass reset)
    ///   TapThreshold, IsPanning, IsGliding  shared tap-vs-drag discrimination
    ///
    /// Attach to Main Camera. Assign gridRenderer in the Inspector.
    /// </summary>
    [DefaultExecutionOrder(10)]
    public class CameraController : MonoBehaviour
    {
        [SerializeField] private Vector3      offset           = new Vector3(0f, 8f, -6f);
        [SerializeField] private float        minFOV           = 30f;
        [SerializeField] private float        maxFOV           = 80f;
        [SerializeField] private float        zoomSpeed        = 0.05f;   // FOV units per pinch pixel
        [SerializeField] private float        scrollZoom       = 4f;      // FOV units per scroll tick
        [SerializeField] private float        tutorialPanSpeed = 4f;
        [SerializeField] private float        minPitch         = 10f;     // near-horizon (degrees above ground)
        [SerializeField] private float        maxPitch         = 89.5f;   // straight down (kept off 90 so look-at stays stable)
        [SerializeField] private float        rotateSpeedTouch = 0.2f;    // degrees per pixel of two-finger vertical (tilt) move
        [SerializeField] private float        rotateSpeedTwist = 1f;      // yaw degrees per degree of two-finger twist
        [SerializeField] private float        rotateSpeedMouse = 0.2f;    // degrees per pixel of middle-mouse drag
        [SerializeField] private float        panInertiaDamping = 6f;     // higher = pan glide stops sooner after release
        [SerializeField] private float        resetDuration    = 0.35f;   // seconds for the compass reset to settle
        [SerializeField] private GridRenderer gridRenderer;

        /// <summary>Field of view at launch and after a compass reset.</summary>
        public const float DefaultFOV = 60f;

        // ── Player camera preferences (read live from SettingsService) ────────
        private static float PanSensitivity => SettingsService.Instance?.Current?.panSensitivity ?? 1f;
        private static bool  InvertTilt     => SettingsService.Instance?.Current?.invertTilt     ?? false;
        // Default tilt is flipped from the raw drag direction; the invert setting restores it.
        private static float TiltSign       => InvertTilt ? 1f : -1f;

        // ── Shared threshold ─────────────────────────────────────────────────
        /// <summary>
        /// Pixels a finger may move from its press point before the press becomes a pan. The same slop
        /// <see cref="TapGesture"/> uses to rule a press out as a tap (density-aware, at least 20 px).
        /// </summary>
        public static float TapThreshold => TapGesture.SlopPixels;

        /// <summary>
        /// True while the map still glides after a pan was released. A press then only stops the map, so
        /// <see cref="TapGesture"/> does not count it as a tap. Set in LateUpdate (read by the next frame's taps).
        /// </summary>
        public static bool IsGliding { get; private set; }

        // A glide slower than this (world units/s) is not noticeable, so a press then can still tap.
        internal const float GlideTapBlockSpeed = 0.3f;

        // ── Tutorial pan API (matches old IsometricCameraFollow) ─────────────
        public void PanTo(Vector3 worldPos) => _panTarget = worldPos;
        public void ResumeFollow()          => _panTarget = null;

        /// <summary>True while the active pointer gesture qualifies as a drag, not a tap.</summary>
        public bool IsPanning => _isPanActive && _dragAccum > TapThreshold;

        /// <summary>True while camera input is frozen (placement, Maxwell's Demon). The compass is inert then.</summary>
        public bool IsPanLocked => _panLocked;

        public void SetPanLocked(bool locked)
        {
            _panLocked = locked;
            if (locked) CancelReset();
        }

        // ── Two-finger gesture lock ──────────────────────────────────────────
        public enum TwoFingerGesture { None, Pinch, Twist, Tilt }

        // ── Orbit state ──────────────────────────────────────────────────────
        // Pivot is authoritative here and pushed to the pivot transform. Yaw and pitch live in the
        // OrbitalFollow axes once the rig exists (recentering animates them there); the fields are the
        // fallback when there is no rig (edit-mode tests).
        private Vector3 _pivot;     // focal point on the Y=0 ground plane
        private float   _yaw;       // degrees around Y; +yaw swings the camera toward +X
        private float   _pitch;     // degrees above ground (clamped minPitch..maxPitch)
        private float   _launchYaw, _launchPitch;
        private float   _fov = DefaultFOV;

        // ── Cinemachine rig ──────────────────────────────────────────────────
        private Camera                   _cam;
        private CinemachineBrain         _brain;
        private CinemachineCamera        _vcam;
        private CinemachineOrbitalFollow _orbit;
        private Transform                _pivotTarget;

        // ── Gesture state ────────────────────────────────────────────────────
        private Vector2  _panPrev;
        private Vector2  _pressStart;
        private bool     _isPanActive;
        private bool     _panLocked;
        private bool     _pressOverUI;
        private float    _dragAccum;
        private Vector3? _panTarget;
        private Vector2  _mouseOrbitPrev;
        private bool     _isMouseOrbiting;
        private Vector3  _panVelocity;   // world units/sec, drives inertial glide after a pan release

        private bool             _twoFingerActive;
        private int              _touchIdA, _touchIdB;
        private Vector2          _twoStartA, _twoStartB, _twoPrevA, _twoPrevB;
        private TwoFingerGesture _twoGesture;

        // ── Compass reset ────────────────────────────────────────────────────
        private bool    _resetting;
        private Vector3 _resetPivotVel;
        private float   _resetFovVel;

        // ── Background / resume (#222) ───────────────────────────────────────
        // Longest frame the inertial glide integrates. The first frame after a resume can report
        // the whole time spent in background, which would otherwise fling the camera.
        internal const float MaxGlideDelta = 0.1f;
        // Frames after a resume during which input is ignored, so stale touch positions from
        // the gesture that backgrounded the app (e.g. swipe-home) cannot produce a drag.
        internal const int ResumeGuardFrames = 2;

        private bool    _suspended;
        private Vector3 _suspendPivot;
        private float   _suspendYaw, _suspendPitch, _suspendFov;
        private int     _resumeGuard;

        // ── Lifecycle ────────────────────────────────────────────────────────

        void Awake()
        {
            _cam              = GetComponent<Camera>();
            _cam.orthographic = false;
            _cam.fieldOfView  = DefaultFOV;

            // Seed launch yaw/pitch from the configured offset so the launch view matches the old fixed angle.
            float horizLen = new Vector2(offset.x, offset.z).magnitude;
            _launchPitch   = Mathf.Clamp(Mathf.Atan2(offset.y, horizLen) * Mathf.Rad2Deg, minPitch, maxPitch);
            _launchYaw     = Mathf.Atan2(offset.x, -offset.z) * Mathf.Rad2Deg;
            _yaw           = _launchYaw;
            _pitch         = _launchPitch;

            BuildRig();
        }

        void OnEnable()  => EnhancedTouchSupport.Enable();

        void OnDisable()
        {
            IsGliding = false;
            EnhancedTouchSupport.Disable();
        }

        void Start()
        {
            _pivot = GridCentre();
            ApplyRig(snap: true);
        }

        /// <summary>
        /// Builds the Cinemachine rig: a pivot transform, a CinemachineCamera orbiting it, and a brain on
        /// this camera that we update by hand. Recentering is off (no auto-recenter); <see cref="ResetView"/>
        /// triggers it on demand.
        /// </summary>
        private void BuildRig()
        {
            _brain = GetComponent<CinemachineBrain>();
            if (_brain == null) _brain = gameObject.AddComponent<CinemachineBrain>();
            _brain.UpdateMethod      = CinemachineBrain.UpdateMethods.ManualUpdate;
            _brain.BlendUpdateMethod = CinemachineBrain.BrainUpdateMethods.LateUpdate;
            _brain.IgnoreTimeScale   = true;
            _brain.DefaultBlend      = new CinemachineBlendDefinition(CinemachineBlendDefinition.Styles.Cut, 0f);

            _pivotTarget = new GameObject("CameraPivot").transform;

            var rigGo = new GameObject("CM_MapCamera");
            _vcam  = rigGo.AddComponent<CinemachineCamera>();
            _orbit = rigGo.AddComponent<CinemachineOrbitalFollow>();
            rigGo.AddComponent<CinemachineHardLookAt>();

            _vcam.Follow = _pivotTarget;
            _vcam.LookAt = _pivotTarget;
            var lens = _vcam.Lens;
            lens.FieldOfView    = DefaultFOV;
            lens.NearClipPlane  = _cam.nearClipPlane;
            lens.FarClipPlane   = _cam.farClipPlane;
            _vcam.Lens = lens;

            _orbit.OrbitStyle = CinemachineOrbitalFollow.OrbitStyles.Sphere;
            _orbit.Radius     = offset.magnitude;
            _orbit.RecenteringTarget = CinemachineOrbitalFollow.ReferenceFrames.AxisCenter;

            var tracker = _orbit.TrackerSettings;
            tracker.BindingMode     = BindingMode.WorldSpace;
            tracker.PositionDamping = Vector3.zero;
            tracker.RotationDamping = Vector3.zero;
            _orbit.TrackerSettings  = tracker;

            var recenter = new InputAxis.RecenteringSettings { Enabled = false, Wait = 0f, Time = resetDuration };
            _orbit.HorizontalAxis = new InputAxis
            {
                Value = ToAxisYaw(_launchYaw), Center = ToAxisYaw(_launchYaw),
                Range = new Vector2(-180f, 180f), Wrap = true, Recentering = recenter,
            };
            _orbit.VerticalAxis = new InputAxis
            {
                Value = _launchPitch, Center = _launchPitch,
                Range = new Vector2(minPitch, maxPitch), Wrap = false, Recentering = recenter,
            };
        }

        void OnDestroy()
        {
            if (_vcam != null)        Destroy(_vcam.gameObject);
            if (_pivotTarget != null) Destroy(_pivotTarget.gameObject);
        }

        void OnApplicationPause(bool paused) { if (paused) Suspend(); else Resume(); }
        void OnApplicationFocus(bool focused) { if (focused) Resume(); else Suspend(); }

        /// <summary>
        /// Called when the app loses focus or is backgrounded (both events fire; idempotent).
        /// Remembers where the camera was left and drops any in-flight gesture or glide: the
        /// release of a gesture that backgrounds the app (swipe-home) never reaches us.
        /// </summary>
        internal void Suspend()
        {
            if (_suspended) return;
            _suspended    = true;
            _suspendPivot = _pivot;
            _suspendYaw   = Yaw;
            _suspendPitch = Pitch;
            _suspendFov   = _fov;
            ResetGesture();
            CancelReset();
        }

        /// <summary>Puts the camera back where it was left and briefly ignores input.</summary>
        internal void Resume()
        {
            if (!_suspended) return;
            _suspended = false;
            _pivot     = _suspendPivot;
            Yaw        = _suspendYaw;
            Pitch      = _suspendPitch;
            if (_suspendFov > 0f) _fov = _suspendFov;
            ResetGesture();
            _resumeGuard = ResumeGuardFrames;
            if (_vcam != null) _vcam.PreviousStateIsValid = false;
            ApplyRig(snap: true);
        }

        private void ResetGesture()
        {
            _isPanActive     = false;
            _isMouseOrbiting = false;
            _twoFingerActive = false;
            _dragAccum       = 0f;
            _panVelocity     = Vector3.zero;
        }

        internal Vector3 Pivot       => _pivot;
        internal Vector3 PanVelocity => _panVelocity;
        internal bool    IsSuspended => _suspended;

        /// <summary>Current yaw in degrees (0 = launch "north"); the HUD compass needle follows it.</summary>
        public float YawDegrees => Yaw;

        /// <summary>True when the view is already at (or very near) the launch view, so the compass can dim.</summary>
        public bool IsAtDefaultView =>
            !_resetting
            && Mathf.Abs(Mathf.DeltaAngle(Yaw, _launchYaw)) < 1f
            && Mathf.Abs(Pitch - _launchPitch) < 1f
            && Mathf.Abs(_fov - DefaultFOV) < 1f
            && (_pivot - GridCentre()).sqrMagnitude < 0.25f;

        void LateUpdate()
        {
            if (_resumeGuard > 0)
            {
                _resumeGuard--;
                ResetGesture();
                ApplyRig(snap: true);
                return;
            }

            bool gotInput = HandleSwipePan();
            gotInput |= HandleTwoFinger();
            gotInput |= HandleScrollZoom();
            gotInput |= HandleMouseOrbit();
            if (gotInput) CancelReset();

            // Inertial glide: after a pan release, keep drifting and decelerate so the map
            // feels natural rather than snapping to a dead stop. Suppressed while actively
            // panning, locked, or following a tutorial pan.
            if (!_isPanActive && !_panLocked && !_panTarget.HasValue && _panVelocity.sqrMagnitude > 1e-4f)
            {
                float dt     = GlideDelta(Time.unscaledDeltaTime);
                _pivot       = ClampPivot(_pivot + _panVelocity * dt);
                _panVelocity = DecayVelocity(_panVelocity, panInertiaDamping, dt);
                if (_panVelocity.sqrMagnitude < 1e-4f) _panVelocity = Vector3.zero;
            }

            // Smooth tutorial pan toward the requested focal point.
            if (_panTarget.HasValue)
                _pivot = Vector3.Lerp(_pivot, _panTarget.Value, tutorialPanSpeed * Time.unscaledDeltaTime);

            if (_resetting) StepReset();

            IsGliding = !_isPanActive && _panVelocity.sqrMagnitude > GlideTapBlockSpeed * GlideTapBlockSpeed;

            ApplyRig(snap: false);
        }

        // ── Compass reset ────────────────────────────────────────────────────

        /// <summary>
        /// Smoothly returns to the launch view: launch yaw and tilt (Cinemachine axis recentering),
        /// default zoom, and the pivot back on the grid centre. Ignored while camera input is locked.
        /// Any new camera gesture cancels it.
        /// </summary>
        public void ResetView()
        {
            if (_panLocked) return;
            _panTarget     = null;
            _panVelocity   = Vector3.zero;
            _resetPivotVel = Vector3.zero;
            _resetFovVel   = 0f;
            _resetting     = true;

            if (_orbit != null)
            {
                _orbit.HorizontalAxis.TriggerRecentering();
                _orbit.VerticalAxis.TriggerRecentering();
            }
            else
            {
                _yaw   = _launchYaw;
                _pitch = _launchPitch;
            }
        }

        private void StepReset()
        {
            float dt     = GlideDelta(Time.unscaledDeltaTime);
            float smooth = resetDuration * 0.5f;
            _pivot = Vector3.SmoothDamp(_pivot, GridCentre(), ref _resetPivotVel, smooth, Mathf.Infinity, dt);
            _fov   = Mathf.SmoothDamp(_fov, DefaultFOV, ref _resetFovVel, smooth, Mathf.Infinity, dt);

            bool settled = (_pivot - GridCentre()).sqrMagnitude < 1e-4f
                           && Mathf.Abs(_fov - DefaultFOV) < 0.01f
                           && Mathf.Abs(Mathf.DeltaAngle(Yaw, _launchYaw)) < 0.05f
                           && Mathf.Abs(Pitch - _launchPitch) < 0.05f;
            if (settled)
            {
                _pivot     = GridCentre();
                _fov       = DefaultFOV;
                _resetting = false;
            }
        }

        private void CancelReset()
        {
            if (!_resetting) return;
            _resetting = false;
            if (_orbit != null)
            {
                _orbit.HorizontalAxis.CancelRecentering();
                _orbit.VerticalAxis.CancelRecentering();
            }
        }

        // ── Swipe pan ────────────────────────────────────────────────────────

        private bool HandleSwipePan()
        {
            if (_panLocked) { _isPanActive = false; return false; }

            // Two-finger gestures are owned by zoom/rotate/tilt; skip single-finger pan
            // and cancel any inertial glide so the map doesn't drift meanwhile.
            if (ActiveTouchCount() >= 2)
            {
                _isPanActive = false;
                _panVelocity = Vector3.zero;
                return false;
            }

            bool moved = false;

            if (InputUtils.WasPointerPressed())
            {
                _panPrev     = InputUtils.GetPointerPosition();
                _pressStart  = _panPrev;
                // A press that starts on a menu/panel/button must never pan the map.
                _pressOverUI = UIInputBlocker.IsPointerOverUI(_panPrev);
                _isPanActive = !_pressOverUI;
                _dragAccum   = 0f;
                _panVelocity = Vector3.zero; // touching down halts any inertial glide
            }

            if (InputUtils.IsPointerHeld() && _isPanActive)
            {
                Vector2 cur = InputUtils.GetPointerPosition();
                // Farthest distance from the press point (not the summed path), the same measure
                // TapGesture uses, so a press can't both pan the map and count as a tap.
                _dragAccum = Mathf.Max(_dragAccum, Vector2.Distance(cur, _pressStart));

                if (_dragAccum > TapThreshold)
                {
                    // Player manually panning cancels any active tutorial pan
                    _panTarget = null;
                    moved      = true;

                    Vector3 prevGround = ScreenToGround(_panPrev);
                    Vector3 curGround  = ScreenToGround(cur);
                    // negative so the grid follows the finger; scaled by the sensitivity preference
                    Vector3 worldDelta = (prevGround - curGround) * PanSensitivity;

                    _pivot = ClampPivot(_pivot + worldDelta);

                    // Track a smoothed velocity so releasing the drag flings the map.
                    if (Time.unscaledDeltaTime > 0f)
                    {
                        Vector3 instantV = worldDelta / Time.unscaledDeltaTime;
                        _panVelocity = Vector3.Lerp(_panVelocity, instantV, 0.5f);
                    }
                }

                _panPrev = cur;
            }

            if (InputUtils.WasPointerReleased())
                _isPanActive = false; // _panVelocity persists -> inertial glide in LateUpdate

            return moved;
        }

        // ── Two-finger zoom / twist / tilt (EnhancedTouch) ────────────────────

        private bool HandleTwoFinger()
        {
            if (!EnhancedTouchSupport.enabled) return false;
            var touches = ETouch.activeTouches;
            if (touches.Count < 2) { _twoFingerActive = false; return false; }

            var a = touches[0];
            var b = touches[1];
            Vector2 posA = a.screenPosition;
            Vector2 posB = b.screenPosition;

            // A new pair of fingers (or a finger swap) restarts the gesture and its lock.
            if (!_twoFingerActive || a.touchId != _touchIdA || b.touchId != _touchIdB)
            {
                _twoFingerActive = true;
                _touchIdA   = a.touchId;
                _touchIdB   = b.touchId;
                _twoStartA  = _twoPrevA = posA;
                _twoStartB  = _twoPrevB = posB;
                _twoGesture = TwoFingerGesture.None;
                return false;
            }

            if (_twoGesture == TwoFingerGesture.None)
            {
                float spacing = Vector2.Distance(posA, posB) - Vector2.Distance(_twoStartA, _twoStartB);
                float radius  = 0.25f * (Vector2.Distance(posA, posB) + Vector2.Distance(_twoStartA, _twoStartB));
                float twistArc = SignedAngleDelta(_twoStartA, _twoStartB, posA, posB) * Mathf.Deg2Rad * radius;
                float tilt    = ((posA.y + posB.y) - (_twoStartA.y + _twoStartB.y)) * 0.5f;
                _twoGesture   = ClassifyTwoFingerGesture(spacing, twistArc, tilt, TapThreshold);
                // Pinch while the camera is locked still zooms; twist and tilt stay frozen.
            }

            bool changed = false;
            switch (_twoGesture)
            {
                case TwoFingerGesture.Pinch:
                {
                    float prevDist = Vector2.Distance(_twoPrevA, _twoPrevB);
                    float currDist = Vector2.Distance(posA, posB);
                    if (prevDist > 0f)
                    {
                        _fov    = Mathf.Clamp(_fov - (currDist - prevDist) * zoomSpeed, minFOV, maxFOV);
                        changed = true;
                    }
                    break;
                }
                case TwoFingerGesture.Twist when !_panLocked:
                    Yaw       += SignedAngleDelta(_twoPrevA, _twoPrevB, posA, posB) * rotateSpeedTwist;
                    _panTarget = null; // manual rotate cancels any tutorial pan
                    changed    = true;
                    break;
                case TwoFingerGesture.Tilt when !_panLocked:
                {
                    float centroidDeltaY = ((posA.y + posB.y) - (_twoPrevA.y + _twoPrevB.y)) * 0.5f;
                    Pitch     += centroidDeltaY * rotateSpeedTouch * TiltSign;
                    _panTarget = null;
                    changed    = true;
                    break;
                }
            }

            _twoPrevA = posA;
            _twoPrevB = posB;
            return changed;
        }

        /// <summary>
        /// Decides which single component a two-finger gesture is, from how far it has moved since the
        /// second finger landed: the change in finger spacing (pinch, px), the twist as arc length at the
        /// fingers' radius (px), and the vertical movement of their midpoint (tilt, px). Returns None until
        /// one passes <paramref name="slopPixels"/>, then the largest. Pure function (unit-tested).
        /// </summary>
        public static TwoFingerGesture ClassifyTwoFingerGesture(
            float spacingDeltaPx, float twistArcPx, float tiltDeltaPx, float slopPixels)
        {
            float pinch = Mathf.Abs(spacingDeltaPx);
            float twist = Mathf.Abs(twistArcPx);
            float tilt  = Mathf.Abs(tiltDeltaPx);
            float max   = Mathf.Max(pinch, Mathf.Max(twist, tilt));
            if (max < slopPixels) return TwoFingerGesture.None;
            if (max == pinch) return TwoFingerGesture.Pinch;
            return max == twist ? TwoFingerGesture.Twist : TwoFingerGesture.Tilt;
        }

        // ── Scroll zoom + middle-mouse orbit (desktop) ────────────────────────

        private bool HandleScrollZoom()
        {
            if (Mouse.current == null) return false;
            float scroll = Mouse.current.scroll.y.ReadValue();
            if (Mathf.Abs(scroll) <= 0.01f) return false;
            _fov = Mathf.Clamp(_fov - scroll * scrollZoom, minFOV, maxFOV);
            return true;
        }

        private bool HandleMouseOrbit()
        {
            if (_panLocked) { _isMouseOrbiting = false; return false; }
            if (Mouse.current == null) return false;

            bool changed = false;
            if (Mouse.current.middleButton.wasPressedThisFrame)
            {
                _mouseOrbitPrev  = Mouse.current.position.ReadValue();
                _isMouseOrbiting = true;
            }

            if (_isMouseOrbiting && Mouse.current.middleButton.isPressed)
            {
                Vector2 cur    = Mouse.current.position.ReadValue();
                Vector2 cDelta = cur - _mouseOrbitPrev;
                if (cDelta.sqrMagnitude > 0f)
                {
                    Yaw       += cDelta.x * rotateSpeedMouse;
                    Pitch     += cDelta.y * rotateSpeedMouse * TiltSign;
                    _panTarget = null; // manual rotate cancels any tutorial pan
                    changed    = true;
                }
                _mouseOrbitPrev = cur;
            }

            if (Mouse.current.middleButton.wasReleasedThisFrame)
                _isMouseOrbiting = false;
            return changed;
        }

        // ── Helpers ──────────────────────────────────────────────────────────

        // Cinemachine's horizontal axis turns the other way from our yaw (+axis swings toward -X).
        private static float ToAxisYaw(float yaw) => -yaw;

        private float Yaw
        {
            get => _orbit != null ? -_orbit.HorizontalAxis.Value : _yaw;
            set
            {
                if (_orbit != null) _orbit.HorizontalAxis.Value = Mathf.Repeat(ToAxisYaw(value) + 180f, 360f) - 180f;
                else _yaw = value;
            }
        }

        private float Pitch
        {
            get => _orbit != null ? _orbit.VerticalAxis.Value : _pitch;
            set
            {
                float v = Mathf.Clamp(value, minPitch, maxPitch);
                if (_orbit != null) _orbit.VerticalAxis.Value = v;
                else _pitch = v;
            }
        }

        /// <summary>
        /// Signed change in the angle of the vector between two fingers, in degrees
        /// (the "twist" of a two-finger gesture). Positive = counter-clockwise. Pure
        /// function so it stays orthogonal to pinch spacing and is unit-testable.
        /// </summary>
        public static float SignedAngleDelta(Vector2 prevA, Vector2 prevB, Vector2 curA, Vector2 curB)
        {
            Vector2 prev = prevB - prevA;
            Vector2 cur  = curB  - curA;
            if (prev.sqrMagnitude < 1e-6f || cur.sqrMagnitude < 1e-6f) return 0f;
            return Vector2.SignedAngle(prev, cur);
        }

        /// <summary>
        /// One step of exponential velocity decay toward zero. Pure function (unit-tested).
        /// </summary>
        public static Vector3 DecayVelocity(Vector3 velocity, float damping, float dt)
            => Vector3.Lerp(velocity, Vector3.zero, Mathf.Clamp01(damping * dt));

        /// <summary>
        /// Frame delta used by the inertial glide, capped at <see cref="MaxGlideDelta"/> so a
        /// long hitch (e.g. the first frame after resuming from background) cannot fling the
        /// camera. Pure function (unit-tested).
        /// </summary>
        public static float GlideDelta(float dt) => Mathf.Clamp(dt, 0f, MaxGlideDelta);

        /// <summary>
        /// Pushes pivot and zoom into the Cinemachine rig and updates the brain, so the camera matches
        /// this frame's input. <paramref name="snap"/> skips any damping (launch, resume).
        /// </summary>
        private void ApplyRig(bool snap)
        {
            if (_vcam == null || _pivotTarget == null || _brain == null) return;
            _pivotTarget.position = _pivot;
            var lens = _vcam.Lens;
            lens.FieldOfView = _fov;
            _vcam.Lens = lens;
            if (snap) _vcam.PreviousStateIsValid = false;
            _brain.ManualUpdate();
        }

        /// <summary>Centre of the current grid on the ground plane (the launch and compass-reset pivot).</summary>
        private Vector3 GridCentre()
        {
            if (gridRenderer == null) return Vector3.zero;
            float cx = (gridRenderer.Width  - 1) * gridRenderer.CellSize * 0.5f;
            float cz = (gridRenderer.Height - 1) * gridRenderer.CellSize * 0.5f;
            return new Vector3(cx, 0f, cz);
        }

        /// <summary>Number of fingers on the screen now.</summary>
        private static int ActiveTouchCount() => InputUtils.ActiveTouchCount();

        /// <summary>
        /// Projects a screen-space point onto the Y=0 ground plane.
        /// Returns the current pivot if the ray is degenerate (near-horizontal view).
        /// </summary>
        private Vector3 ScreenToGround(Vector2 screenPos)
        {
            var ray = _cam.ScreenPointToRay(new Vector3(screenPos.x, screenPos.y, 0f));
            if (Mathf.Abs(ray.direction.y) < 0.0001f) return _pivot;
            float t = -ray.origin.y / ray.direction.y;
            return ray.origin + ray.direction * t;
        }

        /// <summary>
        /// Clamps the ground pivot so it stays within the grid bounds plus a small margin.
        /// </summary>
        private Vector3 ClampPivot(Vector3 pivot)
        {
            if (gridRenderer == null) return pivot;

            float cs     = gridRenderer.CellSize;
            float maxX   = (gridRenderer.Width  - 1) * cs;
            float maxZ   = (gridRenderer.Height - 1) * cs;
            float margin = cs * 2f;

            pivot.x = Mathf.Clamp(pivot.x, -margin, maxX + margin);
            pivot.y = 0f;
            pivot.z = Mathf.Clamp(pivot.z, -margin, maxZ + margin);
            return pivot;
        }
    }
}
