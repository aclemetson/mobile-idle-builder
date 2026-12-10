using System.Collections.Generic;
using UnityEngine;

namespace MobileIdleBuilder.Crew
{
    /// <summary>
    /// The crew workers as baked flipbooks (owner pick 2026-12-07: concept A+, the smooth chunky toy; baked by
    /// scripts/crew_workers/bake_workers.py into Resources/CrewBodies.bytes, the <see cref="MetalBodies"/> format).
    /// Per role, in <see cref="CrewSpots.RoleIds"/> order: a <see cref="Loop.Walk"/>, the role's <see cref="Loop.Work"/> at its
    /// post (a transporter's is its idle; a miner's shovels the ore its screw drill brings up, owner 2026-12-09), <see cref="Loop.Confused"/> (it carries its own "?"), and for transporters
    /// <see cref="Loop.Carry"/>. Each frame is a mesh <c>worker_&lt;role&gt;_&lt;loop&gt;_&lt;i&gt;</c>, in cells, feet at y = 0,
    /// facing +Z, with base and emission colours per vertex. Loaded once and shared.
    /// </summary>
    public static class CrewBodies
    {
        public enum Loop { Walk, Work, Confused, Carry }

        /// <summary>Role names in the bake, in the game's role index order.</summary>
        public static readonly string[] Roles = { "miner", "smelter", "forger", "operator", "transporter", "loader", "builder" };
        static readonly string[] LoopKeys = { "walk", "work", "confused", "carry" };

        /// <summary>Playback rate in loops a second at the bake's own pace (animate_workers.py LOOPS: frames / fps).</summary>
        static readonly Dictionary<string, float> WorkRate = new()
        {
            { "miner", 0.75f }, { "smelter", 8f / 12f }, { "forger", 1.5f }, { "operator", 10f / 12f },
            { "transporter", 5f / 12f }, { "loader", 8f / 12f }, { "builder", 16f / 12f },
        };

        /// <summary>Cells one walk cycle covers with the feet planted: the model walks 0.3 m a cycle (animate_workers.py
        /// WALK: 2 x 0.09 m stride / 0.6 duty) and is 1 m tall, the bake 0.45 cells.</summary>
        public const float CellsPerWalkCycle = 0.3f * 0.45f;

        static Mesh[][][] s_Frames;   // [role][loop][frame], null loop = not baked for that role

        public static bool Available
        {
            get { Load(); return s_Frames != null && s_Frames[0][(int)Loop.Walk] != null; }
        }

        /// <summary>The frames of a loop; null when the role has no such loop (carry is the transporters' only).</summary>
        public static Mesh[] Frames(int role, Loop loop)
        {
            Load();
            if (s_Frames == null || role < 0 || role >= s_Frames.Length) return null;
            return s_Frames[role][(int)loop];
        }

        /// <summary>Loops a second of the role's work loop.</summary>
        public static float WorkLoopsPerSecond(int role) =>
            role >= 0 && role < Roles.Length && WorkRate.TryGetValue(Roles[role], out var r) ? r : 1f;

        static void Load()
        {
            // The meshes die with the scene in the Editor; the array doesn't.
            if (s_Frames != null && s_Frames[0][(int)Loop.Walk] != null && s_Frames[0][(int)Loop.Walk][0] != null) return;
            var meshes = new Dictionary<string, Mesh>();
            MetalBodies.ReadFile("CrewBodies", meshes, new Dictionary<string, Vector3>(), new HashSet<string>(),
                                 readable: Application.isEditor);
            if (meshes.Count == 0) { s_Frames = null; return; }
            s_Frames = new Mesh[Roles.Length][][];
            for (int r = 0; r < Roles.Length; r++)
            {
                s_Frames[r] = new Mesh[LoopKeys.Length][];
                for (int l = 0; l < LoopKeys.Length; l++)
                {
                    var list = new List<Mesh>();
                    while (meshes.TryGetValue($"worker_{Roles[r]}_{LoopKeys[l]}_{list.Count}", out var m)) list.Add(m);
                    s_Frames[r][l] = list.Count > 0 ? list.ToArray() : null;
                }
            }
        }
    }
}
