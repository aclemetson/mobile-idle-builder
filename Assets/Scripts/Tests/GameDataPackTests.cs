using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace MobileIdleBuilder.Tests
{
    /// <summary>Live-ops data packs in the game (#765): the hash, every field in live-ops/pack_fields.json, and each way a pack can fail.</summary>
    [TestFixture]
    public class GameDataPackTests
    {
        static string Root => Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
        static byte[] GameDataBytes => File.ReadAllBytes(Path.Combine(Root, "Assets/Data/game_data.json"));

        string _dir, _previousDir;
        GameDataIndexSO _index;

        [SetUp]
        public void SetUp()
        {
            _dir = Path.Combine(Path.GetTempPath(), "qf-pack-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_dir);
            _previousDir = LocalSaveService.SaveDirectoryOverride;
            LocalSaveService.SaveDirectoryOverride = _dir;
            GameDataPackService.ResetState();
            GameDataPackService.MinLabelSeconds = 0f;
            _index = Resources.Load<GameDataIndexSO>(GameDataIndexSO.ResourcePath);
        }

        [TearDown]
        public void TearDown()
        {
            GameDataPackService.ResetState();
            LocalSaveService.SaveDirectoryOverride = _previousDir;
            try { Directory.Delete(_dir, true); } catch (IOException) { }
        }

        // ── Hash and index ───────────────────────────────────────────────────

        [Test]
        public void DataHash_MatchesPython()
        {
            var cases = (JArray)JObject.Parse(File.ReadAllText(Path.Combine(Root, "live-ops/testdata/data_hash_cases.json")))["cases"];
            Assert.Greater(cases.Count, 0);
            foreach (var c in cases)
                Assert.AreEqual((string)c["hash"], GameDataHash.OfGameData(Convert.FromBase64String((string)c["base64"])), (string)c["name"]);
        }

        [Test]
        public void Index_NamesTheShippedGameData()
        {
            Assert.IsNotNull(_index, "Resources/GameDataIndex.asset missing: run MobileIdleBuilder > Import Game Data");
            Assert.AreEqual(GameDataHash.OfGameData(GameDataBytes), _index.dataHash,
                "game_data.json changed without an import: run MobileIdleBuilder > Import Game Data and commit the assets");
            Assert.IsNotNull(_index.config);
            Assert.Greater(_index.fields.Length, 0);
            CollectionAssert.AllItemsAreNotNull(_index.fields);
        }

        // ── Every field the pack builder allows ──────────────────────────────

        /// <summary>
        /// Each allowed number of every entry resolves to the asset field holding exactly that JSON value, so a pack
        /// lands where importing the changed game_data.json would have put it.
        /// </summary>
        [Test]
        public void EveryPackField_ReachesTheImportedValue()
        {
            var fields   = JObject.Parse(File.ReadAllText(Path.Combine(Root, "live-ops/pack_fields.json")));
            var listKeys = fields["list_keys"].ToObject<Dictionary<string, string>>();
            var data     = JObject.Parse(Encoding.UTF8.GetString(GameDataBytes).TrimStart('﻿'));
            var values   = new GameDataPackValues(_index);
            var wrong    = new List<string>();
            var unseen   = new List<string>();
            int checkedCount = 0;

            foreach (var section in ((JObject)fields["sections"]).Properties())
            {
                bool single = (bool?)section.Value["single"] ?? false;
                var entries = single ? new[] { (JObject)data[section.Name] } : data[section.Name].Cast<JObject>().ToArray();
                foreach (var rule in ((JObject)section.Value["paths"]).Properties())
                {
                    int found = 0;
                    foreach (var entry in entries)
                    {
                        string id = single ? null : (string)entry["id"];
                        foreach (var (path, value) in Numbers(entry, rule.Name, listKeys))
                        {
                            found++;
                            string at = $"{section.Name}.{id}.{path}";
                            var slot = values.Resolve(section.Name, id, path);
                            if (slot == null) { wrong.Add($"{at}: not reachable"); continue; }
                            double got = slot.Get(), want = slot.MaxWhole > 0 ? value : (float)value;
                            if (got != want) wrong.Add($"{at}: asset has {got}, game_data.json {value}");
                            if (slot.MaxWhole > 0 != ((bool?)rule.Value["int"] ?? false)) wrong.Add($"{at}: whole-number rule differs");
                        }
                    }
                    checkedCount += found;
                    if (found == 0) unseen.Add($"{section.Name}.{rule.Name}");
                }
            }
            Assert.IsEmpty(wrong, $"{wrong.Count} wrong, e.g.\n" + string.Join("\n", wrong.Take(20)));
            Assert.IsEmpty(unseen, "no entry uses these, so they are untested");
            Assert.Greater(checkedCount, 1000);
        }

        /// <summary>Each field writes back what it was given, and only that field (proved by restoring).</summary>
        [Test]
        public void EveryPackField_SetsAndRestores()
        {
            var data   = JObject.Parse(Encoding.UTF8.GetString(GameDataBytes).TrimStart('﻿'));
            var fields = JObject.Parse(File.ReadAllText(Path.Combine(Root, "live-ops/pack_fields.json")));
            var listKeys = fields["list_keys"].ToObject<Dictionary<string, string>>();
            var changes = new List<GameDataPackChange>();
            foreach (var section in ((JObject)fields["sections"]).Properties())
            {
                bool single = (bool?)section.Value["single"] ?? false;
                var entries = single ? new[] { (JObject)data[section.Name] } : data[section.Name].Cast<JObject>();
                foreach (var entry in entries)
                    foreach (var rule in ((JObject)section.Value["paths"]).Properties())
                        foreach (var (path, value) in Numbers(entry, rule.Name, listKeys))
                            if (value > 0 && value < 1e9)
                                changes.Add(new GameDataPackChange { s = section.Name, id = single ? null : (string)entry["id"], p = path, v = value * 2 });
            }
            var pack   = new GameDataPack { format = 1, version = 1, @base = _index.dataHash, changes = changes.ToArray() };
            var values = new GameDataPackValues(_index);
            Assert.IsNull(values.Problem(pack));
            values.Apply(pack);
            try
            {
                foreach (var c in changes)
                    Assert.AreEqual(c.v, values.Resolve(c.s, c.id, c.p).Get(), c.v * 1e-6, c.Key);
            }
            finally { values.Restore(); }
            foreach (var c in changes)
                Assert.AreEqual(c.v / 2, values.Resolve(c.s, c.id, c.p).Get(), c.v * 1e-6, c.Key);
        }

        static IEnumerable<(string path, double value)> Numbers(JToken node, string pattern, Dictionary<string, string> listKeys, string prefix = "")
        {
            int dot = pattern.IndexOf('.');
            string step = dot < 0 ? pattern : pattern.Substring(0, dot), rest = dot < 0 ? null : pattern.Substring(dot + 1);
            bool list = step.EndsWith("[]");
            string name = list ? step.Substring(0, step.Length - 2) : step;
            var child = (node as JObject)?[name];
            if (child == null || child.Type == JTokenType.Null) yield break;
            if (!list)
            {
                if (child.Type == JTokenType.Integer || child.Type == JTokenType.Float) yield return (prefix + name, (double)child);
                yield break;
            }
            foreach (var item in (JArray)child)
                foreach (var n in Numbers(item, rest, listKeys, $"{prefix}{name}[{(string)item[listKeys[name]]}]."))
                    yield return n;
        }

        // ── What a pack may hold ─────────────────────────────────────────────

        [TestCase("items", "proton", "base_sell_value", 0d, "between 0")]
        [TestCase("items", "proton", "base_sell_value", -1d, "bad value")]
        [TestCase("items", "proton", "item_id", 5d, "no such number")]
        [TestCase("items", "no_such_item", "base_sell_value", 5d, "no such number")]
        [TestCase("recipes", "proton", "inputs[up_quark].quantity", 2.5d, "whole number")]
        [TestCase("recipes", "proton", "inputs[].quantity", 2d, "no such number")]
        [TestCase("game_config", null, "belt_items_per_tile", 3d, "no such number")]
        public void BadChange_RefusesTheWholePack(string s, string id, string p, double v, string expected)
        {
            var good = new GameDataPackChange { s = "items", id = "neutron", p = "base_sell_value", v = 7 };
            var pack = new GameDataPack
            {
                format = 1, version = 1, @base = _index.dataHash,
                changes = new[] { good, new GameDataPackChange { s = s, id = id, p = p, v = v } },
            };
            StringAssert.Contains(expected, new GameDataPackValues(_index).Problem(pack) ?? "(accepted)");
        }

        // ── The launch step ──────────────────────────────────────────────────

        static ItemSO Proton => Resources.Load<ItemSO>("Items/proton");

        byte[] PackBytes(float protonValue, int version = 1, string baseHash = null) => Encoding.UTF8.GetBytes(
            $"{{\"format\":1,\"version\":{version},\"base\":\"{baseHash ?? _index.dataHash}\",\"baseRef\":\"x\"," +
            $"\"changes\":[{{\"s\":\"items\",\"id\":\"proton\",\"p\":\"base_sell_value\",\"v\":{protonValue}}}]}}");

        void Point(byte[] pack, int version = 1, string baseHash = null, string sha = null) =>
            GameDataPackService.PointerOverrideForTests =
                $"{{\"bucket\":\"b\",\"packs\":[{{\"base\":\"other\",\"version\":9,\"path\":\"o.json\",\"sha256\":\"00\"}}," +
                $"{{\"base\":\"{baseHash ?? _index.dataHash}\",\"version\":{version},\"path\":\"p.json\",\"sha256\":\"{sha ?? GameDataHash.Sha256(pack)}\"}}]}}";

        static void Serve(byte[] bytes) => GameDataPackService.Fetch = _ => Task.FromResult(bytes);

        static IEnumerator Launch()
        {
            GameDataPackService.BeginLaunch();
            var run = GameDataPackService.Run();
            while (run.MoveNext()) yield return null;
        }

        static void LaunchNow() { var run = Launch(); while (run.MoveNext()) { } }

        [Test]
        public void Pack_AppliesOnThisLaunch_AndComesOffWhenWithdrawn()
        {
            float built = Proton.baseSellValue;
            var pack = PackBytes(built * 3);
            Serve(pack); Point(pack);

            LaunchNow();
            Assert.AreEqual(built * 3, Proton.baseSellValue);
            Assert.AreEqual(1, GameDataPackService.ActiveVersion);
            Assert.IsFalse(GameDataPackService.IsRunning);
            Assert.AreEqual(GameDataPackStatus.Idle, GameDataPackService.Status);

            GameDataPackService.PointerOverrideForTests = "{\"bucket\":\"b\",\"packs\":[]}";
            LaunchNow();
            Assert.AreEqual(built, Proton.baseSellValue);
            Assert.AreEqual(0, GameDataPackService.ActiveVersion);
        }

        [Test]
        public void SecondPack_ReplacesTheFirst_NotOnTopOfIt()
        {
            float built = Proton.baseSellValue;
            var first = PackBytes(built * 3);
            Serve(first); Point(first);
            LaunchNow();

            var second = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(PackBytes(5, 2)).Replace("proton", "neutron"));
            Serve(second); Point(second, 2);
            LaunchNow();
            Assert.AreEqual(built, Proton.baseSellValue, "a number only the first pack changed must go back");
            Assert.AreEqual(5f, Resources.Load<ItemSO>("Items/neutron").baseSellValue);
            Assert.AreEqual(2, GameDataPackService.ActiveVersion);
        }

        [Test]
        public void SavedPack_IsUsedWithoutDownloading()
        {
            var pack = PackBytes(42);
            Serve(pack); Point(pack);
            LaunchNow();
            string pointer = GameDataPackService.PointerOverrideForTests;

            GameDataPackService.ResetState();   // a cold start
            GameDataPackService.MinLabelSeconds = 0f;
            GameDataPackService.PointerOverrideForTests = pointer;
            GameDataPackService.Fetch = _ => throw new InvalidOperationException("must not download");
            LaunchNow();
            Assert.AreEqual(42f, Proton.baseSellValue);
        }

        static IEnumerable<string> Failures() => new[] { "http", "checksum", "other build", "bad value", "not json", "format" };

        [TestCaseSource(nameof(Failures))]
        public void FailedPack_KeepsTheLastGoodOne(string failure)
        {
            var good = PackBytes(42);
            Serve(good); Point(good);
            LaunchNow();

            byte[] bad = failure switch
            {
                "other build" => PackBytes(99, 2, "0123456789abcdef"),
                "bad value"   => PackBytes(0, 2),
                "not json"    => Encoding.UTF8.GetBytes("<html>"),
                "format"      => Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(PackBytes(99, 2)).Replace("\"format\":1", "\"format\":2")),
                _             => PackBytes(99, 2),
            };
            Serve(failure == "http" ? null : bad);
            Point(bad, 2, sha: failure == "checksum" ? new string('a', 64) : null);

            // Cold start: the good pack comes back from the file.
            string pointer = GameDataPackService.PointerOverrideForTests;
            var fetch = GameDataPackService.Fetch;
            GameDataPackService.ResetState();
            GameDataPackService.MinLabelSeconds = 0f;
            GameDataPackService.PointerOverrideForTests = pointer;
            GameDataPackService.Fetch = fetch;
            LogAssert.ignoreFailingMessages = true;
            LaunchNow();
            LogAssert.ignoreFailingMessages = false;

            Assert.AreEqual(42f, Proton.baseSellValue);
            Assert.AreEqual(1, GameDataPackService.ActiveVersion);
        }

        [Test]
        public void DamagedFile_IsIgnored()
        {
            float built = Proton.baseSellValue;
            var pack = PackBytes(42);
            Serve(pack); Point(pack);
            LaunchNow();
            string pointer = GameDataPackService.PointerOverrideForTests;

            string file = Path.Combine(_dir, GameDataPackService.CacheFile);
            byte[] saved = File.ReadAllBytes(file);
            int at = Encoding.UTF8.GetString(saved).LastIndexOf("42", StringComparison.Ordinal);
            saved[at] = (byte)'9';
            File.WriteAllBytes(file, saved);

            GameDataPackService.ResetState();
            GameDataPackService.MinLabelSeconds = 0f;
            GameDataPackService.PointerOverrideForTests = pointer;
            Serve(null);
            LaunchNow();
            Assert.AreEqual(built, Proton.baseSellValue);
        }

        [Test]
        public void SlowDownload_StopsWaiting_ThenIsReadyNextLaunch()
        {
            float built = Proton.baseSellValue;
            var pack = PackBytes(42);
            var slow = new TaskCompletionSource<byte[]>();
            int downloads = 0;
            GameDataPackService.Fetch = _ => { downloads++; return slow.Task; };
            GameDataPackService.WaitSeconds = 0.05f;
            Point(pack);

            LaunchNow();
            Assert.AreEqual(built, Proton.baseSellValue);

            // SaveManager's second go in the same launch neither waits nor downloads again.
            var again = GameDataPackService.Run();
            Assert.IsFalse(again.MoveNext());
            Assert.AreEqual(1, downloads);

            slow.SetResult(pack);
            SpinUntil(() => File.Exists(Path.Combine(_dir, GameDataPackService.CacheFile)));
            Assert.AreEqual(built, Proton.baseSellValue, "never mid-game");
            LaunchNow();
            Assert.AreEqual(42f, Proton.baseSellValue);
        }

        // The finished download continues on the main thread's queue, which a plain test has to turn itself.
        static void SpinUntil(Func<bool> done)
        {
            var context = System.Threading.SynchronizationContext.Current;
            var exec = context?.GetType().GetMethod("Exec", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
            for (int i = 0; i < 200 && !done(); i++) { exec?.Invoke(context, null); System.Threading.Thread.Sleep(5); }
            Assert.IsTrue(done());
        }

        [Test]
        public void RunInProgress_IsNeverChanged()
        {
            float built = Proton.baseSellValue;
            var pack = PackBytes(42);
            Serve(pack); Point(pack);
            GameDataPackService.BeginLaunch();
            GameDataPackService.LockForRun();
            var run = GameDataPackService.Run();
            while (run.MoveNext()) { }
            Assert.AreEqual(built, Proton.baseSellValue);
            LaunchNow();
            Assert.AreEqual(42f, Proton.baseSellValue);
        }

        [Test]
        public void OffSwitchAndPointer_AreRegisteredFlags()
        {
            var flags = FeatureFlags.All.ToDictionary(f => f.Key, f => f.Type);
            Assert.AreEqual(FlagType.String, flags["gamedata.pack"]);
            Assert.AreEqual(FlagType.Bool, flags["gamedata.pack.enabled"]);
            Assert.IsTrue(FeatureFlags.GameDataPackEnabledDefault);
            Assert.IsNull(GameDataPackPointer.Parse(""));
            Assert.IsNull(GameDataPackPointer.Parse("nonsense"));
        }

        [Test]
        public void Pointer_FromThePublishWorkflow_Parses()
        {
            // The shape scripts/gamedata_publish.py writes (#766): compact, with a "ref" the game ignores.
            var p = GameDataPackPointer.Parse(
                "{\"bucket\":\"b-1\",\"packs\":[{\"base\":\"aaaa000011112222\",\"version\":4," +
                "\"path\":\"gamedata-pack-aaaa000011112222-4.json\",\"sha256\":\"abcd\",\"ref\":\"build/ios/0.7.12\"}]}");
            Assert.AreEqual("b-1", p.bucket);
            var e = p.For("aaaa000011112222");
            Assert.IsNotNull(e);
            Assert.AreEqual(4, e.version);
            Assert.AreEqual("gamedata-pack-aaaa000011112222-4.json", e.path);
            Assert.IsNull(p.For("ffff000011112222"));
        }

        [Test]
        public void Url_IsTheBuildsEnvironmentAndEscapesThePath()
        {
            string url = GameDataPackService.Url("5d1f", "a b/c.json");
            StringAssert.StartsWith("https://", url);
            StringAssert.Contains("/environments/development/buckets/5d1f/release_by_badge/latest/", url);
            StringAssert.EndsWith("?path=a%20b%2Fc.json", url);
        }
    }
}
