using System.Collections.Generic;
using Unity.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Draws the crew world's workers (C4a): <c>Graphics.RenderMeshInstanced</c> with the spike's A+ worker mesh, one draw per
    /// role with a MaterialPropertyBlock colour (the real uniforms are C8), and a marker over the head: the spike's "?" when
    /// Confused, a small red sign when on strike. Agent positions are in cell units (cell x spans [x, x+1)); the grid puts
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
            _glyphMatrices.Clear();
            _signMatrices.Clear();
            foreach (var l in _loadMatrices.Values) l.Clear();
            float time = Time.time;
            for (int i = 0; i < agents.Length; i++)
            {
                var a = agents[i];
                var pos = new Vector3((a.Position.x - 0.5f) * cs, 0.02f * cs, (a.Position.y - 0.5f) * cs);
                var fwd = new Vector3(a.Heading.x, 0f, a.Heading.y);
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.back;
                int role = Mathf.Min(refs[i].Role, RoleColors.Length - 1);
                _roleMatrices[role].Add(Matrix4x4.TRS(pos, Quaternion.LookRotation(fwd, Vector3.up), Vector3.one * cs));

                if (hauls[i].Phase == CrewHaulPhase.ToDest && hauls[i].Carried > 0)
                {
                    long loadKey = LoadKey(hauls[i].Item, CrewHeat.Glow(hauls[i].Heat, _heatSeconds));
                    if (!_loadMatrices.TryGetValue(loadKey, out var load)) _loadMatrices[loadKey] = load = new List<Matrix4x4>();
                    var carry = pos + fwd.normalized * (0.22f * cs) + new Vector3(0f, 0.42f * cs, 0f);
                    load.Add(Matrix4x4.TRS(carry, Quaternion.LookRotation(fwd, Vector3.up), new Vector3(0.26f, 0.2f, 0.26f) * cs));
                }

                var above = pos + new Vector3(0f, 1.05f * cs + 0.05f * cs * Mathf.Sin(time * 4f + i), 0f);
                if (refs[i].Striking != 0)
                    _signMatrices.Add(Matrix4x4.TRS(above, camRot, new Vector3(0.26f, 0.34f, 0.04f) * cs));
                else if (a.State == CrewAgentState.Confused && a.Timer >= ConfusedAfter)
                    _glyphMatrices.Add(Matrix4x4.TRS(above, camRot, Vector3.one * cs));
            }

            var bounds = new Bounds(new Vector3((_grid.Width - 1) * cs * 0.5f, 0.5f * cs, (_grid.Height - 1) * cs * 0.5f),
                                    new Vector3(_grid.Width * cs + 2f, 4f * cs, _grid.Height * cs + 2f));
            for (int r = 0; r < RoleColors.Length; r++) Draw(cam, _worker, _roleMatrices[r], _roleBlocks[r], bounds);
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
            Draw(cam, _glyph, _glyphMatrices, _glyphBlock, bounds);
            Draw(cam, _sign, _signMatrices, _signBlock, bounds);
            LastDrawn = agents.Length;
        }

        static long LoadKey(int item, int glow) => ((long)item << 8) | (uint)glow;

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

        // One box per waiting truck, inside the dock's footprint: bays are laid out two across and two deep. Away trucks are not drawn.
        void DrawTrucks(Camera cam)
        {
            LastTrucksDrawn = 0;
            var svc = CrewService.Instance;
            if (svc == null) return;
            svc.GetParkedTrucks(_parked);
            foreach (var l in _truckMatrices.Values) l.Clear();
            if (_parked.Count == 0) return;

            float cs = _grid.CellSize;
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

        void Draw(Camera cam, Mesh mesh, List<Matrix4x4> matrices, MaterialPropertyBlock block, Bounds bounds)
        {
            if (matrices.Count == 0) return;
            var rp = new RenderParams(_material)
            {
                camera = cam, matProps = block, worldBounds = bounds,
                shadowCastingMode = ShadowCastingMode.Off, receiveShadows = false,
            };
            for (int start = 0; start < matrices.Count; start += Batch)
                Graphics.RenderMeshInstanced(rp, mesh, 0, matrices, Mathf.Min(Batch, matrices.Count - start), start);
        }
    }
}
