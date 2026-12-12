using System;
using UnityEngine;

namespace MobileIdleBuilder
{
    /// <summary>One number a pack changes: section, entry id (blank for config and megastructure), path, value.</summary>
    [Serializable]
    public class GameDataPackChange
    {
        public string s;
        public string id;
        public string p;
        public double v;

        public string Key => $"{s}|{id}|{p}";
    }

    /// <summary>
    /// A live-ops data pack: the game_data.json numbers that differ from one build's data (written by
    /// scripts/gamedata_pack.py, docs/design/live-ops-game-data.md).
    /// </summary>
    [Serializable]
    public class GameDataPack
    {
        public const int SupportedFormat = 1;

        public int    format;
        public int    version;
        public string @base;
        public GameDataPackChange[] changes;

        /// <summary>Reads a pack; null when it isn't one this build understands. Never throws.</summary>
        public static GameDataPack Parse(byte[] bytes)
        {
            if (bytes == null || bytes.Length == 0) return null;
            try
            {
                var pack = JsonUtility.FromJson<GameDataPack>(System.Text.Encoding.UTF8.GetString(bytes));
                return pack != null && pack.format == SupportedFormat && pack.version > 0 && pack.changes != null ? pack : null;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[GameDataPack] Not a readable pack: {ex.Message}");
                return null;
            }
        }
    }

    /// <summary>The Remote Config pointer (<c>gamedata.pack</c>): which pack each build's data should run.</summary>
    [Serializable]
    public class GameDataPackPointer
    {
        [Serializable]
        public class Entry
        {
            public string @base;
            public int    version;
            public string path;
            public string sha256;
        }

        public string  bucket;
        public Entry[] packs;

        /// <summary>Reads the pointer; null when blank or unreadable. Never throws.</summary>
        public static GameDataPackPointer Parse(string json)
        {
            if (string.IsNullOrWhiteSpace(json)) return null;
            try { return JsonUtility.FromJson<GameDataPackPointer>(json); }
            catch (Exception ex)
            {
                GameLogger.Warning($"[GameDataPack] Pointer unreadable: {ex.Message}");
                return null;
            }
        }

        /// <summary>The entry made for this build's data, or null: the build then runs its own numbers.</summary>
        public Entry For(string dataHash)
        {
            if (packs == null || string.IsNullOrEmpty(dataHash)) return null;
            foreach (var e in packs)
                if (e != null && e.@base == dataHash && !string.IsNullOrEmpty(e.path) && !string.IsNullOrEmpty(e.sha256))
                    return e;
            return null;
        }
    }
}
