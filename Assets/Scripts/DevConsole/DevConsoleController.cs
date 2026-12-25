#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Unity.Entities;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

namespace MobileIdleBuilder.Dev
{
    /// <summary>
    /// Drives the dev console UI and dispatches commands.
    /// Activated via backtick/tilde (`) key on desktop, or device shake on mobile.
    /// Attach to a GameObject that also has a UIDocument (Sort Order 10).
    /// </summary>
    [RequireComponent(typeof(UIDocument))]
    [DefaultExecutionOrder(-80)]
    public sealed class DevConsoleController : MonoBehaviour
    {
        // ── Activation ────────────────────────────────────────────────────────

        private const float ShakeThreshold    = 2.5f;
        private const float ShakeWindow       = 1.5f;
        private const int   ShakePeaksRequired = 3;

        private readonly ShakePeakDetector _shakeDetector =
            new ShakePeakDetector(ShakeThreshold, ShakeWindow, ShakePeaksRequired);

        private bool _isVisible;
        private bool _clearFieldNextFrame;
        private bool _refocusFieldNextFrame;

        // ── UI ────────────────────────────────────────────────────────────────

        private VisualElement _consoleRoot;
        private ScrollView    _logView;
        private TextField     _inputField;

        private const int MaxLogLines = 10;
        private readonly List<Label> _logLabels = new();

        // ── ECS ───────────────────────────────────────────────────────────────

        private EntityManager _em;
        private EntityQuery   _progressQuery;
        private EntityQuery   _prestigeQuery;
        private EntityQuery   _inventoryQuery;
        private EntityQuery   _tutorialQuery;

        // ── Commands ──────────────────────────────────────────────────────────

        private DevCommandRegistry _registry;
        private DevTimeButton      _timeButton;

        // ── Singleton ─────────────────────────────────────────────────────────

        private static DevConsoleController s_Instance;

        // ── Unity lifecycle ───────────────────────────────────────────────────

        void Awake()
        {
            if (s_Instance != null && s_Instance != this)
            {
                Destroy(gameObject);   // destroy the whole GO so the UIDocument goes with it
                return;
            }
            s_Instance = this;
            DontDestroyOnLoad(gameObject);
            SceneManager.sceneLoaded += OnSceneLoaded;
            _timeButton = gameObject.AddComponent<DevTimeButton>();
        }

        void OnEnable()
        {
            BindUI();
            SetVisible(false);
        }

        private void BindUI()
        {
            GameLogger.Info("[DevConsole] BindUI — start");
            var root = GetComponent<UIDocument>().rootVisualElement;

            _consoleRoot = root.Q("dev-console-root");
            _logView     = root.Q<ScrollView>("dev-console-log");
            ScrollEnds.Clamp(_logView);
            _inputField  = root.Q<TextField>("dev-console-input");

            // Stale label references belong to the old visual tree.
            _logLabels.Clear();

            var closeBtn  = root.Q<Button>("btn-close-console");
            var submitBtn = root.Q<Button>("btn-submit-console");

            // Unregister first so repeated BindUI calls don't stack duplicates.
            closeBtn.clicked  -= OnCloseButtonClicked;
            submitBtn.clicked -= SubmitCommand;
            _inputField?.UnregisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);
            root.UnregisterCallback<KeyDownEvent>(OnRootKeyDown, TrickleDown.TrickleDown);

            closeBtn.clicked  += OnCloseButtonClicked;
            submitBtn.clicked += SubmitCommand;
            _inputField.RegisterCallback<KeyDownEvent>(OnInputKeyDown, TrickleDown.TrickleDown);

            root.focusable = true;
            root.RegisterCallback<KeyDownEvent>(OnRootKeyDown, TrickleDown.TrickleDown);
            GameLogger.Info("[DevConsole] BindUI — done");

            // Block world input (camera pan + gameplay taps) over the console overlay.
            UIInputBlocker.Register(GetComponent<UIDocument>());
        }

        private void OnCloseButtonClicked() => SetVisible(false);

        void OnDisable()
        {
            UIInputBlocker.Unregister(GetComponent<UIDocument>());
            UIInputBlocker.SetModal(this, false);
        }

