using System.Collections.Generic;
using TMPro;
using Unity.Entities;
using UnityEngine;
using UnityEngine.Rendering;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// Crew building number plates (owner 2026-12-09): the building's number ("2" for Roaster 2) lies flat on the ground just in front of
    /// every numbered crew building (<see cref="CrewNames"/>), so a transporter's route can be read off the map. The full name was too wide
    /// for a 1x1 harvester next to another one; it is in the route picker, the inspector title and the Jobs tab. Single buildings (the
    /// dock, the lab, the site) have no plate. Synced twice a second from <see cref="CrewService.LabelledBuildings"/>; hidden whenever the crew world is not live.
    /// <see cref="CrewService"/> adds it next to the <see cref="CrewAgentRenderer"/>.
    /// </summary>
    public class CrewBuildingLabels : MonoBehaviour
    {
        public const float FontSize = 3f;       // TMP world units per cell (about 0.1 per point)
        const float Front = 0.72f;              // cells from the front row's centre to the plate, toward the camera (just past the edge)
        const float Lift  = 0.05f;              // above the ground, under the workers' feet
        const float SyncInterval = 0.5f;
        const int   Queue = 3150;

        readonly Dictionary<int, TextMeshPro> _plates = new();
        readonly List<KeyValuePair<int, string>> _wanted = new();
        readonly HashSet<int> _seen = new();
        GridRenderer _grid;
        Material _material;
        float _syncIn;

        /// <summary>Where a plate goes in the grid's local space: centred under the footprint, just in front of its south edge.</summary>
        public static Vector3 PlateLocal(int anchorX, int anchorY, int width, float cellSize) =>
            new Vector3((anchorX + (width - 1) * 0.5f) * cellSize, Lift, (anchorY - Front) * cellSize);

        void Update()
        {
            var crew = CrewService.Instance;
            bool live = crew != null && crew.IsLive && CrewNavHost.IsActive;
            if (!live) { if (_plates.Count > 0) Clear(); return; }
            _syncIn -= Time.unscaledDeltaTime;
            if (_syncIn > 0f) return;
            _syncIn = SyncInterval;
            if (_grid == null) _grid = FindAnyObjectByType<GridRenderer>();
            if (_grid == null) return;
            Sync(crew);
        }

        void Sync(CrewService crew)
        {
            crew.LabelledBuildings(_wanted);
            var world = World.DefaultGameObjectInjectionWorld;
            var widths = Widths(world);
            float cs = _grid.CellSize;
            _seen.Clear();
            foreach (var kv in _wanted)
            {
                int key = kv.Key;
                if (!widths.TryGetValue(key, out int width)) continue;   // not on the map (yet)
                _seen.Add(key);
                if (!_plates.TryGetValue(key, out var tmp) || tmp == null)
                {
                    tmp = Create(kv.Value, cs);
                    if (tmp == null) return;
                    _plates[key] = tmp;
                }
                if (tmp.text != kv.Value) tmp.text = kv.Value;
                tmp.transform.localPosition = PlateLocal(key / 10000, key % 10000, width, cs);
            }
            var gone = new List<int>();
            foreach (var key in _plates.Keys) if (!_seen.Contains(key)) gone.Add(key);
            foreach (var key in gone) { if (_plates[key] != null) Destroy(_plates[key].gameObject); _plates.Remove(key); }
        }

        // Anchor key -> footprint width of every building on the map.
        readonly Dictionary<int, int> _widths = new();
        Dictionary<int, int> Widths(World world)
        {
            _widths.Clear();
            if (world == null || !world.IsCreated) return _widths;
            var em = world.EntityManager;
            using var q = em.CreateEntityQuery(ComponentType.ReadOnly<BuildingData>(), ComponentType.ReadOnly<GridPosition>());
            using var entities = q.ToEntityArray(Unity.Collections.Allocator.Temp);
            foreach (var e in entities)
            {
                var cell = em.GetComponentData<GridPosition>(e).Cell;
                int w = em.HasComponent<BuildingFootprint>(e) ? Mathf.Max(1, em.GetComponentData<BuildingFootprint>(e).Width) : 1;
                _widths[CrewRules.PosKey(cell.x, cell.y)] = w;
            }
            return _widths;
        }

        TextMeshPro Create(string text, float cs)
        {
            var font = TMP_Settings.defaultFontAsset;
            if (font == null) return null;
            if (_material == null)
            {
                _material = new Material(font.material) { name = "CrewPlate (outline)", renderQueue = Queue };
                _material.EnableKeyword(ShaderUtilities.Keyword_Outline);
                _material.SetFloat(ShaderUtilities.ID_OutlineWidth, 0.3f);
                _material.SetColor(ShaderUtilities.ID_OutlineColor, new Color(0.05f, 0.03f, 0.02f, 1f));
                _material.SetFloat(ShaderUtilities.ID_FaceDilate, 0.1f);
            }
            var go = new GameObject("CrewPlate");
            go.transform.SetParent(_grid.transform, worldPositionStays: false);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);   // flat, reading upright from the default camera
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.font               = font;
            tmp.fontSharedMaterial = _material;
            tmp.text               = text;
            tmp.fontSize           = FontSize * cs;
            tmp.fontStyle          = FontStyles.Bold;
            tmp.color              = new Color(1f, 0.86f, 0.6f);   // the Forge glow's warm white
            tmp.alignment          = TextAlignmentOptions.Center;
            tmp.textWrappingMode   = TextWrappingModes.NoWrap;
            tmp.overflowMode       = TextOverflowModes.Overflow;
            tmp.rectTransform.sizeDelta = new Vector2(3f * cs, 0.5f * cs);
            var r = tmp.GetComponent<MeshRenderer>();
            if (r != null) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }
            return tmp;
        }

        void Clear()
        {
            foreach (var t in _plates.Values) if (t != null) Destroy(t.gameObject);
            _plates.Clear();
        }

        void OnDestroy() => Clear();
    }
}
