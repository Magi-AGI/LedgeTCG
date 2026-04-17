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
        [Tooltip("Index 0 = Alice's core; index 1 = Bob's core. Missing entries render as grey placeholders.")]
        public List<LedgeCard> CoreCards = new();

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
        private readonly Dictionary<int, LedgeCardId> playerCoreIds = new();
        private bool gameOverLogged;

        private void Start() => Initialize();

        /// Sets up the game state, zone views, and core cards. Runtime
        /// invocation comes from Start; tests call this directly to skip
        /// the frame yield that Start would otherwise require. Idempotent.
        public void Initialize()
        {
            if (state != null) return;
            BuildInitialState();
            BuildZoneViews();
            SeatCoreCards();
        }

        private void BuildInitialState()
        {
            state = new LedgeGameState();
            state.AddPlayer(new LedgePlayer(0, "Alice") { CoreCardId = AliceCoreId });
            state.AddPlayer(new LedgePlayer(1, "Bob") { CoreCardId = BobCoreId });
            state.AddZone(new LedgeZone(0, ownerIndex: 0, width: 3, height: 3));
            state.AddZone(new LedgeZone(1, ownerIndex: 1, width: 3, height: 3));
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

        private void SeatCoreCards()
        {
            SeatCore(playerIndex: 0, cardId: AliceCoreId, zoneId: 0, spaceId: CoreSpaceId, data: GetCoreData(0));
            SeatCore(playerIndex: 1, cardId: BobCoreId, zoneId: 1, spaceId: CoreSpaceId, data: GetCoreData(1));
            foreach (var v in zoneViews.Values) v.RefreshAllEnergy();
        }

        private void SeatCore(int playerIndex, LedgeCardId cardId, int zoneId, int spaceId, LedgeCard data)
        {
            var cardState = new LedgeCardState(
                cardId,
                LedgeOrientation.FaceUpUpright,
                new LedgePosition(zoneId, spaceId),
                stackIndex: 0);
            state.PlaceCard(cardState);
            playerCoreIds[playerIndex] = cardId;
            SpawnCardView(cardState, data);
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
            foreach (var kv in cardViews)
            {
                if (!state.TryGetCardState(kv.Key, out var cs)) continue;
                var (p, r) = ResolveWorldTransform(cs);
                kv.Value.AnimateTo(p, r, MoveDuration);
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
            else if (kb.lKey.wasPressedThisFrame)
                TryApply(new LedgeMoveEnergyAction(active, Tone.Light, CoreOf(active)));
            else if (kb.dKey.wasPressedThisFrame)
                TryApply(new LedgeMoveEnergyAction(active, Tone.Dark, CoreOf(active)));
        }

        private LedgePosition CoreOf(int playerIndex)
        {
            var cardId = playerCoreIds[playerIndex];
            return state.GetCardState(cardId).Position;
        }
    }
}
