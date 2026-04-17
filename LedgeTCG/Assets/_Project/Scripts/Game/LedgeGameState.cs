using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Top-level runtime state. Owns players, zones, on-grid card states,
    /// and minimal turn tracking. The sole authority for on-grid card
    /// placement: PlaceCard/MoveCard/RemoveCard atomically update the
    /// dictionary, the owning LedgeHexSpace.Cards stack, and each card's
    /// StackIndex. Direct mutation of LedgeCardState.Position/StackIndex
    /// is internal and not available to callers.
    [Serializable]
    public sealed class LedgeGameState
    {
        private readonly List<LedgePlayer> players = new();
        private readonly List<LedgeZone> zones = new();
        private readonly Dictionary<LedgeCardId, LedgeCardState> cardStates = new();

        public IReadOnlyList<LedgePlayer> Players => players;
        public IReadOnlyList<LedgeZone> Zones => zones;
        public IReadOnlyDictionary<LedgeCardId, LedgeCardState> CardStates => cardStates;

        public int ActivePlayerIndex { get; private set; }
        public int TurnNumber { get; private set; }
        public LedgeTurnStep TurnStep { get; private set; }
        public LedgeResolutionQueue ResolutionQueue { get; } = new();
        public int? WinnerIndex { get; private set; }
        public bool IsGameOver => WinnerIndex.HasValue;

        public LedgePlayer ActivePlayer => players[ActivePlayerIndex];

        public void AddPlayer(LedgePlayer player)
        {
            if (player == null) throw new ArgumentNullException(nameof(player));
            if (players.Count != player.Index)
                throw new InvalidOperationException(
                    $"Player index {player.Index} out of order; expected {players.Count}");
            players.Add(player);
        }

        public void AddZone(LedgeZone zone)
        {
            if (zone == null) throw new ArgumentNullException(nameof(zone));
            if (zones.Count != zone.Index)
                throw new InvalidOperationException(
                    $"Zone index {zone.Index} out of order; expected {zones.Count}");
            foreach (var z in zones)
                if (z.OwnerIndex == zone.OwnerIndex)
                    throw new InvalidOperationException(
                        $"Owner {zone.OwnerIndex} already has zone {z.Index}; only one play zone per player is allowed");
            zones.Add(zone);
        }

        public LedgeZone ZoneOf(int ownerIndex)
        {
            foreach (var z in zones)
                if (z.OwnerIndex == ownerIndex) return z;
            throw new InvalidOperationException($"No zone owned by player {ownerIndex}");
        }

        public LedgeHexSpace GetSpaceAt(LedgePosition pos)
        {
            foreach (var z in zones)
            {
                if (z.Index != pos.ZoneId) continue;
                if (pos.SpaceId < 0 || pos.SpaceId >= z.Grid.SpaceCount)
                    throw new ArgumentOutOfRangeException(
                        nameof(pos),
                        $"Space {pos.SpaceId} out of range in zone {z.Index} (space count: {z.Grid.SpaceCount})");
                return z.Grid.GetSpace(pos.SpaceId);
            }
            throw new InvalidOperationException($"No zone with id {pos.ZoneId}");
        }

        public bool TryGetCardState(LedgeCardId id, out LedgeCardState state) =>
            cardStates.TryGetValue(id, out state);

        public LedgeCardState GetCardState(LedgeCardId id) => cardStates[id];

        /// Place a card on the grid. Pushes onto the target space's stack
        /// (top by default), rewrites the card's StackIndex to match, and
        /// registers it by id. Throws if the id is already registered.
        public void PlaceCard(LedgeCardState state, bool placeOnTop = true)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (cardStates.ContainsKey(state.Id))
                throw new InvalidOperationException($"{state.Id} already registered");
            var space = GetSpaceAt(state.Position);
            if (placeOnTop) space.Cards.PlaceOnTop(state.Id);
            else space.Cards.PlaceOnBottom(state.Id);
            cardStates[state.Id] = state;
            ReindexStack(space);
        }

        /// Move a registered card to a new position. Removes it from its
        /// current space's stack (reindexing remaining cards), adds it to
        /// the new space's stack, and updates Position + StackIndex.
        public void MoveCard(LedgeCardId id, LedgePosition newPosition, bool placeOnTop = true)
        {
            if (!cardStates.TryGetValue(id, out var state))
                throw new InvalidOperationException($"{id} not registered");
            var oldSpace = GetSpaceAt(state.Position);
            var newSpace = GetSpaceAt(newPosition);
            oldSpace.Cards.Remove(id);
            ReindexStack(oldSpace);
            if (placeOnTop) newSpace.Cards.PlaceOnTop(id);
            else newSpace.Cards.PlaceOnBottom(id);
            int newIndex = newSpace.Cards.IndexOf(id);
            state.MoveTo(newPosition, newIndex);
            ReindexStack(newSpace);
        }

        /// Remove a registered card from the grid. Returns false if the
        /// id was not registered. Reindexes the remaining cards in the
        /// space the card was removed from.
        public bool RemoveCard(LedgeCardId id)
        {
            if (!cardStates.TryGetValue(id, out var state)) return false;
            var space = GetSpaceAt(state.Position);
            space.Cards.Remove(id);
            cardStates.Remove(id);
            ReindexStack(space);
            return true;
        }

        private void ReindexStack(LedgeHexSpace space)
        {
            for (int i = 0; i < space.Cards.Count; i++)
            {
                var id = space.Cards[i];
                if (cardStates.TryGetValue(id, out var s))
                    s.SetStackIndex(i);
            }
        }

        public void AdvanceTurn()
        {
            if (players.Count == 0) throw new InvalidOperationException("No players");
            ActivePlayerIndex = (ActivePlayerIndex + 1) % players.Count;
            if (ActivePlayerIndex == 0) TurnNumber++;
        }

        public void SetActivePlayer(int index)
        {
            if (index < 0 || index >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            ActivePlayerIndex = index;
        }

        public void SetTurnStep(LedgeTurnStep step) => TurnStep = step;

        public void SetWinner(int playerIndex)
        {
            if (playerIndex < 0 || playerIndex >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            WinnerIndex = playerIndex;
        }
    }
}