        void Start()
        {
            TryEnableAccelerometer();
            InputSystem.onDeviceChange += OnInputDeviceChange;

            _registry = new DevCommandRegistry();
            RegisterCommands();

            var world = World.DefaultGameObjectInjectionWorld;
            if (world == null) return;

            _em             = world.EntityManager;
            _progressQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
            _prestigeQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PrestigeData>());
            _inventoryQuery = _em.CreateEntityQuery(
                ComponentType.ReadOnly<PlayerInventoryTag>(),
                ComponentType.ReadWrite<InventorySlot>());
            _tutorialQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<TutorialStateData>());
        }

        void OnDestroy()
        {
            InputSystem.onDeviceChange -= OnInputDeviceChange;
            if (s_Instance == this)
            {
                s_Instance = null;
                SceneManager.sceneLoaded -= OnSceneLoaded;
            }
            if (Accelerometer.current != null)
                InputSystem.DisableDevice(Accelerometer.current);
        }

        /// <summary>'crew test': give the reply a moment on screen, then close (the Editor just stops Play).</summary>
        private System.Collections.IEnumerator QuitForDevBoot()
        {
            yield return new WaitForSecondsRealtime(1.5f);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            GameLogger.Info($"[DevConsole] OnSceneLoaded — scene='{scene.name}'  _isVisible={_isVisible}");

            // Re-acquire ECS queries — the world is recreated on each scene reload.
            var world = World.DefaultGameObjectInjectionWorld;
            GameLogger.Info($"[DevConsole] OnSceneLoaded — world={(world != null ? "found" : "null")}");
            if (world != null)
            {
                _em             = world.EntityManager;
                _progressQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PlayerProgressData>());
                _prestigeQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<PrestigeData>());
                _inventoryQuery = _em.CreateEntityQuery(
                    ComponentType.ReadOnly<PlayerInventoryTag>(),
                    ComponentType.ReadWrite<InventorySlot>());
                _tutorialQuery  = _em.CreateEntityQuery(ComponentType.ReadWrite<TutorialStateData>());
            }

            // Re-bind UI — UIDocument rebuilds its visual tree on each scene reload.
            // Without this, _consoleRoot and button handlers point to the old detached tree.
            BindUI();
            // Close the console only when we arrive at the destination scene, not during the
            // intermediate loading screen.  Calling SetVisible(false) while LoadingScreen is
            // active dismisses the soft keyboard mid-LoadSceneAsync and deadlocks Vulkan.
            if (scene.name != SceneLoader.LoadingSceneName)
            {
                GameLogger.Info($"[DevConsole] OnSceneLoaded — destination scene, calling SetVisible(false)");
                SetVisible(false);
            }
            else
            {
                GameLogger.Info($"[DevConsole] OnSceneLoaded — loading screen, keeping console state _isVisible={_isVisible}");
            }
            GameLogger.Info($"[DevConsole] OnSceneLoaded — done for scene='{scene.name}'");
        }

        void Update()
        {
            if (_clearFieldNextFrame)
            {
                _inputField?.SetValueWithoutNotify(string.Empty);
                _clearFieldNextFrame = false;
            }
            if (_refocusFieldNextFrame)
            {
                _inputField?.Focus();
                _refocusFieldNextFrame = false;
            }
            DetectKeyboard();
            DetectShake();
        }

        // ── Activation detection ──────────────────────────────────────────────

        private void DetectKeyboard()
        {
            if (Keyboard.current == null) return;
            if (Keyboard.current.backquoteKey.wasPressedThisFrame)
                SetVisible(!_isVisible);
        }

        private void OnRootKeyDown(KeyDownEvent e) { /* reserved for future use */ }

        private static void TryEnableAccelerometer()
        {
            if (Accelerometer.current != null)
                InputSystem.EnableDevice(Accelerometer.current);
        }

        private static void OnInputDeviceChange(InputDevice device, InputDeviceChange change)
        {
            if (device is Accelerometer && change == InputDeviceChange.Added)
                InputSystem.EnableDevice(device);
        }

        private void DetectShake()
        {
            var accel = Accelerometer.current;
            if (accel == null) return;

            // On Android the device may arrive after Start(); enable it lazily.
            if (!accel.enabled)
                InputSystem.EnableDevice(accel);

            float magnitude = accel.acceleration.ReadValue().magnitude;
            if (_shakeDetector.Feed(magnitude, Time.realtimeSinceStartup))
                SetVisible(!_isVisible);
        }

        // ── Visibility ────────────────────────────────────────────────────────

        private void SetVisible(bool visible)
        {
            GameLogger.Info($"[DevConsole] SetVisible({visible}) — consoleRoot={((_consoleRoot == null) ? "null" : "ok")}");
            _isVisible = visible;
            // The console is a debug overlay sharing the HUD's panel; block ALL world input
            // (camera pan + gameplay taps) while it is open rather than relying on per-element
            // hit-testing across the shared panel.
            UIInputBlocker.SetModal(this, visible);
            if (_consoleRoot == null) return;

            if (visible)
            {
                _consoleRoot.RemoveFromClassList("hidden");
                _inputField?.Focus();
                _clearFieldNextFrame = true;
                if (_logLabels.Count == 0)
                    AppendLog("Dev console ready. Type 'help' for commands.", "log-entry--info");
            }
            else
            {
                _consoleRoot.AddToClassList("hidden");
            }
            GameLogger.Info($"[DevConsole] SetVisible({visible}) — done");
        }

        // ── Input ─────────────────────────────────────────────────────────────

        private void OnInputKeyDown(KeyDownEvent e)
        {
            if (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
            {
                SubmitCommand();
                e.StopPropagation();
            }
        }

        private void SubmitCommand()
        {
            if (_inputField == null || _registry == null) return;
            var input = _inputField.value?.Trim() ?? string.Empty;
            if (string.IsNullOrEmpty(input)) return;

            _inputField.SetValueWithoutNotify(string.Empty);
            RunAndLog(input);

            // Don't re-focus if a scene transition is already underway — keeping the input
            // field focused leaves UI Toolkit's keyboard-poll timer running into the loading
            // screen where it fires CloseTouchScreenKeyboard() on the same frame as
            // LoadSceneAsync, triggering a Vulkan swapchain race on Android.
            if (!SceneLoader.IsTransitioning)
            {
                _refocusFieldNextFrame = true;
                _inputField.Focus();
            }
            else
            {
                _inputField.Blur();
            }
        }

        /// <summary>
        /// Runs one command without the console UI open (the AI playtest tools drive the
        /// console this way). Same logging and save tainting as a typed command. Returns
        /// null when the console has not run Start() yet.
        /// </summary>
        public static string ExecuteCommand(string input)
        {
            var console = s_Instance;
            if (console == null || console._registry == null) return null;
            return console.RunAndLog(input?.Trim() ?? string.Empty);
        }

        private string RunAndLog(string input)
        {
            if (string.IsNullOrEmpty(input)) return string.Empty;

            AppendLog($"> {input}", "log-entry--info");
            var result = _registry.Execute(input);
            bool isError = !string.IsNullOrEmpty(result)
                        && (result.StartsWith("Error") || result.StartsWith("Unknown"));
            if (!string.IsNullOrEmpty(result))
                AppendLog(result, isError ? "log-entry--error" : "log-entry--success");

            if (!isError) MarkDevConsoleUsed(input);
            return result;
        }

        // Alpha builds ship the console, so a command that ran taints this save's balancing data:
        // set the sticky save flag (stamped on telemetry snapshots) and emit the once-per-session event.
        // Only the command name is reported, never its arguments.
        private static void MarkDevConsoleUsed(string input)
        {
            var save = SaveManager.Instance?.Current;
            if (save != null) save.devConsoleUsed = true;

            int space = input.IndexOf(' ');
            string command = (space < 0 ? input : input.Substring(0, space)).ToLowerInvariant();
            TelemetryService.Instance?.RecordDevConsoleUsed(command);
        }

        // ── PvE helpers ───────────────────────────────────────────────────────

        /// <summary>Starts a PvE call and appends its formatted result to the log when it returns.</summary>
        private string RunPve<T>(System.Threading.Tasks.Task<T> call, Func<T, string> format)
        {
            AwaitPve(call, format);
            return "PvE request sent...";
        }

        private async void AwaitPve<T>(System.Threading.Tasks.Task<T> call, Func<T, string> format)
        {
            string text;
            try { text = format(await call); }
            catch (Exception e) { text = $"PvE error: {e.Message}"; }
            if (this != null) AppendLog(text);
        }

        private static string FormatPveStatus(PveStatusResponse r)
        {
            if (!string.IsNullOrEmpty(r.error)) return $"PvE: {r.error}";
            var p = r.profile;
            var sb = new StringBuilder($"PvE week {r.week}: {r.phase} until {r.phaseEndsUtc} (server {r.serverNowUtc})\n");
            sb.AppendLine($"  league {p?.league}, last week {p?.lastWeek ?? "-"}, joined this week {r.joinedThisWeek}");
            if (!string.IsNullOrEmpty(r.startUtc)) sb.AppendLine($"  run {r.startUtc} -> {r.runEndsUtc}, bracket {r.bracketId}{(r.bracketSettled ? " (settled)" : "")}");
            if (p?.pendingRewards != null)
                foreach (var w in p.pendingRewards) sb.AppendLine($"  reward {w.week}: rank {w.rank}/{w.size}, {w.crystals} crystals, {w.stars} stars");
            if (p?.history != null)
                foreach (var h in p.history) sb.AppendLine($"  {h.week} {h.league}: {h.rank}/{h.size} {h.result} -> {h.newLeague}");
            return sb.ToString();
        }

        // ── Log ───────────────────────────────────────────────────────────────

        private void AppendLog(string text, string cssClass = null)
        {
            if (_logView == null) return;

            var label = new Label(text);
            label.AddToClassList("log-entry");
            if (!string.IsNullOrEmpty(cssClass))
                label.AddToClassList(cssClass);

            _logView.Add(label);
            _logLabels.Add(label);

            while (_logLabels.Count > MaxLogLines)
            {
                _logView.Remove(_logLabels[0]);
                _logLabels.RemoveAt(0);
            }

            // Runs a frame later: a scene reload in between (snapshot load) rebinds the UI and
            // empties _logLabels, so scroll to this label only if it is still in the log.
            _logView.schedule.Execute(() =>
            {
                if (label.parent == _logView) _logView.ScrollTo(label);
            });
        }

        // ── Command registration ──────────────────────────────────────────────

        private static System.Collections.IEnumerator ThrowNextFrame()
        {
            yield return null;
            throw new InvalidOperationException("Dev console test exception (diag exception)");
        }

        private static System.Collections.IEnumerator CrashNextFrame()
        {
            yield return null;
            GameLogger.Warning("[Diag] Forcing a native crash (diag crash)");
            UnityEngine.Diagnostics.Utils.ForceCrash(UnityEngine.Diagnostics.ForcedCrashCategory.Abort);
        }

        private void RegisterCommands()
        {
            // ── help ─────────────────────────────────────────────────────────
            _registry.Register("help", "List all commands",
                _ => _registry.GetHelpText());

            // ── crew world workers and payroll (C2c) ─────────────────────────
            CrewDevCommands.Register(_registry);

            // ── performance readout (#958 items 2 and 5: measure on a phone) ──
            _registry.Register("perf", "Show the performance readout (frame, script and main-thread ms, GC, building animations, inspector)",
                _ => { PerfReadout.Show(); return "Readout on. 'perf uncap' lifts the frame cap, 'perf anim off' pauses building animations, 'perf off' hides it."; });
            _registry.Register("perf off", "Hide the performance readout (restores the frame cap and building animations)",
                _ => { PerfReadout.Hide(); return "Readout off."; });
            _registry.Register("perf uncap", "Lift the frame-rate cap while measuring (restored by 'perf cap' or 'perf off')",
                _ => { PerfReadout.Show(); PerfReadout.Uncap(true); return "Frame cap lifted (120 fps target, vsync off)."; });
            _registry.Register("perf cap", "Restore the frame-rate cap",
                _ => { PerfReadout.Uncap(false); return "Frame cap restored."; });
            _registry.Register("perf copy", "Copy the readout and the device details to the clipboard (paste them into chat or a bug report)",
                _ => { string r = PerfReadout.Report(); GUIUtility.systemCopyBuffer = r; return "Copied:\n" + r; });
            _registry.Register("perf anim <on|off>", "Switch every building's animation script on or off, to measure what they cost (#958 item 2)",
                a => a[0] == "on" || a[0] == "off"
                    ? $"{PerfReadout.SetAnimations(a[0] == "on")} building scripts switched {a[0]}." + (PerfReadout.Visible ? "" : " Type 'perf' to see the readout.")
                    : "Error: use 'perf anim on' or 'perf anim off'.");

            // ── local notifications (docs/runbooks/notifications-device-testing.md) ──
            _registry.Register("notif status", "Notification flag / toggle / OS permission / active state",
                _ => NotificationService.Instance?.DevStatus() ?? "Error: NotificationService not running.");

            _registry.Register("notif plan", "Preview what backgrounding the app would schedule now",
                _ => NotificationService.Instance?.DevPreviewPlan() ?? "Error: NotificationService not running.");

            _registry.Register("notif test <seconds>", "Schedule a test notification in N seconds (then background the app)",
                args =>
                {
                    if (!int.TryParse(args[0], out int seconds) || seconds < 5)
                        return "Error: <seconds> must be an integer >= 5.";
                    return NotificationService.Instance?.DevScheduleTest(seconds) ?? "Error: NotificationService not running.";
                });

            _registry.Register("notif permission", "Show the OS notification permission prompt (if the OS still allows it)",
                _ =>
                {
                    var svc = NotificationService.Instance;
                    if (svc == null) return "Error: NotificationService not running.";
                    svc.RequestPermission("dev_console", granted => GameLogger.Info($"[Notifications] dev permission -> {granted}"));
                    return "Permission requested; run 'notif status' after answering.";
                });

            _registry.Register("push status", "Remote push: registered / why not / device token (for dashboard Test on Device)",
                _ => RemotePushService.Instance?.DevStatus() ?? "Error: RemotePushService not running.");

            // ── company logo: what happened at this launch (no device log on iOS without a Mac) ──
            _registry.Register("splash status", "How the company logo video went at this launch",
                _ => SplashLogoPlayer.LastReport);

            // ── crash reporting check (docs/runbooks/cloud-diagnostics-setup.md, #168) ──
            // The registry catches handler exceptions, so throw on the next frame to make it uncaught.
            _registry.Register("diag exception", "Throw an uncaught exception next frame (Cloud Diagnostics check)",
                _ =>
                {
                    StartCoroutine(ThrowNextFrame());
                    return "Throwing next frame; look under Diagnostics in the Unity Dashboard in a few minutes.";
                });

            _registry.Register("diag crash", "Force a native crash: the app closes (symbol upload check)",
                _ =>
                {
                    StartCoroutine(CrashNextFrame());
                    return "Crashing next frame. Reopen the app so the report is sent.";
                });

            _registry.Register("notif prompt","Reset the opt-in answers (asked, next ask date, never ask) and show the card now",
                _ => NotificationService.Instance?.DevShowPrompt() ?? "Error: NotificationService not running.");

            _registry.Register("notif exact", "Show the on-time reminders card (Android Alarms & reminders) now",
                _ => NotificationService.Instance?.DevShowExactPrompt() ?? "Error: NotificationService not running.");

            // ── player name (PvE phase 1) ────────────────────────────────────
            _registry.Register("name status", "Cached player name, skip flag, and whether UGS is reachable",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    bool online = PlayerNameService.Backend?.IsReady ?? false;
                    return $"name='{save?.playerName}' skipped={save?.namePromptSkipped} online={online} " +
                           $"patterns={PlayerNameService.Patterns.Count}";
                });

            _registry.Register("name check <text>", "Validate a name against the rules and filter (saves nothing)",
                args =>
                {
                    string name = PlayerNameRules.Clean(args[0]);
                    var check = PlayerNameRules.Validate(name, PlayerNameService.Patterns);
                    return $"'{name}' (normalised '{PlayerNameRules.Normalize(name)}'): {check}";
                });

            _registry.Register("name prompt", "Clear the 'Later' answer and open the name card now",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save != null) save.namePromptSkipped = false;
                    var card = FindAnyObjectByType<PlayerNamePromptController>();
                    if (card == null) return "Error: HUD not ready.";
                    card.OpenFromSettings();
                    return "Name card shown.";
                });

            // ── PvE backend (phase 3; docs/runbooks/pve-backend-setup.md) ────
            // Results arrive asynchronously and are appended to the log. Using the console marks the save as a
            // dev save, so these joins land in the separate dev brackets.
            // ── Server-held Crystals (docs/runbooks/economy-setup.md) ────────────
            _registry.Register("crystals", "Crystal wallet: economy.enabled, server balance read, cached balance, queued grants",
                _ =>
                {
                    var s = SaveManager.Instance?.Current;
                    return $"economy.enabled={CrystalWallet.Enabled}  serverBalanceRead={CrystalWallet.HasServerBalance}  " +
                           $"canSpend={CrystalWallet.CanSpend}  cached={s?.paidCurrency ?? 0}  " +
                           $"queued={s?.pendingCrystalGrants?.Count ?? 0} ({CrystalWallet.PendingSum(s)})  suspended={AccountSuspension.IsSuspended}";
                });

            _registry.Register("crystals refresh", "Read the server balance now (runs the one-time migration on the first call), then send queued grants",
                _ => RunPve(CrystalWallet.RefreshAsync(), ok =>
                    ok ? $"Crystals: server balance read, cached {SaveManager.Instance?.Current?.paidCurrency ?? 0}."
                       : "Crystals: refresh failed or economy.enabled is off (see the log)."));

            _registry.Register("pve status", "PvE server status: week, phase, league, joined, pending rewards",
                _ => RunPve(PveApi.Status(), FormatPveStatus));

            _registry.Register("pve join", "Join this week's tournament on the server (no prestige; phase 4 adds that)",
                _ => RunPve(PveApi.Join(SaveManager.Instance?.Current?.devConsoleUsed ?? true), FormatPveStatus));

            _registry.Register("pve snap <netWorth> <rate>", "Send a PvE snapshot (net worth, idle net worth/s)",
                args =>
                {
                    if (!double.TryParse(args[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double nw)
                        || !double.TryParse(args[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out double rate))
                        return "Error: numbers expected, e.g. pve snap 125000 12.5";
                    return RunPve(PveApi.Snapshot(nw, rate, 1800),
                        r => string.IsNullOrEmpty(r.error) ? $"Snapshot accepted at t={r.t}s" : $"Snapshot: {r.error} (t={r.t}s)");
                });

            _registry.Register("pve board", "Show your PvE bracket at your elapsed time (~ = projected)",
                _ => RunPve(PveApi.Board(), r =>
                {
                    if (!string.IsNullOrEmpty(r.error)) return $"Board: {r.error}";
                    var sb = new StringBuilder($"Week {r.week} {r.league}, at t={r.viewerT}s{(r.settled ? " (final)" : "")}\n");
                    foreach (var row in r.rows)
                        sb.AppendLine($"  {row.rank,3}. {(row.you ? ">" : " ")}{row.name,-16} {(row.projected ? "~" : " ")}{row.value:N0}  ({row.elapsed / 3600f:0.0}h played)");
                    return sb.ToString();
                }));

            _registry.Register("pve claim <week>", "Claim a pending PvE reward (server side only; phase 5 applies it)",
                args => RunPve(PveApi.Claim(args[0]), r =>
                    string.IsNullOrEmpty(r.error) ? $"Claimed {r.reward.week}: rank {r.reward.rank}/{r.reward.size}, {r.reward.crystals} crystals, {r.reward.stars} stars" : $"Claim: {r.error}"));

            _registry.Register("pve time <iso|off>", "Send a fake server time (needs pve_settings.allowDebugTime on the server)",
                args =>
                {
                    if (args[0] == "off") { PveApi.DebugNowUtc = null; return "PvE debug time off."; }
                    if (!DateTime.TryParse(args[0], System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AdjustToUniversal | System.Globalization.DateTimeStyles.AssumeUniversal, out var t))
                        return "Error: ISO time expected, e.g. pve time 2026-11-27T10:00:00Z";
                    PveApi.DebugNowUtc = t;
                    return $"PvE debug time {PveRules.Iso(t)} ({PveRules.Phase(t)}, week {PveRules.WeekId(t)}).";
                });

            // ── tournament item stars (PvE phase 2) ──────────────────────────
            _registry.Register("stars grant <n>", "Grant N tournament stars on random discovered items (+20% value each)",
                args =>
                {
                    if (!int.TryParse(args[0], out int n) || n <= 0 || n > 1000)
                        return "Error: <n> must be an integer 1..1000.";
                    var landed = ItemStars.GrantLive(n);
                    if (landed.Count == 0) return "No stars granted: no save, or no discovered items yet.";
                    var counts = new Dictionary<string, int>();
                    foreach (var id in landed) counts[id] = counts.TryGetValue(id, out int c) ? c + 1 : 1;
                    var sb = new StringBuilder($"Granted {landed.Count} star(s):\n");
                    foreach (var kv in counts) sb.AppendLine($"  {kv.Key} +{kv.Value}");
                    return sb.ToString();
                });

            _registry.Register("stars list", "List every item with tournament stars and its value multiplier",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: no save.";
                    if (ItemStars.Total(save) == 0) return "No stars.";
                    var sb = new StringBuilder($"{ItemStars.Total(save)} star(s):\n");
                    for (int i = 0; i < save.itemStarIds.Count && i < save.itemStarCounts.Count; i++)
                        sb.AppendLine($"  {save.itemStarIds[i],-24} ★{save.itemStarCounts[i]}  x{ItemStars.MultiplierFor(save.itemStarCounts[i]):0.0#}");
                    return sb.ToString();
                });

            _registry.Register("stars clear", "Remove every tournament star",
                _ => { ItemStars.ClearLive(); return "Stars cleared."; });

            // ── item listing ─────────────────────────────────────────────────
            _registry.Register("evolve <form> <n>", "Biology: add N generations to a life form (prokaryotic_cell, eukaryotic_cell, organism, fish, ...)",
                args =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null || !int.TryParse(args[1], out int n)) return "Usage: evolve <form> <n>";
                    foreach (var f in Evolution.Line)
                        if (f.Id == args[0])
                        {
                            Evolution.Made(save, f.ItemId, n);
                            return $"{f.Id}: generation {Evolution.Generations(save, f)}, {Evolution.Pending(save, f)} mutation(s) to choose";
                        }
                    return $"No life form '{args[0]}'.";
                });

            _registry.Register("list items", "List all items with their string IDs",
                _ =>
                {
                    var db = ItemDatabase.Instance;
                    if (db?.All == null || db.All.Count == 0)
                        return "Error: ItemDatabase not ready or empty.";
                    var sb = new System.Text.StringBuilder();
                    foreach (var item in db.All)
                        if (item != null)
                            sb.AppendLine($"  {item.id,-24} {item.symbol} {item.displayName}");
                    return sb.ToString().TrimEnd();
                });

            // ── building spawning (visual / structure testing) ───────────────
            _registry.Register("list buildings", "List placeable buildings (name, #, footprint, structure)",
                _ => ListBuildings());

            _registry.Register("spawn building <id>", "Spawn a building by name or # at the first free cell",
                args => SpawnBuilding(args[0], null, null));

            _registry.Register("spawn building <id> <x> <y>", "Spawn a building by name or # at cell (x, y)",
                args =>
                {
                    if (!int.TryParse(args[1], out int x) || !int.TryParse(args[2], out int y))
                        return "Error: <x> and <y> must be integers.";
                    return SpawnBuilding(args[0], x, y);
                });

            _registry.Register("spawn all buildings", "Spawn one of every building for a visual sweep",
                _ => SpawnAllBuildings());

            // ── currency & prestige currency ─────────────────────────────────
            _registry.Register("add currency <amount>", "Add BaseCurrency",
                args =>
                {
                    if (!long.TryParse(args[0], out long amount) || amount <= 0)
                        return "Error: <amount> must be a positive integer.";
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    var entity = _progressQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PlayerProgressData>(entity);
                    data.BaseCurrency += amount;
                    _em.SetComponentData(entity, data);
                    return $"Added {amount} currency. Total: {data.BaseCurrency}";
                });

            _registry.Register("add prestige <amount>", "Add PrestigeCurrency",
                args =>
                {
                    if (!long.TryParse(args[0], out long amount) || amount <= 0)
                        return "Error: <amount> must be a positive integer.";
                    if (_prestigeQuery.IsEmpty) return "Error: PrestigeData not found.";
                    var entity = _prestigeQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PrestigeData>(entity);
                    data.PrestigeCurrency += amount;
                    _em.SetComponentData(entity, data);
                    return $"Added {amount} Higgs Bosons. Total: {data.PrestigeCurrency}";
                });

            // ── inventory item ────────────────────────────────────────────────
            _registry.Register("add item <itemId> <qty>", "Add inventory item by string ID",
                args =>
                {
                    var itemId = args[0];
                    if (!int.TryParse(args[1], out int qty) || qty <= 0)
                        return "Error: <qty> must be a positive integer.";

                    int numericId = ItemDatabase.Instance?.GetItemId(itemId) ?? -1;
                    if (numericId == -1)
                        return $"Error: Item '{itemId}' not found in ItemDatabase.";
                    if (_inventoryQuery.IsEmpty)
                        return "Error: Player inventory entity not found.";

                    var entity = _inventoryQuery.GetSingletonEntity();
                    var buffer = _em.GetBuffer<InventorySlot>(entity);

                    for (int i = 0; i < buffer.Length; i++)
                    {
                        if (buffer[i].ItemID == numericId)
                        {
                            var slot = buffer[i];
                            slot.Quantity += qty;
                            buffer[i] = slot;
                            return $"Added {qty}x {itemId}. New total: {slot.Quantity}";
                        }
                    }

                    buffer.Add(new InventorySlot { ItemID = numericId, Quantity = qty });
                    return $"Added {qty}x {itemId} (new slot).";
                });

            _registry.Register("add all elements <qty>", "Add <qty> of every Element/Isotope item (full value/visual sweep)",
                args =>
                {
                    if (!int.TryParse(args[0], out int qty) || qty <= 0)
                        return "Error: <qty> must be a positive integer.";

                    var db = ItemDatabase.Instance;
                    if (db?.All == null || db.All.Count == 0)
                        return "Error: ItemDatabase not ready or empty.";
                    if (_inventoryQuery.IsEmpty)
                        return "Error: Player inventory entity not found.";

                    var entity = _inventoryQuery.GetSingletonEntity();
                    var buffer = _em.GetBuffer<InventorySlot>(entity);

                    int added = 0;
                    foreach (var item in db.All)
                    {
                        if (item == null) continue;
                        if (item.category != ItemCategory.Element && item.category != ItemCategory.Isotope) continue;

                        int numericId = item.itemId;
                        bool found = false;
                        for (int i = 0; i < buffer.Length; i++)
                        {
                            if (buffer[i].ItemID == numericId)
                            {
                                var slot = buffer[i];
                                slot.Quantity += qty;
                                buffer[i] = slot;
                                found = true;
                                break;
                            }
                        }
                        if (!found) buffer.Add(new InventorySlot { ItemID = numericId, Quantity = qty });
                        added++;
                    }
                    return $"Added {qty}x of {added} element/isotope items to inventory.";
                });

            // ── research ──────────────────────────────────────────────────────
            _registry.Register("unlock research <id>", "Force-unlock a research node by string ID (ignores cost/prereqs)",
                args =>
                {
                    var rs = ResearchService.Instance;
                    if (rs == null) return "Error: ResearchService not found.";

                    string id    = args[0];
                    bool   exists = false;
                    if (rs.AllResearch != null)
                        foreach (var r in rs.AllResearch)
                            if (r != null && r.id == id) { exists = true; break; }
                    if (!exists)
                        return $"Error: research '{id}' not found. Use lowercase IDs from game_data.json (e.g. megastructure_theory).";
                    if (rs.IsUnlocked(id))
                        return $"Research '{id}' already unlocked.";

                    rs.ForceUnlock(id);
                    return $"Unlocked research '{id}'.";
                });

            _registry.Register("research deliver <id>", "Mark a research's Demon delivery pack as delivered (lattice L5)",
                args =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: no save loaded.";
                    var r = System.Array.Find(ResearchDeliveries.All, x => x != null && x.id == args[0]);
                    if (r == null) return $"Error: research '{args[0]}' not found.";
                    if (!ResearchDeliveries.Needs(r) && !ResearchDeliveries.NeedsWorld(r)) return $"Research '{r.id}' needs no deliveries.";
                    ResearchDeliveries.Complete(save, r);
                    SaveManager.Instance.SaveLocal();
                    return $"Delivered the pack for '{r.id}'.";
                });

            _registry.Register("research finish", "Finish the research that is running now",
                _ =>
                {
                    var rs = ResearchService.Instance;
                    if (rs == null) return "Error: ResearchService not found.";
                    var done = rs.DevFinishActive();
                    return done == null ? "No research is running." : $"Finished research '{done.displayName}'.";
                });

            _registry.Register("unlock all research", "Force-unlock every research node (ignores cost/prereqs)",
                _ =>
                {
                    var rs = ResearchService.Instance;
                    if (rs == null) return "Error: ResearchService not found.";
                    if (rs.AllResearch == null) return "Error: no research loaded.";

                    int unlocked = 0;
                    foreach (var r in rs.AllResearch)
                    {
                        if (r == null || rs.IsUnlocked(r.id)) continue;
                        rs.ForceUnlock(r.id);
                        unlocked++;
                    }
                    return $"Unlocked {unlocked} research node(s). All research now complete.";
                });

            // ── show prestige ─────────────────────────────────────────────────
            _registry.Register("show prestige", "Dump PrestigeData (run count, currency, multipliers)",
                _ =>
                {
                    if (_prestigeQuery.IsEmpty) return "Error: PrestigeData not found.";
                    var data = _em.GetComponentData<PrestigeData>(_prestigeQuery.GetSingletonEntity());
                    return $"RunCount={data.RunCount}  Currency={data.PrestigeCurrency}  Speed={data.SpeedMultiplier}  Output={data.OutputMultiplier}";
                });

            // ── show progress ─────────────────────────────────────────────────
            _registry.Register("show progress", "Dump PlayerProgressData (entropy, tier, research, NetWorth, prestige)",
                _ =>
                {
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    var data = _em.GetComponentData<PlayerProgressData>(_progressQuery.GetSingletonEntity());
                    int researchCount = -1;
                    var rs2 = ResearchService.Instance;
                    if (rs2?.AllResearch != null)
                    {
                        researchCount = 0;
                        foreach (var r in rs2.AllResearch)
                            if (rs2.IsUnlocked(r.id)) researchCount++;
                    }
                    string research = researchCount >= 0 ? researchCount.ToString() : "?";
                    return $"Entropy={data.BaseCurrency}  Tier={data.CurrentTier}  Research={research}  NetWorth={data.NetWorth:F0}  Base={data.BaseNetWorth:F0}  Wall={data.PrestigeWallValue:F0}  Available={data.PrestigeAvailable}";
                });

            // ── set prestige available ────────────────────────────────────────
            _registry.Register("set prestige available", "Force PrestigeAvailable = true",
                _ =>
                {
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    var entity = _progressQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PlayerProgressData>(entity);
                    data.PrestigeAvailable = true;
                    _em.SetComponentData(entity, data);
                    return "PrestigeAvailable = true. Prestige button should now appear.";
                });

            // ── set tier ──────────────────────────────────────────────────────
            _registry.Register("set tier <n>", "Set CurrentTier",
                args =>
                {
                    if (!int.TryParse(args[0], out int n) || n < 0)
                        return "Error: <n> must be a non-negative integer.";
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    var entity = _progressQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PlayerProgressData>(entity);
                    data.CurrentTier = n;
                    _em.SetComponentData(entity, data);
                    return $"Tier set to {n}.";
                });

            // ── set prestige_count ────────────────────────────────────────────
            _registry.Register("set prestige_count <n>", "Set prestige run count",
                args =>
                {
                    if (!int.TryParse(args[0], out int n) || n < 0)
                        return "Error: <n> must be a non-negative integer.";
                    if (_prestigeQuery.IsEmpty) return "Error: PrestigeData not found.";
                    var entity = _prestigeQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PrestigeData>(entity);
                    data.RunCount = n;
                    _em.SetComponentData(entity, data);
                    if (SaveManager.Instance?.Current != null)
                        SaveManager.Instance.Current.prestigeCount = n;
                    return $"Prestige count set to {n}.";
                });

            // ── set multiplier ────────────────────────────────────────────────
            _registry.Register("set multiplier speed <n>", "Set SpeedMultiplier",
                args =>
                {
                    if (!float.TryParse(args[0], out float n) || n <= 0)
                        return "Error: <n> must be a positive number.";
                    if (_prestigeQuery.IsEmpty) return "Error: PrestigeData not found.";
                    var entity = _prestigeQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PrestigeData>(entity);
                    data.SpeedMultiplier = n;
                    _em.SetComponentData(entity, data);
                    return $"SpeedMultiplier set to {n}.";
                });

            _registry.Register("set multiplier output <n>", "Set OutputMultiplier",
                args =>
                {
                    if (!float.TryParse(args[0], out float n) || n <= 0)
                        return "Error: <n> must be a positive number.";
                    if (_prestigeQuery.IsEmpty) return "Error: PrestigeData not found.";
                    var entity = _prestigeQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PrestigeData>(entity);
                    data.OutputMultiplier = n;
                    _em.SetComponentData(entity, data);
                    return $"OutputMultiplier set to {n}.";
                });

            // ── force prestige ────────────────────────────────────────────────
            _registry.Register("force prestige", "Trigger prestige (sets PrestigeRequested flag)",
                _ =>
                {
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    var entity = _progressQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PlayerProgressData>(entity);
                    data.PrestigeRequested = true;
                    _em.SetComponentData(entity, data);
                    return "Prestige requested. PrestigeSystem will process on next frame.";
                });

            // ── Ascension (Item Timeline phase 4) ─────────────────────────────
            _registry.Register("ascend", "Ascend now (skips the every-research check): prestige + lock worlds + pay megastructure material",
                _ =>
                {
                    if (_progressQuery.IsEmpty) return "Error: PlayerProgressData not found.";
                    AscensionRules.Pending = true;
                    var entity = _progressQuery.GetSingletonEntity();
                    var data   = _em.GetComponentData<PlayerProgressData>(entity);
                    data.PrestigeRequested = true;
                    _em.SetComponentData(entity, data);
                    var save = SaveManager.Instance?.Current;
                    return $"Ascension requested: +{AscensionRules.MaterialFor(save?.ascensionCount ?? 0)} material.";
                });

            _registry.Register("add material <n>", "Add megastructure material (buys Expansion levels in the Megastructure panel)",
                args =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: no save.";
                    if (!long.TryParse(args[0], out long n) || n <= 0) return "Error: <n> must be a positive integer.";
                    save.megastructureMaterial += n;
                    MegastructureService.Instance?.ApplyBonusToECS();
                    return $"Megastructure material: {save.megastructureMaterial:N0}.";
                });

            // ── Tournament (PvE phase 4) ─────────────────────────────────────
            _registry.Register("tournament status", "Local tournament state: entry, run timer, prestige lock, pending join prestige",
                _ => TournamentService.Instance?.DevStatus() ?? "Error: TournamentService not running.");

            _registry.Register("tournament unlock", "Mark the Chemistry tutorial done so tournaments unlock",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: SaveManager not ready.";
                    var slot = TutorialFlows.Slot(save, TournamentRules.UnlockWorld, create: true);
                    slot.done = true;
                    SaveManager.Instance.SaveLocal();
                    return "Chemistry tutorial marked done: tournaments unlocked.";
                });

            _registry.Register("tournament intro", "Show this week's tournament message again (when entry is open)",
                _ => TournamentIntroController.DevReset(full: false));

            _registry.Register("tournament intro full", "Reset the first-time tournament explainer so it plays again",
                _ => TournamentIntroController.DevReset(full: true));

            _registry.Register("tournament forget", "Clear this device's tournament entry (the server keeps its copy)",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: SaveManager not ready.";
                    save.tournament = new TournamentSaveData();
                    SaveManager.Instance.SaveLocal();
                    return "Local tournament entry cleared (prestige unlocked).";
                });

            _registry.Register("win tournament", "Count a tournament win (promotion zone) for the achievements",
                _ =>
                {
                    AchievementService.Instance?.NotifyTournamentWin();
                    return "Tournament win counted.";
                });

            // ── achievements ──────────────────────────────────────────────────
            _registry.Register("complete achievement <id>", "Force-complete one achievement by ID",
                args =>
                {
                    if (AchievementService.Instance == null)
                        return "Error: AchievementService not found.";
                    AchievementService.Instance.ForceComplete(args[0]);
                    return $"Force-completed achievement '{args[0]}'.";
                });

            _registry.Register("complete all achievements", "Force-complete all achievements",
                _ =>
                {
                    if (AchievementService.Instance == null)
                        return "Error: AchievementService not found.";
                    AchievementService.Instance.ForceCompleteAll();
                    return "All achievements force-completed.";
                });

            // ── sites (multi-grids) ──────────────────────────────────────────
            _registry.Register("site list", "List all build sites (index, id, cost, unlocked, active)",
                _ =>
                {
                    var svc = SiteService.Instance;
                    if (svc?.AllSites == null || svc.AllSites.Count == 0)
                        return "Error: SiteService not ready or SiteDatabase empty.";
                    var sb = new StringBuilder($"Sites ({svc.AllSites.Count}):\n");
                    for (int i = 0; i < svc.AllSites.Count; i++)
                    {
                        var s = svc.AllSites[i];
                        if (s == null) continue;
                        string flags = (i == svc.ActiveIndex ? "ACTIVE " : "")
                                     + (svc.IsUnlocked(i) ? "unlocked" : "locked");
                        sb.AppendLine($"  [{i}] {s.id,-18} {s.unlockCost,12}e  {flags}");
                    }
                    return sb.ToString().TrimEnd();
                });

            _registry.Register("site switch <n>", "Switch the live grid to site index n",
                args =>
                {
                    if (!int.TryParse(args[0], out int n) || n < 0)
                        return "Error: <n> must be a non-negative integer.";
                    var svc = SiteService.Instance;
                    if (svc == null) return "Error: SiteService not ready.";
                    if (svc.GetSite(n) == null) return $"Error: no site at index {n}. Try 'site list'.";
                    if (!svc.IsUnlocked(n)) return $"Error: site [{n}] is locked. Unlock it first.";
                    if (n == svc.ActiveIndex) return $"Already on site [{n}].";
                    return svc.SwitchTo(n)
                        ? $"Switched to site [{n}] '{svc.GetSite(n).id}'."
                        : $"Error: switch to [{n}] failed.";
                });

            _registry.Register("site unlock <id>", "Unlock a site by id (deducts entropy)",
                args =>
                {
                    var svc = SiteService.Instance;
                    if (svc == null) return "Error: SiteService not ready.";
                    int idx = svc.IndexOf(args[0]);
                    var site = svc.GetSite(idx);
                    if (site == null) return $"Error: unknown site '{args[0]}'. Try 'site list'.";
                    if (svc.IsUnlocked(idx)) return $"Site '{site.id}' already unlocked.";
                    if (!svc.CanUnlock(idx)) return $"Error: cannot afford '{site.id}' ({site.unlockCost}e).";
                    return svc.UnlockSite(site.id)
                        ? $"Unlocked '{site.id}' for {site.unlockCost}e."
                        : $"Error: unlock of '{site.id}' failed.";
                });

            // ── worlds (tracks) ──────────────────────────────────────────────
            _registry.Register("world list", "List all worlds (index, id, cost, prereqs, unlocked, active)",
                _ =>
                {
                    var svc = WorldService.Instance;
                    if (svc?.AllWorlds == null || svc.AllWorlds.Count == 0)
                        return "Error: WorldService not ready or WorldDatabase empty.";
                    var save = SaveManager.Instance?.Current;
                    var sb = new StringBuilder($"Worlds ({svc.AllWorlds.Count}):\n");
                    for (int i = 0; i < svc.AllWorlds.Count; i++)
                    {
                        var w = svc.AllWorlds[i];
                        if (w == null) continue;
                        string state = svc.IsUnlocked(i) ? "unlocked"
                                     : WorldService.PrereqsMet(save, w) ? "locked (prereqs met)"
                                     : $"locked (needs {string.Join(",", w.prereqUnlockIds ?? new System.Collections.Generic.List<string>())})";
                        string flags = (i == svc.ActiveIndex ? "ACTIVE " : "") + state;
                        sb.AppendLine($"  [{i}] {w.id,-16} {w.unlockCost,12}e  {flags}");
                    }
                    return sb.ToString().TrimEnd();
                });

            _registry.Register("world switch <n>", "Travel the live grid to world index n (its entry site)",
                args =>
                {
                    if (!int.TryParse(args[0], out int n) || n < 0)
                        return "Error: <n> must be a non-negative integer.";
                    var svc = WorldService.Instance;
                    if (svc == null) return "Error: WorldService not ready.";
                    if (svc.GetWorld(n) == null) return $"Error: no world at index {n}. Try 'world list'.";
                    if (!svc.IsUnlocked(n)) return $"Error: world [{n}] is locked. Unlock it first.";
                    if (n == svc.ActiveIndex) return $"Already on world [{n}].";
                    return svc.SwitchTo(n)
                        ? $"Traveled to world [{n}] '{svc.GetWorld(n).id}'."
                        : $"Error: switch to world [{n}] failed.";
                });

            _registry.Register("world unlock <id>", "Unlock a world by id (checks prereqs, deducts entropy)",
                args =>
                {
                    var svc = WorldService.Instance;
                    if (svc == null) return "Error: WorldService not ready.";
                    int idx = svc.IndexOf(args[0]);
                    var w = svc.GetWorld(idx);
                    if (w == null) return $"Error: unknown world '{args[0]}'. Try 'world list'.";
                    if (svc.IsUnlocked(idx)) return $"World '{w.id}' already unlocked.";
                    if (!WorldService.PrereqsMet(SaveManager.Instance?.Current, w))
                        return $"Error: prereqs unmet for '{w.id}' (needs {string.Join(",", w.prereqUnlockIds ?? new System.Collections.Generic.List<string>())}).";
                    if (!svc.CanUnlock(idx)) return $"Error: cannot afford '{w.id}' ({w.unlockCost}e).";
                    return svc.UnlockWorld(w.id)
                        ? $"Unlocked world '{w.id}' for {w.unlockCost}e."
                        : $"Error: unlock of '{w.id}' failed.";
                });

            // ── world delivery tasks (Chemistry gate) ────────────────────────
            _registry.Register("task status", "Show the world delivery task stage and progress",
                _ =>
                {
                    var svc = WorldTaskService.Instance;
                    if (svc?.Data == null) return "Error: WorldTaskService not ready or WorldTasks asset missing.";
                    if (svc.IsComplete) return $"All {svc.StageCount} stages done; '{svc.Data.worldId}' unlocks from them.";
                    var stage = svc.CurrentStage;
                    var save  = SaveManager.Instance?.Current;
                    var sb = new StringBuilder($"{WorldGate.DisplayName(svc.Data.worldId)} tasks, stage {svc.CompletedStages + 1}/{svc.StageCount}: {stage.displayName}\n");
                    for (int i = 0; i < stage.items.Length; i++)
                    {
                        var it = stage.items[i];
                        if (it == null) continue;
                        sb.AppendLine($"  {it.id,-12} {WorldTasks.Delivered(save, svc.Data, it.itemId),8} / {WorldTasks.Required(stage, it.itemId)}");
                    }
                    return sb.ToString().TrimEnd();
                });

            _registry.Register("task add <item> <qty>", "Credit items to the current task stage as if the Demon got them",
                args =>
                {
                    var svc = WorldTaskService.Instance;
                    if (svc?.Data == null) return "Error: WorldTaskService not ready.";
                    if (args.Length < 2 || !long.TryParse(args[1], out long qty) || qty <= 0)
                        return "Error: usage 'task add <item> <qty>'.";
                    var item = ItemDatabase.GetStatic(args[0]);
                    if (item == null) return $"Error: unknown item '{args[0]}'.";
                    int counted = svc.DevCredit(item.itemId, qty);
                    return $"Counted {counted} {item.id}. Now stage {svc.CompletedStages + (svc.IsComplete ? 0 : 1)}/{svc.StageCount}.";
                });

            _registry.Register("task stage <n>", "Set the number of finished task stages (progress on the next is cleared)",
                args =>
                {
                    var svc = WorldTaskService.Instance;
                    if (svc?.Data == null) return "Error: WorldTaskService not ready.";
                    if (!int.TryParse(args[0], out int n) || n < 0) return "Error: <n> must be a non-negative integer.";
                    svc.DevSetStage(n);
                    return $"Finished stages set to {svc.CompletedStages}/{svc.StageCount}.";
                });

            _registry.Register("task complete", "Finish every task stage (unlocks the world on the next frame)",
                _ =>
                {
                    var svc = WorldTaskService.Instance;
                    if (svc?.Data == null) return "Error: WorldTaskService not ready.";
                    svc.DevSetStage(svc.StageCount);
                    return $"All {svc.StageCount} stages finished.";
                });

            // ── tutorial ─────────────────────────────────────────────────────
            _registry.Register("skip tutorial", "Complete tutorial immediately and unlock all tutorial research",
                _ =>
                {
                    // ECS — mark tutorial finished
                    if (!_tutorialQuery.IsEmpty)
                    {
                        var entity = _tutorialQuery.GetSingletonEntity();
                        var ts     = _em.GetComponentData<TutorialStateData>(entity);
                        var flow   = TutorialFlowSO.Current;
                        ts.CurrentStepIndex = flow?.steps?.Length ?? int.MaxValue;
                        ts.IsActive         = false;
                        ts.FirstRunComplete = true;
                        _em.SetComponentData(entity, ts);
                    }

                    // Save data — persist so tutorial doesn't restart on reload
                    if (SaveManager.Instance?.Current != null)
                    {
                        SaveManager.Instance.Current.tutorial.hasCompletedFirstRun = true;
                        SaveManager.Instance.Current.tutorial.isActive             = false;
                    }

                    // Research — force-unlock every research gate the tutorial would have awarded
                    var rs = ResearchService.Instance;
                    var tutFlow = TutorialFlowSO.Current;
                    int unlocked = 0;
                    if (rs != null && tutFlow?.steps != null)
                    {
                        foreach (var step in tutFlow.steps)
                        {
                            var cond = step.advanceCondition;
                            if (cond?.type == ConditionType.ResearchUnlocked &&
                                !string.IsNullOrEmpty(cond.researchId))
                            {
                                rs.ForceUnlock(cond.researchId);
                                unlocked++;
                            }
                        }
                    }

                    return $"Tutorial skipped. {unlocked} research node(s) unlocked.";
                });

            _registry.Register("tutorial list", "List all tutorial step IDs with their indices",
                _ =>
                {
                    var flow = TutorialFlowSO.Current;
                    if (flow?.steps == null || flow.steps.Length == 0)
                        return "Error: TutorialFlowSO not loaded. Run the GameData importer.";

                    var sb = new StringBuilder($"Tutorial steps ({flow.steps.Length} total):\n");
                    for (int i = 0; i < flow.steps.Length; i++)
                        sb.AppendLine($"  [{i,2}]  {flow.steps[i].id}");
                    return sb.ToString().TrimEnd();
                });

            _registry.Register("tutorial skip <id>", "Skip to a tutorial step by ID (use 'tutorial list' to find IDs)",
                args =>
                {
                    var flow = TutorialFlowSO.Current;
                    if (flow?.steps == null || flow.steps.Length == 0)
                        return "Error: TutorialFlowSO not loaded. Run the GameData importer.";

                    // Find step index — args[0] is already lowercased by registry
                    int idx = -1;
                    string targetId = args[0];
                    for (int i = 0; i < flow.steps.Length; i++)
                    {
                        if (flow.steps[i].id.ToLowerInvariant() == targetId)
                        {
                            idx = i;
                            break;
                        }
                    }
                    if (idx < 0)
                        return $"Unknown step '{targetId}'. Type 'tutorial list' to see all IDs.";

                    string canonicalId = flow.steps[idx].id;

                    // ── ECS: set tutorial step, entropy, and net worth ────────
                    long  entropy    = TutorialStepPresets.GetEntropy(flow, idx);
                    float netWorth   = TutorialStepPresets.GetNetWorth(flow, idx);
                    long  totalSpent = TutorialStepPresets.GetTotalEntropySpent(flow, idx);
                    float totalEarned = (float)(entropy + totalSpent);

                    if (!_tutorialQuery.IsEmpty)
                    {
                        var entity = _tutorialQuery.GetSingletonEntity();
                        var ts     = _em.GetComponentData<TutorialStateData>(entity);
                        ts.CurrentStepIndex = idx;
                        ts.IsActive         = true;
                        _em.SetComponentData(entity, ts);
                    }

                    if (!_progressQuery.IsEmpty)
                    {
                        var pp = _progressQuery.GetSingleton<PlayerProgressData>();
                        pp.BaseCurrency      = entropy;
                        pp.TotalEntropySpent = totalSpent;
                        pp.TotalEntropyDiscounted = 0;
                        pp.BaseNetWorth      = System.Math.Max(0f, netWorth - totalEarned);
                        pp.NetWorth          = System.Math.Max(netWorth, totalEarned);
                        _progressQuery.SetSingleton(pp);
                    }

                    // ── Research: unlock all gates for steps 0..(idx-1) ──────
                    var rs           = ResearchService.Instance;
                    int  unlocked    = 0;
                    long researchCost = 0;
                    if (rs != null)
                    {
                        for (int i = 0; i < idx; i++)
                        {
                            var cond = flow.steps[i].advanceCondition;
                            if (cond?.type == ConditionType.ResearchUnlocked &&
                                !string.IsNullOrEmpty(cond.researchId))
                            {
                                rs.ForceUnlock(cond.researchId);
                                unlocked++;
                                foreach (var r in rs.AllResearch)
                                    if (r != null && r.id == cond.researchId)
                                        { researchCost += r.costBaseCurrency; break; }
                            }
                        }
                    }

                    // ── SaveData: persist tutorial and currency state ─────────
                    var save = SaveManager.Instance?.Current;
                    if (save != null)
                    {
                        save.tutorial.currentStepId           = canonicalId;
                        save.tutorial.isActive                 = true;
                        save.currentRun.baseCurrency           = entropy;
                        save.currentRun.totalEntropySpent      = totalSpent;
                        save.currentRun.totalEntropyDiscounted = 0;
                        save.currentRun.baseNetWorth           = System.Math.Max(0f, netWorth - totalEarned);
                    }

                    // ── Grid: apply building/conveyor preset if defined ───────
                    var buildings = TutorialStepPresets.GetBuildings(canonicalId);
                    var conveyors = TutorialStepPresets.GetConveyors(canonicalId);

                    if (buildings != null && save != null)
                    {
                        save.currentRun.grid.buildings = new List<BuildingSaveData>(buildings);
                        save.currentRun.grid.conveyors = conveyors != null
                            ? new List<ConveyorSaveData>(conveyors)
                            : new List<ConveyorSaveData>();
                        var presetFields = TutorialStepPresets.GetFields(canonicalId);
                        save.currentRun.grid.fields = presetFields != null
                            ? new List<FieldSaveData>(presetFields)
                            : new List<FieldSaveData>();
                        GridSaveService.Instance?.ClearGrid();
                        GridSaveService.Instance?.LoadGrid(forceApply: true);

                        // Set TotalEntropySpent = actual research costs + actual building costs
                        // so net worth (BaseCurrency + TotalEntropySpent) correctly reflects
                        // the full investment at this tutorial checkpoint.
                        long buildingCost  = GridSaveService.Instance?.ComputeGridBuildingCost() ?? 0;
                        long totalInvested = researchCost + buildingCost;
                        if (!_progressQuery.IsEmpty)
                        {
                            var pp = _progressQuery.GetSingleton<PlayerProgressData>();
                            pp.BaseCurrency      = entropy;
                            pp.TotalEntropySpent = totalInvested;
                            pp.TotalEntropyDiscounted = 0;
                            pp.BaseNetWorth      = 0f;
                            pp.NetWorth          = entropy + totalInvested;
                            _progressQuery.SetSingleton(pp);
                        }

                        SaveManager.Instance.SaveLocal(skipGridFlush: true);
                        return $"Skipped to '{canonicalId}' [{idx}]. Entropy: {entropy}e. " +
                               $"{unlocked} research node(s) unlocked. Grid applied.";
                    }

                    SaveManager.Instance?.SaveLocal();

                    // Before place_conveyor the player has built nothing, so there is no layout to miss.
                    string gridNote = idx >= 31
                        ? " This step has no saved layout, so the grid was left as it was: place the buildings yourself."
                        : string.Empty;

                    return $"Skipped to '{canonicalId}' [{idx}]. Entropy: {entropy}e. " +
                           $"{unlocked} research node(s) unlocked.{gridNote}";
                });

            // ── testing helpers ───────────────────────────────────────────────
            _registry.Register("reset firstrun", "Reset hasCompletedFirstRun=false so the prestige unlock notification can re-trigger",
                _ =>
                {
                    var save = SaveManager.Instance?.Current;
                    if (save == null) return "Error: SaveManager not ready.";
                    save.tutorial.hasCompletedFirstRun = false;
                    SaveManager.Instance.SaveLocal();
                    return "hasCompletedFirstRun reset to false and saved. Run 'reload', then 'tutorial skip <id>' + 'set prestige available' + prestige to re-test.";
                });

            // ── analytics / telemetry ────────────────────────────────────────
            _registry.Register("analytics status", "Show whether telemetry is collecting + the phase",
                _ =>
                {
                    var t = TelemetryService.Instance;
                    return t == null ? "Error: TelemetryService not found." : t.DevStatus();
                });

            _registry.Register("analytics log", "Show the 20 newest telemetry events with their values",
                _ => TelemetryService.Instance == null ? "Error: TelemetryService not found." : TelemetryService.Instance.DevLog(20));

            _registry.Register("analytics log <count>", "Show the newest <count> telemetry events with their values",
                args => !int.TryParse(args[0], out int count) || count < 1 ? "Error: <count> must be a positive whole number."
                    : TelemetryService.Instance == null ? "Error: TelemetryService not found."
                    : TelemetryService.Instance.DevLog(count));

            _registry.Register("analytics coverage", "Which telemetry events fired since launch, and which never did",
                _ =>
                {
                    var t = TelemetryService.Instance;
                    return t == null ? "Error: TelemetryService not found." : t.DevCoverage();
                });

            _registry.Register("analytics fire", "Fire every telemetry event with sample data, flush, and report what the backend accepted",
                _ =>
                {
                    var t = TelemetryService.Instance;
                    if (t == null) return "Error: TelemetryService not found.";

                    // DevFireAll force-starts (so this works even if analytics.enabled is off), sends one
                    // of each event, flushes, and reports real delivery counts — see TelemetryService.
                    return t.DevFireAll();
                });

            // ── save / reload ─────────────────────────────────────────────────
            _registry.Register("save", "Force local save",
                _ =>
                {
                    SaveManager.Instance?.SaveLocal();
                    return "Saved.";
                });

            _registry.Register("clear save", "Delete local save file and reload scene",
                _ =>
                {
                    GridSaveService.Instance?.ClearGrid();
                    SaveWipe.WipeFilesAndPrefs(scheduleCloudWipe: false);
                    SaveManager.Instance?.ResetToFreshSave();
                    PersistentUpgradeService.Instance?.LoadFromSave(new System.Collections.Generic.List<string>());
                    AchievementService.Instance?.ResetInMemory();
                    SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                    return "Save cleared. Reloading...";
                });

            _registry.Register("clear cloud save", "Delete cloud + local save and restart from tutorial (debug only)",
                _ =>
                {
                    var sm = SaveManager.Instance;
                    if (sm == null)
                    {
                        // SaveManager not ready yet (running before GameScene initializes).
                        // Wipe local files/prefs now and defer the cloud delete to next boot.
                        SaveWipe.WipeFilesAndPrefs(scheduleCloudWipe: true);
                        SceneLoader.GoTo("GameScene");
                        return "SaveManager not ready — local cleared, cloud wipe deferred to next GameScene load.";
                    }
                    GameLogger.Info("[DevConsole] clear cloud save — starting coroutine");
                    StartCoroutine(sm.DeleteCloudSave(success =>
                    {
                        GameLogger.Info($"[DevConsole] clear cloud save callback — success={success}  activeScene='{SceneManager.GetActiveScene().name}'");
                        if (!success)
                            AppendLog("Warning: cloud delete failed (offline?). Scheduling cloud wipe for next boot.", "log-entry--error");
                        GridSaveService.Instance?.ClearGrid();
                        // On an offline/failed cloud delete, schedule the wipe so the cloud key is
                        // removed on the next boot instead of silently leaving stale cloud data.
                        SaveWipe.WipeFilesAndPrefs(scheduleCloudWipe: !success);
                        sm.ResetToFreshSave();
                        PersistentUpgradeService.Instance?.LoadFromSave(new System.Collections.Generic.List<string>());
                        AchievementService.Instance?.ResetInMemory();
                        // Blur the input field before transitioning so UI Toolkit's keyboard-poll
                        // timer is cancelled before LoadSceneAsync runs (async path: field was
                        // re-focused by SubmitCommand after this coroutine started).
                        _inputField?.Blur();
                        GameLogger.Info("[DevConsole] clear cloud save — calling SceneLoader.GoTo");
                        SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                        GameLogger.Info("[DevConsole] clear cloud save — SceneLoader.GoTo returned");
                    }));
                    return "Deleting cloud + local save. Reloading...";
                });

            _registry.Register("wipe now", "Run the scheduled tester wipe now: new game, server progress cleared, sign-in and settings kept",
                _ =>
                {
                    var sm = SaveManager.Instance;
                    if (sm == null || !sm.CloudReconcileDone) return "Error: SaveManager not ready.";
                    _inputField?.Blur();
                    sm.StartCoroutine(sm.WipeLiveGame());
                    return $"Wiping. The old save is kept as {TesterWipe.BackupFile}.";
                });

            _registry.Register("clear all save", "Full fresh-install reset: cloud + local + settings + recipe knowledge + all PlayerPrefs",
                _ =>
                {
                    var sm = SaveManager.Instance;
                    if (sm == null)
                    {
                        // SaveManager not ready yet (running before GameScene initializes).
                        // Wipe everything local now and defer the cloud delete to next boot.
                        var wiped = SaveWipe.WipeEverything(scheduleCloudWipe: true);
                        SceneLoader.GoTo("GameScene");
                        return $"SaveManager not ready — wiped {DescribeWipe(wiped)}; cloud wipe deferred to next GameScene load.";
                    }

                    GameLogger.Info("[DevConsole] clear all save — starting coroutine");
                    StartCoroutine(sm.DeleteCloudSave(success =>
                    {
                        if (!success)
                            AppendLog("Warning: cloud delete failed (offline?). Scheduling cloud wipe for next boot.", "log-entry--error");

                        GridSaveService.Instance?.ClearGrid();
                        var wiped = SaveWipe.WipeEverything(scheduleCloudWipe: !success);

                        // Everything below survives the scene reload (persistent singletons), so it has
                        // to be reset in memory too — otherwise it writes the old run straight back out
                        // over the files we just deleted.
                        sm.ResetToFreshSave();
                        PersistentUpgradeService.Instance?.LoadFromSave(new System.Collections.Generic.List<string>());
                        AchievementService.Instance?.ResetInMemory();
                        RecipeKnowledgeService.Instance?.ResetInMemory();
                        SettingsService.Instance?.ResetToDefaults();

                        AppendLog($"Wiped {DescribeWipe(wiped)} + all PlayerPrefs" +
                                  (success ? " + cloud save." : " (cloud wipe pending)."));

                        // Blur the input field before transitioning so UI Toolkit's keyboard-poll
                        // timer is cancelled before LoadSceneAsync runs.
                        _inputField?.Blur();
                        SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                    }));
                    return "Full reset: deleting cloud + local + settings + prefs. Reloading...";
                });

            _registry.Register("reload", "Reload the active scene",
                _ =>
                {
                    SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                    return "Reloading...";
                });

            // ── crew device test (docs/agents/tasks/crew-c0-spike-results.md) ──
            // Saves, then closes the app; the next launch boots straight into the CrewSpike scene and runs the
            // automatic test (no game, no save loaded). The launch after that is the normal game.
            _registry.Register("crew test", "Save, close the app; reopen it to run the crew device test (~3 min)",
                _ =>
                {
                    SaveManager.Instance?.SaveLocal();
                    DevBootScene.Request("CrewSpike");
                    _inputField?.Blur();
                    StartCoroutine(QuitForDevBoot());
                    return "Saved. Closing the app: reopen it to start the crew device test.";
                });

            // Engineering sandbox (Assets/Scenes/Dev/EngineeringSandbox.unity): the crew economy on its own, no save.
            _registry.Register("engineering", "Save, close the app; reopen it to play the Engineering crew sandbox",
                _ =>
                {
                    SaveManager.Instance?.SaveLocal();
                    DevBootScene.Request("EngineeringSandbox");
                    _inputField?.Blur();
                    StartCoroutine(QuitForDevBoot());
                    return "Saved. Closing the app: reopen it to play the Engineering sandbox ('crew test cancel' undoes).";
                });

            _registry.Register("crew test cancel", "Cancel a pending 'crew test' boot",
                _ =>
                {
                    DevBootScene.Cancel();
                    return "Next launch is the normal game.";
                });

            // ── snapshots (named dev save-states) ─────────────────────────────
            // Capture the entire current game state (grid, currency, inventory, tutorial,
            // prestige, ...) to a named file, then jump back to it later. Snapshots live in
            // Application.persistentDataPath/snapshots and are separate from the real save.json.
            _registry.Register("snapshot save <name>", "Capture current state to snapshots/<name>.json",
                args => SnapshotSave(args[0]));

            _registry.Register("snapshot load <name>", "Restore a saved snapshot and reload the scene",
                args =>
                {
                    var data = SnapshotRead(args[0], out string err);
                    if (data == null) return err;
                    if (SaveManager.Instance == null) return "Error: SaveManager not ready.";

                    SaveManager.Instance.DevReplaceCurrent(data);
                    GridSaveService.Instance?.ClearGrid();
                    // Blur before the transition so UI Toolkit's keyboard-poll timer is cancelled
                    // before LoadSceneAsync (same Vulkan swapchain race guarded in 'clear cloud save').
                    _inputField?.Blur();
                    SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                    return $"Loading snapshot '{args[0]}'...";
                });

            _registry.Register("snapshot list", "List all saved snapshots",
                _ => SnapshotList());

            _registry.Register("parity", "Log live vs idle-snapshot production for this world since you arrived ([Parity] lines)",
                _ => IdleParityProbe.Instance != null ? IdleParityProbe.Instance.Log(force: true) : "Parity probe not running.");

            // ── research blocks (game phases): start any phase as a first-time arrival ───────
            _registry.Register("block list", "List research blocks (game phases) and what 'block load' gives you",
                _ => BlockList());

            _registry.Register("block load <id>", "Start a research block as a first arrival (id, name or number); uses a captured save point if one exists. 'visit return' comes back",
                args => BlockLoad(args[0], preferCapture: true));

            _registry.Register("block fresh <id>", "Start a research block from its data definition, ignoring any captured save point. 'visit return' comes back",
                args => BlockLoad(args[0], preferCapture: false));

            _registry.Register("block capture <id>", "Save the current game as the save point for a research block",
                args =>
                {
                    var block = BlockStartPresets.Find(Resources.Load<ResearchDatabaseSO>("ResearchDatabase"), args[0]);
                    if (block == null) return $"Unknown block '{args[0]}'. Type 'block list'.";
                    return SnapshotSave(BlockStartPresets.CapturePrefix + block.id) +
                           $" 'block load {block.id}' now restores it; 'block fresh {block.id}' still builds from data.";
                });

            // ── prestige snapshots: start run N+1 of the pacing model (scripts/prestige_plan.py) ──
            _registry.Register("prestige snapshot list", "List the pacing model's prestige snapshots (prestige currency, next target, expected hours)",
                _ => PrestigeSnapshotPresets.List());

            _registry.Register("prestige snapshot status", "Time since the last 'prestige snapshot' against the model's expected run length",
                _ => PrestigeSnapshotStatus());

            // Owner 2026-12-05: the plain form buys the plan's levels (the Prestige Test Plan's list), so a test run
            // starts straight away; 'shop' leaves the prestige currency unspent to buy by hand.
            _registry.Register("prestige snapshot <n> shop", "Like 'prestige snapshot <n>', but holding the model's prestige currency unspent (buy upgrades yourself)",
                args => PrestigeSnapshotLoad(args[0], buyPlan: false));

            _registry.Register("prestige snapshot <n> plan", "Same as 'prestige snapshot <n>' (kept for old notes)",
                args => PrestigeSnapshotLoad(args[0], buyPlan: true));

            _registry.Register("prestige snapshot <n>", "Start as if you just did your Nth prestige, with the model's upgrade levels for that run bought from its prestige currency. 'visit return' comes back",
                args => PrestigeSnapshotLoad(args[0], buyPlan: true));

            _registry.Register("snapshot delete <name>", "Delete a saved snapshot",
                args => SnapshotDelete(args[0]));

            // ── visit: try something out, then come back to exactly where you were ──
            // The first 'visit' saves the current game as the return point (snapshots/visit_return.json);
            // further visits keep that original point until 'visit return' restores it. Specific forms are
            // registered before 'visit <name>' because the first matching pattern wins.
            _registry.Register("visit return", "Go back to the game as it was before the first 'visit'",
                _ => VisitReturn());

            _registry.Register("visit status", "Show whether a 'visit' return point is waiting",
                _ => File.Exists(Path.Combine(SnapshotDir, VisitReturnName + ".json"))
                    ? $"Visiting. 'visit return' restores the game saved at " +
                      $"{File.GetLastWriteTime(Path.Combine(SnapshotDir, VisitReturnName + ".json")):g}."
                    : "Not visiting. 'visit <snapshot>' or 'visit world <id>' saves a return point first.");

            _registry.Register("tutorial fresh", "Save a return point, then play from a first install: a brand-new save (same account), main tutorial from step 0; 'visit return' comes back",
                _ => FreshInstallVisit());

            RegisterSeasonCommands();

            _registry.Register("tutorial worlds", "List every world's tutorial and the two ways to jump to it",
                _ => TutorialWorlds());

            _registry.Register("tutorial restart <world>", "Save a return point, then start a world's tutorial over on a fresh map (physics = a fresh run); 'visit return' comes back",
                args => VisitWorld(args[0]));

            _registry.Register("visit world <id>", "Save a return point, then enter a world fresh: unlocked, its buildings cleared, its tutorial from the start",
                args => VisitWorld(args[0]));

            _registry.Register("visit <name>", "Save a return point, then load any snapshot (see 'snapshot list'); 'visit return' comes back",
                args =>
                {
                    if (args[0] == VisitReturnName) return "Use 'visit return' to go back.";
                    var data = SnapshotRead(args[0], out string err);
                    if (data == null) return err;
                    string saved = SaveVisitReturnPoint();
                    if (saved.StartsWith("Error")) return saved;
                    SaveManager.Instance.DevReplaceCurrent(data);
                    GridSaveService.Instance?.ClearGrid();
                    _inputField?.Blur();
                    SceneLoader.GoTo(SceneManager.GetActiveScene().name);
                    return $"{saved} Visiting snapshot '{args[0]}'. 'visit return' brings you back.";
                });

            // ── simulated spending and absence (AI playtest benchmarks) ──────
            _registry.Register("iap grant <tier>", "Simulate buying crystal pack 1-4 ($0.99 / $4.99 / $9.99 / $19.99)",
                args => IapGrant(args[0]));

            _registry.Register("away <seconds>", "Simulate closing the app for <seconds> (offline earnings, timers)",
                args =>
                {
                    if (!double.TryParse(args[0], out double seconds) || seconds <= 0)
                        return "Error: <seconds> must be a positive number.";
                    if (SaveManager.Instance == null || ECSLoadBridge.Instance == null || !ECSLoadBridge.Instance.IsLoaded)
                        return "Error: game not loaded yet.";
                    SaveManager.Instance.DevSimulateAway(seconds);
                    Playtest.PlaytestBenchmark.Active?.AddAway(seconds);
                    return $"Away for {Playtest.PlaytestBenchmark.FormatDuration(seconds)}.";
                });

            // ── game speed: the whole game (crafting, belts, research timers, cooldowns) x times faster ──
            _registry.Register("time off", "Back to normal speed (1x)",
                _ => { DevTimeScale.Off(); return "Game speed 1x."; });

            _registry.Register("time status", "Requested and measured game speed",
                _ => DevTimeScale.Instance == null
                    ? "Game speed 1x (normal). 'time <x>' speeds it up."
                    : $"Game speed {DevTimeScale.Requested:0.##}x requested, {DevTimeScale.Measured:0.##}x measured " +
                      "(game seconds per real second, last 2 s; lower means the frame rate can't keep up).");

            _registry.Register("time button on", "Show a clock button that switches between 20x and normal speed",
                _ => { _timeButton.SetShown(true); return "Time button shown. Tap it for 20x, again for 1x."; });

            _registry.Register("time button off", "Hide the clock button (the game speed stays as it is)",
                _ => { _timeButton.SetShown(false); return "Time button hidden."; });

            _registry.Register("time <x>", $"Run the game x times faster ({DevTimeScale.MinScale}-{DevTimeScale.MaxScale}); timers and crafting keep pace. 'away <s>' skips idle time",
                args =>
                {
                    if (!float.TryParse(args[0].TrimEnd('x'), System.Globalization.NumberStyles.Float,
                                        System.Globalization.CultureInfo.InvariantCulture, out float x) || x <= 0)
                        return "Error: <x> must be a positive number, e.g. 'time 20'.";
                    float set = DevTimeScale.Set(x);
                    if (SaveManager.Instance?.Current != null) SaveManager.Instance.Current.devConsoleUsed = true;
                    string clamped = Mathf.Approximately(set, x) ? "" : $" (clamped from {x:0.##})";
                    return Mathf.Approximately(set, 1f) ? "Game speed 1x." :
                        $"Game speed {set:0.##}x{clamped}. 1 real minute = {set:0.##} game minutes. " +
                        "'time status' shows the measured speed; 'time off' restores 1x.";
                });
        }

        // Grants a crystal pack through the same award path as a completed store purchase, so
        // crystalsPurchased stays a true audit of (simulated) spending.
        private static string IapGrant(string tierArg)
        {
            var tiers = PremiumShopCalculator.CrystalPackTiers;
            if (!int.TryParse(tierArg, out int tier) || tier < 1 || tier > tiers.Length)
                return $"Error: <tier> must be 1-{tiers.Length}.";
            var shop = PremiumShopService.Instance;
            if (shop == null) return "Error: PremiumShopService not ready.";

            var pack = tiers[tier - 1];
            shop.AwardCrystals(pack.CrystalAmount, "dev_console");
            double dollars = double.Parse(pack.DisplayPrice.TrimStart('$'), System.Globalization.CultureInfo.InvariantCulture);
            Playtest.PlaytestBenchmark.Active?.AddPurchase(dollars, pack.CrystalAmount, pack.Name);
            return $"Granted {pack.Name}: +{pack.CrystalAmount} crystals ({pack.DisplayPrice}).";
        }

        // ── Visit helpers ─────────────────────────────────────────────────────

        private const string VisitReturnName = "visit_return";

        /// <summary>
        /// Saves the current game as the return point, unless one is already waiting: chained visits all
        /// come back to the game as it was before the first one.
        /// </summary>
        private static string SaveVisitReturnPoint()
        {
            if (SceneLoader.IsTransitioning || !(ECSLoadBridge.Instance?.SaveApplied ?? false))
                return "Error: the game is still loading. Try again once it has finished.";
            if (File.Exists(Path.Combine(SnapshotDir, VisitReturnName + ".json")))
                return "Return point kept from your first visit.";
            string r = SnapshotSave(VisitReturnName);
            return r.StartsWith("Error") ? r : "Return point saved.";
        }

        private string VisitReturn()
        {
            if (SceneLoader.IsTransitioning) return "The game is still loading. Try again once it has finished.";
            var data = SnapshotRead(VisitReturnName, out _);
            if (data == null) return "Nothing to return to: no 'visit' is in progress.";
            if (SaveManager.Instance == null) return "Error: SaveManager not ready.";

            SaveManager.Instance.DevReplaceCurrent(data);
            File.Delete(Path.Combine(SnapshotDir, VisitReturnName + ".json"));
            GridSaveService.Instance?.ClearGrid();
            _inputField?.Blur();
            SceneLoader.GoTo(SceneManager.GetActiveScene().name);
            return "Returning to the game as it was before your visit...";
        }

        // ── Seasons (#642) ───────────────────────────────────────────────────

        private void RegisterSeasonCommands()
        {
            _registry.Register("season", "Season status: on/off, which season, day and week, points, tier, claimable tiers",
                _ => SeasonStatus());
            _registry.Register("season on", "Turn seasons on for this session (as if season.enabled were on); 'season off' goes back to the flag",
                _ => { FeatureFlags.SeasonEnabledOverride = true; SeasonService.Instance?.Reload(); return "Seasons on for this session.\n" + SeasonStatus(); });
            _registry.Register("season off", "Seasons follow the season.enabled flag again",
                _ => { FeatureFlags.SeasonEnabledOverride = null; SeasonService.Instance?.Reload(); return "Seasons follow the flag again.\n" + SeasonStatus(); });
            _registry.Register("season start", "Start the season today (day 1), keeping its progress",
                _ => SeasonStart(0));
            _registry.Register("season day <n>", "Move to day n of the season (1-14): the season starts n-1 days ago",
                args => int.TryParse(args[0], out int day) && day >= 1 ? SeasonStart(day - 1) : "Error: a day number from 1, e.g. season day 8");
            _registry.Register("season points <n>", "Add n points to the track (negative takes them away)",
                args =>
                {
                    if (!int.TryParse(args[0], out int pts)) return "Error: a whole number, e.g. season points 300";
                    var svc = SeasonService.Instance;
                    if (svc?.Definition == null) return "No season definition (see the log).";
                    svc.DevAddPoints(pts);
                    return SeasonStatus();
                });
            _registry.Register("season reset", "Forget this season's points, tasks and claims (the start day stays)",
                _ => { SeasonService.Instance?.DevReset(clearStart: false); return SeasonStatus(); });
            _registry.Register("season reset all", "Forget this season's progress and the dev start day (back to the definition's dates)",
                _ => { SeasonService.Instance?.DevReset(clearStart: true); return SeasonStatus(); });
            _registry.Register("season reload", "Read the season definition again (Remote Config season.def, else Resources/Seasons)",
                _ => { SeasonService.Instance?.Reload(); return SeasonStatus(); });
            _registry.Register("season sync", "Send the finished stages to the season server now and take its points (the result shows in the log and the next status)",
                _ => { var svc = SeasonService.Instance; if (svc == null) return "No season service."; var sync = svc.SyncAsync(); return "Syncing with the season server; run `season` in a moment."; });
        }

        private static string SeasonStart(int daysAgo)
        {
            var svc = SeasonService.Instance;
            if (svc?.Definition == null) return "No season definition (see the log).";
            svc.DevStart(daysAgo);
            return SeasonStatus();
        }

        private static string SeasonStatus()
        {
            var svc = SeasonService.Instance;
            if (svc == null) return "SeasonService is not running.";
            var def = svc.Definition;
            var sb = new StringBuilder();
            sb.AppendLine($"Seasons: {(FeatureFlags.SeasonEnabled ? "ON" : "off")} (flag season.enabled{(FeatureFlags.SeasonEnabledOverride.HasValue ? ", dev override" : "")})");
            if (def == null) { sb.Append("No valid season definition (see the log)."); return sb.ToString(); }
            svc.Prepare();
            var st = svc.State;
            sb.AppendLine($"Season: {def.id} \"{def.name}\" from {svc.DefinitionSource}");
            if (svc.TryStart(out var start))
                sb.AppendLine($"Starts {SeasonRules.DayKey(start)}{(string.IsNullOrEmpty(st?.devStartUtc) ? "" : " (dev start)")}, {def.days} days; live: {svc.IsLive}; day {svc.Day}, week {svc.Week}, {SeasonPanelView.Countdown(svc.TimeLeft)} left");
            if (st != null)
            {
                int reached = SeasonRules.TierReached(def, st.points);
                sb.AppendLine($"Points: {st.points} (tier {reached}/{SeasonRules.TierCount(def)}); claimed: {st.claimed.Count}; claimable: {SeasonRules.ClaimableCount(def, st)}; idle snapshots deliver {SeasonService.ItemRate(SaveManager.Instance?.Current):0.##} items/s at 100% (other worlds count it in full while you play, idle at the idle rate)");
                var svcS = SeasonService.Instance;
                sb.AppendLine(svcS != null && svcS.ServerMode
                    ? $"Server: keeps points and claims; band {st.band}; {st.pendingReports.Count} stage(s) waiting to send; seeded {st.serverSeeded}; last error \"{svcS.LastServerError}\""
                    : "Server: off for a dev-console start (points and claims stay on this device)");
                var today = new List<string>();
                foreach (var t in svc.TodaysDailies) today.Add($"{t.id} {SeasonRules.Get(st.progress, SeasonRules.DailyPrefix + t.id)}/{SeasonServerRules.StagesFor(t, st.band)[0]}");
                sb.Append("Today: " + string.Join(", ", today));
            }
            return sb.ToString();
        }

        /// <summary>
        /// 'visit world &lt;id&gt;': saves a return point, then sets the game up to try a world as a first
        /// arrival: the world (and its sites) unlocked, travelled to, its buildings and channels removed
        /// (fields stay), and its own tutorial reset to the start. Reloads the scene so everything
        /// (tutorial overlay included) starts clean. Accepts a world id, its short name or its index.
        /// </summary>
        private string FreshInstallVisit()
        {
            var sm = SaveManager.Instance;
            if (sm?.Current == null) return "Error: SaveManager not ready.";
            string saved = SaveVisitReturnPoint();
            if (saved.StartsWith("Error")) return saved;

            long startEntropy = GameBootstrap.Instance?.gameConfig != null ? GameBootstrap.Instance.gameConfig.startingEntropy : 0;
            sm.DevReplaceCurrent(WorldVisit.FreshInstall(sm.Current.playerId, startEntropy));
            SaveManager.ClearLiveRunState();
            GridSaveService.Instance?.ClearGrid();
            _inputField?.Blur();
            SceneLoader.GoTo(SceneManager.GetActiveScene().name);
            return $"{saved} Starting as a first install (main tutorial from step 0). 'visit return' brings you back.";
        }

        private string VisitWorld(string key)
        {
            var svc = WorldService.Instance;
            var sm  = SaveManager.Instance;
            if (svc == null || sm?.Current == null) return "Error: WorldService or SaveManager not ready.";

            int idx = svc.IndexOf(key);
            if (idx < 0) idx = svc.IndexOf("world_" + key);
            if (idx < 0 && int.TryParse(key, out int n) && svc.GetWorld(n) != null) idx = n;
            var world = svc.GetWorld(idx);
            if (world == null) return $"Error: unknown world '{key}'. Try 'world list'.";

            string saved = SaveVisitReturnPoint();
            if (saved.StartsWith("Error")) return saved;

            // Build the visit on a copy of the save and reload once, like 'snapshot load'. No live world
            // switch first: switching and then reloading straight away is what froze on the loading screen.
            var sites    = Resources.Load<SiteDatabaseSO>("SiteDatabase")?.allSites;
            var siteIds  = new List<string>();
            if (sites != null) foreach (var site in sites) siteIds.Add(site != null ? site.id : null);
            var research = Resources.Load<ResearchDatabaseSO>("ResearchDatabase")?.allResearch;
            var fieldWorlds = new Dictionary<string, string>();
            if (sites != null)
                foreach (var site in sites)
                    if (site?.fieldOverrides != null)
                        foreach (var ov in site.fieldOverrides)
                            if (ov.field != null) fieldWorlds[ov.field.id] = ov.field.world;

            var data = WorldVisit.Clone(sm.Current);
            long startEntropy = GameBootstrap.Instance?.gameConfig != null ? GameBootstrap.Instance.gameConfig.startingEntropy : 0;
            WorldVisit.PrepareFreshArrival(data, world, idx, siteIds,
                rid => research == null ? null : System.Array.Find(research, r => r != null && r.id == rid)?.requiredWorld,
                fid => fieldWorlds.TryGetValue(fid, out var w) ? w : null,
                startEntropy);

            sm.DevReplaceCurrent(data);
            SaveManager.ClearLiveRunState();
            _inputField?.Blur();
            SceneLoader.GoTo(SceneManager.GetActiveScene().name);
            string what = idx == 0 ? "a fresh run with the main tutorial"
                        : world.tutorialFlow != null ? "its tutorial from the start" : "no tutorial of its own";
            return $"{saved} Entering '{world.id}' fresh ({what}). 'visit return' brings you back.";
        }

        // ── Snapshot helpers ──────────────────────────────────────────────────

        private static string SnapshotDir =>
            Path.Combine(Application.persistentDataPath, "snapshots");

        // Snapshot names arrive as a single token (the registry splits on spaces) and are
        // lowercased by the registry. Restrict to a safe filename charset so a name can never
        // escape the snapshots folder via path separators or "..".
        private static bool IsValidSnapshotName(string name) =>
            !string.IsNullOrEmpty(name) &&
            System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-z0-9_-]+$");

        private static string SnapshotSave(string name)
        {
            if (!IsValidSnapshotName(name))
                return "Error: name must be letters, digits, '-' or '_' (single word, no spaces).";

            var sm = SaveManager.Instance;
            if (sm?.Current == null) return "Error: SaveManager not ready.";

            sm.SaveLocal();   // flush live ECS + grid into Current before capturing
            Directory.CreateDirectory(SnapshotDir);
            string path = Path.Combine(SnapshotDir, name + ".json");
            File.WriteAllText(path, JsonUtility.ToJson(sm.Current, prettyPrint: true));

            int buildings = sm.Current.currentRun?.ActiveGrid?.buildings?.Count ?? 0;
            string step   = sm.Current.tutorial?.currentStepId;
            return $"Snapshot '{name}' saved — {buildings} building(s), " +
                   $"{sm.Current.currentRun?.baseCurrency ?? 0}e, tutorial '{step}'.";
        }

        private static string BlockList()
        {
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            if (db?.blocks == null || db.blocks.Length == 0)
                return "Error: no research blocks. Run MobileIdleBuilder > Import Game Data.";
            var worldDb = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            var sb = new StringBuilder("Research blocks (load with 'block load <n|id>'):\n");
            int n = 1;
            foreach (var b in System.Linq.Enumerable.OrderBy(db.blocks, b => b.order))
            {
                int research = 0;
                foreach (var r in db.allResearch) if (r != null && r.block == b.id) research++;
                bool captured = File.Exists(Path.Combine(SnapshotDir, BlockStartPresets.CapturePrefix + b.id + ".json"));
                var plan = BlockStartPresets.PlanSnapshot(db, b);
                int ups = plan?.PlanLevels.Length ?? b.startPermanentUpgrades?.Length ?? 0;
                int prestiges = plan?.PrestigesDone ?? b.startPrestigeCount;
                sb.AppendLine($"  [{n++}] {b.id,-20} {b.displayName,-20} {b.targetHours,5:0.#}h  {research,2} research  " +
                              $"start: {prestiges} prestiges, {ups} upgrades, {b.startEntropy:N0}e" +
                              $"  in {BlockStartPresets.BlockWorld(db, b, worldDb)?.displayName ?? "Physics"}" +
                              (captured ? "  [captured save point]" : ""));
            }
            sb.AppendLine("A block in another world opens that world and starts you on its entry site; 'visit world <id>' enters a world at its tutorial.");
            return sb.ToString().TrimEnd();
        }

        private string BlockLoad(string key, bool preferCapture)
        {
            var db = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            var block = BlockStartPresets.Find(db, key);
            if (block == null) return $"Unknown block '{key}'. Type 'block list'.";
            var sm = SaveManager.Instance;
            if (sm?.Current == null) return "Error: SaveManager not ready.";
            // A second scene transition stacked on one in progress leaves the loading screen stuck over the game.
            if (SceneLoader.IsTransitioning || !(ECSLoadBridge.Instance?.SaveApplied ?? false))
                return "The game is still loading. Try again once it has finished.";

            SaveData data = null;
            string source = "data definition";
            if (preferCapture && File.Exists(Path.Combine(SnapshotDir, BlockStartPresets.CapturePrefix + block.id + ".json")))
            {
                data = SnapshotRead(BlockStartPresets.CapturePrefix + block.id, out string err);
                if (data == null) return err;
                source = "captured save point";
            }
            data ??= BlockStartPresets.Build(sm.Current, db, Resources.Load<WorldDatabaseSO>("WorldDatabase"), block);
            if (data == null) return "Error: could not build the block's save.";

            // Like 'visit': keep the game as it was so 'visit return' brings it back (the first return point
            // is kept across chained visits and block loads).
            string returnPoint = SaveVisitReturnPoint();
            if (returnPoint.StartsWith("Error")) return returnPoint;

            // The Recipes panel lists only recipes the player has learned; research learns them.
            var knowledge = RecipeKnowledgeService.Instance;
            var recipes   = RecipeDatabase.Instance?.Recipes;
            if (knowledge != null && recipes != null)
                foreach (var rid in data.unlockedResearch)
                    foreach (var recipeId in ResearchService.RecipesGatedBy(recipes, rid))
                        knowledge.MarkKnown(recipeId);

            sm.DevReplaceCurrent(data);
            GridSaveService.Instance?.ClearGrid();
            _inputField?.Blur();
            SceneLoader.GoTo(SceneManager.GetActiveScene().name);
            return $"Starting '{block.displayName}' from its {source}: {data.unlockedResearch.Count} research done, " +
                   $"{data.prestigeCount} prestiges, {data.permanentUpgrades.Count} permanent upgrades, " +
                   $"{data.currentRun.baseCurrency:N0}e. {returnPoint} Type 'visit return' to come back. Reloading...";
        }

        private const string SnapshotRunPref   = "dev.prestige_snapshot.n";
        private const string SnapshotStartPref = "dev.prestige_snapshot.start_ticks";

        /// <summary>'prestige snapshot &lt;n&gt; [plan]': the start of run N+1 of the pacing model.</summary>
        private string PrestigeSnapshotLoad(string key, bool buyPlan)
        {
            int count = PrestigeSnapshotData.Snapshots.Length;
            if (!int.TryParse(key, out int n) || PrestigeSnapshotPresets.Find(n) == null)
                return $"Error: <n> must be 0-{count - 1} (prestiges done). Type 'prestige snapshot list'.";
            var snap = PrestigeSnapshotPresets.Find(n);
            var sm = SaveManager.Instance;
            if (sm?.Current == null) return "Error: SaveManager not ready.";
            // A second scene transition stacked on one in progress leaves the loading screen stuck over the game.
            if (SceneLoader.IsTransitioning || !(ECSLoadBridge.Instance?.SaveApplied ?? false))
                return "The game is still loading. Try again once it has finished.";

            long startEntropy = GameBootstrap.Instance?.gameConfig != null ? GameBootstrap.Instance.gameConfig.startingEntropy : 0;
            var data = PrestigeSnapshotPresets.Build(sm.Current, snap, Resources.Load<ResearchDatabaseSO>("ResearchDatabase"),
                                                     Resources.Load<WorldDatabaseSO>("WorldDatabase"), startEntropy, buyPlan);
            if (data == null) return "Error: could not build the snapshot's save.";

            string returnPoint = SaveVisitReturnPoint();
            if (returnPoint.StartsWith("Error")) return returnPoint;

            // Recipe knowledge survives prestige: everything the earlier runs researched is known.
            var knowledge = RecipeKnowledgeService.Instance;
            var recipes   = RecipeDatabase.Instance?.Recipes;
            if (knowledge != null && recipes != null)
                foreach (var rid in snap.ResearchedEver)
                    foreach (var recipeId in ResearchService.RecipesGatedBy(recipes, rid))
                        knowledge.MarkKnown(recipeId);

            PlayerPrefs.SetInt(SnapshotRunPref, n);
            PlayerPrefs.SetString(SnapshotStartPref, GameClock.UtcNow.Ticks.ToString());
            PlayerPrefs.Save();

            sm.DevReplaceCurrent(data);
            SaveManager.ClearLiveRunState();
            _inputField?.Blur();
            SceneLoader.GoTo(SceneManager.GetActiveScene().name);

            long held = data.prestigeCurrency - data.prestigeCurrencySpent;
            string bought = buyPlan
                ? $"Bought the plan's levels ({PrestigeSnapshotPresets.DescribeLevels(snap.PlanLevels)}), {held:N0} ✦ left."
                : $"{held:N0} ✦ to spend; the plan buys {PrestigeSnapshotPresets.DescribeLevels(snap.PlanLevels)} " +
                  $"('prestige snapshot {n}' buys them for you).";
            string worldsOpen = snap.Worlds.Length == 0 ? "Physics only"
                : "open: " + string.Join(", ", System.Linq.Enumerable.Select(snap.Worlds, PrestigeSnapshotPresets.Short));
            return $"Prestige {n}: {bought} Model for run {n + 1}: prestige after '{snap.NextTarget}', " +
                   $"~{snap.ExpectedActiveHours:0.0} active h, ~{snap.ExpectedDays:0.0} days with ads, +{snap.ExpectedEarned} ✦. " +
                   $"Worlds {worldsOpen}. {returnPoint} 'prestige snapshot status' compares your time; 'visit return' comes back. Reloading...";
        }

        /// <summary>'prestige snapshot status': game time since the last snapshot load against the model.</summary>
        private static string PrestigeSnapshotStatus()
        {
            if (!PlayerPrefs.HasKey(SnapshotRunPref) ||
                !long.TryParse(PlayerPrefs.GetString(SnapshotStartPref, ""), out long ticks))
                return "No prestige snapshot loaded on this device. 'prestige snapshot <n>' starts one.";
            int n = PlayerPrefs.GetInt(SnapshotRunPref);
            var snap = PrestigeSnapshotPresets.Find(n);
            if (snap == null) return $"Snapshot {n} is no longer in the model (data regenerated). Load one again.";
            double hours = (GameClock.UtcNow - new System.DateTime(ticks, System.DateTimeKind.Utc)).TotalHours;
            int prestiges = SaveManager.Instance?.Current?.prestigeCount ?? -1;
            string done = prestiges > n ? $" You prestiged (now {prestiges}), so run {n + 1} is over." : $" Run {n + 1} is still going.";
            return $"Snapshot {n}: {hours:0.00} game hours since it loaded (time speed and 'away' included). " +
                   $"Model: ~{snap.ExpectedActiveHours:0.0} active h (~{snap.ExpectedDays:0.0} days with ads) to prestige after " +
                   $"'{snap.NextTarget}'.{done}";
        }

        /// <summary>'tutorial worlds': each world's tutorial and the two ways in.</summary>
        private static string TutorialWorlds()
        {
            var worlds = Resources.Load<WorldDatabaseSO>("WorldDatabase");
            var db     = Resources.Load<ResearchDatabaseSO>("ResearchDatabase");
            if (worlds?.allWorlds == null) return "Error: no world database.";
            var sb = new StringBuilder("World tutorials:\n");
            for (int i = 0; i < worlds.allWorlds.Length; i++)
            {
                var w = worlds.allWorlds[i];
                if (w == null) continue;
                string name = PrestigeSnapshotPresets.Short(w.id);
                string first = null;
                if (i == 0) first = "1";
                else if (db?.blocks != null)
                    foreach (var b in System.Linq.Enumerable.OrderBy(db.blocks, b => b.order))
                        if (BlockStartPresets.BlockWorld(db, b, worlds) == w) { first = b.id; break; }
                string tut = i == 0 ? "main tutorial" : w.tutorialFlow != null ? "own tutorial" : "no tutorial";
                sb.AppendLine($"  [{i}] {w.displayName,-12} {tut,-14} 'tutorial restart {name}' (keep your game, fresh map)" +
                              (first != null ? $"  or  'block load {first}' (a typical first arrival)" : ""));
            }
            sb.Append("Both save a return point first; 'visit return' brings your game back.");
            return sb.ToString();
        }

        private static SaveData SnapshotRead(string name, out string error)
        {
            error = null;
            if (!IsValidSnapshotName(name)) { error = "Error: invalid snapshot name."; return null; }

            string path = Path.Combine(SnapshotDir, name + ".json");
            if (!File.Exists(path)) { error = $"Error: no snapshot '{name}'. Try 'snapshot list'."; return null; }

            try
            {
                var data = JsonUtility.FromJson<SaveData>(File.ReadAllText(path));
                if (data == null) { error = $"Error: snapshot '{name}' is empty or corrupt."; return null; }
                return data;
            }
            catch (System.Exception e)
            {
                error = $"Error: failed to read snapshot '{name}': {e.Message}";
                return null;
            }
        }

        private static string SnapshotList()
        {
            if (!Directory.Exists(SnapshotDir)) return "No snapshots saved yet. Use 'snapshot save <name>'.";
            var files = Directory.GetFiles(SnapshotDir, "*.json");
            if (files.Length == 0) return "No snapshots saved yet. Use 'snapshot save <name>'.";

            var sb = new StringBuilder($"Snapshots ({files.Length}):\n");
            foreach (var f in files)
                sb.AppendLine($"  {Path.GetFileNameWithoutExtension(f)}");
            return sb.ToString().TrimEnd();
        }

        private static string SnapshotDelete(string name)
        {
            if (!IsValidSnapshotName(name)) return "Error: invalid snapshot name.";
            string path = Path.Combine(SnapshotDir, name + ".json");
            if (!File.Exists(path)) return $"Error: no snapshot '{name}'.";
            File.Delete(path);
            return $"Snapshot '{name}' deleted.";
        }

        // ── Building spawn helpers ────────────────────────────────────────────

        /// <summary>Names the files a wipe actually removed, so the console says what it did.</summary>
        private static string DescribeWipe(List<string> deleted) =>
            deleted == null || deleted.Count == 0
                ? "no local files (none were present)"
                : string.Join(", ", deleted);

        private static string ListBuildings()
        {
            var pc = FindAnyObjectByType<BuildingPlacementController>();
            if (pc?.availableBuildings == null || pc.availableBuildings.Length == 0)
                return "Error: BuildingPlacementController.availableBuildings is empty (BuildingDatabase missing — run MobileIdleBuilder > Import Game Data).";

            var sb = new StringBuilder($"Buildings ({pc.availableBuildings.Length}):\n");
            foreach (var entry in pc.availableBuildings)
            {
                var b = entry.building;
                if (b == null) continue;
                sb.AppendLine($"  {b.name,-24} #{b.buildingId,-2} {b.footprint.x}x{b.footprint.y}  {b.structureKind}");
            }
            return sb.ToString().TrimEnd();
        }

        // Spawns a building by string name (asset id, e.g. "atomic_assembler") or numeric buildingId,
        // via the real BuildingPlacer so it gets the same components/visuals as a player placement.
        // Auto-picks the first free cell when (cx, cy) are omitted.
        private static string SpawnBuilding(string id, int? cx, int? cy)
        {
            var pc = FindAnyObjectByType<BuildingPlacementController>();
            if (pc?.availableBuildings == null) return "Error: BuildingPlacementController not in scene.";
            var placer = FindAnyObjectByType<BuildingPlacer>();
            if (placer == null) return "Error: BuildingPlacer not in scene.";
            var grid = FindAnyObjectByType<GridRenderer>();
            if (grid == null) return "Error: GridRenderer not in scene.";

            bool numeric = int.TryParse(id, out int numId);
            BuildingPlacementController.BuildingEntry entry = default;
            bool found = false;
            foreach (var e in pc.availableBuildings)
            {
                var b = e.building;
                if (b == null) continue;
                if ((numeric && b.buildingId == numId) ||
                    string.Equals(b.name, id, System.StringComparison.OrdinalIgnoreCase))
                { entry = e; found = true; break; }
            }
            if (!found) return $"Error: building '{id}' not found. Try 'list buildings'.";

            var bso = entry.building;
            int fw = Mathf.Max(1, bso.footprint.x);
            int fh = Mathf.Max(1, bso.footprint.y);

            int x, y;
            if (cx.HasValue && cy.HasValue) { x = cx.Value; y = cy.Value; }
            else if (!FindFreeCell(grid, fw, fh, out x, out y))
                return $"Error: no free {fw}x{fh} cell on the grid.";

            // Field collectors need an output direction + get CollectorData; everything else passes null.
            int? outDir = bso.placementRule == PlacementRule.MustBeOnField
                ? (int)OutputDirection.South
                : (int?)null;

            if (!placer.PlaceBuilding(x, y, bso, entry.defaultRecipe, outDir))
                return $"Error: placement failed at ({x},{y}) — occupied or out of bounds.";

            FindAnyObjectByType<BuildingVisualizer>()?.Refresh();
            return $"Spawned '{bso.name}' (#{bso.buildingId}) at ({x},{y}). Structure={bso.structureKind}.";
        }

        private static string SpawnAllBuildings()
        {
            var pc = FindAnyObjectByType<BuildingPlacementController>();
            if (pc?.availableBuildings == null || pc.availableBuildings.Length == 0)
                return "Error: BuildingPlacementController.availableBuildings is empty.";

            int placed = 0;
            var sb = new StringBuilder();
            foreach (var entry in pc.availableBuildings)
            {
                var b = entry.building;
                if (b == null) continue;
                string r = SpawnBuilding(b.name, null, null);
                sb.AppendLine("  " + r);
                if (r.StartsWith("Spawned")) placed++;
            }
            return $"Spawned {placed} building(s):\n{sb.ToString().TrimEnd()}";
        }

        private static bool FindFreeCell(GridRenderer grid, int fw, int fh, out int ox, out int oy)
        {
            for (int y = 0; y + fh <= grid.Height; y++)
            for (int x = 0; x + fw <= grid.Width; x++)
            {
                bool free = true;
                for (int dx = 0; dx < fw && free; dx++)
                for (int dy = 0; dy < fh && free; dy++)
                {
                    if (!grid.IsInBounds(x + dx, y + dy)) free = false;
                    else if (GridOccupancy.Instance != null && GridOccupancy.Instance.IsOccupied(x + dx, y + dy)) free = false;
                }
                if (free) { ox = x; oy = y; return true; }
            }
            ox = oy = -1;
            return false;
        }
    }
}
#endif
