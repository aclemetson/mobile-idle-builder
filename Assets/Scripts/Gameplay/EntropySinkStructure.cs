using System.Collections.Generic;
using Unity.Entities;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Maxwell's Demon (3x3 entropy sink) as a whirlpool: a basin of cool water with a breaking foam lip,
    /// spiralling down into a dark eye. Shaded by <c>MobileIdleBuilder/DemonWhirlpool</c>; the host's mesh is the
    /// basin, so the host keeps the hover/power tint (the shader reads <c>_BaseColor</c> as the foam colour).
    /// <para>
    /// Reacts to what it burns through <see cref="SinkActivity"/>: each item becomes a warm ember that leaves an
    /// input port, splashes into the rim, then rides the current down into the eye and vanishes in a flash. Where
    /// it landed the shader injects a warm dye that follows the same spiral, mixes into the streaks and fades back
    /// to cool after a few seconds. A busy demon also runs warmer overall and spins a little faster.
    /// </para>
    /// The ember path and the shader's dye share one flow model (<see cref="SwirlPath"/>, <c>_Spin</c>/<c>_Sink</c>).
    /// BuildingVisualizer attaches this to any building carrying <see cref="EntropySinkTag"/> (except the
    /// Calorimeter) and scales the host to the footprint, so one local unit spans it.
    /// </summary>
    [RequireComponent(typeof(MeshFilter), typeof(MeshRenderer))]
    public class EntropySinkStructure : MonoBehaviour
    {
        // Basin shape (host-local; one unit = the footprint).
        public const float Rim   = 0.44f;   // inner edge of the foam lip; r = 1 in the flow model
        private const float Outer = 0.49f;  // where the outer slope meets the ground
        private const float LipH  = 0.06f;
        private const float EyeY  = 0.006f;
        private const float EyeWidth = 0.2f; // normalised radius where the funnel steepens

        // Flow model, mirrored in the shader (set explicitly so the two never drift).
        public const float Spin = 0.9f;     // angular speed = Spin / r (rad per flow-second)
        public const float Sink = 0.45f;    // r(s) = exp(-Sink * s)

        private const float EntrySeconds = 0.45f; // port edge to the rim
        private const float VanishRadius = 0.17f; // normalised radius where an ember is gone
        private const int   MaxEmbers    = 8;
        private const int   TrailLength  = 4;
        private const float TrailGap     = 0.07f; // seconds between trail beads
        private const float EmberSize    = 0.05f;
        private const int   SprayPool    = 28;
        private const int   SprayPerSplash = 7;
        private const float SprayLife    = 0.55f;
        private const float Gravity      = 3.2f;  // local units/s^2 (the host is ~3 world units across)
        private const int   Injections   = 4;     // _Inj0.._Inj3
        private const float SpawnGap     = 0.12f; // several items in one frame enter one after another
        private const int   MaxQueued    = 6;

        private static readonly Color Foam      = new Color(0.78f, 0.92f, 1.0f);
        private static readonly Color EmberHot  = new Color(2.4f, 0.95f, 0.30f);   // HDR, blooms
        private static readonly Color SprayCool = new Color(1.1f, 1.3f, 1.45f);

        private static readonly int RimId      = Shader.PropertyToID("_Rim");
        private static readonly int SpinId     = Shader.PropertyToID("_Spin");
        private static readonly int SinkId     = Shader.PropertyToID("_Sink");
        private static readonly int FlowTimeId = Shader.PropertyToID("_FlowTime");
        private static readonly int HeatId     = Shader.PropertyToID("_Heat");
        private static readonly int EyeFlashId = Shader.PropertyToID("_EyeFlash");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int[] InjIds =
        {
            Shader.PropertyToID("_Inj0"), Shader.PropertyToID("_Inj1"),
            Shader.PropertyToID("_Inj2"), Shader.PropertyToID("_Inj3"),
        };

        private struct Inlet
        {
            public float      Angle;     // rim angle (rad, from +X toward +Z)
            public Vector3    Edge;      // host-local point on the footprint edge where items arrive
            public Vector2Int FeedCell;  // the cell a belt would occupy to feed this port
            public bool       HasFeed;
        }

        private struct Ember
        {
            public bool  Active;
            public int   Inlet;
            public float Age;        // real seconds since it left the port
            public float RimFlow;    // flow time when it hit the rim (valid once Age >= EntrySeconds)
            public bool  Splashed;
            public Transform[] Beads;   // [0] = head
        }

        private struct Drop
        {
            public Transform T;
            public Vector3   Pos, Vel;
            public float     Age;
        }

        private readonly StructureParts _parts = new();
        private readonly List<Inlet> _inlets = new();
        private readonly Ember[] _embers = new Ember[MaxEmbers];
        private readonly Drop[]  _drops  = new Drop[SprayPool];
        private Material _water;
        private Material _emberMat;
        private Material _sprayMat;

        private World  _world;
        private Entity _entity;
        private bool   _hasEntity;
        private int    _lastBurned = -1;
        private int    _previewBurned;

        private float _flowTime;
        private float _heat;
        private float _eyeFlash;
        private int   _queued;
        private float _spawnTimer;
        private int   _nextInjection;
        private int   _nextDrop;

        /// <summary>Builds the basin. Call once after the host has been positioned and scaled.</summary>
        public void Initialize(Entity entity)
        {
            _entity    = entity;
            _world     = World.DefaultGameObjectInjectionWorld;
            _hasEntity = entity != Entity.Null && _world != null && _world.IsCreated;

            // The basin rests on the ground at the host origin.
            var p = transform.localPosition;
            transform.localPosition = new Vector3(p.x, 0f, p.z);

            BuildBasin();
            BuildEmbers();
            FindInlets();
        }

        // ── Flow model (pure, shared with the shader) ─────────────────────────

        /// <summary>
        /// Where a parcel that entered the rim at <paramref name="rimAngle"/> is after <paramref name="flowSeconds"/>:
        /// normalised radius (1 = rim) and angle. Matches the shader's dye and streamlines.
        /// </summary>
        public static Vector2 SwirlPath(float rimAngle, float flowSeconds)
        {
            float r = Mathf.Exp(-Sink * Mathf.Max(0f, flowSeconds));
            return new Vector2(r, rimAngle + (Spin / Sink) * (1f / r - 1f));
        }

        /// <summary>Basin surface height at normalised radius <paramref name="rn"/> (1 = rim, past it the outer slope).</summary>
        public static float SurfaceHeight(float rn)
        {
            if (rn >= 1f)
                return LipH * Mathf.Clamp01(1f - (rn - 1f) / (Outer / Rim - 1f));
            float q = rn / EyeWidth;
            return LipH - (LipH - EyeY) / (1f + q * q) * (1f - rn * 0.04f);
        }

        /// <summary>Host-local point on the water surface.</summary>
        public static Vector3 SurfacePoint(float rn, float angle) =>
            new Vector3(rn * Rim * Mathf.Cos(angle), SurfaceHeight(rn), rn * Rim * Mathf.Sin(angle));

        // ── Build ─────────────────────────────────────────────────────────────

        private void BuildBasin()
        {
            var profile = new List<Vector2>();
            const int Rings = 28;
            for (int i = 0; i <= Rings; i++)
            {
                float u  = (float)i / Rings;
                float rn = Mathf.Pow(u, 1.6f);            // denser rings near the eye, where it is steep
                profile.Add(new Vector2(rn * Rim, SurfaceHeight(rn)));
            }
            profile.Add(new Vector2((Rim + Outer) * 0.5f, SurfaceHeight((Rim + Outer) * 0.5f / Rim)));
            profile.Add(new Vector2(Outer, 0f));

            GetComponent<MeshFilter>().sharedMesh = _parts.Own(RevolveMeshBuilder.Build(profile, 72));
            var renderer = GetComponent<MeshRenderer>();
            StructureParts.Plain(renderer);

            var shader = Shader.Find("MobileIdleBuilder/DemonWhirlpool");
            if (shader == null)
            {
                GameLogger.Warning("[EntropySinkStructure] Shader 'MobileIdleBuilder/DemonWhirlpool' not found; the basin keeps the placeholder material.");
                return;
            }

            _water = _parts.Own(new Material(shader));
            _water.SetColor(BaseColorId, Foam);   // fallback; PresenceReceiver's block overrides per instance
            _water.SetFloat(RimId, Rim);
            _water.SetFloat(SpinId, Spin);
            _water.SetFloat(SinkId, Sink);
            renderer.material = _water;
        }

        private void BuildEmbers()
        {
            _emberMat = _parts.Flat(EmberHot);
            _sprayMat = _parts.Flat(SprayCool);
            if (_emberMat == null || _sprayMat == null) return;   // no shared materials (e.g. icon renders)

            for (int i = 0; i < MaxEmbers; i++)
            {
                var beads = new Transform[TrailLength + 1];
                for (int k = 0; k < beads.Length; k++)
                {
                    beads[k] = StructureParts.AddPrimitive(PrimitiveType.Sphere, k == 0 ? "Ember" : "EmberTrail",
                        transform, _emberMat, Vector3.zero, Vector3.one * EmberSize);
                    beads[k].gameObject.SetActive(false);
                }
                _embers[i] = new Ember { Beads = beads };
            }

            for (int i = 0; i < SprayPool; i++)
            {
                var t = StructureParts.AddPrimitive(PrimitiveType.Sphere, "Spray", transform, _sprayMat,
                    Vector3.zero, Vector3.one * 0.02f);
                t.gameObject.SetActive(false);
                _drops[i] = new Drop { T = t, Age = SprayLife };
            }
        }

        // The input ports, as rim angles in host space. Without an entity (previews, icons), one per side.
        private void FindInlets()
        {
            _inlets.Clear();
            if (_hasEntity && transform.parent != null)
            {
                var em = _world.EntityManager;
                if (em.Exists(_entity) && em.HasBuffer<PlacedPortData>(_entity))
                {
                    var grid = transform.parent.GetComponent<GridRenderer>();
                    float cs = grid != null ? grid.CellSize : 1f;
                    var ports = em.GetBuffer<PlacedPortData>(_entity);
                    for (int i = 0; i < ports.Length; i++)
                    {
                        if (ports[i].PortType != (int)PortType.Input) continue;
                        // An input's Facing is the way items travel, so they arrive from the opposite edge.
                        var from = DirVector((OutputDirection)(((ports[i].Facing) + 2) % 4));
                        var cellPos = new Vector3((ports[i].CellX + from.x * 0.5f) * cs, 0f, (ports[i].CellY + from.y * 0.5f) * cs);
                        var local = transform.InverseTransformPoint(transform.parent.TransformPoint(cellPos));
                        _inlets.Add(new Inlet
                        {
                            Angle    = Mathf.Atan2(local.z, local.x),
                            Edge     = new Vector3(local.x, LipH, local.z),
                            FeedCell = new Vector2Int(ports[i].CellX + from.x, ports[i].CellY + from.y),
                            HasFeed  = true,
                        });
                    }
                }
            }

            if (_inlets.Count > 0) return;
            for (int i = 0; i < 4; i++)
            {
                float a = i * Mathf.PI * 0.5f;
                _inlets.Add(new Inlet { Angle = a, Edge = new Vector3(0.5f * Mathf.Cos(a), LipH, 0.5f * Mathf.Sin(a)) });
            }
        }

        private static Vector2Int DirVector(OutputDirection d) => d switch
        {
            OutputDirection.North => new Vector2Int(0, 1),
            OutputDirection.East  => new Vector2Int(1, 0),
            OutputDirection.South => new Vector2Int(0, -1),
            _                     => new Vector2Int(-1, 0),
        };

        // ── Per frame ─────────────────────────────────────────────────────────

        void Update() => Tick(Time.deltaTime);

        /// <summary>Advances the whirlpool by <paramref name="dt"/> seconds (Update calls it; previews may too).</summary>
        public void Tick(float dt)
        {
            int burned = PollBurned();
            if (burned > 0)
            {
                _queued = Mathf.Min(MaxQueued, _queued + burned);
                _heat   = Mathf.Min(1f, _heat + 0.1f * burned);
            }
            _heat *= Mathf.Exp(-dt / 3.5f);

            _spawnTimer -= dt;
            if (_queued > 0 && _spawnTimer <= 0f && SpawnEmber()) { _queued--; _spawnTimer = SpawnGap; }

            _flowTime += dt * (1f + 0.7f * _heat);
            _eyeFlash *= Mathf.Exp(-dt / 0.18f);

            MoveEmbers(dt);
            MoveSpray(dt);

            if (_water != null)
            {
                _water.SetFloat(FlowTimeId, _flowTime);
                _water.SetFloat(HeatId, _heat);
                _water.SetFloat(EyeFlashId, Mathf.Clamp01(_eyeFlash));
            }
        }

        /// <summary>Preview without ECS (dev scene): burn <paramref name="items"/> this frame.</summary>
        public void PreviewBurn(int items) => _previewBurned += Mathf.Max(0, items);

        // Items burned since the last frame (0 on the first read, so a loaded save doesn't flare).
        private int PollBurned()
        {
            if (_previewBurned > 0) { int n = _previewBurned; _previewBurned = 0; return n; }
            if (!_hasEntity || !_world.IsCreated) return 0;
            var em = _world.EntityManager;
            if (!em.Exists(_entity) || !em.HasComponent<SinkActivity>(_entity)) return 0;
            int total = em.GetComponentData<SinkActivity>(_entity).Burned;
            int delta = _lastBurned < 0 ? 0 : Mathf.Max(0, total - _lastBurned);
            _lastBurned = total;
            return delta;
        }

        private bool SpawnEmber()
        {
            int slot = -1;
            for (int i = 0; i < _embers.Length; i++)
                if (_embers[i].Beads != null && !_embers[i].Active) { slot = i; break; }

            // No free ember (or no ember parts): still mark the water so every burn shows.
            int inlet = PickInlet();
            if (slot < 0)
            {
                Inject(_inlets[inlet].Angle);
                return true;
            }

            ref var e = ref _embers[slot];
            e.Active = true;
            e.Inlet = inlet;
            e.Age = 0f;
            e.Splashed = false;
            return true;
        }

        // Prefer ports with a belt in front of them (that is where items come from); otherwise any input.
        private int PickInlet()
        {
            var occ = GridOccupancy.Instance;
            int fed = 0;
            if (occ != null)
                for (int i = 0; i < _inlets.Count; i++)
                    if (_inlets[i].HasFeed && occ.IsConveyorCell(_inlets[i].FeedCell.x, _inlets[i].FeedCell.y)) fed++;
            if (fed == 0) return Random.Range(0, _inlets.Count);

            int pick = Random.Range(0, fed);
            for (int i = 0; i < _inlets.Count; i++)
                if (_inlets[i].HasFeed && occ.IsConveyorCell(_inlets[i].FeedCell.x, _inlets[i].FeedCell.y) && pick-- == 0)
                    return i;
            return 0;
        }

        private void Inject(float angle)
        {
            if (_water == null) return;
            _water.SetVector(InjIds[_nextInjection], new Vector4(angle, _flowTime, 1f, 0f));
            _nextInjection = (_nextInjection + 1) % Injections;
        }

        private void MoveEmbers(float dt)
        {
            for (int i = 0; i < _embers.Length; i++)
            {
                ref var e = ref _embers[i];
                if (!e.Active) continue;
                e.Age += dt;
                var inlet = _inlets[Mathf.Clamp(e.Inlet, 0, _inlets.Count - 1)];

                if (!e.Splashed && e.Age >= EntrySeconds)
                {
                    e.Splashed = true;
                    e.RimFlow  = _flowTime;
                    Inject(inlet.Angle);
                    Splash(SurfacePoint(1f, inlet.Angle), inlet.Angle);
                }

                bool alive = false;
                for (int k = 0; k < e.Beads.Length; k++)
                {
                    float lag = k * TrailGap;
                    float age = e.Age - lag;
                    var bead = e.Beads[k];
                    if (age < 0f) { bead.gameObject.SetActive(false); alive = true; continue; }

                    Vector3 pos;
                    float size;
                    if (age < EntrySeconds)
                    {
                        // a short hop from the port edge onto the rim
                        float u = age / EntrySeconds;
                        pos = Vector3.Lerp(inlet.Edge, SurfacePoint(1f, inlet.Angle), u);
                        pos.y += Mathf.Sin(u * Mathf.PI) * 0.06f + 0.01f;
                        size = 1f;
                    }
                    else
                    {
                        // ride the current (flow time since this bead reached the rim)
                        float s = (_flowTime - e.RimFlow) - lag * (1f + 0.7f * _heat);
                        var rp = SwirlPath(inlet.Angle, s);
                        if (rp.x < VanishRadius)
                        {
                            if (k == 0 && bead.gameObject.activeSelf) _eyeFlash = 1f;
                            bead.gameObject.SetActive(false);
                            continue;
                        }
                        pos = SurfacePoint(rp.x, rp.y);
                        pos.y += 0.012f;
                        size = Mathf.Clamp01((rp.x - VanishRadius) / 0.35f) * 0.6f + 0.4f * rp.x;   // shrinks into the eye
                    }

                    alive = true;
                    bead.gameObject.SetActive(true);
                    bead.localPosition = pos;
                    bead.localScale = Vector3.one * (EmberSize * size * Mathf.Pow(0.72f, k));
                }

                if (!alive) e.Active = false;
            }
        }

        private void Splash(Vector3 at, float angle)
        {
            if (_sprayMat == null) return;
            var outward = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
            var tangent = new Vector3(-outward.z, 0f, outward.x);
            for (int n = 0; n < SprayPerSplash; n++)
            {
                ref var d = ref _drops[_nextDrop];
                _nextDrop = (_nextDrop + 1) % _drops.Length;
                d.Pos = at;
                d.Vel = outward * Random.Range(-0.15f, 0.25f) + tangent * Random.Range(-0.3f, 0.3f)
                      + Vector3.up * Random.Range(0.45f, 0.85f);
                d.Age = 0f;
                d.T.gameObject.SetActive(true);
            }
        }

        private void MoveSpray(float dt)
        {
            for (int i = 0; i < _drops.Length; i++)
            {
                ref var d = ref _drops[i];
                if (d.T == null || d.Age >= SprayLife) continue;
                d.Age += dt;
                d.Vel += Vector3.down * Gravity * dt;
                d.Pos += d.Vel * dt;
                float life = 1f - d.Age / SprayLife;
                if (life <= 0f) { d.T.gameObject.SetActive(false); continue; }
                d.T.localPosition = d.Pos;
                d.T.localScale = Vector3.one * (0.022f * (0.4f + 0.6f * life));
            }
        }

        void OnDestroy() => _parts.Dispose();
    }
}
