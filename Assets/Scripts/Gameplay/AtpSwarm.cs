using System.Collections.Generic;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Draws the ATP floating around a living world (<see cref="AtpPool"/>): each one drifts at random near the
    /// buildings until one of them pulls it in. Purely visual; AtpSystem decides who gets it. Run by FeedingVisualizer.
    /// </summary>
    sealed class AtpSwarm
    {
        const float PullSeconds = 0.6f;
        const float Speed       = 0.7f;    // tiles a second
        const float Height      = 1.3f;
        const float Size        = 1.5f;
        const float Margin      = 1.5f;    // tiles it strays past the outermost buildings
        const int   MaxShown    = 64;

        sealed class Mote
        {
            public Transform Body;
            public Vector3 Pos, From, To;
            public float Heading, Seed, Born, PulledAt = -1f;
        }

        readonly List<Mote> _floating = new(), _pulled = new();
        readonly Stack<Transform> _spare = new();
        Transform _root;
        Mesh      _mesh;
        Material  _material;

        public void Release(Vector3 from)
        {
            if (_floating.Count >= MaxShown) return;
            var body = _spare.Count > 0 ? _spare.Pop() : Build();
            body.localScale = Vector3.zero;
            body.gameObject.SetActive(true);
            _floating.Add(new Mote
            {
                Body = body, Pos = from, Born = Time.time, Seed = UnityEngine.Random.value * 100f,
                Heading = UnityEngine.Random.value * 2f * Mathf.PI
            });
        }

        /// <summary>The nearest floating ATP shoots into the building that asked for it.</summary>
        public void PullIn(Vector3 to)
        {
            Mote best = null;
            foreach (var m in _floating)
                if (best == null || (m.Pos - to).sqrMagnitude < (best.Pos - to).sqrMagnitude) best = m;
            if (best == null) return;
            _floating.Remove(best);
            best.From = best.Pos;
            best.To   = to;
            best.PulledAt = Time.time;
            _pulled.Add(best);
        }

        /// <param name="buildings">Where the living buildings stand.</param>
        public void Update(int count, EntityQuery buildings, float cellSize)
        {
            for (; _floating.Count > count; _floating.RemoveAt(_floating.Count - 1)) Free(_floating[^1]);
            for (int i = _pulled.Count - 1; i >= 0; i--)
            {
                var m = _pulled[i];
                float t = (Time.time - m.PulledAt) / PullSeconds;
                if (t >= 1f) { Free(m); _pulled.RemoveAt(i); continue; }
                m.Body.position   = Vector3.Lerp(m.From, m.To, t * t);   // speeds up as it is drawn in
                m.Body.localScale = Vector3.one * (Size * Mathf.Clamp01(3f * (1f - t)));
            }
            if (count == 0 || buildings.IsEmpty) return;

            var min = new float2(float.MaxValue);
            var max = new float2(float.MinValue);
            using (var cells = buildings.ToComponentDataArray<GridPosition>(Unity.Collections.Allocator.Temp))
                foreach (var c in cells) { min = math.min(min, c.Cell); max = math.max(max, c.Cell); }
            min = (min - Margin) * cellSize;
            max = (max + Margin) * cellSize;

            // After a load the ATP is already out on the map.
            while (_floating.Count < Mathf.Min(count, MaxShown))
                Release(new Vector3(UnityEngine.Random.Range(min.x, max.x), Height, UnityEngine.Random.Range(min.y, max.y)));

            foreach (var m in _floating)
            {
                m.Heading += (Mathf.PerlinNoise(m.Seed, Time.time * 0.5f) - 0.5f) * 8f * Time.deltaTime;
                var centre = (min + max) * 0.5f;
                if (m.Pos.x < min.x || m.Pos.x > max.x || m.Pos.z < min.y || m.Pos.z > max.y)
                    m.Heading = Mathf.Atan2(centre.y - m.Pos.z, centre.x - m.Pos.x);   // turn back at the edge
                m.Pos += new Vector3(Mathf.Cos(m.Heading), 0f, Mathf.Sin(m.Heading)) * (Speed * cellSize * Time.deltaTime);
                m.Pos.y = Mathf.MoveTowards(m.Pos.y, Height + 0.15f * Mathf.Sin(Time.time * 2f + m.Seed), Time.deltaTime);
                m.Body.SetPositionAndRotation(m.Pos, Quaternion.Euler(0f, 60f * Time.time + m.Seed * 36f, 0f));
                m.Body.localScale = Vector3.one * (Size * Mathf.Clamp01((Time.time - m.Born) * 2f));
            }
        }

        void Free(Mote m)
        {
            m.Body.gameObject.SetActive(false);
            _spare.Push(m.Body);
        }

        /// <summary>A bright core with a tail of three phosphates.</summary>
        Transform Build()
        {
            if (_mesh == null)
            {
                var gold = EnergyMeshBuilder.Hex(0xFFD54A);
                var b = new EnergyMeshBuilder();
                b.Orb(Vector3.zero, 0.2f, gold, 0.3f);
                for (int i = 0; i < 3; i++) b.Orb(new Vector3(0.17f + 0.12f * i, 0f, 0f), 0.1f, EnergyMeshBuilder.Hex(0xFF8A3D), 0.2f, 1.8f);
                _mesh     = b.ToMesh("Atp");
                _material = new Material(Shader.Find("MobileIdleBuilder/EnergyGlow"));
                _material.SetFloat("_Intensity", 2.4f);
                _root = new GameObject("Atp").transform;
                UnityEngine.Object.DontDestroyOnLoad(_root.gameObject);
            }
            return StructureParts.AddMesh("Atp", _root, _mesh, _material, Vector3.zero).transform;
        }
    }
}
