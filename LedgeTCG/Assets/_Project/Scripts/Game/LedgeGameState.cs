using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Top-level runtime state. Owns players, zones, on-grid card states,
    /// and minimal turn tracking. The rules engine (M2/M3) mutates this via
    /// LedgeAction; M1 provides only the structure.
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
            zones.Add(zone);
        }

        public LedgeZone ZoneOf(int ownerIndex)
        {
            foreach (var z in zones)
                if (z.OwnerIndex == ownerIndex) return z;
            throw new InvalidOperationException($"No zone owned by player {ownerIndex}");
        }

        public bool TryGetCardState(LedgeCardId id, out LedgeCardState state) =>
            cardStates.TryGetValue(id, out state);

        public LedgeCardState GetCardState(LedgeCardId id) => cardStates[id];

        public void RegisterCardOnGrid(LedgeCardState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (cardStates.ContainsKey(state.Id))
                throw new InvalidOperationException($"{state.Id} already registered");
            cardStates[state.Id] = state;
        }

        public bool UnregisterCardFromGrid(LedgeCardId id) => cardStates.Remove(id);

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
    }
}
