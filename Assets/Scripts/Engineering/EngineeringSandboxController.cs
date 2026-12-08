using System.Collections.Generic;
using MobileIdleBuilder.Crew;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Engineering
{
    /// <summary>
    /// Driver of the Engineering sandbox (Assets/Scenes/Dev/EngineeringSandbox.unity): runs an <see cref="EngSim"/>,
    /// draws it with instanced meshes (the C0 spike's A+ workers and CrewInstanced shader) and plays it through an
    /// IMGUI panel set: build, crew, research, trucks, log, and an inspector for the tapped building.
    /// Isolated from the game: no save, services or game singletons. Drag to pan, wheel or pinch to zoom, tap to act.
    /// </summary>
    public sealed class EngineeringSandboxController : MonoBehaviour
    {
        [SerializeField] Shader shader;
        [SerializeField] int seed = 7;

        public EngSim Sim { get; private set; }
        public static readonly float[] Speeds = { 0f, 1f, 5f, 20f, 60f };
        int _speed = 1;

        // drawing
        Mesh _worker, _cube, _quad, _glyph;
        readonly Dictionary<Color32, Material> _mats = new Dictionary<Color32, Material>();
        readonly Dictionary<Material, List<Matrix4x4>> _batches = new Dictionary<Material, List<Matrix4x4>>();
        readonly Dictionary<Material, Mesh> _batchMesh = new Dictionary<Material, Mesh>();
        static readonly Color[] RoleColors =
        {
            new Color(0.95f, 0.75f, 0.1f), new Color(0.8f, 0.8f, 0.82f), new Color(0.85f, 0.15f, 0.1f),
            new Color(0.15f, 0.4f, 0.9f), new Color(0.2f, 0.75f, 0.3f), new Color(1f, 0.45f, 0.05f), new Color(0.95f, 0.95f, 0.92f),
        };
        static readonly Dictionary<string, Color> ItemColors = new Dictionary<string, Color>
        {
            { "hematite", new Color(0.62f, 0.22f, 0.16f) }, { "coal", new Color(0.12f, 0.12f, 0.12f) },
            { "silica", new Color(0.92f, 0.9f, 0.8f) }, { "bauxite", new Color(0.8f, 0.45f, 0.25f) },
            { "chalcopyrite", new Color(0.75f, 0.65f, 0.2f) }, { "rutile", new Color(0.5f, 0.15f, 0.35f) },
            { "iron_oxide", new Color(0.7f, 0.3f, 0.15f) }, { "pig_iron", new Color(0.4f, 0.4f, 0.42f) },
            { "steel", new Color(0.7f, 0.75f, 0.8f) }, { "alumina", new Color(0.95f, 0.95f, 0.95f) },
            { "aluminium_ingot", new Color(0.82f, 0.85f, 0.9f) }, { "copper", new Color(0.85f, 0.45f, 0.2f) },
            { "copper_wire", new Color(0.95f, 0.55f, 0.25f) }, { "titanium_alloy", new Color(0.55f, 0.6f, 0.75f) },
            { "carbon_fiber", new Color(0.2f, 0.2f, 0.25f) }, { "silicon", new Color(0.45f, 0.5f, 0.6f) },
            { "semiconductor_wafer", new Color(0.3f, 0.75f, 0.85f) }, { "aerogel", new Color(0.7f, 0.85f, 0.95f) },
            { "superconductor", new Color(0.4f, 0.9f, 0.6f) }, { "metamaterial", new Color(0.8f, 0.4f, 0.95f) },
            { "circuit_board", new Color(0.15f, 0.55f, 0.3f) }, { "plasma_containment_ring", new Color(0.95f, 0.5f, 0.8f) },
            { "orbital_frame", new Color(0.6f, 0.6f, 0.65f) }, { "quantum_processor", new Color(0.3f, 0.3f, 0.85f) },
            { "antimatter_cell", new Color(0.7f, 0.2f, 0.9f) }, { "graviton_lens", new Color(0.5f, 0.95f, 0.95f) },
            { "dyson_node", new Color(1f, 0.85f, 0.25f) }, { "ecosystem", new Color(0.3f, 0.8f, 0.35f) },
        };

        // camera and input
        Camera _cam;
        Vector3 _focus;
        float _dist = 30f;
        bool _wasDown, _dragging, _pressOverUi;
        Vector2 _pressPos, _lastPos;
        float _pinchDist;
        Vector2Int _hover = new Vector2Int(-1, -1);

        // ui state
        enum Tab { None, Build, Crew, Research, Trucks, Log }
        Tab _tab = Tab.Build;
        string _placing;
        EngBuilding _selected;
        string _toast = "";
        float _toastT;
        float _guiScale = 1f;
        readonly List<Rect> _uiRects = new List<Rect>();
        Vector2 _scroll;
        readonly List<(Vector3 pos, string text, float t)> _floaters = new List<(Vector3, string, float)>();

        void Awake()
        {
            if (shader == null) shader = Shader.Find("MobileIdleBuilder/CrewInstanced");
            _worker = CrewMeshes.Worker(2);
            _cube = CrewMeshes.Cube();
            _quad = CrewMeshes.Quad();
            _glyph = CrewMeshes.QuestionMark();
            Sim = new EngSim(EngData.Load(), seed: seed);
            _cam = Camera.main;
            _focus = new Vector3(Sim.W * 0.5f, 0f, Sim.H * 0.5f);
            FitCamera();
            // start closer, on the camp by the dock (Fit shows the whole map)
            _dist *= 0.6f;
            _focus = new Vector3(Sim.W - 9f, 0f, Sim.H * 0.5f - 2f);
            PlaceCamera();
        }

        void Update()
        {
            HandleInput();
            float dt = Mathf.Min(Time.deltaTime, 0.1f) * Speeds[_speed];
            if (dt > 0f) Sim.Advance(dt);
            if (_selected != null && !Sim.Buildings.Contains(_selected)) _selected = null;
            _toastT -= Time.deltaTime;
            Draw();
        }

        // ── camera / input ──────────────────────────────────────────────────────────────────────────────────────
        /// <summary>Whole map in view: width fits on a portrait phone, height on landscape.</summary>
        void FitCamera()
        {
            if (_cam == null) return;
            _cam.fieldOfView = 40f;
            float aspect = Mathf.Max(0.3f, (float)Screen.width / Mathf.Max(1, Screen.height));
            float halfV = Mathf.Tan(20f * Mathf.Deg2Rad), halfH = halfV * aspect;
            _dist = Mathf.Clamp(Mathf.Max((Sim.W * 0.5f + 3f) / halfH, (Sim.H * 0.5f + 2f) / halfV), 6f, 70f);
            _focus = new Vector3(Sim.W * 0.5f + 1.5f, 0f, Sim.H * 0.5f - (aspect < 1f ? 3f : 0f));   // + trucks east of the map
            PlaceCamera();
        }

        void PlaceCamera()
        {
            if (_cam == null) return;
            var rot = Quaternion.Euler(55f, 0f, 0f);
            _cam.transform.rotation = rot;
            _cam.transform.position = _focus - rot * Vector3.forward * _dist;
            _cam.fieldOfView = 40f;
        }

        bool Ground(Vector2 screen, out Vector3 p)
        {
            p = default;
            if (_cam == null) return false;
            var ray = _cam.ScreenPointToRay(screen);
            if (Mathf.Abs(ray.direction.y) < 1e-4f) return false;
            float t = -ray.origin.y / ray.direction.y;
            if (t < 0f) return false;
            p = ray.origin + ray.direction * t;
            return true;
        }

        bool OverUi(Vector2 screen)
        {
            var g = new Vector2(screen.x / _guiScale, (Screen.height - screen.y) / _guiScale);
            foreach (var r in _uiRects) if (r.Contains(g)) return true;
            return false;
        }

        void HandleInput()
        {
            var mouse = Mouse.current;
            if (mouse != null)
            {
                float s = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(s) > 0.01f && !OverUi(mouse.position.ReadValue()))
                {
                    _dist = Mathf.Clamp(_dist * (s > 0 ? 0.9f : 1.1f), 6f, 70f);
                    PlaceCamera();
                }
            }
            var ts = Touchscreen.current;
            if (ts != null && ts.touches.Count > 1 && ts.touches[0].isInProgress && ts.touches[1].isInProgress)
            {
                float d = Vector2.Distance(ts.touches[0].position.ReadValue(), ts.touches[1].position.ReadValue());
                if (_pinchDist > 0f) { _dist = Mathf.Clamp(_dist * _pinchDist / Mathf.Max(1f, d), 6f, 70f); PlaceCamera(); }
                _pinchDist = d;
                _dragging = true;
                return;
            }
            _pinchDist = 0f;

            var p = Pointer.current;
            if (p == null) return;
            var pos = p.position.ReadValue();
            bool down = p.press.isPressed;
            _hover = Ground(pos, out var gp) ? new Vector2Int(Mathf.FloorToInt(gp.x), Mathf.FloorToInt(gp.z)) : new Vector2Int(-1, -1);
            if (down && !_wasDown)
            {
                _pressPos = _lastPos = pos;
                _dragging = false;
                _pressOverUi = OverUi(pos);
            }
            else if (down && !_pressOverUi)
            {
                if (!_dragging && (pos - _pressPos).magnitude > 14f) _dragging = true;
                if (_dragging && Ground(_lastPos, out var a) && Ground(pos, out var b))
                {
                    _focus += a - b;
                    _focus.x = Mathf.Clamp(_focus.x, 0f, Sim.W);
                    _focus.z = Mathf.Clamp(_focus.z, -4f, Sim.H);
                    PlaceCamera();
                }
            }
            else if (!down && _wasDown && !_pressOverUi && !_dragging) Tap(pos);
            _lastPos = pos;
            _wasDown = down;
        }

        void Tap(Vector2 screen)
        {
            if (!Ground(screen, out var g)) return;
            int x = Mathf.FloorToInt(g.x), y = Mathf.FloorToInt(g.z);
            if (!Sim.InBounds(x, y)) { _selected = null; return; }
            if (_placing != null)
            {
                var d = Sim.Data.Building(_placing);
                int px = x - (d.w - 1) / 2, py = y - (d.h - 1) / 2;
                string why = Sim.CanPlace(_placing, px, py);
                if (why != null) { Toast(why); return; }
                _selected = Sim.Build(_placing, px, py);
                Toast($"{d.name} placed: builders will put it up");
                if (Sim.Money < Sim.CostOf(_placing)) _placing = null;
                return;
            }
            foreach (var b in Sim.Buildings)
                if (b.Contains(x, y)) { _selected = b; return; }
            if (Sim.Tiles[Sim.Idx(x, y)] == EngTile.Vein)
            {
                string ore = Sim.VeinOre[Sim.Idx(x, y)];
                if (Sim.Tap(x, y))
                    _floaters.Add((new Vector3(x + 0.5f, 0.6f, y + 0.5f), $"+${Sim.Data.Price(ore) * Sim.T.veinPrice:0}", Time.time));
                else Toast("Tapping too fast: 6 a minute");
                return;
            }
            _selected = null;
        }

        void Toast(string s) { _toast = s; _toastT = 3f; }

        // ── drawing ─────────────────────────────────────────────────────────────────────────────────────────────
        Material Mat(Color c, float ambient = 0.45f)
        {
            Color32 k = c;
            if (_mats.TryGetValue(k, out var m)) return m;
            m = new Material(shader) { enableInstancing = true, name = "Eng_" + c };
            m.SetColor("_BaseColor", c);
            m.SetFloat("_Ambient", ambient);
            _mats[k] = m;
            return m;
        }

        void Put(Material m, Mesh mesh, Matrix4x4 mx)
        {
            if (!_batches.TryGetValue(m, out var list)) { list = new List<Matrix4x4>(); _batches[m] = list; }
            _batchMesh[m] = mesh;
            list.Add(mx);
        }

        void Box(Color c, Vector3 centre, Vector3 size, float ambient = 0.45f) =>
            Put(Mat(c, ambient), _cube, Matrix4x4.TRS(centre - new Vector3(0f, size.y * 0.5f, 0f), Quaternion.identity, size));   // cube mesh sits on y = 0

        static Color ItemColor(string id) => id != null && ItemColors.TryGetValue(id, out var c) ? c : Color.magenta;

        void Draw()
        {
            foreach (var l in _batches.Values) l.Clear();
            var s = Sim;
            // ground, rocks, veins
            Put(Mat(new Color(0.33f, 0.36f, 0.3f), 1f), _quad,
                Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(s.W, 1f, s.H)));   // quad spans 0..1
            for (int y = 0; y < s.H; y++)
            for (int x = 0; x < s.W; x++)
            {
                var t = s.Tiles[s.Idx(x, y)];
                if (t == EngTile.Rock) Box(new Color(0.45f, 0.44f, 0.42f), new Vector3(x + 0.5f, 0.3f, y + 0.5f), new Vector3(0.96f, 0.6f, 0.96f));
                else if (t == EngTile.Vein)
                    Box(ItemColor(s.VeinOre[s.Idx(x, y)]), new Vector3(x + 0.5f, 0.06f, y + 0.5f), new Vector3(0.8f, 0.12f, 0.8f));
            }
            // buildings
            foreach (var b in s.Buildings)
            {
                float done = b.Built ? 1f : 1f - b.BuildLeft / Mathf.Max(1f, s.T.buildWork);
                float h = (b.Kind == "harvester" ? 0.8f : b.Kind == "dock" ? 0.5f : 1.2f) * Mathf.Lerp(0.15f, 1f, done);
                var c = b.Built ? b.Def.Colour : Color.Lerp(new Color(0.55f, 0.5f, 0.4f), b.Def.Colour, done * 0.5f);
                if (b == _selected) c = Color.Lerp(c, Color.white, 0.35f);
                Box(c, new Vector3(b.X + b.W * 0.5f, h * 0.5f, b.Y + b.H * 0.5f), new Vector3(b.W - 0.12f, h, b.H - 0.12f));
                // entrance mat
                int ex = b.Entrance % s.W, ey = b.Entrance / s.W;
                Box(new Color(0.85f, 0.8f, 0.55f), new Vector3(ex + 0.5f, 0.01f, ey + 0.5f), new Vector3(0.6f, 0.02f, 0.3f), 1f);
                // output stock pile
                int stock = 0;
                foreach (var v in b.Out.Values) stock += v;
                if (stock > 0 && b.Recipe != null)
                    Box(ItemColor(b.Recipe.output), new Vector3(b.X + b.W - 0.25f, h + 0.1f + stock * 0.01f, b.Y + 0.25f),
                        new Vector3(0.3f, 0.2f + stock * 0.02f, 0.3f));
            }
            // trucks at the dock's east edge
            var dock = s.Dock;
            foreach (var t in s.Trucks)
            {
                if (t.Away > 0f) continue;
                var p = new Vector3(s.W + 1.5f, 0.6f, dock.Y + 0.5f + t.Bay * 1.6f);
                Box(new Color(0.2f, 0.35f, 0.65f), p, new Vector3(2.6f, 1.2f, 1.2f));
                float f = t.Qty > 0 ? (float)t.Loaded / t.Qty : 0f;
                if (f > 0f) Box(ItemColor(t.Item), p + new Vector3(0.2f, 0.65f, 0f), new Vector3(2.0f * f, 0.25f, 1.0f));
            }
            // workers
            var camRot = _cam != null ? _cam.transform.rotation : Quaternion.identity;
            foreach (var w in s.Workers)
            {
                float bob = w.State == EngWorkerState.Walking ? Mathf.Abs(Mathf.Sin(w.WalkPhase * 9f)) * 0.06f : 0f;
                var pos = new Vector3(w.X, bob, w.Y);
                var rot = Quaternion.Euler(0f, w.Heading * Mathf.Rad2Deg, 0f);
                var col = s.Strike ? Color.Lerp(RoleColors[(int)w.Role], Color.gray, 0.6f) : RoleColors[(int)w.Role];
                Put(Mat(col), _worker, Matrix4x4.TRS(pos, rot, Vector3.one * (0.62f + 0.04f * w.Level)));
                if (w.Carrying) Box(ItemColor(w.Item), pos + new Vector3(0f, 0.85f, 0f), new Vector3(0.28f, 0.22f, 0.28f));
                if (w.State == EngWorkerState.Confused)
                    Put(Mat(new Color(1f, 0.92f, 0.2f), 1f), _glyph, Matrix4x4.TRS(pos + new Vector3(0, 1.1f, 0), camRot, Vector3.one * 0.7f));
            }
            // build ghost
            if (_placing != null && s.InBounds(_hover.x, _hover.y))
            {
                var d = s.Data.Building(_placing);
                int px = _hover.x - (d.w - 1) / 2, py = _hover.y - (d.h - 1) / 2;
                bool ok = s.CanPlace(_placing, px, py) == null;
                Box(ok ? new Color(0.3f, 0.9f, 0.4f) : new Color(0.9f, 0.3f, 0.25f),
                    new Vector3(px + d.w * 0.5f, 0.03f, py + d.h * 0.5f), new Vector3(d.w, 0.06f, d.h), 1f);
                Box(new Color(0.95f, 0.9f, 0.5f), new Vector3(px + 0.5f, 0.02f, py - 0.5f), new Vector3(0.6f, 0.04f, 0.3f), 1f);
            }

            var bounds = new Bounds(new Vector3(s.W * 0.5f, 0f, s.H * 0.5f), new Vector3(s.W + 10f, 10f, s.H + 10f));
            foreach (var kv in _batches)
            {
                if (kv.Value.Count == 0) continue;
                var rp = new RenderParams(kv.Key) { worldBounds = bounds, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                for (int i = 0; i < kv.Value.Count; i += 500)
                    Graphics.RenderMeshInstanced(rp, _batchMesh[kv.Key], 0, kv.Value, Mathf.Min(500, kv.Value.Count - i), i);
            }
        }

        // ── UI ──────────────────────────────────────────────────────────────────────────────────────────────────
        GUIStyle _small, _bold, _box;

        void OnGUI()
        {
            _guiScale = Mathf.Max(1f, Mathf.Min(Screen.width, Screen.height) / 720f);
            GUI.matrix = Matrix4x4.Scale(new Vector3(_guiScale, _guiScale, 1f));
            float vw = Screen.width / _guiScale, vh = Screen.height / _guiScale;
            if (_small == null)
            {
                _small = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
                _bold = new GUIStyle(GUI.skin.label) { fontSize = 16, fontStyle = FontStyle.Bold };
                _box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, padding = new RectOffset(8, 8, 6, 6) };
            }
            GUI.skin.button.fontSize = 14;
            GUI.skin.label.fontSize = 14;
            _uiRects.Clear();
            var s = Sim;

            Labels();

            // top bar
            bool narrow = vw < 820f;
            var top = new Rect(0, 0, vw, narrow ? 112 : 64);
            _uiRects.Add(top);
            GUILayout.BeginArea(top, _box);
            GUILayout.BeginHorizontal();
            GUILayout.Label($"${Money(s.Money)}", _bold, GUILayout.Width(120));
            GUILayout.Label($"Payday in {s.PaydayIn:0}s\npayroll ${s.Payroll:0}" + (s.Strike ? $"  STRIKE (owed ${s.Owed:0})" : ""), _small, GUILayout.Width(170));
            GUILayout.Label($"Crew {s.Workers.Count}/{s.Beds}\nlast payday +${s.IncomeLastPayday:0}", _small, GUILayout.Width(150));
            GUILayout.Label($"Power {s.PowerSupply:0}/{s.PowerDemand:0} eV\nearned ${Money(s.Lifetime)}", _small, GUILayout.Width(150));
            GUILayout.Label($"{EngSim.FormatTime(s.Time)}", _small, GUILayout.Width(60));
            if (s.Site != null) GUILayout.Label($"Sphere {s.Stage}/{s.StageCount}", _bold, GUILayout.Width(110));
            if (narrow) { GUILayout.EndHorizontal(); GUILayout.BeginHorizontal(); }
            GUILayout.FlexibleSpace();
            if (GUILayout.Button("Fit", GUILayout.Width(44), GUILayout.Height(40))) FitCamera();
            for (int i = 0; i < Speeds.Length; i++)
                if (GUILayout.Toggle(_speed == i, i == 0 ? "||" : $"{Speeds[i]:0}x", GUI.skin.button, GUILayout.Width(44), GUILayout.Height(40))) _speed = i;
            if (GUILayout.Button("+$10k", GUILayout.Width(60), GUILayout.Height(40))) s.Money += 10000;
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            // tabs
            var tabs = new Rect(0, vh - 52, Mathf.Min(vw, 560), 52);
            _uiRects.Add(tabs);
            GUILayout.BeginArea(tabs, _box);
            GUILayout.BeginHorizontal();
            foreach (Tab t in System.Enum.GetValues(typeof(Tab)))
            {
                if (t == Tab.None) continue;
                if (GUILayout.Toggle(_tab == t, t.ToString(), GUI.skin.button, GUILayout.Height(38)) != (_tab == t))
                    _tab = _tab == t ? Tab.None : t;
            }
            GUILayout.EndHorizontal();
            GUILayout.EndArea();

            if (_tab != Tab.None)
            {
                var panel = new Rect(0, vh - 52 - 330, Mathf.Min(vw, 380), 330);
                _uiRects.Add(panel);
                GUILayout.BeginArea(panel, _box);
                _scroll = GUILayout.BeginScrollView(_scroll);
                switch (_tab)
                {
                    case Tab.Build: BuildPanel(); break;
                    case Tab.Crew: CrewPanel(); break;
                    case Tab.Research: ResearchPanel(); break;
                    case Tab.Trucks: TrucksPanel(); break;
                    case Tab.Log: foreach (var l in s.Log) GUILayout.Label(l, _small); break;
                }
                GUILayout.EndScrollView();
                GUILayout.EndArea();
            }

            if (_selected != null) Inspector(vw, top.yMax + 8);

            if (_placing != null)
            {
                var r = new Rect(vw * 0.5f - 170, top.yMax + 8, 340, 44);
                _uiRects.Add(r);
                GUILayout.BeginArea(r, _box);
                GUILayout.BeginHorizontal();
                GUILayout.Label($"Tap to place {s.Data.Building(_placing).name} (${s.CostOf(_placing):0})", _small);
                if (GUILayout.Button("Done", GUILayout.Width(60))) _placing = null;
                GUILayout.EndHorizontal();
                GUILayout.EndArea();
            }
            if (_toastT > 0f) GUI.Label(new Rect(vw * 0.5f - 200, top.yMax + 58, 400, 30), _toast, _bold);
        }

        void Labels()
        {
            if (_cam == null) return;
            var st = new GUIStyle(GUI.skin.label) { fontSize = 11, alignment = TextAnchor.MiddleCenter };
            st.normal.textColor = Color.white;
            foreach (var b in Sim.Buildings)
            {
                var sp = _cam.WorldToScreenPoint(new Vector3(b.X + b.W * 0.5f, 1.6f, b.Y + b.H * 0.5f));
                if (sp.z < 0f) continue;
                var g = new Vector2(sp.x / _guiScale, (Screen.height - sp.y) / _guiScale);
                string name = b.Kind == "harvester" ? (b.Recipe != null ? Sim.Data.Item(b.Recipe.output).name : "Harvester") : b.Def.name;
                string text = !b.Built ? $"{name} (building)" : Sim.Slots(b) > 0 ? $"{name} {b.Staff.Count}/{Sim.Slots(b)}" : name;
                GUI.Label(new Rect(g.x - 70, g.y - 10, 140, 20), text, st);
            }
            float now = Time.time;
            _floaters.RemoveAll(f => now - f.t > 1.5f);
            foreach (var f in _floaters)
            {
                var sp = _cam.WorldToScreenPoint(f.pos + Vector3.up * (now - f.t));
                GUI.Label(new Rect(sp.x / _guiScale - 40, (Screen.height - sp.y) / _guiScale - 10, 80, 20), f.text, st);
            }
        }

        static string Money(double v) =>
            v >= 1e6 ? $"{v / 1e6:0.00}M" : v >= 1e4 ? $"{v / 1e3:0.0}k" : $"{v:0}";

        void BuildPanel()
        {
            var s = Sim;
            GUILayout.Label("Tap a building, then tap the map. Harvesters go on ore veins; every building needs its entrance (the mat below it) reachable.", _small);
            foreach (var d in s.Data.buildings)
            {
                if (d.id == "dock" || d.id == "lab") continue;
                if (d.id == "megasite" && s.Site != null) continue;       // one site: hidden once placed
                bool open = s.IsUnlocked(d.unlock);
                GUI.enabled = open;
                string label = open ? $"{d.name}  ${s.CostOf(d.id):0}  ({d.w}x{d.h})" : $"{d.name}  (research {ResearchName(d.unlock)})";
                if (GUILayout.Button(label, GUILayout.Height(30))) { _placing = d.id; _selected = null; }
                GUI.enabled = true;
            }
        }

        string ResearchName(string id)
        {
            foreach (var r in Sim.Data.research) if (r.id == id) return r.name;
            return id;
        }

        void CrewPanel()
        {
            var s = Sim;
            GUILayout.Label($"Crew {s.Workers.Count} of {s.Beds} beds (limit {s.T.crewCap:0}). Payroll ${s.Payroll:0} per payday.", _small);
            GUILayout.Label("Hire adds a level-1 worker (needs a free bed and cash for the next payday). Retrain moves an idle worker of another role here for free, keeping their level.", _small);
            foreach (EngRole r in System.Enum.GetValues(typeof(EngRole)))
            {
                int n = 0, idle = 0, lv = 0;
                foreach (var w in s.Workers)
                    if (w.Role == r)
                    {
                        n++; lv += w.Level;
                        if (w.Post == null && w.From == null && w.To == null) idle++;
                    }
                GUILayout.BeginHorizontal();
                var st = new GUIStyle(_small);
                st.normal.textColor = RoleColors[(int)r];
                GUILayout.Label($"{r} {n}" + (n > 0 ? $" L{(float)lv / n:0.0}" : "") + (idle > 0 ? $" ({idle} idle)" : ""), st, GUILayout.Width(150));
                if (GUILayout.Button($"Hire ${s.Salary(r, 1):0}", GUILayout.Width(80)))
                {
                    string why = s.CanHire(r);
                    if (why != null) Toast(why); else s.Hire(r);
                }
                if (GUILayout.Button("Retrain", GUILayout.Width(64)) && !s.RetrainInto(r)) Toast("No idle worker to retrain");
                if (GUILayout.Button("Promote", GUILayout.Width(64)) && s.PromoteLowest(null, r) == null) Toast("Can't promote (money or top level)");
                GUILayout.EndHorizontal();
            }
        }

        void ResearchPanel()
        {
            var s = Sim;
            var r = s.NextResearch;
            if (r == null) GUILayout.Label("Everything researched.", _bold);
            else
            {
                GUILayout.Label(r.name, _bold);
                GUILayout.Label($"Cost ${r.cost:0}   timer {EngSim.FormatTime(r.timer * s.ResearchTimerScale)}", _small);
                if (r.goodsQty > 0)
                    GUILayout.Label($"Goods at the lab: {s.GoodsAtLab(r)}/{r.goodsQty} {s.Data.Item(r.goods).name} (haulers bring them first)", _small);
                if (s.Researching != null) GUILayout.Label($"Researching: {EngSim.FormatTime(s.ResearchLeft)} left", _small);
                else
                {
                    string why = s.CanStartResearch();
                    GUI.enabled = why == null;
                    if (GUILayout.Button(why ?? "Start research", GUILayout.Height(34))) s.StartResearch();
                    GUI.enabled = true;
                }
            }
            GUILayout.Space(6);
            GUILayout.Label("Haul goods to the lab: " + (s.DeliverGoods ? "yes" : "not yet"), _small);
            GUILayout.BeginHorizontal();
            foreach (EngLabMode m in System.Enum.GetValues(typeof(EngLabMode)))
                if (GUILayout.Toggle(s.LabMode == m, m == EngLabMode.Auto ? "Auto (once cash allows)" : m.ToString(), GUI.skin.button)) s.LabMode = m;
            GUILayout.EndHorizontal();
            bool quick = GUILayout.Toggle(s.ResearchTimerScale < 1f, " Quick timers (x0.1, sandbox only)");
            s.ResearchTimerScale = quick ? 0.1f : 1f;
            if (Debug.isDebugBuild)
            {
                GUILayout.Space(6);
                if (GUILayout.Button("Skip to Engineering (dev)", GUILayout.Height(30)))
                {
                    s.SkipToEngineering();
                    Toast("Research done up to superconductors; cash and dock stock granted");
                }
            }
            GUILayout.Space(6);
            foreach (var x in s.Data.research)
            {
                string state = s.Researched.Contains(x.id) ? "done" : s.Researching == x ? "running" : "";
                string goods = x.goodsQty > 0 ? $" + {x.goodsQty} {x.goods}" : "";
                GUILayout.Label($"{x.name}: ${x.cost:0}{goods}  {state}", _small);
            }
        }

        void TrucksPanel()
        {
            var s = Sim;
            GUILayout.Label($"Bays: {s.Bays} (one more per {s.T.loadersPerBay:0} loaders). Loaders at the dock load the waiting truck; goods at the dock that no truck wants sell at {s.T.veinPrice:P0} each payday.", _small);
            foreach (var t in s.Trucks)
            {
                if (t.Away > 0f) GUILayout.Label($"Bay {t.Bay + 1}: truck back in {t.Away:0}s", _small);
                else GUILayout.Label($"Bay {t.Bay + 1}: {t.Loaded}/{t.Qty} {s.Data.Item(t.Item).name}, pays ${s.OrderPay(t):0}  (dock has {EngSim.Get(s.Dock.In, t.Item)})", _small);
            }
            GUILayout.Label("Dock stock: " + Stock(s.Dock.In), _small);
            if (s.Data.supply != null && !string.IsNullOrEmpty(s.Data.supply.item))
            {
                string name = s.Data.Item(s.Data.supply.item).name;
                string line = s.SupplyActive
                    ? (s.SupplyIn > 0f ? $"on the road, arrives in {s.SupplyIn:0}s" : $"arrived: waiting for ${s.SupplyCost + s.Payroll:0} cash")
                    : s.SupplyWaiting > 0 ? $"{s.SupplyWaiting} waiting to be unloaded" : "idle (starts once Dyson nodes are researched)";
                GUILayout.Label($"Supply truck ({name}, {s.Data.supply.supplyBatch:0} for ${s.SupplyCost:0}): {line}. Dock stock: {EngSim.Get(s.Dock.Out, s.Data.supply.item)}. Trips: {s.SupplyTrips}", _small);
            }
            if (s.Dock.Out.Count > 0) GUILayout.Label("Dock reserve (haulers take it to buildings): " + Stock(s.Dock.Out), _small);
        }

        string Stock(Dictionary<string, int> d)
        {
            if (d.Count == 0) return "-";
            var parts = new List<string>();
            foreach (var kv in d) parts.Add($"{kv.Value} {Sim.Data.Item(kv.Key)?.name ?? kv.Key}");
            return string.Join(", ", parts);
        }

        void SiteInfo()
        {
            var s = Sim;
            var m = s.Data.megastructure;
            if (s.Stage >= s.StageCount)
            {
                GUILayout.Label($"{m.name} complete.", _small);
            }
            else
            {
                var st = s.CurrentStage;
                GUILayout.Label($"Stage {s.Stage + 1}/{s.StageCount}: {st.name}  (reward {st.reward} +{st.value:0.##})", _small);
                var parts = new List<string>();
                foreach (var q in st.costs) parts.Add($"{System.Math.Min(EngSim.Get(s.Site.In, q.item), q.qty)}/{q.qty} {s.Data.Item(q.item).name}");
                GUILayout.Label("Parts on site: " + string.Join(", ", parts), _small);
                float tw = Mathf.Max(1f, s.T.stageBuildWork);
                GUILayout.Label(s.StageReady() ? $"Building: {(1f - s.StageWork / tw):P0} (builders work on it when none are constructing)" : "Building starts when every part is on site", _small);
                GUILayout.HorizontalSlider(1f - s.StageWork / tw, 0f, 1f);
            }
            GUILayout.Label($"Rewards so far: output +{s.OutBonus:0.##}, speed +{s.SpeedBonus:0.##}, prestige gain +{s.PrestigeBonus:0.##} (stored: no prestige here)", _small);
        }

        void Inspector(float vw, float y)
        {
            var s = Sim;
            var b = _selected;
            var r = new Rect(vw - 330, y, 330, 400);
            _uiRects.Add(r);
            GUILayout.BeginArea(r, _box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(b.Def.name, _bold);
            if (GUILayout.Button("X", GUILayout.Width(30))) _selected = null;
            GUILayout.EndHorizontal();
            if (b == null || _selected == null) { GUILayout.EndArea(); return; }
            GUILayout.Label(b.Built ? b.Status : $"Under construction: {b.BuildLeft:0} builder-s left" + (s.Count(EngRole.Builder) == 0 ? " (hire a builder)" : ""), _small);
            if (b.Recipe != null && b.Kind != "generator")
            {
                string ins = b.Recipe.IsMine ? "vein" : string.Join(" + ", System.Array.ConvertAll(b.Recipe.inputs, q => $"{q.qty} {s.Data.Item(q.item).name}"));
                GUILayout.Label($"Recipe: {ins} -> {s.Data.Item(b.Recipe.output).name} ({b.Recipe.craft:0}s, {b.Recipe.role})", _small);
                GUILayout.HorizontalSlider(b.Progress, 0f, 1f);
                if (s.RecipesFor(b).Count > 1 && GUILayout.Button("Change recipe")) s.CycleRecipe(b);
            }
            if (b == s.Site && b.Built) SiteInfo();
            if (b.Kind == "quarters") GUILayout.Label($"{s.T.bedsPerQuarters:0} beds", _small);
            if (b == s.Lab)
            {
                var nr = s.NextResearch;
                GUILayout.Label(nr == null ? "Nothing left to research" : $"Next: {nr.name}, goods {s.GoodsAtLab(nr)}/{nr.goodsQty}", _small);
            }
            GUILayout.Label("In: " + Stock(b.In), _small);
            GUILayout.Label("Out: " + Stock(b.Out), _small);
            var role = s.RoleFor(b);
            if (role != null)
            {
                var lv = new List<string>();
                foreach (var w in b.Staff) lv.Add($"L{w.Level}" + (w.State == EngWorkerState.Working ? "" : w.State == EngWorkerState.Confused ? "?" : "~"));
                GUILayout.Label($"{role}s {b.Staff.Count}/{s.Slots(b)}: {string.Join(" ", lv)}", _small);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("+ worker", GUILayout.Height(32))) { var why = s.AddWorker(b); if (why != null) Toast(why); }
                if (GUILayout.Button("- worker", GUILayout.Height(32))) s.RemoveWorker(b);
                EngWorker low = null;
                foreach (var w in b.Staff) if (low == null || w.Level < low.Level) low = w;
                string pc = low != null && low.Level < s.T.maxLevel ? $"Promote ${s.PromoteCost(low):0}" : "Promote";
                if (GUILayout.Button(pc, GUILayout.Height(32)) && s.PromoteLowest(b, role.Value) == null) Toast("Can't promote");
                GUILayout.EndHorizontal();
            }
            if (b != s.Dock && b != s.Lab && b != s.Site && GUILayout.Button("Demolish (50% back)")) { s.Demolish(b); _selected = null; }
            GUILayout.EndArea();
        }
    }
}
