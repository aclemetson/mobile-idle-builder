using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

namespace MobileIdleBuilder
{
    /// <summary>
    /// The left drawer (left-drawer + drawer-backdrop in GameHUD.uxml) and the docking of the tutorial dialogue and
    /// "Show hint" pill beside an open slide panel (#286, moved out of HUDController). The drawer slides in on the ≡
    /// handle (a pan that starts on the handle is not a tap), closes on the backdrop, and is hidden (not just slid
    /// away) once closed so its scroller can never peek in at the left edge (#196). DrawerTapGuard drops the tap that
    /// opened it. HUDController keeps the panel registry and CloseAllPanels, and listens to <see cref="Opened"/> /
    /// <see cref="Closed"/> (tutorial event, achievements hint pulse). Sibling MonoBehaviour on the HUD GameObject.
    /// </summary>
    [RequireComponent(typeof(HUDController))]
    public class DrawerSubController : MonoBehaviour
    {
        // Matches .left-drawer transition-duration (0.2s) in GameHUD.uss, plus a frame of slack.
        const long DrawerSlideMs = 250;

        // Smallest free strip the tutorial dialogue / "Show hint" pill will move into (panel units).
        const float DialogueDockMinHeight = 200f, DialogueDockMinWidth = 240f;
        const float PillDockMinHeight     = 52f,  PillDockMinWidth     = 120f;
        const float TopBarHeight          = 60f;  // --top-bar-height in tokens.uss
        // The compass (.compass-btn, 48px) and the gap it keeps from a side sheet's left edge.
        const float CompassSize = 48f, CompassGap = 12f;

        readonly DrawerTapGuard _tapGuard = new DrawerTapGuard(DrawerSlideMs / 1000.0);
        VisualElement _drawer, _backdrop;
        VisualElement _hudFrame, _dialogueBox, _hintRestore, _compass;
        PanelDock _pillDock = PanelDock.None, _dialogueDock = PanelDock.None;
        VisualElement _liftedPanel;   // a full-screen menu raised to stop above the tutorial dialogue
        List<VisualElement> _modals = new List<VisualElement>();   // popups (Cyclotron, idle return...) that hide the compass
        float _compassRight = float.NaN;

        public bool IsOpen { get; private set; }

        public event Action Opened;
        public event Action Closed;

        public void Initialize(VisualElement root)
        {
            _drawer   = root.Q("left-drawer");
            _backdrop = root.Q("drawer-backdrop");
            if (_drawer != null) _drawer.style.visibility = Visibility.Hidden;
            _tapGuard.Attach(_drawer);

            _hudFrame    = root.Q("root") ?? root;
            _dialogueBox = root.Q("dialogue-box");
            _hintRestore = root.Q("tutorial-hint-restore");
            _compass     = root.Q("btn-compass");
            _modals      = root.Query(className: "idle-return-modal").ToList();

            // A pan that starts on the handle also ends as a click; ignore clicks where the pointer moved.
            var handle = root.Q<Button>("btn-drawer-handle");
            if (handle != null)
            {
                Vector2 downPos = Vector2.zero;
                handle.RegisterCallback<PointerDownEvent>(e => downPos = e.position, TrickleDown.TrickleDown);
                handle.RegisterCallback<ClickEvent>(e => { if (HudText.IsTap(downPos, e.position, 12f)) Toggle(); });
            }
            _backdrop?.RegisterCallback<ClickEvent>(_ => Close());
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else        Open();
        }

        public void Open()
        {
            if (_drawer == null) return;
            IsOpen = true;
            _tapGuard.MarkOpened();
            _drawer.style.visibility = Visibility.Visible;
            _drawer.AddToClassList("left-drawer--open");
            HUDController.SetElementVisible(_backdrop, true);
            Opened?.Invoke();
        }

        public void Close()
        {
            if (_drawer == null) return;
            IsOpen = false;
            _drawer.RemoveFromClassList("left-drawer--open");
            // Hide once the 0.2 s slide-out transition has finished (unless reopened meanwhile).
            _drawer.schedule.Execute(() =>
            {
                if (!IsOpen) _drawer.style.visibility = Visibility.Hidden;
            }).StartingIn(DrawerSlideMs);
            HUDController.SetElementVisible(_backdrop, false);
            Closed?.Invoke();
        }

