using System;
using System.Collections;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using UnityEngine.Networking;

namespace MobileIdleBuilder
{
    /// <summary>What the loading screen says about the balance data.</summary>
    public enum GameDataPackStatus { Idle, Checking, Downloading }

    /// <summary>
    /// Runs the live-ops data pack Remote Config points this build at (<c>gamedata.pack</c>, #765,
    /// docs/design/live-ops-game-data.md). <see cref="Run"/> goes twice per launch: from <see cref="LaunchGate"/>,
    /// before GameScene loads, and from SaveManager after sign-in, which is the first time a new install can read
    /// Remote Config. Both happen before the save is applied, so the numbers never move under a run in progress.
    ///
    /// Never blocks play: no pointer, no network, a wrong checksum or a bad value all end with the last good pack or
    /// the numbers the build shipped with. <c>gamedata.overrides</c> still applies on top.
    /// </summary>
    public static class GameDataPackService
    {
        public const string CacheFile = "gamedata_pack.dat";
        internal const int MaxBytes = 1_000_000;        // same limit as scripts/gamedata_pack.py

        /// <summary>How long a launch waits for a download. It carries on afterwards, for the next launch.</summary>
        internal static float WaitSeconds = 10f;
        /// <summary>A few KB arrives in an instant; the loading line stays up long enough to read.</summary>
        internal static float MinLabelSeconds = 0.6f;

        public static GameDataPackStatus Status { get; private set; }

        /// <summary>True while a launch is working on the pack; ECSLoadBridge holds the save until it ends.</summary>
        public static bool IsRunning { get; private set; }

        /// <summary>The pack in effect: 0 = the numbers the build shipped with.</summary>
        public static int ActiveVersion { get; private set; }

        /// <summary>sha256 of the pack in effect; null = the numbers the build shipped with.</summary>
        public static string ActiveSha => _activeSha;

        static GameDataPackValues _values;
        static string _activeSha;
        static string _gaveUpSha;            // already waited the full time for this one this launch
        static bool   _runStarted;           // the save is in ECS: numbers must not move under it
        static string _downloadSha;
        static Task<GameDataPack> _download;

        /// <summary>Test seam: fetches a URL (null = failed).</summary>
        internal static Func<string, Task<byte[]>> Fetch = FetchHttp;
        /// <summary>Test seam: the pointer JSON instead of the flag.</summary>
        internal static string PointerOverrideForTests;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        internal static void ResetState()
        {
            Restore();
            _values = null;
            _gaveUpSha = _downloadSha = null;
            _download = null;
            _runStarted = IsRunning = false;
            Status = GameDataPackStatus.Idle;
            Fetch = FetchHttp;
            PointerOverrideForTests = null;
            WaitSeconds = 10f;
            MinLabelSeconds = 0.6f;
        }

#if UNITY_EDITOR
        // The assets are the project's own files in the Editor: never leave a pack's numbers in them.
        [UnityEditor.InitializeOnLoadMethod]
        static void RestoreWhenPlayEnds()
        {
            UnityEditor.EditorApplication.playModeStateChanged += change =>
            {
                if (change == UnityEditor.PlayModeStateChange.ExitingPlayMode) Restore();
            };
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += Restore;
        }
#endif

        /// <summary>The app is at the title screen: a new pack may apply again.</summary>
        public static void BeginLaunch()
        {
            _runStarted = false;
            _gaveUpSha = null;
        }

        /// <summary>Called as the save goes into ECS. From here until the next launch the numbers stay put.</summary>
        public static void LockForRun() => _runStarted = true;

        /// <summary>Finds, downloads and applies this build's pack. Ends at once when there is nothing new to do.</summary>
        public static IEnumerator Run()
        {
            if (IsRunning) yield break;
            IsRunning = true;
            Status = GameDataPackStatus.Checking;
            var steps = RunSteps();
            while (steps.MoveNext()) yield return steps.Current;
            Status = GameDataPackStatus.Idle;
            IsRunning = false;
        }

