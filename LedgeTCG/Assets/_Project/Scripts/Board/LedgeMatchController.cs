using System;
using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeTCG
{
    /// M3.3 hot-seat driver. Builds the game state, seats each player's
    /// core card on the grid, then routes keyboard input into LedgeAction
    /// dispatches that flow through LedgeRules.Apply. Views refresh after
    /// every accepted action. Rejected actions log a warning and leave
    /// state untouched. Once IsGameOver stamps, the winner is logged and
    /// further input is ignored.
    public sealed class LedgeMatchController : MonoBehaviour
    {
        [Header("Layout")]
        public float HexSize = 0.6f;
        public float CardThickness = 0.03f;
        public float ZoneGap = 0.5f;
        public float MoveDuration = 0.25f;

        [Header("Core Cards")]
        [Tooltip("Index 0 = Alice's core; index 1 = Bob's core. Missing entries render as grey placeholders. Ignored when Scenario is assigned.")]
        public List<LedgeCard> CoreCards = new();

        [Header("Scenario")]
        [Tooltip("Optional scripted starting state. When assigned, the scenario replaces the default 2-player / 2-zone / seated-cores setup.")]
        public LedgeScenario Scenario;

        [Header("Input")]
        public bool EnableInput = true;

        [Header("Presentation")]
        [Tooltip("v8: draw the two-zone board front-to-front, so the far player's front row is the "
                 + "row nearest the seam. Presentation only: rules, ids and adjacency are unchanged.")]
        public bool FrontRowsFaceTheSeam = true;

        [Tooltip("v8: gap between the two zones when they face front-to-front (replaces ZoneGap for "
                 + "that layout). Small enough that both front rows fit one close-up, large enough that "
                 + "the seam reads as a seam (the two rows' hex tips face each other across it).")]
        public float SeamGap = 0.15f;

        /// True when this match is drawn front-to-front across one seam.
        private bool FacingLayout => FrontRowsFaceTheSeam && state != null && state.Zones.Count == 2;

        public LedgeGameState State => state;
        public bool IsGameOver => state != null && state.IsGameOver;

        private static readonly LedgeCardId AliceCoreId = new(1);
        private static readonly LedgeCardId BobCoreId = new(2);

        /// Default zone dimensions for the no-scenario path.
        ///
        /// 7 ROWS IS CANONICAL (Magi Archive `Board_Layout`: "Each player has
        /// a 7-row zone"). 7 COLUMNS IS A PLAYTEST CHOICE — no primary source
        /// specifies a width anywhere, so this matches Lake's own "7x7"
        /// phrasing rather than inventing a different number.
        public const int DefaultZoneWidth = 7;
        public const int DefaultZoneHeight = 7;

        /// The core's space, derived from the grid instead of hardcoded.
        ///
        /// This was `const int CoreSpaceId = 4; // centre of a 3x3 zone`,
        /// which silently became the wrong space the moment the zone stopped
        /// being 3x3 — on a 7x7 grid id 4 is (col 4, row 0), a back-row corner
        /// rather than the centre. Computed from the grid's own indexing it
        /// still yields 4 for a 3x3 zone, so nothing that depended on the old
        /// value changes.
        private static int CoreSpaceIdFor(LedgeHexGrid grid) =>
            grid.SpaceId(grid.Width / 2, grid.Height / 2);

        private LedgeGameState state;
        private readonly Dictionary<int, LedgeZoneView> zoneViews = new();
        private readonly Dictionary<LedgeCardId, LedgeCardView> cardViews = new();
        private readonly Dictionary<LedgeCardId, LedgeCard> catalog = new();
        private readonly Dictionary<int, LedgeCardId> playerCoreIds = new();
        private bool gameOverLogged;

        private void Start() => Initialize();

        /// Incremented every time the board is rebuilt (v10 demo layouts),
        /// so UI layers can tell a fresh board from the one they cached.
        public int BoardVersion { get; private set; }

        /// v10 DEMO LAYOUTS: throws away the current match and builds a fresh
        /// one from `scenario` — new state, new views. Fully reversible: the
        /// normal demo is just another scenario. Card ids are assigned the
        /// same deterministic way every time (LedgeScenarioBuilder).
        public void Rebuild(LedgeScenario scenario)
        {
            foreach (var v in cardViews.Values) Retire(v != null ? v.gameObject : null);
            foreach (var v in zoneViews.Values) Retire(v != null ? v.gameObject : null);
            cardViews.Clear();
            zoneViews.Clear();
            catalog.Clear();
            playerCoreIds.Clear();
            gameOverLogged = false;
            state = null;
            Scenario = scenario;
            Initialize();
            BoardVersion++;
        }

        private static void Retire(GameObject go)
        {
            if (go == null) return;
            // Hidden and renamed at once, because Destroy only lands at the
            // end of the frame and the new board is built in this one.
            go.SetActive(false);
            go.name += " (retired)";
            Destroy(go);
        }

        /// v10: redraws every card's energy counters from its own TokenStack
        /// (the card owns its energy, so the counters ride on the card view).
        public void RefreshAllCounters()
        {
            if (state == null) return;
            foreach (var kv in cardViews)
            {
                if (kv.Value == null) continue;
                if (state.TryGetCardState(kv.Key, out var cs))
                    kv.Value.RefreshCounters(cs.Energy);
            }
        }

        /// Sets up the game state, zone views, and core cards. Runtime
        /// invocation comes from Start; tests call this directly to skip
        /// the frame yield that Start would otherwise require. Idempotent.
        public void Initialize()
        {
            if (state != null) return;
            state = new LedgeGameState();
            catalog.Clear();
            if (Scenario != null) BuildFromScenario();
            else BuildDefault();
            BuildZoneViews();
            SeatOnGridCards();
            LedgeRules.StartMatch(state);
        }

        private void BuildDefault()
        {
            state.AddPlayer(new LedgePlayer(0, "Alice") { CoreCardId = AliceCoreId });
            state.AddPlayer(new LedgePlayer(1, "Bob") { CoreCardId = BobCoreId });
            state.AddZone(new LedgeZone(0, ownerIndex: 0,
                width: DefaultZoneWidth, height: DefaultZoneHeight));
            state.AddZone(new LedgeZone(1, ownerIndex: 1,
                width: DefaultZoneWidth, height: DefaultZoneHeight));

            SeatDefaultCore(0, AliceCoreId);
            SeatDefaultCore(1, BobCoreId);
        }

        private void SeatDefaultCore(int playerIndex, LedgeCardId cardId)
        {
            var data = GetCoreData(playerIndex);
            var stats = LedgeCardStats.From(data);
            var coreSpaceId = CoreSpaceIdFor(state.ZoneOf(playerIndex).Grid);
            var cardState = new LedgeCardState(
                cardId,
                playerIndex,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(playerIndex, coreSpaceId),
                stackIndex: 0,
                stats);
            state.PlaceCard(cardState);
            playerCoreIds[playerIndex] = cardId;
            if (data != null)
            {
                catalog[cardId] = data;
                state.RegisterCardStats(cardId, stats);
            }
        }

        private void BuildFromScenario()
        {
            var result = LedgeScenarioBuilder.Apply(Scenario, state);
            for (int i = 0; i < state.Players.Count; i++)
            {
                var p = state.Players[i];
                if (p.CoreCardId.HasValue)
                    playerCoreIds[i] = p.CoreCardId.Value;
            }
            foreach (var kv in result.Catalog) catalog[kv.Key] = kv.Value;
        }

        private void BuildZoneViews()
        {
            for (int i = 0; i < state.Zones.Count; i++)
            {
                var zone = state.Zones[i];
                var go = new GameObject($"Zone_{zone.Index}");
                go.transform.SetParent(transform, false);
                var gridSpan = (zone.Grid.Height - 1) * 1.5f * HexSize + HexSize * 2f;
                float gap = FacingLayout ? SeamGap : ZoneGap;
                go.transform.localPosition = new Vector3(0f, 0f, i * (gridSpan + gap));

                var view = go.AddComponent<LedgeZoneView>();
                view.HexSize = HexSize;
                view.CardThickness = CardThickness;
                view.OnCardTextColor = OnCardTextColorFor;
                // v8: the two boards meet FRONT TO FRONT across the seam. Zone
                // 0 already draws its front row on its far edge (the seam
                // side); the far zone mirrors its drawn rows so its front row
                // sits on its near edge, facing ours. Presentation only — see
                // LedgeZoneView.FrontRowAtNearEdge.
                view.FrontRowAtNearEdge = FacingLayout && i == 1;
                view.Initialize(zone);
                zoneViews[zone.Index] = view;
            }
        }

        private void SeatOnGridCards()
        {
            foreach (var kv in state.CardStates)
            {
                catalog.TryGetValue(kv.Key, out var data);
                SpawnCardView(kv.Value, data);
            }
            RefreshAllCounters();
        }

        private LedgeCard GetCoreData(int playerIndex) =>
            playerIndex < CoreCards.Count ? CoreCards[playerIndex] : null;

        /// Text colour for something printed on card `id`'s face (v5: black on
        /// the light faces). Same rule LedgeCardView uses for the name.
        private Color OnCardTextColorFor(LedgeCardId id)
        {
            catalog.TryGetValue(id, out var data);
            return LedgeCardView.LabelColorFor(LedgeCardView.FaceColorFor(data));
        }

        private void SpawnCardView(LedgeCardState cardState, LedgeCard data)
        {
            var go = new GameObject($"Card_{cardState.Id.Value}");
            go.transform.SetParent(transform, false);
            var view = go.AddComponent<LedgeCardView>();
            view.Build(cardState.Id, data);
            var (pos, rot) = ResolveWorldTransform(cardState);
            view.SnapTo(pos, rot);
            cardViews[cardState.Id] = view;
        }

        private (Vector3 worldPos, Quaternion worldRot) ResolveWorldTransform(LedgeCardState cardState)
        {
            var zoneView = zoneViews[cardState.Position.ZoneId];
            var local = zoneView.LocalPositionFor(cardState.Position, cardState.StackIndex, CardThickness);
            var worldPos = zoneView.transform.TransformPoint(local);
            var worldRot = zoneView.transform.rotation * LedgeOrientationRig.GetLocalRotation(cardState.Orientation);
            return (worldPos, worldRot);
        }

        private void AnimateAllViews()
        {
            // Spawn views for cards newly placed on the grid (e.g. via
            // PlayCard), animate existing ones, and drop any whose state
            // was removed. Catalog lookups may miss for ad-hoc test
            // cards — SpawnCardView tolerates a null data.
            foreach (var kv in state.CardStates)
            {
                if (cardViews.ContainsKey(kv.Key)) continue;
                catalog.TryGetValue(kv.Key, out var data);
                SpawnCardView(kv.Value, data);
            }
            foreach (var kv in cardViews)
            {
                if (!state.TryGetCardState(kv.Key, out var cs)) continue;
                var (p, r) = ResolveWorldTransform(cs);
                kv.Value.AnimateTo(p, r, MoveDuration);
            }
            List<LedgeCardId> stale = null;
            foreach (var id in cardViews.Keys)
            {
                if (state.CardStates.ContainsKey(id)) continue;
                (stale ??= new List<LedgeCardId>()).Add(id);
            }
            if (stale != null)
            {
                foreach (var id in stale)
                {
                    Destroy(cardViews[id].gameObject);
                    cardViews.Remove(id);
                }
            }
            RefreshAllCounters();
        }

        /// Validates and applies `action` via LedgeRules. Returns true on
        /// acceptance; logs and returns false on rejection. Views refresh
        /// and the winner-announcement is emitted here so both keyboard
        /// input and PlayMode tests share the same dispatch path.
        public bool TryApply(LedgeAction action)
        {
            if (state == null) return false;
            if (state.IsGameOver) return false;
            try
            {
                LedgeRules.Apply(state, action);
            }
            catch (InvalidOperationException ex)
            {
                Debug.LogWarning($"Rejected action: {ex.Message}");
                return false;
            }
            AnimateAllViews();
            AnnounceWinnerIfNeeded();
            return true;
        }

        /// Every space `attackerId` could legally Fight, best-first, straight
        /// from LedgeFightMatcher. The controller adds no legality of its own
        /// — this is the same membership LedgeRules.ApplyFight enforces — so a
        /// UI can render every option from it. Element 0 is the default
        /// suggestion; the rest remain valid player overrides.
        ///
        /// Target legality only: the turn step, attacker ownership and the
        /// Down cost are checked when the Fight is submitted. Empty before
        /// Initialize, for an attacker not on the grid, or with nothing in
        /// range.
        public IReadOnlyList<LedgeFightCandidate> GetFightTargets(LedgeCardId attackerId)
        {
            if (state == null || !state.TryGetCardState(attackerId, out _))
                return Array.Empty<LedgeFightCandidate>();
            return LedgeFightMatcher.GetCandidates(state, attackerId);
        }

        /// The matcher's default Fight target for `attackerId`. A suggestion,
        /// never a filter: GetFightTargets still lists every alternative and
        /// TryFight accepts any of them. False when there is nothing to
        /// suggest; nothing is mutated either way.
        public bool TryGetDefaultFightTarget(LedgeCardId attackerId, out LedgePosition target)
        {
            if (state == null || !state.TryGetCardState(attackerId, out _))
            {
                target = default;
                return false;
            }
            return LedgeFightMatcher.TryFindDefaultTarget(state, attackerId, out target);
        }

        /// Accept-the-suggestion Fight: the active player's `attackerId`
        /// fights its default target. Logs and returns false when there is
        /// no default to accept.
        public bool TryFight(LedgeCardId attackerId)
        {
            if (state == null || state.IsGameOver) return false;
            if (!TryGetDefaultFightTarget(attackerId, out var target))
            {
                Debug.LogWarning($"Rejected Fight: {attackerId} has no legal target");
                return false;
            }
            return TryFight(attackerId, target);
        }

        /// Player-override Fight: the active player's `attackerId` fights
        /// exactly `target`, default or not. The choice goes through
        /// LedgeFightAction and LedgeRules.ApplyFight unchanged, so no
        /// GetFightTargets entry is eliminated on target grounds and
        /// anything outside that list is rejected without mutation.
        ///
        /// Target eligibility is not the whole gate: the turn step, attacker
        /// ownership and the Down cost are still checked on submission, so a
        /// listed target can be refused when the attacker cannot act or pay.
        public bool TryFight(LedgeCardId attackerId, LedgePosition target)
        {
            if (state == null) return false;
            return TryApply(new LedgeFightAction(state.ActivePlayerIndex, attackerId, target));
        }

        /// Authored design data for a runtime card id, as resolved at setup
        /// from the scenario (or the CoreCards list). Read-only and
        /// non-mutating: a UI layer needs the display name and printed
        /// thresholds to label what the rules engine is talking about, and
        /// this is the only place that mapping exists.
        ///
        /// False for an ad-hoc card with no authored asset behind it — a
        /// perfectly ordinary case in tests — so callers must have a fallback
        /// rather than assuming a name is always available.
        public bool TryGetCardData(LedgeCardId id, out LedgeCard data) =>
            catalog.TryGetValue(id, out data);

        /// The view rendering `zoneId`, or false before Initialize / for an
        /// unknown zone.
        ///
        /// Read-only accessor added for mouse picking: a click has to be
        /// turned into a board space, and the zone views are the only objects
        /// that know where each hex was actually drawn. Exposing them is
        /// strictly better than a UI layer recomputing the layout, which
        /// would be a second copy of the mapping that could drift from what
        /// is on screen.
        public bool TryGetZoneView(int zoneId, out LedgeZoneView view) =>
            zoneViews.TryGetValue(zoneId, out view);

        /// The view rendering card `id`, or false when it has none. Read-only
        /// accessor (v5) so a test or the smoke run can assert what the card
        /// face actually shows — e.g. the resolved name-label colour — rather
        /// than re-deriving it from source.
        public bool TryGetCardView(LedgeCardId id, out LedgeCardView view) =>
            cardViews.TryGetValue(id, out view);

        /// World-space centre of a board space's TOP card slot, or false when
        /// the position has no view.
        ///
        /// The inverse of picking, and the honest way for a test or a smoke
        /// run to click a named space: it asks the same zone view, with the
        /// same layout helper, that put the hex there.
        public bool TryGetSpaceWorldPosition(LedgePosition position, out Vector3 world)
        {
            world = default;
            if (state == null) return false;
            if (!zoneViews.TryGetValue(position.ZoneId, out var view) || view == null) return false;

            int stackIndex = 0;
            try
            {
                stackIndex = state.GetSpaceAt(position).Cards.Count;
            }
            catch (Exception)
            {
                // An out-of-grid space id: no world position, not a crash.
                return false;
            }

            var local = view.LocalPositionFor(position, stackIndex, CardThickness);
            world = view.transform.TransformPoint(local);
            return true;
        }

        private void AnnounceWinnerIfNeeded()
        {
            if (!state.IsGameOver || gameOverLogged) return;
            var winner = state.Players[state.WinnerIndex.Value];
            Debug.Log($"Game over — winner: {winner.DisplayName} (player {winner.Index})");
            gameOverLogged = true;
        }

        private void Update()
        {
            if (!EnableInput) return;
            if (state == null || state.IsGameOver) return;
            var kb = Keyboard.current;
            if (kb == null) return;

            int active = state.ActivePlayerIndex;
            if (kb.spaceKey.wasPressedThisFrame)
                TryApply(new LedgePassAction(active));
            else if (kb.pKey.wasPressedThisFrame)
                TryPlayFirstHandCard(active);
            else if (kb.lKey.wasPressedThisFrame)
                TryApply(new LedgeMoveEnergyAction(active, Tone.Light, CoreOf(active)));
            else if (kb.dKey.wasPressedThisFrame)
                TryApply(new LedgeMoveEnergyAction(active, Tone.Dark, CoreOf(active)));
        }

        /// Hot-seat shortcut: plays Hand[0] into the first empty space
        /// of the active player's own zone. Silently ignored if the
        /// hand is empty or the zone is full — PlayMode tests drive
        /// card plays directly via TryApply for finer control.
        private void TryPlayFirstHandCard(int playerIndex)
        {
            var player = state.Players[playerIndex];
            if (player.Hand.Count == 0) return;
            var zone = state.ZoneOf(playerIndex);
            for (int i = 0; i < zone.Grid.SpaceCount; i++)
            {
                var pos = new LedgePosition(zone.Index, i);
                if (state.GetSpaceAt(pos).Cards.IsEmpty)
                {
                    TryApply(new LedgePlayCardAction(playerIndex, player.Hand[0], pos));
                    return;
                }
            }
        }

        private LedgePosition CoreOf(int playerIndex)
        {
            var cardId = playerCoreIds[playerIndex];
            return state.GetCardState(cardId).Position;
        }
    }
}