        /// <summary>
        /// Moves the "Show hint" pill and the tutorial dialogue onto the map beside an open slide panel (above it in
        /// portrait, left of it in landscape), so neither covers the panel's buttons. See <see cref="PanelDock"/>.
        /// Null = no panel open (or the drawer is over it).
        /// </summary>
        public void RefreshPanelDocking(VisualElement openPanel)
        {
            if (_hudFrame == null) return;
            var frame = new Vector2(_hudFrame.layout.width, _hudFrame.layout.height);
            if (float.IsNaN(frame.x) || float.IsNaN(frame.y)) return;
            var rect  = openPanel != null ? openPanel.layout : Rect.zero;
            bool sized = openPanel != null && !float.IsNaN(rect.width) && rect.height > 0f;

            var pill = sized ? PanelDock.For(frame, rect, TopBarHeight, PillDockMinHeight, PillDockMinWidth) : PanelDock.None;
            var dlg  = sized ? PanelDock.For(frame, rect, TopBarHeight, DialogueDockMinHeight, DialogueDockMinWidth) : PanelDock.None;

            if (pill.Where != _pillDock.Where || pill.Free != _pillDock.Free)
            {
                _pillDock = pill;
                pill.PlaceBottomRight(_hintRestore, frame);
            }
            if (dlg.Where != _dialogueDock.Where || dlg.Free != _dialogueDock.Free)
            {
                _dialogueDock = dlg;
                dlg.Fill(_dialogueBox, frame);
                _dialogueBox?.EnableInClassList("dialogue-box--docked", dlg.Where != PanelDock.Side.None);
            }

            // Menus fill the screen under the top bar (owner 2026-12-10), so there is no map beside them to dock the
            // tutorial dialogue on. While it shows, the open menu stops just above it instead, so the dialogue never
            // covers the buttons it asks for (the 2026-11-19 problem PanelDock solved for the old sheets).
            float lift = sized && dlg.Where == PanelDock.Side.None ? PanelLiftForDialogue(frame) : float.NaN;
            if (_liftedPanel != null && (_liftedPanel != openPanel || float.IsNaN(lift)))
            {
                _liftedPanel.style.bottom = StyleKeyword.Null;
                _liftedPanel = null;
            }
            if (!float.IsNaN(lift) && openPanel != null)
            {
                var cur = openPanel.style.bottom;
                if (cur.keyword != StyleKeyword.Undefined || Mathf.Abs(cur.value.value - lift) > 0.5f)
                    openPanel.style.bottom = lift;
                _liftedPanel = openPanel;
            }

            // A landscape side sheet covers the right edge where the compass sits (it was on the Research panel's
            // Biology tab and the Builder's Special tab): move it onto the map just left of the sheet. In portrait the
            // menus and the building card fill the screen under the top bar, so there is no map beside them: the compass
            // sat on their tabs (2026-12-10). It hides while such a panel covers it and comes back when the panel closes.
            float compassRight = sized ? CompassRightBeside(frame, rect) : float.NaN;
            if (_compass != null && !SameInset(compassRight, _compassRight))
            {
                _compassRight = compassRight;
                if (float.IsNaN(compassRight)) _compass.style.right = StyleKeyword.Null;
                else _compass.style.right = compassRight;
            }
            if (_compass != null)
            {
                var hud = _hudFrame.worldBound;
                var c   = _compass.worldBound;
                var compassRect = new Rect(c.x - hud.x, c.y - hud.y, c.width, c.height);
                bool covered = (sized && float.IsNaN(compassRight) && CompassCovered(rect, compassRect)) || AnyModalOpen();
                var want = covered ? Visibility.Hidden : Visibility.Visible;
                if (_compass.resolvedStyle.visibility != want) _compass.style.visibility = covered ? Visibility.Hidden : StyleKeyword.Null;
            }
        }

        /// <summary>True when an open panel (frame coordinates) lies over the compass, so the compass would sit on its content.</summary>
        internal static bool CompassCovered(Rect panel, Rect compass) =>
            panel.width > 0f && panel.height > 0f && compass.width > 0f && compass.height > 0f && panel.Overlaps(compass);

        /// <summary>A popup is open: the compass peeked out beside the Cyclotron card (2026-12-10), so it hides too.</summary>
        bool AnyModalOpen()
        {
            foreach (var m in _modals)
                if (m != null && !m.ClassListContains("hidden") && m.resolvedStyle.display != DisplayStyle.None) return true;
            return false;
        }

        /// <summary>
        /// The compass's right inset beside an open side sheet (<paramref name="panel"/> docks on the left of the
        /// map), or NaN to leave it at its USS place: no panel, a bottom sheet, or no room beside the sheet.
        /// </summary>

        internal static float CompassRightBeside(Vector2 frame, Rect panel)
        {
            var dock = PanelDock.For(frame, panel, TopBarHeight, CompassSize, CompassSize + CompassGap);
            if (dock.Where != PanelDock.Side.Left) return float.NaN;
            return frame.x - panel.xMin + CompassGap;
        }

        /// <summary>The bottom inset that keeps an open menu clear of the tutorial dialogue, or NaN when it is not showing.</summary>
        float PanelLiftForDialogue(Vector2 frame)
        {
            if (_dialogueBox == null || _hudFrame == null || !IsShown(_dialogueBox)) return float.NaN;
            float top = _dialogueBox.worldBound.yMin - _hudFrame.worldBound.yMin;
            if (float.IsNaN(top) || top <= 0f || top >= frame.y) return float.NaN;
            return LiftAbove(frame.y, top);
        }

        /// <summary>A menu's bottom inset to end <see cref="PanelDock.Gap"/> above a piece whose top is at <paramref name="pieceTop"/>.</summary>
        internal static float LiftAbove(float frameHeight, float pieceTop) => frameHeight - pieceTop + PanelDock.Gap;

        static bool IsShown(VisualElement e)
        {
            for (var p = e; p != null; p = p.parent)
                if (p.resolvedStyle.display == DisplayStyle.None || p.ClassListContains("hidden")) return false;
            return e.layout.height > 0f;
        }

        static bool SameInset(float a, float b) => float.IsNaN(a) ? float.IsNaN(b) : !float.IsNaN(b) && Mathf.Abs(a - b) < 0.5f;
    }
}