        static IEnumerator RunSteps()
        {
            var pointer = FeatureFlags.GameDataPackEnabled
                ? GameDataPackPointer.Parse(PointerOverrideForTests ?? FeatureFlags.GameDataPackJson) : null;
            bool hasPacks = pointer?.packs != null && pointer.packs.Length > 0;
            var entry = hasPacks && LoadValues() ? pointer.For(_values.Index.dataHash) : null;
            if (entry == null)
            {
                // Switched off, withdrawn, or made for another build.
                if (!_runStarted && ActiveVersion != 0) { Restore(); AfterChange(); }
                yield break;
            }
            if (SameSha(entry.sha256, _activeSha)) yield break;

            var cached = ReadCache(out string cachedSha);
            if (cached != null && SameSha(entry.sha256, cachedSha)) { Apply(cached, cachedSha); yield break; }

            if (Application.internetReachability != NetworkReachability.NotReachable && !SameSha(entry.sha256, _gaveUpSha))
            {
                var download = StartDownload(pointer.bucket, entry);
                if (_runStarted) yield break;   // too late for this run: it is in the cache for the next launch

                Status = GameDataPackStatus.Downloading;
                float started = Time.realtimeSinceStartup;
                while (!download.IsCompleted && Time.realtimeSinceStartup - started < WaitSeconds) yield return null;
                while (Time.realtimeSinceStartup - started < MinLabelSeconds) yield return null;

                if (download.IsCompleted && download.Result != null) { Apply(download.Result, entry.sha256); yield break; }
                _gaveUpSha = entry.sha256;
                GameLogger.Warning($"[GameDataPack] Pack {entry.version} {(download.IsCompleted ? "could not be used" : "is still downloading")}; " +
                                   $"playing on {(cached != null ? $"pack {cached.version}" : "the built-in numbers")}.");
            }
            if (cached != null) Apply(cached, cachedSha);
        }

        static bool LoadValues()
        {
            if (_values != null) return true;
            var index = Resources.Load<GameDataIndexSO>(GameDataIndexSO.ResourcePath);
            if (index == null || string.IsNullOrEmpty(index.dataHash))
            {
                GameLogger.Error("[GameDataPack] Resources/GameDataIndex.asset is missing. Run MobileIdleBuilder > Import Game Data.");
                return false;
            }
            _values = new GameDataPackValues(index);
            return true;
        }

        static bool SameSha(string a, string b) =>
            !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

        // ── Apply ────────────────────────────────────────────────────────────

        static void Apply(GameDataPack pack, string sha)
        {
            if (_runStarted || SameSha(sha, _activeSha)) return;
            _values.Apply(pack);
            _activeSha    = sha;
            ActiveVersion = pack.version;
            AfterChange();
            GameLogger.Info($"[GameDataPack] Running pack {pack.version} ({pack.changes.Length} change(s)).");
        }

        static void Restore()
        {
            _values?.Restore();
            _activeSha    = null;
            ActiveVersion = 0;
        }

        /// <summary>GameScene may already be up (a new install): re-apply what goes on top and drop copies of old numbers.</summary>
        static void AfterChange()
        {
            if (GameBootstrap.Instance != null) GameDataOverrides.ApplyConfig(GameBootstrap.Instance.gameConfig);
            if (ItemDatabase.AllStatic != null) GameDataOverrides.ApplyItems(ItemDatabase.AllStatic);
            if (ResearchService.Instance != null) GameDataOverrides.ApplyResearch(_values.Research);
            ItemDatabase.BumpVersion();
            if (RecipeDatabase.Instance != null) RecipeDatabase.Instance.Reload();
            Evolution.ReloadLine();
        }

        // ── Download ─────────────────────────────────────────────────────────

