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

        public LedgeGameState State => state;
        public bool IsGameOver => state != null && state.IsGameOver;

        private static readonly LedgeCardId AliceCoreId = new(1);
        private static readonly LedgeCardId BobCoreId = new(2);
        private const int CoreSpaceId = 4; // centre of a 3x3 zone

        private LedgeGameState state;
        private readonly Dictionary<int, LedgeZoneView> zoneViews = new();
        private readonly Dictionary<LedgeCardId, LedgeCardView> cardViews = new();
        private readonly Dictionary<LedgeCardId, LedgeCard> catalog = new();
        private readonly Dictionary<int, LedgeCardId> playerCoreIds = new();
        private bool gameOverLogged;

        private void Start() => Initialize();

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
            state.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            state.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));

            SeatDefaultCore(0, AliceCoreId);
            SeatDefaultCore(1, BobCoreId);
        }

        private void SeatDefaultCore(int playerIndex, LedgeCardId cardId)
        {
            var data = GetCoreData(playerIndex);
            long light = data != null ? data.light : 0;
            long dark = data != null ? data.dark : 0;
            var cardState = new LedgeCardState(
                cardId,
                playerIndex,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(playerIndex, CoreSpaceId),
                stackIndex: 0,
                light,
                dark);
            state.PlaceCard(cardState);
            playerCoreIds[playerIndex] = cardId;
            if (data != null)
            {
                catalog[cardId] = data;
                state.RegisterCardStats(cardId, data.light, data.dark);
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
                go.transform.localPosition = new Vector3(0f, 0f, i * (gridSpan + ZoneGap));

                var view = go.AddComponent<LedgeZoneView>();
                view.HexSize = HexSize;
                view.CardThickness = CardThickness;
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
            foreach (var v in zoneViews.Values) v.RefreshAllEnergy();
        }

        private LedgeCard GetCoreData(int playerIndex) =>
            playerIndex < CoreCards.Count ? CoreCards[playerIndex] : null;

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
            foreach (var v in zoneViews.Values) v.RefreshAllEnergy();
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
