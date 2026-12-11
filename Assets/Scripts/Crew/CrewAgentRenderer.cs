using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Draws the crew world's workers (C4a): <c>Graphics.RenderMeshInstanced</c> of the baked A+ figures (<see cref="CrewBodies"/>,
    /// 2026-12-09: one draw per flipbook frame in use; walking, carrying, at work or confused, the confused loop has its own "?"),
    /// else the spike's code-built stand-in in a role colour; a small red sign over the head when on strike. Parked trucks are
    /// the dock concept's flatbed (<c>crew_truck</c>), else item-tinted boxes. Agent positions are in cell units (cell x spans [x, x+1)); the grid puts
    /// cell x's centre at <c>x * cellSize</c>, so a position maps to <c>(p - 0.5) * cellSize</c>.
    /// <para>
    /// Draws only while <see cref="CrewNavHost"/> is active (the crew world is live) and the gameplay camera
    /// (<c>Camera.main</c>) is enabled and renders something; into that camera only. There is no shared "hide under a full-screen
    /// panel" rule in the game: UI Toolkit panels draw over the world, so the workers just sit under them.
    /// </para>
    /// Reading the agents through the EntityManager syncs with the move jobs scheduled earlier in the frame.
    /// </summary>
    public sealed class CrewAgentRenderer : MonoBehaviour
    {
        /// <summary>Role colours, in <see cref="CrewSpots.RoleIds"/> order: miner ochre, smelter orange-red, forger steel blue, then muted.</summary>
        public static readonly Color[] RoleColors =
        {
            new Color(0.80f, 0.58f, 0.12f),   // miner: ochre
            new Color(0.90f, 0.32f, 0.10f),   // smelter: orange-red
            new Color(0.35f, 0.55f, 0.80f),   // forger: steel blue
            new Color(0.55f, 0.62f, 0.64f),   // operator: grey-teal
            new Color(0.40f, 0.60f, 0.42f),   // transporter: muted green
            new Color(0.62f, 0.47f, 0.68f),   // loader: muted violet
            new Color(0.82f, 0.76f, 0.60f),   // builder: sand
        };

        const float ConfusedAfter = 0.5f;   // seconds Confused before the "?" shows (a field being rebuilt is not a problem)
        const int   Batch = 500;

        GridRenderer _grid;
        World _world;
        EntityQuery _query;
        Mesh _worker, _glyph, _sign;
        Material _material;
        // 2026-12-09: the baked A+ workers (CrewBodies, owner pick 2026-12-07) and the dock concept's truck (MetalBodies
        // crew_truck). Null = not baked: the code-built stand-in and the item-tinted truck boxes.
        Material _figureMat, _truckMat, _loadMat;
        // A carried load is the item's own baked model where it has one (MetalBodies item_<id>), else a box in its colour.
        readonly Dictionary<int, Mesh> _loadMesh = new Dictionary<int, Mesh>();
        readonly Dictionary<Mesh, float> _loadScale = new Dictionary<Mesh, float>();
        readonly List<(Mesh mesh, Matrix4x4 trs, int glow)> _models = new List<(Mesh, Matrix4x4, int)>();
        readonly Dictionary<int, MaterialPropertyBlock> _heatBlocks = new Dictionary<int, MaterialPropertyBlock>();
        const float LoadSize = 0.17f;        // cells across, the longest side of a carried model
        Mesh _truck;
        bool _figures;
        readonly Dictionary<Mesh, List<Matrix4x4>> _figureMatrices = new Dictionary<Mesh, List<Matrix4x4>>();
        const float FigureHeight  = 0.45f;   // cells (bake_workers.py HEIGHT)
        const float MaxWalkCycles = 2.6f;    // walk cycles a second at most; faster walking slides the feet rather than blur the legs
        MaterialPropertyBlock[] _roleBlocks;
        MaterialPropertyBlock _glyphBlock, _signBlock;
        readonly List<Matrix4x4>[] _roleMatrices = new List<Matrix4x4>[RoleColors.Length];
        readonly List<Matrix4x4> _glyphMatrices = new List<Matrix4x4>();
        readonly List<Matrix4x4> _signMatrices = new List<Matrix4x4>();
        // C4b: a carrying transporter shows its load as a small box tinted by the item (one draw per item).
        // C7: a hot load glows orange and fades to the item's tint as its heat runs out, so loads are drawn per (item, glow step).
        readonly Dictionary<long, List<Matrix4x4>> _loadMatrices = new Dictionary<long, List<Matrix4x4>>();
        readonly Dictionary<long, MaterialPropertyBlock> _glowBlocks = new Dictionary<long, MaterialPropertyBlock>();
        readonly Dictionary<int, MaterialPropertyBlock> _loadBlocks = new Dictionary<int, MaterialPropertyBlock>();
        static readonly Color HotGlow = new Color(1f, 0.42f, 0.06f);
        float _heatSeconds = 120f;

        // C5a: a parked truck is a simple box per occupied dock bay, tinted by the item it is loading (the real art comes later).
        readonly List<CrewService.ParkedTruck> _parked = new List<CrewService.ParkedTruck>();
        readonly Dictionary<int, List<Matrix4x4>> _truckMatrices = new Dictionary<int, List<Matrix4x4>>();
        // 2026-12-10: trucks drive out over a bridge into a tunnel and back (CrewTruckRoute); the road is one mesh.
        readonly List<CrewService.TruckView> _views = new List<CrewService.TruckView>();
        CrewTruckRoute _route;
        Mesh _road;
        Material _roadMat;
        readonly MaterialPropertyBlock[] _truckBlocks = new MaterialPropertyBlock[2 * CrewTrucks.MaxBays];
        static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");   // MetalForge multiplies its light by this

        // C6b: a construction site is wrapped in a scaffold: four posts and a frame round its footprint, in sand (the real art comes later).
        readonly List<CrewService.SiteView> _sites = new List<CrewService.SiteView>();
        readonly List<Matrix4x4> _scaffold = new List<Matrix4x4>();
        MaterialPropertyBlock _scaffoldBlock;

        /// <summary>Construction sites drawn last frame (readout and tests).</summary>
        public int LastSitesDrawn { get; private set; }

        /// <summary>Trucks drawn last frame (readout and tests).</summary>
        public int LastTrucksDrawn { get; private set; }

        /// <summary>Workers drawn last frame (readout and tests).</summary>
        public int LastDrawn { get; private set; }

        void OnDestroy()
        {
            if (_worker != null) Destroy(_worker);
            if (_glyph != null) Destroy(_glyph);
            if (_sign != null) Destroy(_sign);
            if (_material != null) Destroy(_material);
            if (_figureMat != null) Destroy(_figureMat);
            if (_truckMat != null) Destroy(_truckMat);
            if (_road != null) Destroy(_road);
            if (_roadMat != null) Destroy(_roadMat);
            if (_loadMat != null) Destroy(_loadMat);
        }

        bool EnsureResources()
        {
            if (_material != null) return true;
            var shader = Shader.Find("MobileIdleBuilder/CrewInstanced");
            if (shader == null) return false;
            _material = new Material(shader) { enableInstancing = true, name = "CrewWorkers" };
            _worker = CrewMeshes.Worker(2);
            _glyph  = CrewMeshes.QuestionMark();
            _sign   = CrewMeshes.Cube();
            _roleBlocks = new MaterialPropertyBlock[RoleColors.Length];
            for (int r = 0; r < RoleColors.Length; r++)
            {
                _roleMatrices[r] = new List<Matrix4x4>();
                _roleBlocks[r] = new MaterialPropertyBlock();
                _roleBlocks[r].SetColor("_BaseColor", RoleColors[r]);
                _roleBlocks[r].SetFloat("_Ambient", 0.45f);
            }
            _glyphBlock = new MaterialPropertyBlock();
            _glyphBlock.SetColor("_BaseColor", new Color(1f, 0.92f, 0.2f));
            _glyphBlock.SetFloat("_Ambient", 1f);
            _signBlock = new MaterialPropertyBlock();
            _signBlock.SetColor("_BaseColor", new Color(0.9f, 0.1f, 0.1f));
            _signBlock.SetFloat("_Ambient", 1f);

            _figures = CrewBodies.Available;
            if (_figures)
            {
                _figureMat = new Material(shader) { enableInstancing = true, name = "CrewFigures" };
                _figureMat.SetColor("_BaseColor", Color.white);
                _figureMat.SetFloat("_Ambient", 0.55f);
                _figureMat.SetFloat("_VertexColor", 1f);
            }
            _truck = MetalBodies.Get("crew_truck");
            if (_truck != null) _truckMat = MetalLook.NewMaterial("CrewTruck", Color.white);
            _roadMat = MetalLook.NewMaterial("CrewRoad", Color.white);
            // MetalForge's sheen lights every surface a little, so dark asphalt needs the whole material turned down
            if (_roadMat != null) _roadMat.SetColor(BaseColorId, new Color(0.6f, 0.6f, 0.6f, 1f));
            for (int i = 0; i < _truckBlocks.Length; i++) _truckBlocks[i] = new MaterialPropertyBlock();
            _loadMat = MetalLook.NewMaterial("CrewLoads", Color.white);
            return true;
        }

        void LateUpdate()
        {
            LastDrawn = 0;
            if (!CrewNavHost.IsActive) return;
            var cam = Camera.main;
            if (cam == null || !cam.isActiveAndEnabled || cam.cullingMask == 0) return;
            if (_grid == null) _grid = FindAnyObjectByType<GridRenderer>();
            if (_grid == null || !EnsureResources()) return;

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null || !world.IsCreated) return;
            if (world != _world)
            {
                _world = world;
                _query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CrewAgent>(), ComponentType.ReadOnly<CrewWorkerRef>(),
                                                               ComponentType.ReadOnly<CrewHaul>());
            }
            DrawTrucks(cam);
            DrawSites(cam);
            if (_query.IsEmpty) return;

            using var agents = _query.ToComponentDataArray<CrewAgent>(Allocator.Temp);
            using var refs   = _query.ToComponentDataArray<CrewWorkerRef>(Allocator.Temp);
            using var hauls  = _query.ToComponentDataArray<CrewHaul>(Allocator.Temp);

            float cs = _grid.CellSize;
            var crew = CrewService.Instance;
            if (crew != null) _heatSeconds = crew.Config.HeatSeconds;
            var camRot = cam.transform.rotation;
            foreach (var l in _roleMatrices) l.Clear();
            foreach (var l in _figureMatrices.Values) l.Clear();
            _models.Clear();
            _glyphMatrices.Clear();
            _signMatrices.Clear();
            foreach (var l in _loadMatrices.Values) l.Clear();
            float time = Time.time;
            StandingSlots(agents, refs);
            for (int i = 0; i < agents.Length; i++)
            {
                var a = agents[i];
                var pos = new Vector3((a.Position.x - 0.5f) * cs, 0.02f * cs, (a.Position.y - 0.5f) * cs);
                // At its post a worker faces the building it works (CrewAgent.Face); otherwise the way it last walked.
                bool facePost = a.State == CrewAgentState.Arrived && (a.Face.x != 0f || a.Face.y != 0f);
                var fwd = facePost ? new Vector3(a.Face.x, 0f, a.Face.y) : new Vector3(a.Heading.x, 0f, a.Heading.y);
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.back;
                // Workers pass through each other (owner 2026-12-10), so the ones standing in one cell are fanned out side by side.
                float side = _standOffset[i];
                if (side != 0f) pos += Vector3.Cross(Vector3.up, fwd.normalized) * (side * cs);
                int role = Mathf.Min(refs[i].Role, RoleColors.Length - 1);
                bool carrying = hauls[i].Phase == CrewHaulPhase.ToDest && hauls[i].Carried > 0;
                bool confused = a.State == CrewAgentState.Confused && a.Timer >= ConfusedAfter;
                var trs = Matrix4x4.TRS(pos, Quaternion.LookRotation(fwd, Vector3.up), Vector3.one * cs);
                bool drawn = _figures && AddFigure(role, a, carrying, confused, refs[i].Striking != 0, i, time, trs);
                if (!drawn) _roleMatrices[role].Add(trs);
                float h = drawn ? FigureHeight : 0.8f;   // the figure's height in cells (the stand-in is 0.8)

                var model = carrying ? LoadModel(hauls[i].Item) : null;
                if (model != null)
                {
                    var carry = pos + fwd.normalized * (0.27f * h * cs) + new Vector3(0f, 0.6f * h * cs, 0f);
                    var look = carry - cam.transform.position;   // baked in the mockup camera's frame: face the camera, like the belts
                    _models.Add((model, Matrix4x4.TRS(carry, Quaternion.LookRotation(look, Vector3.up), Vector3.one * (_loadScale[model] * cs)),
                                 CrewHeat.Glow(hauls[i].Heat, _heatSeconds)));
                }
                else if (carrying)
                {
                    long loadKey = LoadKey(hauls[i].Item, CrewHeat.Glow(hauls[i].Heat, _heatSeconds));
                    if (!_loadMatrices.TryGetValue(loadKey, out var load)) _loadMatrices[loadKey] = load = new List<Matrix4x4>();
                    // the figure holds its load at the chest: a small box there shows the item and its heat
                    var carry = pos + fwd.normalized * (0.27f * h * cs) + new Vector3(0f, 0.55f * h * cs, 0f);
                    load.Add(Matrix4x4.TRS(carry, Quaternion.LookRotation(fwd, Vector3.up), new Vector3(0.3f, 0.22f, 0.3f) * (h * cs)));
                }

                var above = pos + new Vector3(0f, (h + 0.25f) * cs + 0.05f * cs * Mathf.Sin(time * 4f + i), 0f);
                if (refs[i].Striking != 0)
                    _signMatrices.Add(Matrix4x4.TRS(above, camRot, new Vector3(0.26f, 0.34f, 0.04f) * cs));
                else if (confused && !drawn)
                    _glyphMatrices.Add(Matrix4x4.TRS(above, camRot, Vector3.one * cs));   // a figure's confused loop has its own "?"
            }

            var bounds = new Bounds(new Vector3((_grid.Width - 1) * cs * 0.5f, 0.5f * cs, (_grid.Height - 1) * cs * 0.5f),
                                    new Vector3(_grid.Width * cs + 2f, 4f * cs, _grid.Height * cs + 2f));
            for (int r = 0; r < RoleColors.Length; r++) Draw(cam, _worker, _roleMatrices[r], _roleBlocks[r], bounds);
            foreach (var kv in _figureMatrices) Draw(cam, kv.Key, kv.Value, null, bounds, _figureMat);
            foreach (var kv in _loadMatrices)
            {
                if (kv.Value.Count == 0) continue;
                if (!_glowBlocks.TryGetValue(kv.Key, out var block))
                {
                    int item = (int)(kv.Key >> 8), glow = (int)(kv.Key & 0xFF);
                    block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", GlowColor(ItemColors.For(item), glow));
                    block.SetFloat("_Ambient", glow > 0 ? 1f : 0.8f);
                    _glowBlocks[kv.Key] = block;
                }
                Draw(cam, _sign, kv.Value, block, bounds);
            }
            DrawModels(cam);
            Draw(cam, _glyph, _glyphMatrices, _glyphBlock, bounds);
            Draw(cam, _sign, _signMatrices, _signBlock, bounds);
            LastDrawn = agents.Length;
        }

        static long LoadKey(int item, int glow) => ((long)item << 8) | (uint)glow;

        /// <summary>The item's baked model (hematite as its ore rock, steel as its beam...), null when it has none.</summary>
        Mesh LoadModel(int item)
        {
            if (_loadMat == null) return null;
            if (_loadMesh.TryGetValue(item, out var m)) return m;
            string name = CrewItems.Name(item);
            m = string.IsNullOrEmpty(name) || !MetalItemVisuals.Has(name) ? null : MetalBodies.Get("item_" + name);
            if (m != null)
            {
                var s = m.bounds.size;
                _loadScale[m] = LoadSize / Mathf.Max(0.01f, Mathf.Max(s.x, Mathf.Max(s.y, s.z)));
            }
            _loadMesh[item] = m;
            return m;
        }

        // One draw per carried model (a hundred transporters at most); a hot load glows by its heat (the shader's _Heat).
        void DrawModels(Camera cam)
        {
            if (_models.Count == 0) return;
            var rp = new RenderParams(_loadMat)
            {
                camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f),
            };
            foreach (var (mesh, trs, glow) in _models)
            {
                if (!_heatBlocks.TryGetValue(glow, out var block))
                {
                    block = new MaterialPropertyBlock();
                    block.SetFloat("_Heat", glow / (float)CrewHeat.GlowSteps);
                    _heatBlocks[glow] = block;
                }
                rp.matProps = block;
                Graphics.RenderMesh(rp, mesh, 0, trs);
            }
        }

        /// <summary>
        /// Queues the worker's baked figure: confused (its own "?"), walking (carrying, for a loaded transporter), at work at
        /// its post (a transporter stands idle), or standing still while on strike. False when the role has no frames.
        /// </summary>
        bool AddFigure(int role, in CrewAgent a, bool carrying, bool confused, bool striking, int i, float time, Matrix4x4 trs)
        {
            CrewBodies.Loop loop;
            float rate;
            if (confused) { loop = CrewBodies.Loop.Confused; rate = 0.8f; }
            else if (striking) { loop = CrewBodies.Loop.Walk; rate = 0f; }
            else if (a.State == CrewAgentState.Walking)
            {
                loop = carrying && CrewBodies.Frames(role, CrewBodies.Loop.Carry) != null ? CrewBodies.Loop.Carry : CrewBodies.Loop.Walk;
                rate = Mathf.Clamp(a.Speed / CrewBodies.CellsPerWalkCycle, 0.8f, MaxWalkCycles);
            }
            else { loop = CrewBodies.Loop.Work; rate = CrewBodies.WorkLoopsPerSecond(role); }

            var frames = CrewBodies.Frames(role, loop);
            if (frames == null || frames.Length == 0) return false;
            float phase = time * rate + i * 0.37f;   // workers out of step with each other
            int f = Mathf.FloorToInt((phase - Mathf.Floor(phase)) * frames.Length) % frames.Length;
            var mesh = frames[f];
            if (mesh == null) return false;
            if (!_figureMatrices.TryGetValue(mesh, out var list)) _figureMatrices[mesh] = list = new List<Matrix4x4>();
            list.Add(trs);
            return true;
        }

        /// <summary>The load box's colour: the item's tint, or orange blended toward it as the heat falls (glow step 0 = cold = the tint).</summary>
        public static Color GlowColor(Color tint, int glow) =>
            glow <= 0 ? tint : Color.Lerp(tint, HotGlow, glow / (float)CrewHeat.GlowSteps);

        // Posts at the four corners and a frame along the top of every construction site's footprint. The building under it still draws.
        void DrawSites(Camera cam)
        {
            LastSitesDrawn = 0;
            _scaffold.Clear();
            var svc = CrewService.Instance;
            if (svc == null) return;
            svc.GetSites(_sites);
            if (_sites.Count == 0) return;

            float cs = _grid.CellSize;
            const float post = 0.07f, height = 1.35f;
            foreach (var s in _sites)
            {
                float x0 = (s.X - 0.5f) * cs + post * cs * 0.5f, x1 = (s.X + s.W - 0.5f) * cs - post * cs * 0.5f;
                float z0 = (s.Y - 0.5f) * cs + post * cs * 0.5f, z1 = (s.Y + s.H - 0.5f) * cs - post * cs * 0.5f;
                for (int ix = 0; ix < 2; ix++)   // no new[] here: it ran every frame per site (C10c)
                    for (int iz = 0; iz < 2; iz++)
                        _scaffold.Add(Matrix4x4.TRS(new Vector3(ix == 0 ? x0 : x1, height * 0.5f * cs, iz == 0 ? z0 : z1), Quaternion.identity, new Vector3(post, height, post) * cs));
                float top = height * cs, w = x1 - x0, d = z1 - z0, mx = (x0 + x1) * 0.5f, mz = (z0 + z1) * 0.5f;
                _scaffold.Add(Matrix4x4.TRS(new Vector3(mx, top, z0), Quaternion.identity, new Vector3(w, post * cs, post * cs)));
                _scaffold.Add(Matrix4x4.TRS(new Vector3(mx, top, z1), Quaternion.identity, new Vector3(w, post * cs, post * cs)));
                _scaffold.Add(Matrix4x4.TRS(new Vector3(x0, top, mz), Quaternion.identity, new Vector3(post * cs, post * cs, d)));
                _scaffold.Add(Matrix4x4.TRS(new Vector3(x1, top, mz), Quaternion.identity, new Vector3(post * cs, post * cs, d)));
                LastSitesDrawn++;
            }
            if (_scaffoldBlock == null)
            {
                _scaffoldBlock = new MaterialPropertyBlock();
                _scaffoldBlock.SetColor("_BaseColor", new Color(0.86f, 0.70f, 0.38f));
                _scaffoldBlock.SetFloat("_Ambient", 0.9f);
            }
            var bounds = new Bounds(new Vector3((_grid.Width - 1) * cs * 0.5f, 0.5f * cs, (_grid.Height - 1) * cs * 0.5f),
                                    new Vector3(_grid.Width * cs + 2f, 4f * cs, _grid.Height * cs + 2f));
            Draw(cam, _sign, _scaffold, _scaffoldBlock, bounds);
        }

        /// <summary>Gap in cells between workers standing side by side in one cell.</summary>
        public const float StandGap = 0.24f;

        readonly List<float> _standOffset = new();
        readonly Dictionary<int, List<int>> _standing = new();

        /// <summary>
        /// The sideways offset (cells) of the k-th of n workers standing in one cell: centred on the cell, <see cref="StandGap"/> apart, at
        /// most 0.4 either way (a crowd squeezes closer).
        /// </summary>
        public static float StandOffset(int k, int n)
        {
            if (n <= 1) return 0f;
            float gap = Mathf.Min(StandGap, 0.8f / (n - 1));
            return (k - (n - 1) * 0.5f) * gap;
        }

        // Arrived workers grouped by cell, in worker id order, so each keeps its place in the line from frame to frame.
        void StandingSlots(NativeArray<CrewAgent> agents, NativeArray<CrewWorkerRef> refs)
        {
            _standOffset.Clear();
            foreach (var l in _standing.Values) l.Clear();
            for (int i = 0; i < agents.Length; i++)
            {
                _standOffset.Add(0f);
                if (agents[i].State != CrewAgentState.Arrived || agents[i].Cell < 0) continue;
                if (!_standing.TryGetValue(agents[i].Cell, out var list)) _standing[agents[i].Cell] = list = new List<int>();
                list.Add(i);
            }
            foreach (var list in _standing.Values)
            {
                if (list.Count < 2) continue;
                list.Sort((x, y) => refs[x].Id.CompareTo(refs[y].Id));
                for (int k = 0; k < list.Count; k++) _standOffset[list[k]] = StandOffset(k, list.Count);
            }
        }

        // The road out (bridge and tunnel) and every truck on it: parked, queued full at its bay, driving out or driving in.
        void DrawTrucks(Camera cam)
        {
            LastTrucksDrawn = 0;
            var svc = CrewService.Instance;
            if (svc == null) return;
            float cs = _grid.CellSize;
            if (_truck != null && _truckMat != null && _roadMat != null && svc.TryGetDockRect(out var dock))
            {
                if (_route == null || !_route.Matches(dock, cs))
                {
                    _route = new CrewTruckRoute(dock.x, dock.y, dock.width, dock.height, cs);
                    if (_road != null) Destroy(_road);
                    _road = CrewRoadMesh.Build(_route);
                }
                var toWorld = _grid.transform.localToWorldMatrix;
                var roadRp = new RenderParams(_roadMat) { camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                                          worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
                Graphics.RenderMesh(roadRp, _road, 0, toWorld);

                svc.GetTruckViews(_views);
                var rp = new RenderParams(_truckMat) { camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
                                                       worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f) };
                foreach (var v in _views)
                {
                    if (LastTrucksDrawn >= _truckBlocks.Length) break;
                    var pose = v.Phase == CrewService.TruckPhase.Leaving  ? _route.Leaving(v.Bay, v.Seconds)
                             : v.Phase == CrewService.TruckPhase.Arriving ? _route.Arriving(v.Bay, v.Seconds)
                             : _route.Parked(v.Bay);
                    if (!pose.Visible) continue;
                    // the mesh's cab is at -z: it looks back along the heading, tilted with the bridge's slope
                    var back = new Vector3(-pose.Heading.x, 0f, -pose.Heading.y);
                    var rot = Quaternion.LookRotation(back, Vector3.up) * Quaternion.Euler(pose.Tilt * Mathf.Rad2Deg, 0f, 0f);
                    var trs = toWorld * Matrix4x4.TRS(pose.Position, rot, Vector3.one * (TruckScale * cs));
                    float light = Mathf.Lerp(1f, 0.04f, pose.Dark);
                    var block = _truckBlocks[LastTrucksDrawn];   // one block per truck: the draws are queued, not drawn now
                    block.SetColor(BaseColorId, new Color(light, light, light, 1f));
                    rp.matProps = block;
                    Graphics.RenderMesh(rp, _truck, 0, trs);
                    LastTrucksDrawn++;
                }
                return;
            }

            svc.GetParkedTrucks(_parked);
            foreach (var l in _truckMatrices.Values) l.Clear();
            if (_parked.Count == 0) return;
            if (_truck != null && _truckMat != null)
            {
                // The dock concept's flatbed, backed up to the dock: bays fill from the middle outwards along the front.
                var rp = new RenderParams(_truckMat) { camera = cam, shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false };
                foreach (var t in _parked)
                {
                    rp.worldBounds = new Bounds(Vector3.zero, Vector3.one * 1e5f);
                    var local = TruckSpot(t);
                    var world = _grid.transform.TransformPoint(new Vector3(local.x * cs, 0f, local.y * cs));
                    Graphics.RenderMesh(rp, _truck, 0, Matrix4x4.TRS(world, _grid.transform.rotation, Vector3.one * (TruckScale * cs)));
                    LastTrucksDrawn++;
                }
                return;
            }
            foreach (var t in _parked)
            {
                float px = t.DockX + t.DockW * (0.25f + 0.5f * (t.Bay % 2));
                float py = t.DockY + t.DockH * (0.25f + 0.5f * ((t.Bay / 2) % 2));
                var pos = new Vector3((px - 0.5f) * cs, 0.22f * cs, (py - 0.5f) * cs);
                if (!_truckMatrices.TryGetValue(t.Item, out var list)) _truckMatrices[t.Item] = list = new List<Matrix4x4>();
                list.Add(Matrix4x4.TRS(pos, Quaternion.identity, new Vector3(t.DockW * 0.38f, 0.44f, t.DockH * 0.38f) * cs));
                LastTrucksDrawn++;
            }
            var bounds = new Bounds(new Vector3((_grid.Width - 1) * cs * 0.5f, 0.5f * cs, (_grid.Height - 1) * cs * 0.5f),
                                    new Vector3(_grid.Width * cs + 2f, 4f * cs, _grid.Height * cs + 2f));
            foreach (var kv in _truckMatrices)
            {
                if (kv.Value.Count == 0) continue;
                if (!_loadBlocks.TryGetValue(kv.Key, out var block))
                {
                    block = new MaterialPropertyBlock();
                    block.SetColor("_BaseColor", kv.Key >= 0 ? ItemColors.For(kv.Key) : new Color(0.6f, 0.6f, 0.6f));
                    block.SetFloat("_Ambient", 0.8f);
                    _loadBlocks[kv.Key] = block;
                }
                Draw(cam, _sign, kv.Value, block, bounds);
            }
        }

        static readonly float[] BaySlot = { 1, 2, 0, 3 };   // middle outwards across four slots
        const float TruckScale = 0.85f;                     // the concept's flatbed, a touch smaller so it stops at the bumpers

        /// <summary>Where a parked truck stands, in cells (the dock's footprint centre is its anchor + (w-1, h-1)/2): one of four
        /// slots across the dock's front, its bed in the front half, tail at the bumpers (the truck mesh's pivot is its bed).</summary>
        public static Vector2 TruckSpot(CrewService.ParkedTruck t)
        {
            float cx = t.DockX + (t.DockW - 1) * 0.5f, cy = t.DockY + (t.DockH - 1) * 0.5f;
            float pitch = t.DockW / 4f;
            float slot = BaySlot[Mathf.Clamp(t.Bay, 0, 3)];
            return new Vector2(cx + (slot - 1.5f) * pitch, cy - t.DockH * 0.2f);
        }

        void Draw(Camera cam, Mesh mesh, List<Matrix4x4> matrices, MaterialPropertyBlock block, Bounds bounds, Material material = null)
        {
            if (matrices.Count == 0) return;
            var rp = new RenderParams(material != null ? material : _material)
            {
                camera = cam, matProps = block, worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            };
            for (int start = 0; start < matrices.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, Mathf.Min(Batch, matrices.Count - start), start);
        }
    }
}
