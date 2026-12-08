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
                _query = world.EntityManager.CreateEntityQuery(ComponentType.ReadOnly<CrewAgent>(), ComponentType.ReadOnly<CrewWorkerRef>());
            }
            if (_query.IsEmpty) return;

            using var agents = _query.ToComponentDataArray<CrewAgent>(Allocator.Temp);
            using var refs   = _query.ToComponentDataArray<CrewWorkerRef>(Allocator.Temp);

            float cs = _grid.CellSize;
            var camRot = cam.transform.rotation;
            foreach (var l in _roleMatrices) l.Clear();
            _glyphMatrices.Clear();
            _signMatrices.Clear();
            float time = Time.time;
            for (int i = 0; i < agents.Length; i++)
            {
                var a = agents[i];
                var pos = new Vector3((a.Position.x - 0.5f) * cs, 0.02f * cs, (a.Position.y - 0.5f) * cs);
                var fwd = new Vector3(a.Heading.x, 0f, a.Heading.y);
                if (fwd.sqrMagnitude < 1e-6f) fwd = Vector3.back;
                int role = Mathf.Min(refs[i].Role, RoleColors.Length - 1);
                _roleMatrices[role].Add(Matrix4x4.TRS(pos, Quaternion.LookRotation(fwd, Vector3.up), Vector3.one * cs));

                var above = pos + new Vector3(0f, 1.05f * cs + 0.05f * cs * Mathf.Sin(time * 4f + i), 0f);
                if (refs[i].Striking != 0)
                    _signMatrices.Add(Matrix4x4.TRS(above, camRot, new Vector3(0.26f, 0.34f, 0.04f) * cs));
                else if (a.State == CrewAgentState.Confused && a.Timer >= ConfusedAfter)
                    _glyphMatrices.Add(Matrix4x4.TRS(above, camRot, Vector3.one * cs));
            }

            var bounds = new Bounds(new Vector3((_grid.Width - 1) * cs * 0.5f, 0.5f * cs, (_grid.Height - 1) * cs * 0.5f),
                                    new Vector3(_grid.Width * cs + 2f, 4f * cs, _grid.Height * cs + 2f));
            for (int r = 0; r < RoleColors.Length; r++) Draw(cam, _worker, _roleMatrices[r], _roleBlocks[r], bounds);
            Draw(cam, _glyph, _glyphMatrices, _glyphBlock, bounds);
            Draw(cam, _sign, _signMatrices, _signBlock, bounds);
            LastDrawn = agents.Length;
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
