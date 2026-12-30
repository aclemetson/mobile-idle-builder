using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Small HUD chrome (#286, moved out of HUDController): the tooltip popup, the ⚡ power-connection toggle with
    /// its map overlay, and the "What's new" / game-data update notice decision. HUDController keeps one-line
    /// public forwarders (ShowTooltip, HideTooltip, MaybeShowGameUpdateNotice) because other classes call them.
    /// Sibling MonoBehaviour on the HUD GameObject (added at runtime when missing).
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class HudChromeSubController : MonoBehaviour
    {
        VisualElement _tooltip;
        Label         _tooltipTitle, _tooltipBody;

        Button _btnPowerToggle;
        PowerConnectionOverlayController _powerOverlay;
        bool   _powerConnectionsShown;

        public void Initialize(VisualElement root)
        {
            // QA builds (f6): version + environment in a corner, so screenshots identify the build.
            var qaBadge = root.Q<Label>("qa-badge");
            if (qaBadge != null && FeatureFlags.IsQaBuild)
            {
                qaBadge.text = VersionLabel.Format();
                qaBadge.RemoveFromClassList("hidden");
            }
            // Tooltip: inner element inside the "tooltip-instance" TemplateContainer
            _tooltip      = root.Q("tooltip-popup");
            _tooltipTitle = root.Q<Label>("tooltip-popup__title");
            _tooltipBody  = root.Q<Label>("tooltip-popup__body");
            HUDController.SetElementVisible(_tooltip, false);

            // Power-connection overlay toggle (⚡ button). Restores its persisted on/off state.
            _btnPowerToggle = root.Q<Button>("btn-power-toggle");
            if (_btnPowerToggle != null)
            {
                _powerConnectionsShown = SettingsService.Instance?.Current?.showPowerConnections ?? false;
                ApplyPowerConnectionState();
                _btnPowerToggle.clicked += TogglePowerConnections;
            }

            root.schedule.Execute(TickBroadcast).Every(2000);

            // Compass: needle follows the camera yaw, tap resets the view.
            _btnCompass   = root.Q<Button>("btn-compass");
            _compassNeedle = root.Q("compass-needle");
            if (_btnCompass != null)
            {
                _btnCompass.clicked += () => EnsureCamera()?.ResetView();
                _btnCompass.schedule.Execute(TickCompass).Every(33);
            }
        }

        // ── Compass (camera reset) ────────────────────────────────────────────

        Button           _btnCompass;
        VisualElement    _compassNeedle;
        CameraController _camera;

        CameraController EnsureCamera()
        {
            if (_camera == null) _camera = FindAnyObjectByType<CameraController>();
            return _camera;
        }

        /// <summary>Rotates the needle to the camera yaw and dims/disables the button when a reset would do nothing.</summary>
        void TickCompass()
        {
            var cam = EnsureCamera();
            if (cam == null || _btnCompass == null) return;
            // Positive yaw turns the view clockwise, so the launch "north" swings clockwise on screen too.
            if (_compassNeedle != null) _compassNeedle.style.rotate = new Rotate(cam.YawDegrees);
            _btnCompass.EnableInClassList("compass-btn--idle", cam.IsAtDefaultView || cam.IsPanLocked);
            _btnCompass.SetEnabled(!cam.IsPanLocked);
        }

        // ── Tooltip ───────────────────────────────────────────────────────────

        /// <summary>Shows the tooltip near <paramref name="anchor"/>: above it, or below when there is no room.</summary>
        public void ShowTooltip(string title, string body, VisualElement anchor)
        {
            if (_tooltip == null) return;
            if (_tooltipTitle != null) _tooltipTitle.text = title;
            if (_tooltipBody  != null) _tooltipBody.text  = body;
            // Layout isn't known until after first render: position once geometry resolves.
            _tooltip.RegisterCallbackOnce<GeometryChangedEvent>(_ => PositionTooltip(anchor));
            HUDController.SetElementVisible(_tooltip, true);
        }

        public void HideTooltip() => HUDController.SetElementVisible(_tooltip, false);

        void PositionTooltip(VisualElement anchor)
        {
            if (anchor == null || _tooltip == null) return;
            var anchorBounds = anchor.worldBound;
            float top = anchorBounds.yMin - _tooltip.layout.height - 8f;
            if (top < 0f) top = anchorBounds.yMax + 8f;   // not enough room above: go below
            _tooltip.style.left = anchorBounds.xMin;
            _tooltip.style.top  = top;
        }

        // ── Power-connection overlay toggle (⚡ top-bar button) ─────────────────

        void TogglePowerConnections()
        {
            _powerConnectionsShown = !_powerConnectionsShown;
            ApplyPowerConnectionState();
            SettingsService.Instance?.SetShowPowerConnections(_powerConnectionsShown);
        }

        /// <summary>Syncs the button's on/off look and the map overlay to the current toggle state.</summary>
        void ApplyPowerConnectionState()
        {
            EnsurePowerOverlay()?.SetVisible(_powerConnectionsShown);
            _btnPowerToggle?.EnableInClassList("power-toggle-btn--active", _powerConnectionsShown);
        }

        /// <summary>
        /// Finds the map power-connection overlay, creating a runtime one if the scene has none (it self-wires to
        /// the GridRenderer), so no manual scene wiring is required.
        /// </summary>
        PowerConnectionOverlayController EnsurePowerOverlay()
        {
            if (_powerOverlay != null) return _powerOverlay;
            _powerOverlay = FindAnyObjectByType<PowerConnectionOverlayController>();
            if (_powerOverlay == null)
                _powerOverlay = new GameObject("PowerConnectionOverlay").AddComponent<PowerConnectionOverlayController>();
            return _powerOverlay;
        }

        // ── Update notice ─────────────────────────────────────────────────────

        /// <summary>
        /// Shows the game-data update notice once if the remote <c>gamedata.updatedUtc</c> stamp is newer than the
        /// saved marker, then records the marker so it fires once per published stamp; and the build's "What's
        /// new" notes once per text (#502). Called by ECSLoadBridge after the save is applied.
        /// </summary>
        public void MaybeShowGameUpdateNotice(GameUpdateNoticeSubController notice)
        {
            var save = SaveManager.Instance?.Current;
            _notice = notice;
            _seenFetchCount = FeatureFlagService.Instance?.FetchCount ?? 0;

            string notes = FeatureFlags.WhatsNewNotes, notesVersion = FeatureFlags.WhatsNewVersion;
            bool newPlayer = !(save?.tutorial.hasCompletedFirstRun ?? false);
            var whatsNew = WhatsNew.Decide(Application.version, notesVersion, notes, save?.lastSeenWhatsNewHash,
                                           newPlayer: newPlayer);
            // A pack notice waits until that pack is running (#766); unseen, it is asked again next launch.
            bool dataChanged = GameUpdateNotice.ShouldShow(FeatureFlags.GameDataUpdatedUtc, save?.lastSeenGameDataUtc, newPlayer)
                            && GameUpdateNotice.PackReady(FeatureFlags.GameDataNoticePack, GameDataPackService.ActiveSha);
            // A new player starts on today's numbers: mark this update seen so it never shows after the tutorial.
            if (newPlayer && save != null && !string.IsNullOrWhiteSpace(FeatureFlags.GameDataUpdatedUtc)
                && save.lastSeenGameDataUtc != FeatureFlags.GameDataUpdatedUtc)
            {
                save.lastSeenGameDataUtc = FeatureFlags.GameDataUpdatedUtc;
                SaveManager.Instance?.SaveLocal();
            }

            if (whatsNew == WhatsNew.Decision.Show)
            {
                // One card: the notes, then the balance notice when values changed too.
                string message = notes.Trim();
                if (dataChanged) message += "\n\n" + FeatureFlags.GameDataNoticeMessage;
                notice?.Show(WhatsNew.Title(notesVersion), message, leftAligned: true);   // bullet lists read left
            }
            else if (dataChanged)
            {
                notice?.Show(FeatureFlags.GameDataNoticeTitle, FeatureFlags.GameDataNoticeMessage);
            }
            if (dataChanged) TelemetryService.Instance?.RecordGameUpdateNotice(FeatureFlags.GameDataVersion);
            MaybeShowBroadcast(notice, save);
            MaybeShowManagerRefund(notice, save);

            if (save == null || (whatsNew == WhatsNew.Decision.Hide && !dataChanged)) return;
            if (whatsNew != WhatsNew.Decision.Hide) save.lastSeenWhatsNewHash = WhatsNew.Hash(notes);
            if (dataChanged) save.lastSeenGameDataUtc = FeatureFlags.GameDataUpdatedUtc;
            SaveManager.Instance.SaveLocal();
        }

        GameUpdateNoticeSubController _notice;   // set once the load has finished
        int    _seenFetchCount;
        string _queuedBroadcastId;               // shown this session: not queued again while it waits for OK

        /// <summary>
        /// A message sent while the game is open shows after the next Remote Config fetch (MaintenanceWatcher polls),
        /// once no dialogue or prompt is on screen.
        /// </summary>
        void TickBroadcast()
        {
            var flags = FeatureFlagService.Instance;
            if (_notice == null || flags == null || flags.FetchCount == _seenFetchCount) return;
            if (ConfirmPrompt.IsOpen || SaveConflictPrompt.IsOpen || PlayerNamePromptController.IsOpen) return;
            var dialogue = FindAnyObjectByType<DialogueController>();
            if (dialogue != null && dialogue.IsPlaying) return;
            _seenFetchCount = flags.FetchCount;
            MaybeShowBroadcast(_notice, SaveManager.Instance?.Current);
        }

        /// <summary>
        /// Dev broadcast (#661): queued after any What's new / data notice, shown once per broadcast.id, and
        /// marked seen when the player dismisses it (so closing the app before OK shows it again next launch).
        /// </summary>
        void MaybeShowBroadcast(GameUpdateNoticeSubController notice, SaveData save)
        {
            string id = FeatureFlags.BroadcastId;
            if (notice == null || !Broadcast.ShouldShow(id, FeatureFlags.BroadcastMessage, FeatureFlags.BroadcastUntilUtc,
                                                        FeatureFlags.BroadcastMinVersion, Application.version,
                                                        save?.lastSeenBroadcastId, System.DateTime.UtcNow))
                return;

            string seenId = id.Trim();
            if (seenId == _queuedBroadcastId) return;
            _queuedBroadcastId = seenId;
            notice.Show(Broadcast.Title(FeatureFlags.BroadcastTitle), Broadcast.LocalizeTimes(FeatureFlags.BroadcastMessage.Trim()),
                        leftAligned: true, onDismiss: () =>
                        {
                            var current = SaveManager.Instance?.Current;
                            if (current == null) return;
                            current.lastSeenBroadcastId = seenId;
                            SaveManager.Instance.SaveLocal();
                        });
            TelemetryService.Instance?.RecordBroadcastShown(seenId);
        }

        bool _refundQueued;   // queued this session: not again while it waits for OK

        /// <summary>
        /// Managers retired (C1): one card telling the player how much ✦ came back. Cleared on OK, so closing the
        /// app first shows it again next launch. The telemetry event is sent on OK too, so it counts each save once.
        /// </summary>
        void MaybeShowManagerRefund(GameUpdateNoticeSubController notice, SaveData save)
        {
            long refund = save?.managerRefundPending ?? 0;
            if (notice == null || refund <= 0 || _refundQueued) return;
            _refundQueued = true;
            notice.Show(Loc.Ui("Managers have retired"),
                        Loc.Ui("Managers are gone from every world. All {0} ✦ you spent on them is back to spend in the prestige shop.",
                               refund.ToString("N0")),
                        onDismiss: () =>
                        {
                            var current = SaveManager.Instance?.Current;
                            if (current == null) return;
                            TelemetryService.Instance?.RecordManagersRefunded(current.managerRefundPending);
                            current.managerRefundPending = 0;
                            SaveManager.Instance.SaveLocal();
                        });
        }
    }
}
