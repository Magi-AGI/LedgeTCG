using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeTCG.Demo
{
    /// Mouse-first playtest input (v3), answering Lake's note that cycling a
    /// list with F/Tab/Enter is not good enough:
    ///
    ///   LEFT-CLICK a card   -> select it as the SOURCE. Legal attack
    ///                          targets (corner brackets) and legal move
    ///                          hexes (arrows) light up at once (v9).
    ///   LEFT-CLICK elsewhere-> deselect, harmlessly.
    ///   RIGHT-CLICK a space -> resolve that (source, target) pair:
    ///                            0 legal actions -> nothing happens
    ///                            1 legal action  -> it happens, immediately,
    ///                                               with no confirmation
    ///                            2+ legal actions-> a small menu opens and
    ///                                               NOTHING mutates until a
    ///                                               row is clicked
    ///   ESC                 -> cancel an open menu, no mutation; with no
    ///                          menu open, deselect the current source.
    ///
    /// MOVEMENT (v9). The source card's own hex still offers the posture
    /// ladder — [ STAND ] / [ KNEEL ], in place, never labelled MOVE — and
    /// since CP024 each EMPTY touching hex on the card's own board is a real
    /// MOVE destination: right-clicking it steps the card there through
    /// LedgeRules.ApplyMoveCard, spending the same single free move. Which
    /// hexes qualify is LedgeMovement's answer, asked through the option
    /// source; nothing here re-derives it.
    ///
    /// NO RULE LIVES HERE, same contract as LedgeFightDemo. The option list
    /// comes from ILedgeActionOptionSource (production: a query of
    /// LedgeFightMatcher + the same orientation/free-move predicates
    /// LedgeRules gates on), and execution goes back through
    /// LedgeMatchController.TryFight / TryApply into LedgeRules. The matcher
    /// still decides Fight target legality and ApplyFight still re-checks it,
    /// so this component can only ever submit something the engine already
    /// agreed to — and when the engine refuses anyway, that refusal is
    /// reported rather than hidden.
    ///
    /// Why it cohabits with LedgeFightDemo rather than replacing it: the
    /// demo owns the scenario, the card loading and the HUD text, and all of
    /// that is proven by the existing PlayMode suite. This component adds an
    /// input path beside the keyboard one. The keyboard path still works —
    /// F/Tab/Enter are untouched — and the two cannot fight over state
    /// because this one holds only a selection and submits through the same
    /// controller.
    [RequireComponent(typeof(LedgeMatchController))]
    public sealed class LedgeMouseDemo : MonoBehaviour
    {
        public const string ControlHint =
            "LEFT-CLICK a card to select   RIGHT-CLICK a bracketed card to attack "
            + "or an arrowed hex to move   ESC closes a menu / deselects";

        [Header("Mouse demo")]
        [Tooltip("Master switch. False leaves the mouse path entirely out of the loop, "
                 + "so the scene behaves exactly as it did before this component existed.")]
        public bool EnableMouse = true;

        [Tooltip("Draws the on-board highlight rings/glyphs. Off = state only.")]
        public bool ShowOverlay = true;

        private LedgeMatchController controller;
        private LedgeFightDemo demo;
        private LedgeMouseOverlay overlay;
        private LedgeContextMenu menu;
        private LedgeMouseHud hud;
        private LedgeBoardZoom zoom;
        private LedgeHoverTip hoverTip;
        private Camera cam;

        private ILedgeActionOptionSource optionSource = new LedgeRulesActionOptionSource();

        private bool hasSelection;
        private LedgeCardId selectedId;
        private LedgePosition selectedPosition;

        private readonly List<LedgeBoardMarker> markers = new();
        private readonly List<LedgeActionOption> scratch = new();
        private readonly List<LedgeActionOption> pending = new();
        private readonly StringBuilder sb = new();

        private string statusLine = string.Empty;
        private int executedActionCount;

        // v8 pre-commit "why" for the space under the cursor (ask C). The
        // reason is recomputed only when the hovered space or anything it
        // depends on changes (hoverStamp), never every frame.
        private readonly List<LedgeActionOption> hoverScratch = new();
        private bool hasHover;
        private bool hoverShown;
        private LedgePosition hoverPosition;
        private int hoverStamp;
        private LedgeTargetReason hoverReason = LedgeTargetReason.Nothing;
        private LedgeTargetReason lastRefusal = LedgeTargetReason.Nothing;
        private readonly List<Rect> cardScreenRects = new();

        /// Cheap scalar digest of everything the marker set depends on, so a
        /// board change made by a NON-mouse path (the still-live keyboard
        /// F/Tab/Enter path, or anything else that mutates through the
        /// controller) cannot leave stale highlights on screen.
        ///
        /// A stamp rather than an unconditional recompute because
        /// RefreshMarkers asks the matcher and LedgeMovement, and both
        /// ALLOCATE — doing it every frame would churn the heap for no
        /// reason. The stamp is read every frame; the recompute only runs
        /// when it actually moved.
        private int markerStateStamp;

        // ---- Read-only surface for tests, tooling and the smoke run ----

        public LedgeMatchController Controller => controller;
        public LedgeMouseOverlay Overlay => overlay;
        public LedgeContextMenu Menu => menu;
        public LedgeMouseHud Hud => hud;
        public string HudText => hud != null ? hud.Text : string.Empty;
        public Camera BoardCamera => cam;

        /// The board camera (wheel zoom, WASD pan and middle-drag rotate/tilt
        /// since v11, R reset).
        /// Camera-only: see LedgeBoardZoom. Null when the mouse path is
        /// disabled.
        public LedgeBoardZoom Zoom => zoom;

        public bool HasSelection => hasSelection;
        public LedgeCardId SelectedId => selectedId;
        public LedgePosition SelectedPosition => selectedPosition;

        /// The marker set currently advising the player. Recomputed from the
        /// rules on every selection change and after every executed action,
        /// so it can never show a stale or used target.
        public IReadOnlyList<LedgeBoardMarker> Markers => markers;

        /// How many actions this component has actually submitted and had
        /// accepted. The double-apply guard: a sole-option right-click must
        /// raise this by exactly one.
        public int ExecutedActionCount => executedActionCount;

        public bool IsMenuOpen => menu != null && menu.IsOpen;

        /// v8: the hover tooltip (null with ShowOverlay off).
        public LedgeHoverTip HoverTip => hoverTip;

        /// v8: true while the cursor is over a board space.
        public bool HasHover => hasHover;

        /// v8: the board space under the cursor (valid while HasHover).
        public LedgePosition HoverPosition => hoverPosition;

        /// v8: why the selected card can or cannot act on the hovered space,
        /// from LedgeTargetReasons (which reads the rules, never restates
        /// them). Nothing when not hovering.
        public LedgeTargetReason HoverReason => hoverReason;

        /// v8: the explanation attached to the most recent right-click that
        /// found no legal action.
        public LedgeTargetReason LastRefusal => lastRefusal;

        /// One line describing the last thing that happened, including an
        /// explicit "no legal action" when a right-click found nothing.
        public string StatusLine => statusLine;

        /// Swaps the option provider. TEST SEAM ONLY.
        ///
        /// It exists because the shipped rules currently yield at most ONE
        /// legal action per (source, target) pair for a card that still holds
        /// its free movement on a NEIGHBOURING space — Fight. The multi-option
        /// arm is reachable in production on the source's OWN space (Move Up
        /// and Move Down are both legal for a kneeling card that has not
        /// moved), and that real case is what the demo scenario exercises
        /// after one Fight. The seam lets a test also drive a 3-option menu
        /// without inventing a rule, and is never used by the shipped player.
        public void SetOptionSourceForTesting(ILedgeActionOptionSource source)
        {
            optionSource = source ?? new LedgeRulesActionOptionSource();
            RefreshMarkers();
        }

        // ---- Lifecycle ----

        private void Awake()
        {
            controller = GetComponent<LedgeMatchController>();
            demo = GetComponent<LedgeFightDemo>();
        }

        private void Start()
        {
            if (!EnableMouse) return;
            controller.Initialize();
            cam = ResolveCamera();

            if (ShowOverlay)
            {
                overlay = gameObject.AddComponent<LedgeMouseOverlay>();
                menu = gameObject.AddComponent<LedgeContextMenu>();
                hud = gameObject.AddComponent<LedgeMouseHud>();
                hud.Build();
                hoverTip = gameObject.AddComponent<LedgeHoverTip>();
                hoverTip.Build();
            }
            BindZoom();
            statusLine = "Click one of your cards to begin.";
            RefreshMarkers();
            RefreshHud();
        }

        /// v5: arms the player zoom against the board camera's authored pose,
        /// which becomes the overview the zoom always returns to. Added at
        /// runtime like the overlay/menu/HUD, so Match.unity needs no edit.
        private void BindZoom()
        {
            if (zoom == null) zoom = GetComponent<LedgeBoardZoom>();
            if (zoom == null) zoom = gameObject.AddComponent<LedgeBoardZoom>();
            zoom.Bind(cam, controller, IsPointerOverHud, () => IsMenuOpen);
        }

        /// True when `screenPoint` is over a HUD panel's reserved gutter. At
        /// the overview the board never reaches it; once zoomed in, board
        /// geometry can sit underneath the panels, so a click or scroll there
        /// must be treated as a HUD interaction, not a board one.
        public bool IsPointerOverHud(Vector2 screenPoint)
        {
            bool anyHud = hud != null || (demo != null && demo.Hud != null);
            return anyHud && LedgeHudGutter.Contains(screenPoint, Screen.width, Screen.height);
        }

        /// EDIT-MODE CAPTURE SEAM ONLY — never called by the shipped player.
        ///
        /// `cam` is resolved in Start, which edit mode never runs, so every
        /// TryGetScreenPointFor/TryPick call returns false against a null
        /// camera and an offscreen capture of the SELECTED and MENU-ARMED
        /// states would silently degrade to the idle frame. Takes the camera
        /// explicitly so the capture injects the exact camera it renders
        /// from, rather than hoping Camera.main is tagged in edit mode.
        ///
        /// Mirrors Start's body otherwise, and is safe to call twice.
        public void EditorBootstrapForCapture(Camera captureCamera)
        {
            if (controller == null) controller = GetComponent<LedgeMatchController>();
            if (demo == null) demo = GetComponent<LedgeFightDemo>();
            if (!EnableMouse) return;

            controller.Initialize();
            cam = captureCamera != null ? captureCamera : ResolveCamera();

            if (ShowOverlay)
            {
                if (overlay == null) overlay = gameObject.AddComponent<LedgeMouseOverlay>();
                if (menu == null) menu = gameObject.AddComponent<LedgeContextMenu>();
                if (hud == null) hud = gameObject.AddComponent<LedgeMouseHud>();
                hud.Build();
                if (hoverTip == null) hoverTip = gameObject.AddComponent<LedgeHoverTip>();
                hoverTip.Build();
            }
            BindZoom();
            statusLine = "Click one of your cards to begin.";
            RefreshMarkers();
            RefreshHud();
        }

        private Camera ResolveCamera()
        {
            if (Camera.main != null) return Camera.main;
            var found = Object.FindFirstObjectByType<Camera>();
            if (found == null)
                Debug.LogWarning("[LedgeMouseDemo] No camera in the scene; "
                                 + "mouse picking is unavailable.");
            return found;
        }

        // ---- Input ----

        private void Update()
        {
            if (!EnableMouse) return;

            var kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.escapeKey.wasPressedThisFrame)
                {
                    if (IsMenuOpen)
                    {
                        CancelMenu("Menu cancelled (Esc) — nothing changed.");
                        RefreshHud();
                        return;
                    }
                    // FIX E: Esc with no menu open is the player's reflex for
                    // "never mind" — deselect instead of doing nothing. Still
                    // a pure query: no mutation, and LedgeFightDemo's own
                    // Escape-to-quit is untouched (it already defers while a
                    // menu is open, and quitting is inert in batchmode).
                    if (hasSelection)
                    {
                        ClearSelection("Selection cleared (Esc) — nothing changed.");
                        RefreshHud();
                        return;
                    }
                }

                // FIX C: the legacy keyboard action path (LedgeFightDemo's
                // F/Tab/Enter) is NOT gated on IsMenuOpen, so Enter could
                // mutate the board while this component still held a
                // `pending` option list captured BEFORE that mutation.
                // LedgeRules re-validates everything, so the worst case was a
                // legal-but-unintended action rather than an illegal one —
                // but a stale list must not be actionable at all. Cancel the
                // menu first and let the keypress fall through to
                // LedgeFightDemo as normal.
                if (IsMenuOpen && KeyboardActionPressed(kb))
                {
                    CancelMenu("Menu cancelled (keyboard action used) — "
                               + "the option list was recomputed.");
                    RefreshHud();
                    return;
                }
            }

            var mouse = Mouse.current;
            if (mouse != null)
            {
                if (mouse.leftButton.wasPressedThisFrame)
                    HandleLeftClick(mouse.position.ReadValue());
                else if (mouse.rightButton.wasPressedThisFrame)
                    HandleRightClick(mouse.position.ReadValue());
            }

            // FIX D: a mutation that did NOT come through this component
            // (keyboard Fight, anything else on the controller) would
            // otherwise leave the cached marker list — and therefore the
            // on-board highlights and the HUD listing them — describing a
            // board that no longer exists.
            SyncMarkersToBoardState();

            UpdateHover(mouse);

            RefreshHud();
        }

        /// v8 (ask C): explain the space under the cursor BEFORE anything is
        /// clicked. A pure query — it reads the option source and the rules'
        /// own diagnostics and mutates nothing, not even the selection.
        ///
        /// Shown for cards and for the selected card's own space; an empty
        /// hex stays quiet on hover (a right-click on it still explains
        /// itself) so the tip is not flickering across every empty space.
        /// Hidden while a menu is open, while a middle-drag turns the view,
        /// and over the HUD.
        private void UpdateHover(Mouse mouse)
        {
            var state = controller != null ? controller.State : null;
            if (mouse == null || state == null || cam == null) { ClearHover(); return; }

            var p = mouse.position.ReadValue();
            bool onScreen = p.x >= 0f && p.y >= 0f && p.x <= Screen.width && p.y <= Screen.height;
            if (!onScreen || IsMenuOpen || (zoom != null && zoom.IsOrbiting)
                || !TryPickSpace(p, out var pos))
            {
                ClearHover();
                return;
            }

            int stamp;
            unchecked { stamp = ComputeMarkerStateStamp() * 31 + StampForSpace(state, pos); }
            if (!hasHover || stamp != hoverStamp || pos != hoverPosition)
            {
                hoverScratch.Clear();
                if (hasSelection) optionSource.Collect(controller, selectedId, pos, hoverScratch);
                hoverReason = LedgeTargetReasons.Explain(
                    controller, hasSelection, selectedId, pos, hoverScratch, NameOf);
                hoverPosition = pos;
                hoverStamp = stamp;
                hasHover = true;
                // v9: an empty hex speaks up only when it is a move question
                // worth answering (a legal step, or a touching hex the spent
                // free move can no longer reach) — not across every empty hex.
                hoverShown = hoverReason.Kind != LedgeReasonKind.None
                             && (state.GetSpaceAt(pos).IsOccupied
                                 || (hasSelection && pos == selectedPosition)
                                 || hoverReason.Kind == LedgeReasonKind.MoveLegal
                                 || hoverReason.Kind == LedgeReasonKind.MoveAlreadyUsed);
            }

            if (hoverTip == null) return;
            if (!hoverShown) { hoverTip.Hide(); return; }
            CollectCardScreenRects(state);
            // v9: keep the tip off the reticule labels too, not just the cards.
            tipAvoidRects.Clear();
            tipAvoidRects.AddRange(cardScreenRects);
            CollectLabelScreenRects(tipAvoidRects);
            hoverTip.Show(hoverReason.Text, p, tipAvoidRects);
        }

        private readonly List<Rect> tipAvoidRects = new();

        /// The on-screen rectangles of the reticule labels the overlay drew.
        private void CollectLabelScreenRects(List<Rect> into)
        {
            if (overlay == null || controller == null) return;
            float y = controller.transform.position.y;
            var rects = overlay.VisibleLabelRects;
            for (int i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                if (r.width <= 0f || r.height <= 0f) continue;
                float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
                bool any = false;
                for (int cx = 0; cx < 2; cx++)
                    for (int cz = 0; cz < 2; cz++)
                    {
                        var sp = cam.WorldToScreenPoint(new Vector3(cx == 0 ? r.xMin : r.xMax, y, cz == 0 ? r.yMin : r.yMax));
                        if (sp.z <= 0f) continue;
                        any = true;
                        xMin = Mathf.Min(xMin, sp.x); xMax = Mathf.Max(xMax, sp.x);
                        yMin = Mathf.Min(yMin, sp.y); yMax = Mathf.Max(yMax, sp.y);
                    }
                if (any) into.Add(Rect.MinMaxRect(xMin, yMin, xMax, yMax));
            }
        }

        /// The on-screen footprint of every seated card, so the tip can sit
        /// where it hides none of them. A square of the card's longer side, so
        /// a kneeling (turned) card is covered too.
        private void CollectCardScreenRects(LedgeGameState state)
        {
            cardScreenRects.Clear();
            float half = Mathf.Max(LedgeCardView.WidthUnits, LedgeCardView.HeightUnits) * 0.5f;
            foreach (var kv in state.CardStates)
            {
                if (!controller.TryGetSpaceWorldPosition(kv.Value.Position, out var w)) continue;
                float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;
                bool any = false;
                for (int sx = -1; sx <= 1; sx += 2)
                    for (int sz = -1; sz <= 1; sz += 2)
                    {
                        var sp = cam.WorldToScreenPoint(w + new Vector3(sx * half, 0f, sz * half));
                        if (sp.z <= 0f) continue;
                        any = true;
                        xMin = Mathf.Min(xMin, sp.x); xMax = Mathf.Max(xMax, sp.x);
                        yMin = Mathf.Min(yMin, sp.y); yMax = Mathf.Max(yMax, sp.y);
                    }
                if (any) cardScreenRects.Add(Rect.MinMaxRect(xMin, yMin, xMax, yMax));
            }
        }

        /// The card footprints the hover tip last avoided (screen pixels).
        public IReadOnlyList<Rect> CardScreenRects => cardScreenRects;

        private void ClearHover()
        {
            hasHover = false;
            hoverShown = false;
            hoverReason = LedgeTargetReason.Nothing;
            hoverTip?.Hide();
        }

        /// The keys LedgeFightDemo acts on. Escape is excluded: it is handled
        /// above as this component's own cancel.
        private static bool KeyboardActionPressed(Keyboard kb) =>
            kb.fKey.wasPressedThisFrame
            || kb.tabKey.wasPressedThisFrame
            || kb.enterKey.wasPressedThisFrame
            || kb.numpadEnterKey.wasPressedThisFrame;

        /// Recomputes the markers only when the board they describe actually
        /// changed. Deliberately NOT an unconditional per-frame refresh:
        /// RefreshMarkers asks the matcher and LedgeMovement, and both
        /// allocate.
        private void SyncMarkersToBoardState()
        {
            if (ComputeMarkerStateStamp() == markerStateStamp) return;
            RefreshMarkers();
        }

        /// Everything an advisory marker is derived from, folded into one int:
        /// whose turn it is, which step, the selected card's own position /
        /// orientation / spent-move flag, and EVERY space's occupancy and
        /// counters (v9: Fight reach now spans the whole opposing front row
        /// and moves read the touching hexes, so a neighbour list is no
        /// longer enough — and two 7x7 boards are cheap to fold).
        ///
        /// ALLOCATION-FREE on purpose. It reads state only — no matcher query
        /// — with index loops over the zones' own space arrays.
        private int ComputeMarkerStateStamp()
        {
            var state = controller != null ? controller.State : null;
            if (state == null) return 0;

            unchecked
            {
                int h = 17;
                h = h * 31 + state.TurnNumber;
                h = h * 31 + (int)state.TurnStep;
                h = h * 31 + state.ActivePlayerIndex;
                h = h * 31 + (state.IsGameOver ? 1 : 0);
                h = h * 31 + (hasSelection ? 1 : 0);
                if (!hasSelection) return h;

                h = h * 31 + selectedId.Value;
                if (!state.TryGetCardState(selectedId, out var source))
                    return h * 31 + 7;

                h = h * 31 + source.Position.ZoneId;
                h = h * 31 + source.Position.SpaceId;
                h = h * 31 + (int)source.Orientation;
                h = h * 31 + (source.HasUsedFreeMove ? 1 : 0);
                // v10: range (dev control) and the board build both change
                // what is in reach.
                h = h * 31 + source.Range;
                h = h * 31 + controller.BoardVersion;

                var zones = state.Zones;
                for (int z = 0; z < zones.Count; z++)
                {
                    var spaces = zones[z].Grid.Spaces;
                    for (int i = 0; i < spaces.Count; i++)
                    {
                        var space = spaces[i];
                        h = h * 31 + space.Cards.Count;
                        if (space.Cards.IsEmpty) continue;
                        h = h * 31 + space.Cards.Top.Value;
                        // v10: energy lives on the card, and it now decides
                        // the predicted outcome on every attack label.
                        if (state.TryGetCardState(space.Cards.Top, out var top))
                        {
                            h = h * 31 + top.Energy.DarkCount;
                            h = h * 31 + top.Energy.LightCount;
                            h = h * 31 + (int)top.Orientation;
                        }
                    }
                }

                return h;
            }
        }

        private static int StampForSpace(LedgeGameState state, LedgePosition pos)
        {
            var space = state.GetSpaceAt(pos);
            unchecked
            {
                int h = pos.ZoneId * 397 ^ pos.SpaceId;
                h = h * 31 + space.Cards.Count;
                if (!space.Cards.IsEmpty)
                {
                    h = h * 31 + space.Cards.Top.Value;
                    if (state.TryGetCardState(space.Cards.Top, out var top))
                    {
                        h = h * 31 + top.Energy.DarkCount;
                        h = h * 31 + top.Energy.LightCount;
                    }
                }
                return h;
            }
        }

        private void RefreshHud()
        {
            if (hud == null) return;
            hud.Text = BuildStatusText();
        }

        /// Left-click. While a menu is open, a left-click is the CHOICE (on a
        /// row) or the CANCEL (anywhere else) — a menu must not be bypassed
        /// by a stray board click, or the player would act on a target they
        /// were still deciding about.
        public void HandleLeftClick(Vector2 screenPoint)
        {
            if (IsMenuOpen)
            {
                if (menu.TryHitTest(screenPoint, out int row))
                {
                    ChooseMenuOption(row);
                    return;
                }
                CancelMenu("Menu cancelled (clicked away) — nothing changed.");
                return;
            }

            if (!TryPickSpace(screenPoint, out var picked))
            {
                ClearSelection("Nothing there — selection cleared.");
                return;
            }

            var state = controller.State;
            var space = state.GetSpaceAt(picked);
            if (space.Cards.IsEmpty)
            {
                ClearSelection($"zone {picked.ZoneId} space {picked.SpaceId} is empty "
                               + "— selection cleared.");
                return;
            }

            var topId = space.Cards.Top;

            // Re-clicking the selected card deselects: the cheapest possible
            // "I changed my mind", and it costs nothing.
            if (hasSelection && topId.Equals(selectedId))
            {
                ClearSelection($"Deselected {NameOf(topId)}.");
                return;
            }

            if (!state.TryGetCardState(topId, out var cardState))
            {
                ClearSelection("That card is not on the grid — selection cleared.");
                return;
            }

            // Selecting is a pure query, so selecting an opponent's card is
            // allowed and simply yields no actions. Say so rather than
            // silently refusing, which reads as a broken click.
            hasSelection = true;
            selectedId = topId;
            selectedPosition = cardState.Position;

            statusLine = cardState.OwnerIndex == state.ActivePlayerIndex
                ? $"Selected {NameOf(topId)} at zone {picked.ZoneId} space {picked.SpaceId}. "
                  + "Right-click a highlighted space or card."
                : $"Selected {NameOf(topId)} — it belongs to "
                  + $"{state.Players[cardState.OwnerIndex].DisplayName}, so you cannot act with it.";

            RefreshMarkers();
        }

        /// Right-click. The three-arm dispatch, derived entirely from the
        /// option source.
        public void HandleRightClick(Vector2 screenPoint)
        {
            if (IsMenuOpen)
            {
                CancelMenu("Menu cancelled — nothing changed.");
                return;
            }
            if (!hasSelection)
            {
                statusLine = "Select a card with LEFT-click first.";
                return;
            }
            if (!TryPickSpace(screenPoint, out var target))
            {
                statusLine = "Right-clicked off the board — nothing changed.";
                return;
            }

            CollectOptions(target, scratch);

            if (scratch.Count == 0)
            {
                // v8: say WHY, from the same explanation the hover tip shows.
                lastRefusal = LedgeTargetReasons.Explain(
                    controller, true, selectedId, target, scratch, NameOf);
                statusLine = $"No legal action for {NameOf(selectedId)} on zone "
                             + $"{target.ZoneId} space {target.SpaceId} — nothing changed. "
                             + $"Why: {lastRefusal.Text}";
                return;
            }

            if (scratch.Count == 1)
            {
                Execute(scratch[0]);
                return;
            }

            // FIX B: with ShowOverlay=false there IS no menu component, so
            // `menu?.Open(...)` silently did nothing while the status line
            // still told the player "click one". Nothing mutated, but the
            // choice was unreachable and the message was a lie. Say so, and
            // leave nothing half-armed.
            if (menu == null)
            {
                pending.Clear();
                statusLine = $"{scratch.Count} legal actions for {NameOf(selectedId)} on zone "
                             + $"{target.ZoneId} space {target.SpaceId}, but the choice menu is "
                             + "unavailable in this configuration (overlay disabled) — nothing "
                             + "changed. Use the keyboard path, or enable ShowOverlay.";
                return;
            }

            pending.Clear();
            for (int i = 0; i < scratch.Count; i++) pending.Add(scratch[i]);
            menu.Open(
                screenPoint, pending,
                $"{NameOf(selectedId)} -> zone {target.ZoneId} space {target.SpaceId}"
                + $"   ({pending.Count} legal actions)");
            statusLine = $"{pending.Count} legal actions — click one, or click away to cancel. "
                         + "Nothing has changed yet.";
        }

        /// Executes the chosen row. The ONLY mutating path in this component
        /// besides a sole-option right-click.
        public void ChooseMenuOption(int index)
        {
            if (!IsMenuOpen) return;
            if (index < 0 || index >= pending.Count)
            {
                CancelMenu("Menu cancelled — nothing changed.");
                return;
            }
            var option = pending[index];
            menu.Close();
            Execute(option);
        }

        public void CancelMenu(string reason)
        {
            menu?.Close();
            pending.Clear();
            statusLine = reason;
            RefreshMarkers();
        }

        // ---- Execution ----

        private void Execute(LedgeActionOption option)
        {
            var state = controller.State;
            if (state == null) return;

            string sourceName = NameOf(option.SourceId);
            var beforeOrientation = state.TryGetCardState(option.SourceId, out var before)
                ? before.Orientation : LedgeOrientation.FaceUpUpright;

            bool accepted;
            string what;

            if (option.Kind == LedgeActionKind.Fight)
            {
                // Through the controller's own Fight entry point, which builds
                // a LedgeFightAction and routes it to LedgeRules.ApplyFight —
                // where matcher membership is re-checked. Nothing here
                // bypasses that.
                var occupantSpace = state.GetSpaceAt(option.Target);
                string targetName = occupantSpace.Cards.IsEmpty
                    ? "the space"
                    : NameOf(occupantSpace.Cards.Top);
                accepted = controller.TryFight(option.SourceId, option.Target);
                what = $"Fight {sourceName} -> {targetName} "
                       + $"(zone {option.Target.ZoneId} space {option.Target.SpaceId})";
            }
            else
            {
                var action = option.BuildMoveAction(state.ActivePlayerIndex);
                if (action == null)
                {
                    statusLine = $"{option.Kind} is not a submittable action — nothing changed.";
                    return;
                }
                var fromPos = before != null ? before.Position : option.Target;
                accepted = controller.TryApply(action);
                what = option.Kind == LedgeActionKind.Step
                    ? $"Move {sourceName} one hex {LedgeRulesActionOptionSource.StepWords(option.StepDirection)} "
                      + $"(zone {fromPos.ZoneId} space {fromPos.SpaceId} -> "
                      + $"zone {option.Target.ZoneId} space {option.Target.SpaceId})"
                    : $"{option.Kind} {sourceName}";
            }

            if (!accepted)
            {
                // The engine had the last word. Report it instead of pretending
                // the click worked.
                statusLine = $"REFUSED: {what}. Nothing changed — the engine rejected it.";
                RefreshMarkers();
                return;
            }

            executedActionCount++;

            var afterOrientation = state.TryGetCardState(option.SourceId, out var after)
                ? after.Orientation : beforeOrientation;

            sb.Clear();
            sb.Append("DONE: ").Append(what).Append('.');
            if (afterOrientation != beforeOrientation)
                sb.Append("  ").Append(sourceName).Append(": ")
                  .Append(LedgeFightDemo.Word(beforeOrientation)).Append(" -> ")
                  .Append(LedgeFightDemo.Word(afterOrientation)).Append('.');
            if (option.Kind == LedgeActionKind.Step)
                sb.Append("  Free move used — no more moves or posture changes for ")
                  .Append(sourceName).Append(" this turn.");
            if (option.Kind == LedgeActionKind.Fight && state.LastFight != null)
                sb.Append("  ").Append(LedgeTargetReasons.DescribeExecutedFight(state, state.LastFight, NameOf));
            statusLine = sb.ToString();

            // The selected card may have been destroyed by its own Fight's
            // breach resolution (a stacked space clears), so re-validate the
            // selection against the post-action state rather than assuming it
            // survived.
            if (!state.TryGetCardState(selectedId, out var stillThere))
            {
                hasSelection = false;
                statusLine += "  (the selected card is no longer on the grid)";
            }
            else
            {
                selectedPosition = stillThere.Position;
            }

            // Keep the keyboard HUD honest about the board this just changed.
            demo?.OpenOrRefreshTargets();
            RefreshMarkers();
        }

        // ---- Advice (markers) ----

        /// Recomputes the marker set by ASKING the rules about every space the
        /// selection could act on (v9):
        ///
        ///   * its own space — the posture ladder (SOURCE);
        ///   * every LEGAL FIGHT TARGET the matcher lists — anywhere in reach,
        ///     not just the neighbours, since Lake dropped the same-column
        ///     limit (CP024) — each marked with its preference place, and
        ///     TIED targets marked as tied (LedgeFightMatcher.PreferencePlaceOf);
        ///   * every hex LedgeMovement lets it STEP into (MOVE);
        ///   * any occupied touching hex with no action (NoAction), so "I
        ///     clicked and nothing happened" has a visible explanation.
        ///
        /// Every marker is kept only if the option source (the very list a
        /// right-click executes) offers an action there — so a marker can
        /// never advertise something the engine would then refuse.
        public void RefreshMarkers()
        {
            markers.Clear();
            if (!EnableMouse || controller == null)
            {
                markerStateStamp = ComputeMarkerStateStamp();
                overlay?.Hide();
                return;
            }
            var state = controller.State;
            if (state == null || !hasSelection
                || !state.TryGetCardState(selectedId, out var source))
            {
                markerStateStamp = ComputeMarkerStateStamp();
                overlay?.Hide();
                return;
            }

            // The source's own space: the ORIENTATION LADDER (posture in
            // place). Never labelled MOVE — a card's own hex is not a
            // destination.
            CollectOptions(source.Position, scratch);
            markers.Add(new LedgeBoardMarker(
                source.Position,
                scratch.Count > 0 ? LedgeMarkerKind.SourceWithMove : LedgeMarkerKind.Source,
                scratch.Count > 0
                    ? $"[[ SOURCE ]] {OrientationLabelFor(scratch)}"
                    : "[[ SOURCE ]]",
                scratch.Count));

            // Every legal Fight target, in the matcher's order.
            var candidates = controller.GetFightTargets(selectedId);
            for (int i = 0; i < candidates.Count; i++)
            {
                var pos = candidates[i].Position;
                CollectOptions(pos, scratch);
                if (!Contains(scratch, LedgeActionKind.Fight)) continue;
                int place = LedgeFightMatcher.PreferencePlaceOf(candidates, i, out int sharedBy);
                var kind = ClassifyTarget(state, source, pos);
                markers.Add(new LedgeBoardMarker(pos, kind,
                    AttackLabel(kind, place, sharedBy, candidates.Count, candidates[i].Outcome),
                    scratch.Count, place, sharedBy, null));
            }

            // Every hex the free move can step into.
            var steps = LedgeMovement.GetSteps(state, selectedId);
            for (int i = 0; i < steps.Count; i++)
            {
                var pos = steps[i].Destination;
                CollectOptions(pos, scratch);
                if (!Contains(scratch, LedgeActionKind.Step)) continue;
                markers.Add(new LedgeBoardMarker(pos, LedgeMarkerKind.Move, "MOVE HERE",
                    scratch.Count, 0, 0, source.Position));
            }

            // Occupied touching hexes that offer nothing, so the silence is
            // explained. Only touching ones: marking every card on the board
            // would bury the real cues.
            var zone = ZoneOf(state, source.Position.ZoneId);
            if (zone != null)
            {
                var neighbours = zone.Grid.Neighbors(source.Position.SpaceId);
                for (int n = 0; n < neighbours.Count; n++)
                {
                    var pos = new LedgePosition(zone.Index, neighbours[n]);
                    if (!state.GetSpaceAt(pos).IsOccupied || HasMarker(pos)) continue;
                    CollectOptions(pos, scratch);
                    if (scratch.Count == 0)
                        markers.Add(new LedgeBoardMarker(
                            pos, LedgeMarkerKind.NoAction, "- no action -", 0));
                }
            }

            if (ShowOverlay && overlay != null)
            {
                overlay.Show(controller, markers);
                // v10: the faint THREAT BAND — every space across the seam the
                // selected card reaches with its range, empty ones included.
                overlay.ShowBand(controller,
                    LedgeFightReach.BandOf(state, source.Position, source.Range));
            }
            markerStateStamp = ComputeMarkerStateStamp();
        }

        /// v10: the band the selected card would draw right now (for tests and
        /// the smoke run) — the same query RefreshMarkers hands the overlay.
        public IReadOnlyList<LedgePosition> CurrentBand()
        {
            var state = controller != null ? controller.State : null;
            if (state == null || !hasSelection || !state.TryGetCardState(selectedId, out var source))
                return System.Array.Empty<LedgePosition>();
            return LedgeFightReach.BandOf(state, source.Position, source.Range);
        }

        /// v10 DEV CONTROL: flips the selected card's Fight range 1 <-> 2 so
        /// range 2 can be seen next to range 1. Runtime only — no card asset
        /// changes. Returns false (and says why) with nothing selected.
        public bool ToggleSelectedRange()
        {
            var state = controller != null ? controller.State : null;
            if (state == null || !hasSelection || !state.TryGetCardState(selectedId, out var card))
            {
                statusLine = "Range toggle: select a card first (left-click it), then press 3.";
                return false;
            }
            int before = card.Range;
            int after = before == 1 ? 2 : 1;
            state.SetCardRange(selectedId, after);
            statusLine = $"DEV: {NameOf(selectedId)} range {before} -> {after}. The faint amber hexes "
                         + "show every space it reaches; range counts rows from each side's front line.";
            RefreshMarkers();
            return true;
        }

        /// v10: the controller rebuilt the board (a demo layout). Everything
        /// this component cached about the old board is dropped.
        public void OnBoardRebuilt(string reason)
        {
            if (IsMenuOpen) CancelMenu(reason);
            hasSelection = false;
            ClearHover();
            statusLine = reason;
            RefreshMarkers();
        }

        private static bool Contains(List<LedgeActionOption> options, LedgeActionKind kind)
        {
            for (int i = 0; i < options.Count; i++)
                if (options[i].Kind == kind) return true;
            return false;
        }

        private bool HasMarker(LedgePosition pos)
        {
            for (int i = 0; i < markers.Count; i++)
                if (markers[i].Position == pos) return true;
            return false;
        }

        private static LedgeZone ZoneOf(LedgeGameState state, int zoneId)
        {
            var zones = state.Zones;
            for (int i = 0; i < zones.Count; i++)
                if (zones[i].Index == zoneId) return zones[i];
            return null;
        }

        /// Names the ladder move(s) actually on offer, in the player's words.
        ///
        /// MoveUp is "stand" and MoveDown is "kneel" because that is literally
        /// what the orientation ladder does to the card; when both are legal
        /// the marker says so rather than implying a destination hex.
        private static string OrientationLabelFor(List<LedgeActionOption> options)
        {
            bool up = false, down = false;
            for (int i = 0; i < options.Count; i++)
            {
                if (options[i].Kind == LedgeActionKind.MoveUp) up = true;
                else if (options[i].Kind == LedgeActionKind.MoveDown) down = true;
            }
            if (up && down) return "[ STAND / KNEEL ]";
            if (up) return "[ STAND ]";
            if (down) return "[ KNEEL ]";
            // Any other shape (a test seam provider, a future action kind) is
            // still reported honestly rather than mislabelled as movement.
            return $"[ ORIENT {options.Count} ]";
        }

        /// The on-board words for a legal Fight target (v9). With more than
        /// one target the label says where this one stands — and TIED targets
        /// say "tied", never first and second: their order is only the
        /// board-order tie-break (LedgeFightMatcher.IsTie), not a preference.
        public static string AttackLabel(
            LedgeMarkerKind kind, int place, int sharedBy, int targetCount, LedgeFightOutcome outcome)
        {
            var first = AttackLabel(kind, place, sharedBy, targetCount);
            // v10: the PREFERRED-OUTCOME CUE, on its own line under the target
            // label — a cue only; the bracket and the label stay either way.
            return outcome == null ? first : first + "\n" + LedgeFightMatcher.DescribeOutcome(outcome);
        }

        public static string AttackLabel(LedgeMarkerKind kind, int place, int sharedBy, int targetCount)
        {
            string what;
            switch (kind)
            {
                case LedgeMarkerKind.AttackConfusedAlly: what = "ATTACK YOUR OWN (confused)"; break;
                case LedgeMarkerKind.AttackNeutral: what = "ATTACK (neutral)"; break;
                default: what = "ATTACK"; break;
            }
            if (targetCount <= 1 || place <= 0) return $"<< {what} >>";
            string where = sharedBy > 1 ? $"tied {Ordinal(place)}" : $"{Ordinal(place)} pick";
            return $"<< {what} · {where} >>";
        }

        private static string Ordinal(int n)
        {
            switch (n)
            {
                case 1: return "1st";
                case 2: return "2nd";
                case 3: return "3rd";
                default: return $"{n}th";
            }
        }

        /// Which flavour of attack marker a legal Fight target deserves.
        ///
        /// Reads ownership and neutrality the same way LedgeAllegiance does,
        /// but ONLY to choose a glyph — legality was already settled by the
        /// option source. A confused attacker can reach its own ally (that is
        /// the documented behaviour of confusion, not a bug), and that case
        /// gets its own marker so the player is not surprised by friendly
        /// fire they technically asked for.
        private static LedgeMarkerKind ClassifyTarget(
            LedgeGameState state, LedgeCardState source, LedgePosition pos)
        {
            var space = state.GetSpaceAt(pos);
            bool anyEnemy = false;
            bool anyOwnAlly = false;

            for (int i = 0; i < space.Cards.Count; i++)
            {
                if (!state.TryGetCardState(space.Cards[i], out var occ)) continue;
                if (occ.Id.Equals(source.Id)) continue;
                bool neutral = state.Players[occ.OwnerIndex].IsNeutral;
                if (neutral) continue;
                if (occ.OwnerIndex == source.OwnerIndex) anyOwnAlly = true;
                else anyEnemy = true;
            }

            if (anyOwnAlly) return LedgeMarkerKind.AttackConfusedAlly;
            if (anyEnemy) return LedgeMarkerKind.Attack;
            return LedgeMarkerKind.AttackNeutral;
        }

        private void CollectOptions(LedgePosition target, List<LedgeActionOption> into)
        {
            optionSource.Collect(controller, selectedId, target, into);
        }

        /// The legal actions for an arbitrary (selected source, target) pair,
        /// as a fresh list. For tests and the smoke run; the hot paths reuse
        /// a scratch buffer.
        public IReadOnlyList<LedgeActionOption> OptionsFor(LedgePosition target)
        {
            var list = new List<LedgeActionOption>();
            if (!hasSelection) return list;
            optionSource.Collect(controller, selectedId, target, list);
            return list;
        }

        // ---- Helpers ----

        /// NO CLICK-THROUGH (v5). Zooming in lets the board extend underneath
        /// the HUD gutter, so a click on a HUD panel must not select or act on
        /// a card hidden behind it. A HUD click resolves exactly like a click
        /// on bare table did at the overview — where nothing in the gutter was
        /// ever pickable — so overview behaviour is unchanged.
        private bool TryPickSpace(Vector2 screenPoint, out LedgePosition position)
        {
            if (IsPointerOverHud(screenPoint))
            {
                position = default;
                return false;
            }
            return LedgeBoardPicker.TryPick(controller, cam, screenPoint, out position);
        }

        /// The screen point for a board space, so a test or smoke run can
        /// click a known card through the real input path rather than calling
        /// HandleLeftClick with a guessed coordinate.
        public bool TryGetScreenPointFor(LedgePosition position, out Vector2 screenPoint) =>
            LedgeBoardPicker.TryScreenPointFor(controller, cam, position, out screenPoint);

        private void ClearSelection(string reason)
        {
            hasSelection = false;
            statusLine = reason;
            RefreshMarkers();
        }

        private string NameOf(LedgeCardId id)
        {
            if (demo != null) return demo.DisplayNameOf(id);
            if (controller != null
                && controller.TryGetCardData(id, out var data)
                && data != null
                && !string.IsNullOrEmpty(data.displayName))
                return data.displayName;
            return $"Card#{id.Value}";
        }

        /// The mouse block appended to the Game-view readout.
        ///
        /// The per-marker `Highlights:` echo is COLLAPSED BY DEFAULT (v4): it
        /// duplicated, in text, the rings and glyphs already drawn on the
        /// board, one line per marker — so on a 7x7 board with a front-row
        /// selection it was the single largest contributor to HUD growth while
        /// telling the player nothing the board was not already showing. A
        /// count stays, and the full list returns with H.
        public string BuildStatusText()
        {
            sb.Clear();
            sb.Append("MOUSE: ").Append(ControlHint).Append('\n');
            // v5: the one-line zoom hint, with the live magnification so the
            // player can tell at a glance whether they are zoomed in.
            if (zoom != null && zoom.IsBound)
                sb.Append("ZOOM ").Append(zoom.MagnificationLabel).Append(": ")
                  .Append(LedgeBoardZoom.ControlHint).Append('\n');
            if (hasSelection) sb.Append("Selected: ").Append(NameOf(selectedId))
                                .Append(" at zone ").Append(selectedPosition.ZoneId)
                                .Append(" space ").Append(selectedPosition.SpaceId).Append('\n');
            else sb.Append("Selected: none").Append('\n');
            // v10: what the faint band means, with the card's live range.
            var st = controller != null ? controller.State : null;
            if (hasSelection && st != null && st.TryGetCardState(selectedId, out var sel))
                sb.Append("Faint amber hexes = everything it can reach: range ").Append(sel.Range)
                  .Append(", counted in rows from each side's front line (3 toggles range 1/2)").Append('\n');

            bool showDetail = demo != null && demo.ShowHelp;

            if (markers.Count > 0)
            {
                if (showDetail)
                {
                    sb.Append("Highlights:").Append('\n');
                    for (int i = 0; i < markers.Count; i++)
                        sb.Append("  ").Append(markers[i].Label)
                          .Append("  zone ").Append(markers[i].Position.ZoneId)
                          .Append(" space ").Append(markers[i].Position.SpaceId).Append('\n');
                }
                else
                {
                    sb.Append("Highlights on board: ").Append(markers.Count)
                      .Append("   (H for the list)").Append('\n');
                }
            }
            if (IsMenuOpen)
            {
                sb.Append("MENU OPEN (nothing committed):").Append('\n');
                var labels = menu.OptionLabels;
                for (int i = 0; i < labels.Count; i++)
                    sb.Append("  ").Append(i + 1).Append(". ").Append(labels[i]).Append('\n');
            }
            if (!string.IsNullOrEmpty(statusLine)) sb.Append(statusLine).Append('\n');
            return sb.ToString();
        }
    }
}
