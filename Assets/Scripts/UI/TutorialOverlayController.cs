using System.Collections;
using Unity.Entities;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// Watches TutorialStateData.CurrentStepIndex each frame and drives all tutorial UI.
    /// Step definitions — dialogues, highlights, hints, collection gates — are read entirely
    /// from TutorialFlowSO.Current (generated from game_data.json). No step names live here.
    ///
    /// UI events that advance UiEvent-conditioned steps are routed through TryAdvanceOnUiEvent().
    /// On every step advance the current state is written to tutorial_state.json.
    /// </summary>
    public class TutorialOverlayController : MonoBehaviour
    {
        [SerializeField] private TutorialFlowSO          tutorialFlow;
        [SerializeField] private DialogueController      dialogueController;
        [SerializeField] private UIDocument              uiDocument;
        [SerializeField] private TutorialHighlighter     tutorialHighlighter;
        [SerializeField] private MaxwellsDemonController maxwellsDemon;
        [SerializeField] private HUDController           hudController;

        private int    _lastStepIndex = -1;
        private bool   _wasActive;
        private TutorialFlowSO _lastFlow;   // a world switch swaps the running flow (TutorialFlows)
        private VisualElement _pulsingButton;
        private Coroutine     _pulseRoutine;

        // Pulses pause while the player is placing in the world (found at Start; no scene wiring).
        private ConveyorPlacementController _conveyorController;
        private BuildingPlacementController _placementController;

        // Hint text held back while a step's dialogue is on screen, revealed when the
        // dialogue closes so the hint bar and dialogue panel never stack at the bottom.
        private string _pendingHintText;

        // A deferred hint waits this long after its dialogue closes. Acting on the hint often opens
        // the next step's dialogue within a second, which hid a just-revealed hint again: the bar
        // flashed up from the bottom edge and vanished before it could be read (#238).
        internal const float HintRevealDelaySeconds = 2f;
        private Coroutine _hintReveal;

        private EntityQuery _tutorialQuery;
        private bool        _queryReady;
        private EntityQuery _powerGridQuery;
        private bool        _powerQueryReady;
        private EntityQuery _inventoryQuery;
        private bool        _inventoryQueryReady;
        private string      _lastHintProgress;
        private float       _nextHintProgressAt;

        // Collect taps are human-paced; refreshing the counts a few times a second avoids a string per frame.
        private const float HintProgressInterval = 0.2f;

        void Start()
        {
            Loc.Changed += OnLanguageChanged;
            if (dialogueController != null)
            {
                dialogueController.OnDialogueComplete   += OnDialogueComplete;
                dialogueController.OnHighlightRequested += OnHighlightRequested;
                dialogueController.OnActionTriggered    += OnActionTriggered;
            }

            if (hudController == null)
                hudController = FindAnyObjectByType<HUDController>();

            _conveyorController  = FindAnyObjectByType<ConveyorPlacementController>();
            _placementController = FindAnyObjectByType<BuildingPlacementController>();
            if (_conveyorController != null) _conveyorController.OnStartChanged += OnConveyorStartChanged;
            if (_placementController != null) _placementController.OnBuildingPlaced += OnBuildingPlacedHandler;

            if (hudController != null)
            {
                hudController.OnDrawerOpened        += OnDrawerOpenedHandler;
                hudController.OnResearchPanelOpened += OnResearchPanelOpened;
                hudController.OnRecipePanelOpened   += OnRecipePanelOpenedHandler;
                hudController.OnConveyorPlaced      += OnConveyorPlacedHandler;
                hudController.OnBuildingRecipeSet   += OnBuildingRecipeSetHandler;
            }

            if (maxwellsDemon == null)
                maxwellsDemon = FindAnyObjectByType<MaxwellsDemonController>();

            if (maxwellsDemon != null)
            {
                maxwellsDemon.OnOpened         += OnDemonOpened;
                maxwellsDemon.OnItemsDeposited += OnDemonItemsDeposited;
                maxwellsDemon.OnClosed         += OnDemonClosed;
            }

            var world = World.DefaultGameObjectInjectionWorld;
            if (world != null)
            {
                _tutorialQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadWrite<TutorialStateData>());
                _queryReady = true;

                _powerGridQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<PowerGridState>());
                _powerQueryReady = true;

                _inventoryQuery = world.EntityManager.CreateEntityQuery(
                    ComponentType.ReadOnly<PlayerInventoryTag>(),
                    ComponentType.ReadOnly<InventorySlot>());
                _inventoryQueryReady = true;
            }
        }

        void OnDestroy()
        {
            Loc.Changed -= OnLanguageChanged;
            if (dialogueController != null)
            {
                dialogueController.OnDialogueComplete   -= OnDialogueComplete;
                dialogueController.OnHighlightRequested -= OnHighlightRequested;
                dialogueController.OnActionTriggered    -= OnActionTriggered;
            }

            if (_conveyorController != null) _conveyorController.OnStartChanged -= OnConveyorStartChanged;
            if (_placementController != null) _placementController.OnBuildingPlaced -= OnBuildingPlacedHandler;

            if (hudController != null)
            {
                hudController.OnDrawerOpened        -= OnDrawerOpenedHandler;
                hudController.OnResearchPanelOpened -= OnResearchPanelOpened;
                hudController.OnRecipePanelOpened   -= OnRecipePanelOpenedHandler;
                hudController.OnConveyorPlaced      -= OnConveyorPlacedHandler;
                hudController.OnBuildingRecipeSet   -= OnBuildingRecipeSetHandler;
            }

            if (maxwellsDemon != null)
            {
                maxwellsDemon.OnOpened         -= OnDemonOpened;
                maxwellsDemon.OnItemsDeposited -= OnDemonItemsDeposited;
                maxwellsDemon.OnClosed         -= OnDemonClosed;
            }
        }

        void Update()
        {
            if (!_queryReady || _tutorialQuery.IsEmpty) return;

            // Don't react until ECSLoadBridge has applied saved progress to ECS.
            // Without this guard the baked step-0 default fires OnStepChanged before
            // the saved step index is written, replaying the intro dialogue on every load.
            var bridge = ECSLoadBridge.Instance;
            if (bridge != null && !bridge.IsLoaded) return;

            var state = _tutorialQuery.GetSingleton<TutorialStateData>();

            // The running flow changed (travelled to or from a world with its own tutorial): drop the old
            // flow's UI without a "complete" toast, and enter the new flow's current step from scratch.
            if (TutorialFlowSO.Current != _lastFlow)
            {
                bool hadFlow = _lastFlow != null;
                _lastFlow = TutorialFlowSO.Current;
                if (hadFlow)
                {
                    UnlockAllFields();
                    StopPulseRoutine();
                    tutorialHighlighter?.ClearHighlight();
                    hudController?.HideTutorialHint();
                    CancelHintReveal();
                    _pendingHintText = null;
                    _lastHintProgress = null;
                    hudController?.SetTutorialHintProgress(null);
                    // A step dialogue of the flow we just left (e.g. Chemistry's) must not stay open in the other world.
                    dialogueController?.HideDialogue();
                }
                _wasActive     = false;
                _lastStepIndex = -1;
            }

            // Tutorial just ended — clean up all tutorial UI and stop watching.
            if (_wasActive && !state.IsActive)
            {
                _wasActive = false;
                // Finished by the ECS step system (AdvanceECSStep reports its own completion and sets _lastStepIndex
                // past the end). An end by prestige leaves the index inside the flow and is not a completion.
                var endedFlow = TutorialFlowSO.Current;
                if (endedFlow?.steps != null && state.CurrentStepIndex >= endedFlow.steps.Length
                    && _lastStepIndex < endedFlow.steps.Length)
                    ReportStep(state.CurrentStepIndex);
                // A real finish (not a prestige mid-flow): the first tutorial ends at first Carbon.
                if (endedFlow?.steps != null && state.CurrentStepIndex >= endedFlow.steps.Length)
                    Sfx.Play(TutorialFlows.WorldFlowActive ? SfxId.TutorialStep : SfxId.FirstCarbon);
                UnlockAllFields();
                StopPulseRoutine();
                tutorialHighlighter?.ClearHighlight();
                // Don't clear the hint when ended by prestige — HUDController shows the
                // achievements unlock hint on the same frame and we must not stomp it.
                bool worldFlow = TutorialFlows.WorldFlowActive;
                if (worldFlow || !(SaveManager.Instance?.Current?.tutorial.hasCompletedFirstRun ?? false))
                {
                    hudController?.HideTutorialHint();
                    // Real active -> complete transition only (_wasActive is never set by a save that loads complete).
                    string done = DialogueTokens.Resolve(Loc.Data(TutorialFlowSO.Current?.completionMessage));
                    if (!string.IsNullOrEmpty(done))
                        hudController?.ShowNotification("★", done, "success");
                }
                dialogueController?.HideDialogue();
                _lastHintProgress = null;
                hudController?.SetTutorialHintProgress(null);
                return;
            }

            if (!state.IsActive) return;
            _wasActive = true;

            // Proximity power: the power tutorial step advances when the Combiner becomes powered.
            // There is no manual linking, so fire consumer_powered whenever a consumer is connected.
            // Runs every active frame (even when the step index is stable) so the event is not missed.
            if (_powerQueryReady && !_powerGridQuery.IsEmpty &&
                _powerGridQuery.GetSingleton<PowerGridState>().ConnectedCount > 0)
            {
                int before = state.CurrentStepIndex;
                TryAdvanceOnUiEvent("consumer_powered");
                if (_tutorialQuery.GetSingleton<TutorialStateData>().CurrentStepIndex != before)
                    return; // advanced — OnStepChanged already ran
            }

            // Crew world (C4b, C10a): a step waits on a state of the crew, not a click: crew_<role>_hired (that role is on the
            // roster) or crew_first_sale (the run has earned money). Polled every frame, so a step whose event is already
            // true when it starts advances at once.
            var crewFlow = TutorialFlowSO.Current;
            if (CrewService.Instance != null && crewFlow?.steps != null && state.CurrentStepIndex < crewFlow.steps.Length)
            {
                var crewCond = crewFlow.steps[state.CurrentStepIndex].advanceCondition;
                if (crewCond != null && crewCond.type == ConditionType.UiEvent && CrewTutorial.IsCrewEvent(crewCond.uiEventId)
                    && CrewTutorial.IsMet(crewCond.uiEventId, CrewService.Instance.Roster, CrewService.Instance.LifetimeMoney))
                {
                    int before = state.CurrentStepIndex;
                    TryAdvanceOnUiEvent(crewCond.uiEventId);
                    if (_tutorialQuery.GetSingleton<TutorialStateData>().CurrentStepIndex != before)
                        return; // advanced: OnStepChanged already ran
                }
            }

            bool stepChanged = state.CurrentStepIndex != _lastStepIndex;
            if (stepChanged)
            {
                int prevIdx = _lastStepIndex;
                _lastStepIndex = state.CurrentStepIndex;
                // prevIdx -1 is the first frame after a load (or a flow switch): the step was already reported
                // when it was entered, so only step 0 (a fresh start) counts as new here.
                if (prevIdx >= 0 || state.CurrentStepIndex == 0) ReportStep(state.CurrentStepIndex);
                if (prevIdx >= 0 && state.CurrentStepIndex > prevIdx) Sfx.Play(SfxId.TutorialStep);
                OnStepChanged(state.CurrentStepIndex, prevIdx);
            }

            if (stepChanged || Time.unscaledTime >= _nextHintProgressAt)
            {
                _nextHintProgressAt = Time.unscaledTime + HintProgressInterval;
                RefreshHintProgress(state.CurrentStepIndex);
                RefreshCraftRescue(state.CurrentStepIndex);
            }
        }

        /// <summary>
        /// Keeps the have/need line under the hint current for gather (InventoryMin) steps (#260). Pushed
        /// to the banner only when the text changes; the banner keeps it hidden while the hint is.
        /// </summary>
        private void RefreshHintProgress(int stepIndex)
        {
            string progress = null;
            var flow = TutorialFlowSO.Current;
            if (flow != null && stepIndex < flow.steps.Length && _inventoryQueryReady
                && _inventoryQuery.CalculateEntityCount() == 1)
            {
                var inv = _inventoryQuery.GetSingletonBuffer<InventorySlot>(true);
                progress = TutorialHintProgress.Format(
                    flow.steps[stepIndex].advanceCondition,
                    id => SlotBufferUtils.CountInInventory(inv, id),
                    id => ItemDatabase.GetStatic(id)?.DisplayName);
            }

            if (progress == _lastHintProgress) return;
            _lastHintProgress = progress;
            hudController?.SetTutorialHintProgress(progress);
        }

        // The player's language first, then $id.property game-data references.
        private static string HintFor(TutorialStepDef step) => DialogueTokens.Resolve(Loc.Data(step.hintText));

        private void OnLanguageChanged()
        {
            if (!_queryReady || _tutorialQuery.IsEmpty) return;
            var state = _tutorialQuery.GetSingleton<TutorialStateData>();
            var flow  = TutorialFlowSO.Current;
            if (!state.IsActive || flow?.steps == null || state.CurrentStepIndex >= flow.steps.Length) return;
            string hint = HintFor(flow.steps[state.CurrentStepIndex]);
            if (string.IsNullOrEmpty(hint)) return;
            if (!string.IsNullOrEmpty(_pendingHintText)) _pendingHintText = hint;
            else hudController?.RetextTutorialHint(hint);
        }

        // ── Step entry ────────────────────────────────────────────────────────

        private void OnStepChanged(int stepIndex, int prevStepIndex = -1)
        {
            StopPulseRoutine();
            tutorialHighlighter?.ClearHighlight();
            _dialogueHighlight = false;
            hudController?.HideTutorialHint();
            _pendingHintText = null;
            CancelHintReveal();

            // Checkpoint: persist the new step immediately rather than waiting for auto-save.
            SaveManager.Instance?.SaveLocal();

            var flow = TutorialFlowSO.Current;
            if (flow == null || stepIndex >= flow.steps.Length) return;

            var step = flow.steps[stepIndex];
            string hint = HintFor(step);

            // When an inventory goal was just met, flash the next instruction as a popup
            // so the player knows both that the goal is done and what to do next.
            if (!string.IsNullOrEmpty(hint)
                && prevStepIndex >= 0 && prevStepIndex < flow.steps.Length)
            {
                var prevCond = flow.steps[prevStepIndex].advanceCondition;
                if (prevCond?.type == ConditionType.InventoryMin
                    || prevCond?.type == ConditionType.InventoryZero)
                    hudController?.ShowNotification("→", hint);
            }

            // Defer the hint bar when this step also plays a dialogue, so the dialogue
            // panel and the bottom hint bar don't cover each other. The hint is revealed
            // by OnDialogueComplete once the dialogue box closes.
            if (!string.IsNullOrEmpty(hint))
            {
                if (step.onEnter?.dialogue != null)
                    _pendingHintText = hint;
                else
                    hudController?.ShowTutorialHint(hint);
            }

            ApplyOnEnterActions(step.onEnter);
        }

        private void ApplyOnEnterActions(TutorialOnEnter enter)
        {
            if (enter == null) return;

            ApplyFieldLockStates(enter);

            // Dialogue
            if (enter.dialogue != null)
            {
                CancelHintReveal();
                dialogueController?.PlayDialogue(enter.dialogue);
            }

            // World highlight
            ShowStepHighlight(enter);

            // UI button pulse
            if (!string.IsNullOrEmpty(enter.pulseButtonId))
                StartPulseButton(enter.pulseButtonId);

            // Maxwell's Demon panel item highlights
            if (enter.demonHighlightItemIds != null)
                foreach (var id in enter.demonHighlightItemIds)
                    maxwellsDemon?.HighlightTutorialItem(id);
        }

        // ── UI event routing ─────────────────────────────────────────────────

        /// <summary>
        /// Advances the current step if it is waiting for the named UI event.
        /// Safe to call speculatively — no-ops if the current step expects a different event.
        /// </summary>
        private void TryAdvanceOnUiEvent(string eventId)
        {
            if (!_queryReady || _tutorialQuery.IsEmpty) return;
            var flow = TutorialFlowSO.Current;
            if (flow == null) return;

            var state = _tutorialQuery.GetSingleton<TutorialStateData>();
            if (!state.IsActive || state.CurrentStepIndex >= flow.steps.Length) return;

            var cond = flow.steps[state.CurrentStepIndex].advanceCondition;
            if (cond == null || cond.type != ConditionType.UiEvent) return;
            if (cond.uiEventId != eventId) return;

            AdvanceECSStep();
        }

        private void AdvanceECSStep()
        {
            if (!_queryReady || _tutorialQuery.IsEmpty) return;

            var state = _tutorialQuery.GetSingleton<TutorialStateData>();
            var flow  = TutorialFlowSO.Current;

            state.CurrentStepIndex++;
            if (flow == null || state.CurrentStepIndex >= flow.steps.Length)
                state.IsActive = false;

            _tutorialQuery.SetSingleton(state);

            _lastStepIndex = state.CurrentStepIndex;
            ReportStep(state.CurrentStepIndex);
            if (state.IsActive) Sfx.Play(SfxId.TutorialStep);   // the finish plays its own sting
            OnStepChanged(state.CurrentStepIndex);
        }

        // Tutorial funnel telemetry (#567): one tutorial_step per step entered, plus "complete" when the flow ends.
        private static void ReportStep(int stepIndex)
        {
            var flow = TutorialFlowSO.Current;
            if (flow?.steps == null || TelemetryService.Instance == null) return;
            string prefix = string.IsNullOrEmpty(flow.worldId) ? "" : flow.worldId + "/";
            string id = stepIndex >= flow.steps.Length ? "complete" : flow.steps[stepIndex]?.id;
            TelemetryService.Instance.RecordTutorialStep(prefix + (string.IsNullOrEmpty(id) ? $"step_{stepIndex}" : id), stepIndex);
        }

        // ── Dialogue event handlers ───────────────────────────────────────────

        private void OnDialogueComplete()
        {
            int stepBefore = _lastStepIndex;
            TryAdvanceOnUiEvent("dialogue_complete");

            // If the dialogue was contextual (this step advances on something other than
            // dialogue_complete), the step index is unchanged. Now that the dialogue box
            // has closed, reveal the hint we deferred in OnStepChanged.
            if (_lastStepIndex == stepBefore && !string.IsNullOrEmpty(_pendingHintText))
            {
                CancelHintReveal();
                _hintReveal = StartCoroutine(RevealHintAfterDelay(_pendingHintText));
                _pendingHintText = null;
            }
        }

        private IEnumerator RevealHintAfterDelay(string hint)
        {
            yield return new WaitForSecondsRealtime(HintRevealDelaySeconds);
            _hintReveal = null;
            // Another dialogue (the next step's, or a site/world one) may be up by now; its own
            // completion reveals that step's hint instead.
            if (dialogueController != null && dialogueController.IsPlaying) yield break;
            hudController?.ShowTutorialHint(hint);
        }

        private void CancelHintReveal()
        {
            if (_hintReveal == null) return;
            StopCoroutine(_hintReveal);
            _hintReveal = null;
        }

        // True while the highlight on screen was set by a dialogue line rather than by the step.
        private bool _dialogueHighlight;

        /// <summary>
        /// Every dialogue line, and the dialogue closing, asks for a highlight; empty means none. That only takes down
        /// a highlight a line put up: clearing the step's own lost its glow and the orientation of its spot
        /// (the Atom Generator no longer started turned the right way).
        /// </summary>
        private void OnHighlightRequested(string target)
        {
            if (string.IsNullOrEmpty(target))
            {
                if (!_dialogueHighlight) return;
                _dialogueHighlight = false;
                tutorialHighlighter?.ClearHighlight();
                ShowStepHighlight(CurrentOnEnter());
                return;
            }
            if (target == "btn-research")
                StartPulseButton("btn-research");
            else
            {
                _dialogueHighlight = true;
                tutorialHighlighter?.ShowHighlight(target);
            }
        }

        private TutorialOnEnter CurrentOnEnter()
        {
            var steps = TutorialFlowSO.Current?.steps;
            return _wasActive && steps != null && _lastStepIndex >= 0 && _lastStepIndex < steps.Length
                ? steps[_lastStepIndex].onEnter : null;
        }

        private void ShowStepHighlight(TutorialOnEnter enter)
        {
            switch (enter?.highlightMode)
            {
                case HighlightMode.Full:
                    tutorialHighlighter?.ShowHighlight(enter.highlightTarget);
                    break;
                case HighlightMode.VisualOnly:
                    tutorialHighlighter?.ShowVisualOnly(enter.highlightTarget);
                    break;
            }
        }

        private void OnActionTriggered(string action)
        {
            if (string.IsNullOrEmpty(action)) return;
            GameLogger.Develop($"[TutorialOverlay] Action: {action}");
        }

        // ── Maxwell's Demon event handlers ────────────────────────────────────

        private void OnDemonOpened()
        {
            tutorialHighlighter?.ClearHighlight();
            TryAdvanceOnUiEvent("demon_opened");
        }

        private void OnDemonItemsDeposited()
        {
            if (!_queryReady || _tutorialQuery.IsEmpty) return;
            var flow = TutorialFlowSO.Current;
            if (flow == null) return;

            var state = _tutorialQuery.GetSingleton<TutorialStateData>();
            if (!state.IsActive || state.CurrentStepIndex >= flow.steps.Length) return;

            // Clear demon panel item highlights as soon as any deposit occurs
            var enter = flow.steps[state.CurrentStepIndex].onEnter;
            if (enter?.demonHighlightItemIds != null && enter.demonHighlightItemIds.Length > 0)
                maxwellsDemon?.ClearTutorialHighlight();
        }

        private void OnDemonClosed() => TryAdvanceOnUiEvent("demon_closed");

        private void OnDrawerOpenedHandler()        => TryAdvanceOnUiEvent("drawer_opened");
        private void OnResearchPanelOpened()         => TryAdvanceOnUiEvent("research_panel_opened");
        private void OnRecipePanelOpenedHandler()    => TryAdvanceOnUiEvent("recipe_panel_opened");
        private void OnConveyorPlacedHandler()
        {
            TryAdvanceOnUiEvent("conveyor_placed");
            NoteBeltPlaced();
        }

        // ── Belt feedback (#255) ──────────────────────────────────────────────

        // One line in the notification banner, which does not wrap: keep it short.
        internal static string UnlinkedBeltMessage => Loc.Ui("Belt not linked. Draw it between the two glowing tiles.");

        // The new belt reaches ECS and TutorialSystem a few frames after the chain is placed.
        private const float BeltCheckDelaySeconds = 0.5f;
        private Coroutine _beltCheck;

        // Link count when the open chain's first segment was placed; -1 when no chain is open.
        private int _chainLinksBefore = -1;
        private int _chainStepIndex   = -1;

        /// <summary>
        /// On a ConveyorLinked step, a placed belt that adds no link used to leave the step stuck with no
        /// word why. Remember the count before the belt and judge it once the trace ends (the controller clears
        /// the trace after every confirmed belt, raising OnStartChanged(false)).
        /// </summary>
        private void NoteBeltPlaced()
        {
            var flow = TutorialFlowSO.Current;
            if (flow == null || _lastStepIndex < 0 || _lastStepIndex >= flow.steps.Length) return;
            if (flow.steps[_lastStepIndex].advanceCondition?.type != ConditionType.ConveyorLinked) return;

            if (_chainStepIndex != _lastStepIndex)
            {
                _chainStepIndex   = _lastStepIndex;
                _chainLinksBefore = TutorialSystem.CurrentStepConveyorLinks;
            }
            if (_conveyorController == null || !_conveyorController.HasStart) EndBeltChain();
        }

        // The start drops when the player taps New, leaves belt mode, or placed a single belt.
        private void OnConveyorStartChanged(bool hasStart)
        {
            if (!hasStart) EndBeltChain();
        }

        /// <summary>Warns, and re-shows the glowing route, when the chain that just ended linked nothing new.</summary>
        private void EndBeltChain()
        {
            if (_chainStepIndex < 0) return;
            int stepIndex = _chainStepIndex, linksBefore = _chainLinksBefore;
            _chainStepIndex   = -1;
            _chainLinksBefore = -1;

            if (_beltCheck != null) StopCoroutine(_beltCheck);
            _beltCheck = StartCoroutine(WarnIfBeltUnlinked(stepIndex, linksBefore));
        }

        private IEnumerator WarnIfBeltUnlinked(int stepIndex, int linksBefore)
        {
            yield return new WaitForSecondsRealtime(BeltCheckDelaySeconds);
            _beltCheck = null;

            int linksAfter = TutorialSystem.CurrentStepConveyorLinks;
            if (!IsBeltUnlinked(stepAdvanced: _lastStepIndex != stepIndex, linksBefore, linksAfter)) yield break;

            InventoryPopupController.NotifyWarning(UnlinkedBeltMessage);
            var enter = TutorialFlowSO.Current?.steps[stepIndex].onEnter;
            if (enter != null && enter.highlightMode == HighlightMode.Full && !string.IsNullOrEmpty(enter.highlightTarget))
                tutorialHighlighter?.ShowHighlight(enter.highlightTarget);
        }

        /// <summary>
        /// True when a belt placed on a ConveyorLinked step linked nothing new: the step did not advance and
        /// the link count did not rise. A count of -1 means the step is no longer being evaluated.
        /// </summary>
        internal static bool IsBeltUnlinked(bool stepAdvanced, int linksBefore, int linksAfter) =>
            !stepAdvanced && linksAfter >= 0 && linksAfter <= Mathf.Max(0, linksBefore);
        // ── Placement glow (#308) ─────────────────────────────────────────────

        // The placed building reaches ECS, GridOccupancy and TutorialSystem a few frames later.
        private const float PlacementGlowRecheckSeconds = 0.5f;
        private Coroutine _placementGlowRecheck;

        /// <summary>
        /// A placement glow (where to put a building) used to stay lit when the player built somewhere
        /// else, or stay on the spot they just built on while the step waited for more. Any placement
        /// clears it. If the step still wants a building, the glow comes back worked out fresh from the
        /// grid as it is now, without moving the camera.
        /// </summary>
        private void OnBuildingPlacedHandler(BuildingPlacementController.BuildingEntry _)
        {
            var flow = TutorialFlowSO.Current;
            if (flow == null || _lastStepIndex < 0 || _lastStepIndex >= flow.steps.Length) return;
            var enter = flow.steps[_lastStepIndex].onEnter;
            if (enter == null || enter.highlightMode == HighlightMode.None) return;
            if (!TutorialHighlighter.IsPlacementSuggestion(enter.highlightTarget)) return;

            tutorialHighlighter?.ClearHighlight();
            if (_placementGlowRecheck != null) StopCoroutine(_placementGlowRecheck);
            _placementGlowRecheck = StartCoroutine(ReshowPlacementGlow(_lastStepIndex, enter.highlightTarget));
        }

        private IEnumerator ReshowPlacementGlow(int stepIndex, string target)
        {
            yield return new WaitForSecondsRealtime(PlacementGlowRecheckSeconds);
            _placementGlowRecheck = null;
            // Advanced: OnStepChanged already showed the next step's guidance.
            if (_lastStepIndex != stepIndex || !_wasActive) yield break;
            tutorialHighlighter?.ShowVisualOnly(target);
        }

        private void OnBuildingRecipeSetHandler()    => TryAdvanceOnUiEvent("combiner_recipe_set");
        // The speed-upgrade step reads the Atom Generator's level (BuildingUpgradeMin, #232), so the
        // upgrade UI needs no tutorial hook.

        // ── Field lock states ─────────────────────────────────────────────────

        /// <summary>
        /// Dims fields that are not accessible in the given step and restores those that are.
        /// - blockCollection=true  → all fields locked
        /// - collectionFilter set  → fields of the filtered type unlocked, all others locked
        /// - neither               → all fields unlocked
        /// </summary>
        private void ApplyFieldLockStates(TutorialOnEnter enter)
        {
            _rescueFields = null;
            ApplyFieldLockStates(enter.blockCollection, enter.collectionFilter);
        }

        private static void ApplyFieldLockStates(bool blockCollection, string collectionFilter)
        {
            foreach (var fi in FieldGenerator.AllInstances)
            {
                if (fi == null || fi.Field == null) continue;
                bool locked;
                if (blockCollection)
                    locked = true;
                else if (!FieldTypes.IsUnrestricted(collectionFilter))
                    locked = fi.Field.fieldType != collectionFilter;
                else
                    locked = false;
                fi.SetLocked(locked);
            }
        }

        // ── Craft-step rescue ─────────────────────────────────────────────────

        internal static string RescueMessage => Loc.Ui("Out of inputs. Collect a few more to finish crafting.");

        // Field type reopened by TutorialCraftRescue on the current step; null when none is.
        private string _rescueFields;

        /// <summary>
        /// On a craft step that pauses collection, a player who no longer holds the inputs could neither
        /// craft nor collect. ManualFieldCollector lets them collect again; this un-dims those fields.
        /// </summary>
        private void RefreshCraftRescue(int stepIndex)
        {
            var flow = TutorialFlowSO.Current;
            if (flow == null || stepIndex < 0 || stepIndex >= flow.steps.Length) return;
            var step = flow.steps[stepIndex];
            if (step.onEnter == null || !step.onEnter.blockCollection) return;

            string rescue = TutorialCraftRescue.FieldsNeededNow(step);
            if (rescue == _rescueFields) return;

            bool started = _rescueFields == null;
            _rescueFields = rescue;
            if (rescue == null)
                ApplyFieldLockStates(true, step.onEnter.collectionFilter);
            else
            {
                ApplyFieldLockStates(false, rescue);
                if (started) hudController?.ShowNotification("⚠", RescueMessage, "warning");
            }
        }

        private void UnlockAllFields()
        {
            foreach (var fi in FieldGenerator.AllInstances)
                if (fi != null) fi.SetLocked(false);
        }

        // ── UI helpers ────────────────────────────────────────────────────────

        private void StartPulseButton(string buttonId)
        {
            if (uiDocument == null || string.IsNullOrEmpty(buttonId)) return;
            StopPulseRoutine();
            _pulseRoutine = StartCoroutine(PulseButton(buttonId));
        }

        private void StopPulseRoutine()
        {
            if (_pulseRoutine != null) { StopCoroutine(_pulseRoutine); _pulseRoutine = null; }
            if (_pulsingButton != null)
            {
                _pulsingButton.RemoveFromClassList("panel-btn--highlight");
                _pulsingButton = null;
            }
            _scrolledCard?.RemoveFromClassList("building-card--tutorial");
            _scrolledCard = null;
        }

        /// <summary>
        /// Pulses the next visible step towards <paramref name="buttonId"/> (drawer handle, then the
        /// panel's button, then the target; see <see cref="TutorialPulseResolver"/>). Re-resolved each
        /// cycle so the pulse follows the player. Paused while the player is placing a building or a
        /// belt: the world highlight is the guide then, and the closed menu path would mislead (#202).
        /// </summary>
        private IEnumerator PulseButton(string buttonId)
        {
            while (true)
            {
                var el = IsPlacingInWorld()
                    ? null
                    : TutorialPulseResolver.Resolve(uiDocument.rootVisualElement, buttonId);

                _pulsingButton = el;
                el?.AddToClassList("panel-btn--highlight");
                // The target itself (e.g. a Place button in the Builder list): bring its card into view
                // and light the whole card, so a building far down the list is never missed.
                var card = el != null && el.name == buttonId ? CardOf(el) : null;
                if (card != null)
                {
                    card.AddToClassList("building-card--tutorial");
                    if (!ReferenceEquals(card, _scrolledCard))
                    {
                        _scrolledCard = card;
                        card.GetFirstAncestorOfType<ScrollView>()?.ScrollTo(card);
                    }
                }
                yield return new WaitForSecondsRealtime(0.7f);
                el?.RemoveFromClassList("panel-btn--highlight");
                card?.RemoveFromClassList("building-card--tutorial");
                _pulsingButton = null;
                yield return new WaitForSecondsRealtime(0.7f);
            }
        }

        private VisualElement _scrolledCard;

        /// <summary>The Builder card a Place button sits on, or null for any other button.</summary>
        private static VisualElement CardOf(VisualElement button)
        {
            for (var e = button.parent; e != null; e = e.parent)
                if (e.ClassListContains("building-card")) return e;
            return null;
        }

        private bool IsPlacingInWorld() =>
            (_conveyorController != null && _conveyorController.IsPlacing)
            || (_placementController != null && _placementController.IsPlacing);

    }
}
