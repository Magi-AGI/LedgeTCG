using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Magi.LedgeTCG
{
    /// Dev-only M2a driver: owns a LedgeGameState, builds two opposing zones
    /// and a handful of placeholder cards, and demos the three visual axes
    /// (orientation, position, stack) via keyboard input. Views are passive;
    /// this controller is the sole author of state mutations.
    public sealed class LedgeMatchController : MonoBehaviour
    {
        [Header("Layout")]
        public float HexSize = 0.6f;
        public float CardThickness = 0.03f;
        public float ZoneGap = 0.5f;
        public float MoveDuration = 0.25f;

        [Header("Deck")]
        [Tooltip("Placeholder cards spawned on each zone. If empty, a single grey card per zone is created.")]
        public List<LedgeCard> StarterCards = new();

        [Header("Dev Input (Unity Input System)")]
        public bool EnableDevInput = true;

        private LedgeGameState state;
        private readonly Dictionary<int, LedgeZoneView> zoneViews = new();
        private readonly Dictionary<LedgeCardId, LedgeCardView> cardViews = new();
        private readonly List<LedgeCardId> cardOrder = new();
        private int activeCardIndex = -1;
        private int nextCardRawId = 1;

        private void Start()
        {
            BuildInitialState();
            BuildZoneViews();
            SpawnStarterHand();
        }

        private void BuildInitialState()
        {
            state = new LedgeGameState();
            state.AddPlayer(new LedgePlayer(0, "Alice"));
            state.AddPlayer(new LedgePlayer(1, "Bob"));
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

        private void SpawnStarterHand()
        {
            for (int zi = 0; zi < state.Zones.Count; zi++)
            {
                var zone = state.Zones[zi];
                int cardsForZone = Mathf.Min(3, zone.Grid.SpaceCount);
                for (int s = 0; s < cardsForZone; s++)
                {
                    LedgeCard data = null;
                    if (StarterCards.Count > 0)
                        data = StarterCards[(zi * cardsForZone + s) % StarterCards.Count];

                    // Zone 0 seeds a two-card stack on space 0 so the demo
                    // exercises restack and energy-above-stack from frame 1.
                    int spaceId = zi == 0 && s < 2 ? 0 : s;
                    var id = new LedgeCardId(nextCardRawId++);
                    var pos = new LedgePosition(zone.Index, spaceId);
                    var cardState = new LedgeCardState(id, LedgeOrientation.FaceUpUpright, pos, 0);
                    state.PlaceCard(cardState);
                    SpawnCardView(cardState, data);
                }
            }
            if (cardOrder.Count > 0) activeCardIndex = 0;
            foreach (var v in zoneViews.Values) v.RefreshAllEnergy();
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
            cardOrder.Add(cardState.Id);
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

        private void Update()
        {
            if (!EnableDevInput || activeCardIndex < 0) return;
            var kb = Keyboard.current;
            if (kb == null) return;
            var id = cardOrder[activeCardIndex];
            if (!state.TryGetCardState(id, out var cs)) return;

            bool stateChanged = false;

            if (kb.spaceKey.wasPressedThisFrame) { cs.Flip(); stateChanged = true; }
            if (kb.rKey.wasPressedThisFrame) { cs.RotateClockwise(); stateChanged = true; }
            if (kb.qKey.wasPressedThisFrame) { cs.RotateCounterClockwise(); stateChanged = true; }

            int dc = 0, dr = 0;
            if (kb.dKey.wasPressedThisFrame) dc = 1;
            else if (kb.aKey.wasPressedThisFrame) dc = -1;
            if (kb.wKey.wasPressedThisFrame) dr = 1;
            else if (kb.sKey.wasPressedThisFrame) dr = -1;
            if ((dc != 0 || dr != 0) && TryStepActive(id, cs, dc, dr)) stateChanged = true;

            if (kb.eKey.wasPressedThisFrame)
            {
                state.GetSpaceAt(cs.Position).Energy.ResolveEntry(Tone.Dark, 1);
                stateChanged = true;
            }
            if (kb.zKey.wasPressedThisFrame)
            {
                state.GetSpaceAt(cs.Position).Energy.RemoveOne(Tone.Dark);
                stateChanged = true;
            }

            if (kb.tabKey.wasPressedThisFrame) CycleActive();

            if (stateChanged) AnimateAllViews();
        }

        private bool TryStepActive(LedgeCardId id, LedgeCardState cs, int dc, int dr)
        {
            var zone = state.Zones[cs.Position.ZoneId];
            var curSpace = zone.Grid.GetSpace(cs.Position.SpaceId);
            int nc = curSpace.Column + dc;
            int nr = curSpace.Row + dr;
            if (nc < 0 || nc >= zone.Grid.Width) return false;
            if (nr < 0 || nr >= zone.Grid.Height) return false;
            int newId = zone.Grid.SpaceId(nc, nr);
            state.MoveCard(id, new LedgePosition(zone.Index, newId));
            return true;
        }

        private void CycleActive()
        {
            if (cardOrder.Count == 0) return;
            activeCardIndex = (activeCardIndex + 1) % cardOrder.Count;
        }
    }
}
