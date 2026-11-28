using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;

namespace MobileIdleBuilder.PveModule
{
    /// <summary>
    /// What CrystalGrant may pay, from the game's own data embedded at build time (like PveGameConfig): achievement
    /// crystal rewards and categories (Assets/Data/achievements.json) and the 28-day login calendar's crystals
    /// (game_data.json daily_rewards). Redeploy the module after changing either.
    /// </summary>
    public sealed class CrystalGrantTables
    {
        public sealed class Achievement
        {
            public long Reward;
            public string Category;
        }

        public IReadOnlyDictionary<string, Achievement> Achievements { get; private set; } = new Dictionary<string, Achievement>();
        public IReadOnlyList<long> LoginRewards { get; private set; } = Array.Empty<long>();

        static readonly Lazy<CrystalGrantTables> s_embedded = new Lazy<CrystalGrantTables>(LoadEmbedded);

        public static CrystalGrantTables Embedded => s_embedded.Value;

        static CrystalGrantTables LoadEmbedded()
        {
            var asm = typeof(CrystalGrantTables).Assembly;
            return Parse(Read(asm, "achievements.json"), Read(asm, "game_data.json"));
        }

        static string Read(System.Reflection.Assembly asm, string name)
        {
            using var stream = asm.GetManifestResourceStream(name)
                               ?? throw new InvalidOperationException($"{name} is not embedded in the module");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        }

        public static CrystalGrantTables Parse(string achievementsJson, string gameDataJson)
        {
            var opts = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip };
            var tables = new CrystalGrantTables();

            var achievements = new Dictionary<string, Achievement>();
            using (var doc = JsonDocument.Parse(achievementsJson, opts))
            {
                if (doc.RootElement.TryGetProperty("achievements", out var list) && list.ValueKind == JsonValueKind.Array)
                    foreach (var a in list.EnumerateArray())
                    {
                        if (!a.TryGetProperty("id", out var id) || id.ValueKind != JsonValueKind.String) continue;
                        long reward = a.TryGetProperty("paidCurrencyReward", out var r) && r.TryGetInt64(out long v) ? v : 0;
                        string category = a.TryGetProperty("category", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : "";
                        achievements[id.GetString()] = new Achievement { Reward = reward, Category = category };
                    }
            }
            tables.Achievements = achievements;

            var login = new List<long>();
            using (var doc = JsonDocument.Parse(gameDataJson, opts))
            {
                if (doc.RootElement.TryGetProperty("daily_rewards", out var days) && days.ValueKind == JsonValueKind.Array)
                    foreach (var d in days.EnumerateArray())
                        login.Add(d.TryGetProperty("crystals", out var cr) && cr.TryGetInt64(out long v) ? v : 0);
            }
            tables.LoginRewards = login;
            return tables;
        }
    }
}
