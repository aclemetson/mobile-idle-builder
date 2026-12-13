using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Items going into buildings (owner request 2026-12-06): instead of vanishing at the end of a belt or a stream
    /// bank, the item itself (its own visual, handed over by <see cref="ConveyorVisualizer"/> from
    /// <see cref="BeltIntakeLog"/>) slides to the building's centre over <see cref="Seconds"/>, shrinking as it goes,
    /// with a short fading trail, a ring of light at the port it crosses and a burst of sparks in its colour where it
    /// vanishes. Into Maxwell's Demon it instead rides the feed of the belt it came from, at belt speed, and shrinks
    /// into the gate (<see cref="EntropySinkStructure"/>), which sends the sorted orb up into a chamber.
    /// <para>
    /// Cheap on phones: one shared particle system for every spark, pooled trails and rings, at most
    /// <see cref="MaxFlights"/> items in flight (past that an item vanishes as before, sparks only), sparks and rings
    /// throttled per building, and no trails or rings when the camera is far away. Creates itself; no scene wiring.
    /// Biology has no belts: its deliveries fly through <see cref="FeedingVisualizer"/>.
    /// </para>
    /// </summary>
    public class ItemIntakeAnimator : MonoBehaviour
    {
        public const float Seconds     = 0.5f;
        public const int   MaxFlights  = 96;
        const int   MaxRings     = 24;
        const float TrailSeconds = 0.22f;
        const float RingSeconds  = 0.3f;
        const float SparkGap     = 0.1f;    // per building, seconds between spark bursts
        const float RingGap      = 0.12f;   // per port
        const int   SparkCount   = 7;
        const float ItemY        = 0.3f;    // belt items ride at this height (ConveyorVisualizer)
        const float TargetY      = 0.45f;   // into the building's body
        const float FarDistance  = 60f;     // camera distance (world units) past which trails and rings are skipped
        const string GlowShader  = "MobileIdleBuilder/EnergyGlow";
        const string FxShader    = "MobileIdleBuilder/IntakeFx";

        public static ItemIntakeAnimator Instance { get; private set; }

        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        static readonly int ColorId     = Shader.PropertyToID("_Color");

        struct Flight
        {
            public GameObject Item;
            public ConveyorVisualizer Owner;
            public int     ItemId;
            public Entity  Building;
            public Vector3 From, To, StartScale;   // grid-local
            public float   Age;
            public Color   Color;
            public BeltItemVisuals.Facing Facing;
            public TrailRenderer Trail;
            // Into the Demon: along a feed at belt speed.
            public EntropySinkStructure Demon;
            public int   Inlet;
            public float Cells, Length;
            public Vector3 Offset;                  // from the feed's start to where the item was, faded out over the first cells
        }

        struct Ring
        {
            public Transform T;
            public MeshRenderer R;
            public float Age, Radius;
            public Color Color;
        }

        struct FadingTrail { public TrailRenderer Trail; public float Until; }

        // An item growing out of a building (the reverse of an intake). ConveyorVisualizer still places it on its
        // belt every frame and asks Emerging() how far out of the building it is yet.
        struct Outgoing { public Vector3 From; public float Age; public TrailRenderer Trail; }

        readonly List<Flight>       _flights = new();
        readonly List<Ring>         _rings   = new();
        readonly Stack<Transform>   _freeRings  = new();
        readonly Stack<TrailRenderer> _freeTrails = new();
        readonly List<FadingTrail>  _fading  = new();
        readonly Dictionary<GameObject, Outgoing> _outgoing = new();
        readonly List<GameObject>   _outKeys = new();
        readonly Dictionary<Entity, float>       _lastSpark = new();
        readonly Dictionary<(int, int, int), float> _lastRing = new();
        readonly Dictionary<int, Color> _colors = new();

        ParticleSystem _sparks;
        Material _sparkMat, _trailMat, _ringMat;
        Mesh     _ringMesh;
        MaterialPropertyBlock _mpb;
        Transform _root;
        Camera _cam;
        float  _lastPhase = -1f;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Create() => DontDestroyOnLoad(new GameObject(nameof(ItemIntakeAnimator), typeof(ItemIntakeAnimator)));

        void Awake()
        {
            if (Instance != null && Instance != this) { Destroy(gameObject); return; }
            Instance = this;
            _root = transform;
            _mpb  = new MaterialPropertyBlock();
        }

        void OnEnable()
        {
            // A script reload while playing clears statics but keeps this object, and runs OnEnable (not Awake) again.
            if (Instance == null) Instance = this;
            _root = transform;
            _mpb ??= new MaterialPropertyBlock();
            SettingsService.AccessibilityChanged += OnAccessibilityChanged;
        }

        void OnDisable() => SettingsService.AccessibilityChanged -= OnAccessibilityChanged;
        void OnAccessibilityChanged(SettingsData s) => _colors.Clear();   // colour-blind mode recolours items

        void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_sparkMat != null) Destroy(_sparkMat);
            if (_trailMat != null) Destroy(_trailMat);
            if (_ringMat  != null) Destroy(_ringMat);
            if (_ringMesh != null) Destroy(_ringMesh);
        }

        // ── Pure helpers (tested) ─────────────────────────────────────────────

        /// <summary>How far along its path an item is at time fraction <paramref name="t"/>: half belt speed at first,
        /// speeding up as it is drawn in.</summary>
        public static float Travel(float t)
        {
            t = Mathf.Clamp01(t);
            return 0.5f * t + 0.5f * t * t;
        }

        /// <summary>The item's size at fraction <paramref name="t"/> of its path: whole at the start (still readable),
        /// collapsing to nothing at the end.</summary>
        public static float Shrink(float t)
        {
            t = Mathf.Clamp01(t);
            return 1f - t * t;
        }

        /// <summary>Outgoing, the intake run backwards: how far from the building centre toward its belt place an
        /// item is at time fraction <paramref name="t"/> (fast out of the building, easing onto the belt).</summary>
        public static float EmergeTravel(float t) => 1f - Travel(1f - t);

        /// <summary>Outgoing size at fraction <paramref name="t"/>: nothing at the centre, whole on the belt.</summary>
        public static float Grow(float t) => Shrink(1f - t);

        /// <summary>Intakes and outgoing items in flight together; both count against <see cref="MaxFlights"/>.</summary>
        public int InFlight => _flights.Count + _outgoing.Count;

        // ── Launch ────────────────────────────────────────────────────────────

        /// <summary>
        /// Plays one intake. <paramref name="item"/> is the item's own visual, taken off the belt (null when it had
        /// none). Returns false when it did not take the visual; the caller then pools it at once.
        /// </summary>
        internal bool Launch(ConveyorVisualizer owner, GameObject item, in BeltTick.Intake intake)
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (owner == null || world == null || !world.IsCreated) return false;
            var em = world.EntityManager;
            float cs = owner.CellSize;
            var parent = owner.ItemParent;

            var cellCentre = new Vector3(intake.Cell.x * cs, 0f, intake.Cell.y * cs);
            Vector3 from = item != null
                ? item.transform.localPosition
                : cellCentre + (intake.Dir >= 0 ? ConveyorFlowMeshBuilder.Dir(intake.Dir) * (0.45f * cs) : Vector3.zero) + Vector3.up * ItemY;

            bool mouth = intake.Kind == BeltIntakeLog.SoldAtMouth;
            Vector3 to;
            if (!mouth && BuildingCentre.TryGet(em, intake.Building, cs, out var centre)) to = centre + Vector3.up * TargetY;
            else to = from - Vector3.up * 0.1f;   // an open mouth: it sinks where it is

            if (_cam == null) _cam = Camera.main;
            // Off screen: nobody sees it, so it vanishes as before and takes no flight slot, trail, ring or sparks.
            // (A Demon burn with no carried item raises its orb from the gate, as for a hand deposit.)
            if (!OnScreen(parent.TransformPoint(from), parent.TransformPoint(to), cs)) return false;

            var color = ColorOf(intake.ItemID, item);
            bool near = _cam != null && (parent.TransformPoint(from) - _cam.transform.position).sqrMagnitude < FarDistance * FarDistance;

            if (near && !mouth && intake.Dir >= 0)
                SpawnRing(parent, cellCentre + ConveyorFlowMeshBuilder.Dir(intake.Dir) * (0.5f * cs) + Vector3.up * ItemY,
                          ConveyorFlowMeshBuilder.Dir(intake.Dir), cs, color, (intake.Cell.x, intake.Cell.y, intake.Dir));

            if (InFlight >= MaxFlights)
            {
                Sparks(parent.TransformPoint(to), color, cs, intake.Building);
                return false;
            }

            if (item == null)
            {
                item = owner.AcquireItemVisual(intake.ItemID);
                if (item == null) { Sparks(parent.TransformPoint(to), color, cs, intake.Building); return true; }
                item.transform.localPosition = from;
                item.transform.localScale    = owner.BaseScaleOf(item);
            }

            var so = ItemDatabase.Instance != null ? ItemDatabase.Instance.Get(intake.ItemID) : null;
            var f = new Flight
            {
                Item = item, Owner = owner, ItemId = intake.ItemID, Building = intake.Building,
                From = from, To = to, StartScale = item.transform.localScale, Color = color,
                Facing = BeltItemVisuals.FacingOf(so), Inlet = -1,
            };

            // Into the Demon: ride the feed of this belt.
            if (intake.Kind == BeltIntakeLog.Deliver)
            {
                var demon = EntropySinkStructure.ForEntity(intake.Building);
                if (demon != null && demon.TryGetFeed(new Vector2Int(intake.Cell.x, intake.Cell.y), out int inlet, out float length))
                {
                    f.Demon  = demon;
                    f.Inlet  = inlet;
                    f.Length = length;
                    f.Offset = parent.TransformPoint(from) - demon.FeedPointWorld(inlet, 0f, out _);
                    demon.NotifyCarried();
                }
            }

            if (near) f.Trail = AttachTrail(item.transform, color, cs);
            _flights.Add(f);
            return true;
        }

        /// <summary>
        /// Plays one outgoing item: <paramref name="item"/> (already in its belt slot) grows out of the building's centre
        /// to its place on the belt over <see cref="Seconds"/>, with a puff of sparks at the building, a ring at the port
        /// it crosses and a short trail. Off screen, or past the shared cap, it just appears on the belt as before.
        /// </summary>
        internal void LaunchOut(ConveyorVisualizer owner, GameObject item, in BeltTick.Emission emission)
        {
            var world = World.DefaultGameObjectInjectionWorld;
            if (owner == null || item == null || world == null || !world.IsCreated) return;
            if (InFlight >= MaxFlights || _outgoing.ContainsKey(item)) return;
            var em = world.EntityManager;
            float cs = owner.CellSize;
            var parent = owner.ItemParent;

            if (!BuildingCentre.TryGet(em, emission.Building, cs, out var centre)) return;
            var from = centre + Vector3.up * TargetY;
            var cellCentre = new Vector3(emission.Cell.x * cs, 0f, emission.Cell.y * cs);
            var to = cellCentre + Vector3.up * ItemY;

            if (_cam == null) _cam = Camera.main;
            if (!OnScreen(parent.TransformPoint(from), parent.TransformPoint(to), cs)) return;

            var color = ColorOf(emission.ItemID, item);
            bool near = _cam != null && (parent.TransformPoint(from) - _cam.transform.position).sqrMagnitude < FarDistance * FarDistance;
            if (near && emission.Dir >= 0)
            {
                var toward = ConveyorFlowMeshBuilder.Dir(emission.Dir);
                SpawnRing(parent, cellCentre + toward * (0.5f * cs) + Vector3.up * ItemY, -toward, cs, color,
                          (emission.Cell.x, emission.Cell.y, emission.Dir));
            }
            Sparks(parent.TransformPoint(from), color, cs, emission.Building);

            // Start it hidden at the centre; the belt pass grows it out from the next frame on.
            item.transform.localPosition = from;
            item.transform.localScale    = Vector3.zero;
            _outgoing[item] = new Outgoing { From = from, Trail = near ? AttachTrail(item.transform, color, cs) : null };
        }

        /// <summary>
        /// True while <paramref name="item"/> is growing out of a building: <paramref name="from"/> is the building
        /// centre (grid-local), <paramref name="grow"/> its size factor and <paramref name="along"/> how far it is from
        /// there to its belt place (0..1).
        /// </summary>
        public bool Emerging(GameObject item, out Vector3 from, out float grow, out float along)
        {
            from = default; grow = 1f; along = 1f;
            if (_outgoing.Count == 0 || !_outgoing.TryGetValue(item, out var o)) return false;
            float t = o.Age / Seconds;
            from  = o.From;
            grow  = Grow(t);
            along = EmergeTravel(t);
            return true;
        }

        /// <summary>Stops an outgoing animation early (its visual went back to the pool).</summary>
        public void ForgetOut(GameObject item)
        {
            if (_outgoing.Count == 0 || !_outgoing.Remove(item, out var o)) return;
            DropTrail(o.Trail);
        }

        void UpdateOutgoing(float dt)
        {
            if (_outgoing.Count == 0) return;
            _outKeys.Clear();
            _outKeys.AddRange(_outgoing.Keys);
            foreach (var item in _outKeys)
            {
                var o = _outgoing[item];
                o.Age += dt;
                if (item == null || !item.activeInHierarchy || o.Age >= Seconds)
                {
                    DropTrail(o.Trail);
                    _outgoing.Remove(item);
                    continue;
                }
                _outgoing[item] = o;
            }
        }

        // The camera's view, worked out once per frame (non-allocating) and shared by every intake that frame.
        readonly Plane[] _frustum = new Plane[6];
        int _frustumFrame = -1;

        /// <summary>
        /// True when any part of the path from <paramref name="a"/> to <paramref name="b"/> (world), padded by about a
        /// cell for the shrinking item, its trail and sparks, is inside the camera's view. True without a camera, so
        /// nothing is lost when there is no main camera to test against.
        /// </summary>
        bool OnScreen(Vector3 a, Vector3 b, float cs)
        {
            if (_cam == null) return true;
            if (_frustumFrame != Time.frameCount)
            {
                GeometryUtility.CalculateFrustumPlanes(_cam, _frustum);
                _frustumFrame = Time.frameCount;
            }
            return PathVisible(_frustum, a, b, cs);
        }

        /// <summary>Whether the box around <paramref name="a"/>..<paramref name="b"/>, padded by
        /// <paramref name="pad"/>, touches the view <paramref name="frustum"/>.</summary>
        public static bool PathVisible(Plane[] frustum, Vector3 a, Vector3 b, float pad)
        {
            var bounds = new Bounds((a + b) * 0.5f, Vector3.zero);
            bounds.Encapsulate(a);
            bounds.Encapsulate(b);
            bounds.Expand(pad * 2f);
            return GeometryUtility.TestPlanesAABB(frustum, bounds);
        }

        // ── Per frame ─────────────────────────────────────────────────────────

        void Update()
        {
            float dt = Time.deltaTime;
            float beltCells = BeltCells(dt);
            if (_cam == null) _cam = Camera.main;

            for (int i = _flights.Count - 1; i >= 0; i--)
            {
                var f = _flights[i];
                if (f.Item == null || f.Owner == null) { DropTrail(f.Trail); _flights.RemoveAt(i); continue; }
                var tr = f.Item.transform;
                var parent = tr.parent;
                bool done;
                Vector3 heading;

                if (f.Demon != null)
                {
                    f.Cells += beltCells;
                    float s = f.Length > 1e-4f ? f.Cells / f.Length : 1f;
                    done = s >= 1f;
                    var world = f.Demon.FeedPointWorld(f.Inlet, Mathf.Min(f.Cells, f.Length), out var tangent)
                              + f.Offset * Mathf.Clamp01(1f - f.Cells / 0.3f);
                    var local = parent != null ? parent.InverseTransformPoint(world) : world;
                    local.y = f.From.y;
                    heading = parent != null ? parent.InverseTransformDirection(tangent) : tangent;
                    tr.localPosition = local;
                    tr.localScale    = f.StartScale * Shrink(s);
                    if (done) f.Demon.ItemArrived();
                }
                else
                {
                    f.Age += dt;
                    float t = f.Age / Seconds;
                    done = t >= 1f;
                    tr.localPosition = Vector3.Lerp(f.From, f.To, Travel(t));
                    tr.localScale    = f.StartScale * Shrink(t);
                    heading = f.To - f.From;
                }

                if (done)
                {
                    if (f.Demon == null && parent != null) Sparks(parent.TransformPoint(f.To), f.Color, f.Owner.CellSize, f.Building);
                    DropTrail(f.Trail);
                    f.Owner.ReleaseIntakeVisual(f.ItemId, f.Item);
                    _flights.RemoveAt(i);
                    continue;
                }

                if (f.Facing == BeltItemVisuals.Facing.AlongBelt)
                {
                    heading.y = 0f;
                    if (heading.sqrMagnitude > 1e-6f) tr.localRotation = Quaternion.LookRotation(heading, Vector3.up);
                }
                else if (f.Facing == BeltItemVisuals.Facing.Camera && _cam != null)
                    tr.rotation = Quaternion.LookRotation(tr.position - _cam.transform.position, Vector3.up);
                _flights[i] = f;
            }

            UpdateOutgoing(dt);
            UpdateRings(dt);
            UpdateFadingTrails();
            if (_lastSpark.Count > 512) _lastSpark.Clear();
            if (_lastRing.Count  > 512) _lastRing.Clear();
        }

        // Cells the belts moved this frame (the change in the global _BeltPhase, wrapped at 64), so a Demon rider keeps
        // belt speed as the belt it left.
        float BeltCells(float dt)
        {
            float phase = Shader.GetGlobalFloat(ConveyorVisualizer.BeltPhaseId);
            float d = _lastPhase < 0f ? dt : Mathf.Repeat(phase - _lastPhase, 64f);
            _lastPhase = phase;
            if (d <= 0f || d > 8f) d = dt;
            return d;
        }

        // ── Colour ────────────────────────────────────────────────────────────

        // The item's own colour: the most vivid vertex colour of its glow meshes (energy items carry their colours
        // there), else its material tint, else ItemColors. Cached per item id.
        Color ColorOf(int itemId, GameObject visual)
        {
            if (_colors.TryGetValue(itemId, out var c)) return c;
            c = visual != null && TryVividColor(visual, out var v) ? v : ItemColors.For(itemId);
            if (visual != null) _colors[itemId] = c;   // only cache what came from the real look
            return c;
        }

        static bool TryVividColor(GameObject visual, out Color best)
        {
            best = default;
            float bestScore = 0.05f;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            var colors = new List<Color>();
            foreach (var mf in visual.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = mf.sharedMesh;
                if (mesh == null || !mesh.isReadable) continue;
                mesh.GetColors(colors);
                int step = Mathf.Max(1, colors.Count / 256);
                for (int k = 0; k < colors.Count; k += step)
                {
                    var col = linear ? colors[k].gamma : colors[k];
                    Color.RGBToHSV(col, out _, out float s, out float val);
                    float score = s * val;
                    if (score > bestScore) { bestScore = score; best = col; }
                }
            }
            if (bestScore > 0.05f) { best.a = 1f; return true; }

            foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
            {
                var m = r.sharedMaterial;
                if (m == null) continue;
                Color col = m.HasProperty(BaseColorId) ? m.GetColor(BaseColorId) : m.HasProperty(ColorId) ? m.GetColor(ColorId) : default;
                Color.RGBToHSV(col, out _, out float s, out float val);
                if (s * val > bestScore) { bestScore = s * val; best = col; }
            }
            best.a = 1f;
            return bestScore > 0.05f;
        }

        // ── Sparks ────────────────────────────────────────────────────────────

        void Sparks(Vector3 worldPos, Color color, float cs, Entity building)
        {
            float now = Time.time;
            if (building != Entity.Null && _lastSpark.TryGetValue(building, out float last) && now - last < SparkGap) return;
            _lastSpark[building] = now;
            var ps = SparkSystem();
            if (ps == null) return;
            var ep = new ParticleSystem.EmitParams { startColor = Color.Lerp(color, Color.white, 0.25f), applyShapeToPosition = false };
            for (int k = 0; k < SparkCount; k++)
            {
                var dir = Random.insideUnitSphere;
                dir.y = Mathf.Abs(dir.y) * 0.8f + 0.2f;
                ep.position      = worldPos;
                ep.velocity      = dir.normalized * Random.Range(0.8f, 1.6f) * cs;
                ep.startSize     = Random.Range(0.05f, 0.09f) * cs;
                ep.startLifetime = Random.Range(0.25f, 0.4f);
                ps.Emit(ep, 1);
            }
        }

        ParticleSystem SparkSystem()
        {
            if (_sparks != null) return _sparks;
            _sparkMat ??= FxMaterial("IntakeSparks", shape: 0f, intensity: 1.1f);
            if (_sparkMat == null) return null;

            var go = new GameObject("IntakeSparks");
            go.transform.SetParent(_root, false);
            _sparks = go.AddComponent<ParticleSystem>();
            _sparks.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _sparks.main;
            main.loop            = true;    // stay alive (rate 0) so Emit() bursts simulate, as FieldEffect does
            main.playOnAwake     = false;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.maxParticles    = 512;
            main.startSpeed      = 0f;
            var emission = _sparks.emission;
            emission.enabled      = true;
            emission.rateOverTime = 0f;
            var shape = _sparks.shape;
            shape.enabled = false;
            var size = _sparks.sizeOverLifetime;
            size.enabled = true;
            var curve = new AnimationCurve();
            curve.AddKey(0f, 1f);
            curve.AddKey(1f, 0f);
            size.size = new ParticleSystem.MinMaxCurve(1f, curve);
            var drag = _sparks.limitVelocityOverLifetime;
            drag.enabled = true;
            drag.drag    = 3f;
            var rend = go.GetComponent<ParticleSystemRenderer>();
            rend.renderMode        = ParticleSystemRenderMode.Billboard;
            rend.shadowCastingMode = ShadowCastingMode.Off;
            rend.receiveShadows    = false;
            rend.sortingOrder      = 1;
            rend.sharedMaterial = _sparkMat;
            _sparks.Play();
            return _sparks;
        }

        // ── Trails ────────────────────────────────────────────────────────────

        TrailRenderer AttachTrail(Transform item, Color color, float cs)
        {
            TrailRenderer trail = null;
            while (_freeTrails.Count > 0 && trail == null) trail = _freeTrails.Pop();
            if (trail == null)
            {
                var mat = TrailMaterial();
                if (mat == null) return null;
                var go = new GameObject("IntakeTrail");
                trail = go.AddComponent<TrailRenderer>();
                trail.sharedMaterial    = mat;
                trail.time              = TrailSeconds;
                trail.minVertexDistance = 0.03f;
                trail.numCapVertices    = 2;
                trail.shadowCastingMode = ShadowCastingMode.Off;
                trail.receiveShadows    = false;
                trail.alignment         = LineAlignment.View;
                trail.textureMode       = LineTextureMode.Stretch;
            }
            trail.transform.SetParent(item, false);
            trail.transform.localPosition = Vector3.zero;
            trail.widthMultiplier = 0.12f * cs;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0f));
            var grad = new Gradient();
            grad.SetKeys(new[] { new GradientColorKey(Color.Lerp(color, Color.white, 0.2f), 0f), new GradientColorKey(color, 1f) },
                         new[] { new GradientAlphaKey(0.9f, 0f), new GradientAlphaKey(0f, 1f) });
            trail.colorGradient = grad;
            trail.gameObject.SetActive(true);
            trail.Clear();
            trail.emitting = true;
            return trail;
        }

        Material TrailMaterial()
        {
            return _trailMat ??= FxMaterial("IntakeTrail", shape: 1f, intensity: 0.8f);
        }

        // Additive, vertex-coloured, soft-edged, no texture (IntakeFx.shader, always included). Null if it is missing:
        // the effect is skipped rather than drawn untinted.
        static Material FxMaterial(string name, float shape, float intensity)
        {
            var shader = Shader.Find(FxShader);
            if (shader == null) return null;
            var m = new Material(shader) { name = name };
            m.SetFloat("_Shape", shape);
            m.SetFloat("_Intensity", intensity);
            return m;
        }

        // The item is leaving: the trail stops growing and its tail fades out where it is, then goes back to the pool.
        void DropTrail(TrailRenderer trail)
        {
            if (trail == null) return;
            trail.emitting = false;
            trail.transform.SetParent(_root, true);
            _fading.Add(new FadingTrail { Trail = trail, Until = Time.time + TrailSeconds });
        }

        void UpdateFadingTrails()
        {
            float now = Time.time;
            for (int i = _fading.Count - 1; i >= 0; i--)
            {
                if (_fading[i].Until > now) continue;
                var trail = _fading[i].Trail;
                _fading.RemoveAt(i);
                if (trail == null) continue;
                trail.Clear();
                trail.gameObject.SetActive(false);
                _freeTrails.Push(trail);
            }
        }

        // ── Port rings ────────────────────────────────────────────────────────

        void SpawnRing(Transform parent, Vector3 localPos, Vector3 localDir, float cs, Color color, (int, int, int) port)
        {
            if (_rings.Count >= MaxRings) return;
            float now = Time.time;
            if (_lastRing.TryGetValue(port, out float last) && now - last < RingGap) return;
            _lastRing[port] = now;

            Transform t = _freeRings.Count > 0 ? _freeRings.Pop() : NewRing();
            if (t == null) return;
            t.position = parent.TransformPoint(localPos);
            var dirWorld = parent.TransformDirection(localDir);
            t.rotation = dirWorld.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dirWorld, Vector3.up) : Quaternion.identity;
            t.localScale = Vector3.one * (0.15f * cs);
            t.gameObject.SetActive(true);
            var r = new Ring { T = t, R = t.GetComponent<MeshRenderer>(), Radius = 0.15f * cs, Color = color };
            _rings.Add(r);
            Tint(r, 1f);
        }

        Transform NewRing()
        {
            if (_ringMat == null)
            {
                var shader = Shader.Find(GlowShader);
                if (shader == null) return null;
                _ringMat = new Material(shader) { name = "IntakeRing", renderQueue = 3100 };
                _ringMat.SetFloat("_Intensity", 2.2f);
            }
            if (_ringMesh == null)
            {
                var b = new EnergyMeshBuilder();
                b.Ring(Vector3.zero, 1f, Vector3.forward, Color.white, width: 0.14f, heat: 0.3f, alpha: 1f, segments: 32);
                _ringMesh = b.ToMesh("IntakeRing");
            }
            var go = new GameObject("IntakeRing", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(_root, false);
            go.GetComponent<MeshFilter>().sharedMesh = _ringMesh;
            var mr = go.GetComponent<MeshRenderer>();
            mr.sharedMaterial    = _ringMat;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            mr.receiveShadows    = false;
            return go.transform;
        }

        void UpdateRings(float dt)
        {
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var r = _rings[i];
                r.Age += dt;
                float t = r.Age / RingSeconds;
                if (t >= 1f || r.T == null)
                {
                    if (r.T != null) { r.T.gameObject.SetActive(false); _freeRings.Push(r.T); }
                    _rings.RemoveAt(i);
                    continue;
                }
                float ease = 1f - (1f - t) * (1f - t);
                r.T.localScale = Vector3.one * (r.Radius * Mathf.Lerp(1f, 2.7f, ease));
                Tint(r, (1f - t) * (1f - t));
                _rings[i] = r;
            }
        }

        // Additive: fading is dimming the tint.
        void Tint(in Ring r, float strength)
        {
            if (r.R == null) return;
            var c = r.Color * strength;
            c.a = 1f;
            _mpb.SetColor(BaseColorId, QualitySettings.activeColorSpace == ColorSpace.Linear ? c.linear : c);
            r.R.SetPropertyBlock(_mpb);
        }
    }
}
