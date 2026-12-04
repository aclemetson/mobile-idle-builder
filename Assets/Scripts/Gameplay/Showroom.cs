using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MobileIdleBuilder
{
    /// <summary>
    /// What the dev building scenes share: tiles, building hosts, labels and the camera. Drag to turn the view, scroll to
    /// zoom, click a building for a closer look and click the ground to go back.
    /// </summary>
    public class Showroom : MonoBehaviour
    {
        readonly List<GameObject> _labels = new();
        readonly List<Bounds> _targets = new();
        Vector3  _home, _look;
        Vector3? _target;
        float _yaw, _pitch, _distance, _wanted, _far, _dragged;

        /// <summary>The view to start from and return to.</summary>
        public void Frame(Vector3 look, float distance)
        {
            _home = _look = look;
            _far = _distance = distance;
            _yaw = 0f;
            _pitch = 53f;   // the game's angle
            Show(-1);
        }

        public void Sky(string backdrop) =>
            SpaceBackdrop.Apply(Camera.main, new WorldTheme { backgroundColor = new Color(0.04f, 0.08f, 0.1f), backdrop = backdrop });

        public void Tiles(Vector3 origin, int columns, int rows, Color color)
        {
            for (int x = 0; x < columns; x++)
            for (int z = 0; z < rows; z++)
            {
                var tile = Primitive(PrimitiveType.Quad, "Tile", origin + new Vector3(x, 0f, z), color, RenderingMaterials.Instance.Transparent);
                tile.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                tile.transform.localScale = new Vector3(0.95f, 0.95f, 1f);   // the game's gap
            }
        }

        /// <summary>A labelled building host as BuildingVisualizer makes one. <paramref name="size"/>: its footprint in cells.</summary>
        public GameObject Host(string label, Vector3 at, Color color, float size = 1f)
        {
            _targets.Add(new Bounds(at + Vector3.up * (0.45f * size), Vector3.one * (0.9f * size)));
            Label(label, at + new Vector3(0f, 0.02f, -0.5f * size - 0.27f));
            return Primitive(PrimitiveType.Cube, label, at, color, RenderingMaterials.Instance.Opaque);
        }

        GameObject Primitive(PrimitiveType type, string label, Vector3 at, Color color, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = label;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false);
            go.transform.localPosition = at;
            var r = go.GetComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            StructureParts.Plain(r);
            go.AddComponent<PresenceReceiver>().SetBaseColor(color);
            return go;
        }

        void Label(string text, Vector3 at)
        {
            var go = new GameObject("Label");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = at;
            go.transform.localRotation = Quaternion.Euler(53f, 0f, 0f);
            var tm = go.AddComponent<TextMesh>();
            tm.text = text;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.characterSize = 0.035f;
            tm.fontSize = 48;
            tm.color = new Color(0.82f, 0.9f, 0.88f);
            tm.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            go.GetComponent<MeshRenderer>().material = new Material(tm.font.material) { renderQueue = 3500 };   // over the tiles
            _labels.Add(go);
        }

        /// <summary>Frames building <paramref name="index"/> (in the order they were added), or everything when out of range.</summary>
        public void Show(int index)
        {
            bool one = index >= 0 && index < _targets.Count;
            _target = one ? _targets[index].center : null;
            _wanted = one ? 2.7f * _targets[index].size.x : _far;
            foreach (var l in _labels) l.SetActive(!one);   // text draws over everything
        }

        void LateUpdate()
        {
            var cam = Camera.main;
            var mouse = Mouse.current;
            if (cam == null || _far <= 0f) return;
            if (mouse != null)
            {
                if (mouse.leftButton.wasPressedThisFrame) _dragged = 0f;
                if (mouse.leftButton.isPressed)
                {
                    var d = mouse.delta.ReadValue();
                    _dragged += d.magnitude;
                    _yaw += d.x * 0.3f;
                    _pitch = Mathf.Clamp(_pitch - d.y * 0.3f, 12f, 88f);
                }
                if (mouse.leftButton.wasReleasedThisFrame && _dragged < 6f)
                {
                    var ray = cam.ScreenPointToRay(mouse.position.ReadValue());
                    int hit = -1;
                    float nearest = Mathf.Infinity;
                    for (int i = 0; i < _targets.Count; i++)
                        if (_targets[i].IntersectRay(ray, out float far) && far < nearest) { hit = i; nearest = far; }
                    Show(hit);
                }
                float scroll = mouse.scroll.ReadValue().y;
                if (scroll != 0f) _wanted = Mathf.Clamp(_wanted * (scroll > 0f ? 0.88f : 1.14f), 1.6f, 24f);
            }
            float k = 1f - Mathf.Exp(-Time.deltaTime * 7f);
            _distance = Mathf.Lerp(_distance, _wanted, k);
            _look = Vector3.Lerp(_look, _target ?? _home, k);
            cam.transform.rotation = Quaternion.Euler(_pitch, _yaw, 0f);
            cam.transform.position = _look - cam.transform.forward * _distance;
        }
    }
}