        static Task<GameDataPack> StartDownload(string bucket, GameDataPackPointer.Entry entry)
        {
            bool running = _download != null && !_download.IsCompleted && SameSha(_downloadSha, entry.sha256);
            if (!running)
            {
                _downloadSha = entry.sha256;
                _download    = DownloadAsync(Url(bucket, entry.path), entry.sha256, _values);
            }
            return _download;
        }

        internal static string Url(string bucket, string path) =>
            $"https://{Application.cloudProjectId}.client-api.unity3dusercontent.com/client_api/v1/environments/{UgsEnvironment.Name}" +
            $"/buckets/{Uri.EscapeDataString(bucket ?? "")}/release_by_badge/latest/entry_by_path/content/?path={Uri.EscapeDataString(path)}";

        /// <summary>The checked pack, already in the cache; null on any failure. Never throws.</summary>
        static async Task<GameDataPack> DownloadAsync(string url, string sha256, GameDataPackValues values)
        {
            try
            {
                byte[] bytes = await Fetch(url);
                if (bytes == null) return null;
                string got = GameDataHash.Sha256(bytes);
                if (bytes.Length > MaxBytes || !SameSha(got, sha256))
                {
                    GameLogger.Warning($"[GameDataPack] Refused a download: {bytes.Length} bytes, checksum {got}, expected {sha256}.");
                    return null;
                }
                var pack = GameDataPack.Parse(bytes);
                string problem = values.Problem(pack);
                if (problem != null)
                {
                    GameLogger.Warning($"[GameDataPack] Refused a pack: {problem}.");
                    return null;
                }
                WriteCache(bytes, got);
                return pack;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[GameDataPack] Download failed: {ex.Message}");
                return null;
            }
        }

        static async Task<byte[]> FetchHttp(string url)
        {
            using var req = UnityWebRequest.Get(url);
            req.timeout = 60;
            var op = req.SendWebRequest();
            while (!op.isDone) await Task.Yield();
            if (req.result == UnityWebRequest.Result.Success) return req.downloadHandler.data;
            GameLogger.Warning($"[GameDataPack] Download failed: HTTP {req.responseCode} {req.error}");
            return null;
        }

        // ── Cache: the pack's sha256 on the first line, then the pack as downloaded ──

        static string CachePath => Path.Combine(LocalSaveService.SaveDirectory, CacheFile);

        static void WriteCache(byte[] bytes, string sha)
        {
            try
            {
                string tmp = CachePath + ".tmp";
                using (var f = File.Create(tmp))
                {
                    byte[] head = Encoding.ASCII.GetBytes(sha + "\n");
                    f.Write(head, 0, head.Length);
                    f.Write(bytes, 0, bytes.Length);
                }
                if (File.Exists(CachePath)) File.Delete(CachePath);
                File.Move(tmp, CachePath);
            }
            catch (Exception ex) { GameLogger.Warning($"[GameDataPack] Could not save the pack: {ex.Message}"); }
        }

        /// <summary>The last good pack if it still fits this build, else null (none, damaged, or an older build's).</summary>
        static GameDataPack ReadCache(out string sha)
        {
            sha = null;
            try
            {
                if (!File.Exists(CachePath)) return null;
                byte[] all = File.ReadAllBytes(CachePath);
                int line = Array.IndexOf(all, (byte)'\n');
                if (line != 64) return null;
                var bytes = new byte[all.Length - line - 1];
                Buffer.BlockCopy(all, line + 1, bytes, 0, bytes.Length);
                string named = Encoding.ASCII.GetString(all, 0, line);
                if (!SameSha(named, GameDataHash.Sha256(bytes)))
                {
                    GameLogger.Warning("[GameDataPack] The saved pack is damaged; ignoring it.");
                    return null;
                }
                var pack = GameDataPack.Parse(bytes);
                if (_values.Problem(pack) != null) return null;
                sha = named;
                return pack;
            }
            catch (Exception ex)
            {
                GameLogger.Warning($"[GameDataPack] Could not read the saved pack: {ex.Message}");
                return null;
            }
        }
    }
}
