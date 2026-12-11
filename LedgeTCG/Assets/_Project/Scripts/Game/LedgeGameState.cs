using System;
using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;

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
        private readonly Dictionary<LedgeCardId, LedgeCardStats> cardStats = new();
        private readonly Dictionary<LedgeCardId, LedgeColor[]> cardColors = new();

        public IReadOnlyList<LedgePlayer> Players => players;
        public IReadOnlyList<LedgeZone> Zones => zones;
        public IReadOnlyDictionary<LedgeCardId, LedgeCardState> CardStates => cardStates;
        public IReadOnlyDictionary<LedgeCardId, LedgeCardStats> CardStats => cardStats;

        public int ActivePlayerIndex { get; private set; }
        public int TurnNumber { get; private set; }
        public LedgeTurnStep TurnStep { get; private set; }

        /// Encounter scale for this match. One energy counter is worth
        /// 10^EncounterScale when compared against a card's printed
        /// threshold — see LedgeEncounterScale. Defaults to 0 (a counter
        /// is worth 1), which keeps every pre-scale fixture behaving
        /// exactly as before.
        public int EncounterScale { get; private set; }
        public LedgeResolutionQueue ResolutionQueue { get; } = new();
        public LedgeRng Rng { get; } = new(0);
        public int? WinnerIndex { get; private set; }
        public bool IsGameOver => WinnerIndex.HasValue;

        /// v10: the exchange the most recent accepted Fight actually
        /// executed (null before any). Read-only record for status lines and
        /// for proving a preview matched the executed result.
        public LedgeFightOutcome LastFight { get; private set; }

        internal void RecordLastFight(LedgeFightOutcome outcome) => LastFight = outcome;

        /// Per-EnergyPlacement-step budget. The rules engine grants
        /// (1,1) when transitioning CardPlacement → EnergyPlacement and
        /// clears both back to zero when the step ends.
        public int LightEnergyRemaining { get; private set; }
        public int DarkEnergyRemaining { get; private set; }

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

        /// One-step board adjacency, including the join between the two
        /// players' front rows (CP021).
        ///
        /// This lives on LedgeGameState rather than LedgeHexGrid on purpose:
        /// a grid only knows its own local hexes, and deliberately stays that
        /// way. Zones are a state-level concept, so the cross-zone join
        /// belongs here — it is the only layer that can see both boards.
        ///
        /// Two kinds of neighbour are returned:
        ///   - local, lifted from the zone's own LedgeHexGrid.Neighbors;
        ///   - cross-zone, connecting front row to front row, column to
        ///     column (CP016: "the two players' front rows should connect
        ///     across the zone boundary", column-to-column facing).
        ///
        /// Only the front row reaches across, which is what gives the front
        /// line its meaning: back-row cards cannot touch the enemy at all.
        /// The front row is the zone's last row (row == Grid.Height - 1), and
        /// both zones use the same local indexing — the renderer mirrors the
        /// opposing zone so the two front lines face each other.
        ///
        /// Order is deterministic (local neighbours in grid order, then
        /// cross-zone in zone-index order) and the result is duplicate-free,
        /// since local and cross-zone entries never share a ZoneId.
        ///
        /// v9: this is BOARD GEOMETRY — which hex faces which across the seam
        /// — and since CP024 it is neither the Fight reach nor the movement
        /// step. Fight reach is LedgeFightReach (v10: counted in formation
        /// rows from each side's RELATIVE front, not from this physical front
        /// row); a free-move step is LedgeMovement (touching hexes on the
        /// card's own board only, never across the seam). Neither widens or
        /// borrows this adjacency, so no fake adjacency is ever added.
        ///
        /// Throws for an invalid source position, matching GetSpaceAt exactly:
        /// InvalidOperationException for an unknown zone,
        /// ArgumentOutOfRangeException for a space outside that zone.
        public IReadOnlyList<LedgePosition> NeighborsOf(LedgePosition position)
        {
            // Validates the source and gives us Column/Row in one step.
            var space = GetSpaceAt(position);
            var zone = ZoneById(position.ZoneId);

            var result = new List<LedgePosition>();

            foreach (var localId in zone.Grid.Neighbors(position.SpaceId))
                result.Add(new LedgePosition(position.ZoneId, localId));

            if (space.Row == zone.Grid.Height - 1)
            {
                foreach (var other in zones)
                {
                    if (other.Index == zone.Index) continue;
                    // A narrower opposing zone simply has no counterpart for
                    // the outer columns; that is a missing neighbour, not an
                    // error.
                    if (space.Column >= other.Grid.Width) continue;
                    int acrossId = other.Grid.SpaceId(space.Column, other.Grid.Height - 1);
                    result.Add(new LedgePosition(other.Index, acrossId));
                }
            }

            return result;
        }

        /// True when b is one step from a. Symmetric, and false for a position
        /// against itself since a space is not its own neighbour.
        public bool AreAdjacent(LedgePosition a, LedgePosition b)
        {
            foreach (var n in NeighborsOf(a))
                if (n == b) return true;
            return false;
        }

        private LedgeZone ZoneById(int zoneId)
        {
            foreach (var z in zones)
                if (z.Index == zoneId) return z;
            throw new InvalidOperationException($"No zone with id {zoneId}");
        }

        public bool TryGetCardState(LedgeCardId id, out LedgeCardState state) =>
            cardStates.TryGetValue(id, out state);

        public LedgeCardState GetCardState(LedgeCardId id) => cardStates[id];

        /// Pre-registers a card's threshold stats so the rules engine can
        /// seed Light/Dark onto a LedgeCardState when a card transitions
        /// from hand to grid via PlayCard. Scenarios register this at
        /// build time for every card they introduce.
        public void RegisterCardStats(LedgeCardId id, long light, long dark)
        {
            if (light < 0) throw new ArgumentOutOfRangeException(nameof(light));
            if (dark < 0) throw new ArgumentOutOfRangeException(nameof(dark));
            cardStats[id] = new LedgeCardStats(light, dark);
        }

        /// v10: full-stats form — energy cost (card size) and range included.
        public void RegisterCardStats(LedgeCardId id, LedgeCardStats stats)
        {
            if (stats.Light < 0) throw new ArgumentOutOfRangeException(nameof(stats));
            if (stats.Dark < 0) throw new ArgumentOutOfRangeException(nameof(stats));
            cardStats[id] = stats;
        }

        /// v10 DEV CONTROL: sets the Fight range of a card already on the grid.
        /// No card data carries a range yet (the wiki template has no such
        /// field), so this is how the demo shows range 2 next to range 1. It
        /// changes only the runtime card, never a card asset; reach is derived
        /// from the live board on every query, so the next query sees it.
        public void SetCardRange(LedgeCardId id, int range)
        {
            if (!cardStates.TryGetValue(id, out var card))
                throw new InvalidOperationException($"{id} is not on the grid");
            card.SetRange(range);
        }

        /// v10 READ-ONLY convenience: the Dark / Light counters on the top card
        /// of `pos`, or 0 for an empty hex (a hex holds no energy of its own).
        public int DarkCountAt(LedgePosition pos) =>
            TryGetTopCard(pos, out var card) ? card.Energy.DarkCount : 0;

        public int LightCountAt(LedgePosition pos) =>
            TryGetTopCard(pos, out var card) ? card.Energy.LightCount : 0;

        /// The energy of the top card at `pos` — for seeding counters onto a
        /// card that is already on the grid. THROWS for an empty hex: a hex
        /// has no energy of its own, so there is nothing to write to.
        public TokenStack TopCardEnergyAt(LedgePosition pos)
        {
            if (!TryGetTopCard(pos, out var card))
                throw new InvalidOperationException(
                    $"No card at ({pos.ZoneId},{pos.SpaceId}) — energy lives on cards (v10)");
            return card.Energy;
        }

        /// The top card of the stack at `pos`, or false for an empty hex.
        /// Throws for an invalid position, like GetSpaceAt.
        public bool TryGetTopCard(LedgePosition pos, out LedgeCardState card)
        {
            var space = GetSpaceAt(pos);
            card = null;
            return !space.Cards.IsEmpty && cardStates.TryGetValue(space.Cards.Top, out card);
        }

        public bool TryGetCardStats(LedgeCardId id, out LedgeCardStats stats) =>
            cardStats.TryGetValue(id, out stats);

        /// Runtime wheel-colour identity for a card, registered the same way
        /// Light/Dark stats are (CP022).
        ///
        /// Colour lives here rather than on LedgeCardState because it is an
        /// immutable fact about the card, not part of its mutable board state
        /// — the same reasoning that keeps Light/Dark in cardStats. It also
        /// lets tests register synthetic colours without touching the imported
        /// card cache, which CP019H showed is sparsely authored.
        ///
        /// Copied on write so a caller's array cannot mutate registered state.
        public void RegisterCardColors(LedgeCardId id, IReadOnlyList<LedgeColor> colors)
        {
            if (colors == null) throw new ArgumentNullException(nameof(colors));
            var copy = new LedgeColor[colors.Count];
            for (int i = 0; i < colors.Count; i++) copy[i] = colors[i];
            cardColors[id] = copy;
        }

        /// False when the card has no registered colour identity. Callers
        /// should treat that as "unknown", not as "no relationship" — the two
        /// rank differently in target matching.
        public bool TryGetCardColors(LedgeCardId id, out IReadOnlyList<LedgeColor> colors)
        {
            if (cardColors.TryGetValue(id, out var stored))
            {
                colors = stored;
                return true;
            }
            colors = System.Array.Empty<LedgeColor>();
            return false;
        }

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
        ///
        /// v10 (CP025): the card's energy travels with it. Energy lives on
        /// the card (LedgeCardState.Energy), so there is nothing to copy and
        /// nothing to clear: the old hex keeps no counters and no other card
        /// on either hex gains any.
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

            // CP007r: every card regains its single free movement. Refreshing
            // all cards rather than only the new active player's is both
            // simpler and equivalent — a card can only move on its owner's
            // turn, so each card still gets exactly one movement per own turn.
            foreach (var cs in cardStates.Values) cs.ResetFreeMove();
        }

        public void SetActivePlayer(int index)
        {
            if (index < 0 || index >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(index));
            ActivePlayerIndex = index;
        }

        public void SetTurnStep(LedgeTurnStep step) => TurnStep = step;

        /// Sets the match's encounter scale. Validated here rather than
        /// at comparison time so an out-of-range scale fails when it is
        /// configured, not mid-resolution.
        public void SetEncounterScale(int encounterScale)
        {
            if (encounterScale < 0 || encounterScale > LedgeEncounterScale.MaxScale)
                throw new ArgumentOutOfRangeException(
                    nameof(encounterScale), encounterScale,
                    $"Encounter scale must be between 0 and {LedgeEncounterScale.MaxScale}");
            EncounterScale = encounterScale;
        }

        /// Sets TurnNumber directly. Used by scenarios / save-game restore
        /// to jump into mid-match states; normal flow increments via
        /// AdvanceTurn when the active-player rotation wraps.
        public void SetTurnNumber(int turnNumber)
        {
            if (turnNumber < 0) throw new ArgumentOutOfRangeException(nameof(turnNumber));
            TurnNumber = turnNumber;
        }

        /// Seeds the game's shared RNG. All shuffles and future chance-based
        /// operations read from this stream, so scenarios and tests can pin
        /// a seed to produce an identical game trajectory.
        public void SetRngSeed(ulong seed) => Rng.SetSeed(seed);

        /// Resets the per-step energy budget. Called by the rules engine
        /// on step transitions; scenarios can also call this directly to
        /// mid-turn a match that starts in EnergyPlacement.
        public void GrantEnergyBudget(int light, int dark)
        {
            if (light < 0) throw new ArgumentOutOfRangeException(nameof(light));
            if (dark < 0) throw new ArgumentOutOfRangeException(nameof(dark));
            LightEnergyRemaining = light;
            DarkEnergyRemaining = dark;
        }

        /// Decrements the matching tone's remaining budget by one.
        /// Throws if the budget is already exhausted — callers validate
        /// via the rules engine, not by pre-reading the counters.
        public void ConsumeEnergyBudget(Magi.LedgeBoardGame.Models.Tone tone)
        {
            if (tone == Magi.LedgeBoardGame.Models.Tone.Light)
            {
                if (LightEnergyRemaining <= 0)
                    throw new InvalidOperationException("Light energy budget is exhausted");
                LightEnergyRemaining--;
                return;
            }
            if (tone == Magi.LedgeBoardGame.Models.Tone.Dark)
            {
                if (DarkEnergyRemaining <= 0)
                    throw new InvalidOperationException("Dark energy budget is exhausted");
                DarkEnergyRemaining--;
                return;
            }
            throw new ArgumentOutOfRangeException(nameof(tone), tone, "Unsupported tone");
        }

        /// In-place Fisher-Yates shuffle of the given player's Deck using
        /// the shared Rng. Deterministic for a given seed + operation order.
        public void ShuffleDeck(int playerIndex)
        {
            if (playerIndex < 0 || playerIndex >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            Rng.Shuffle(players[playerIndex].Deck);
        }

        /// Moves the top card (index 0) from the player's Deck to the end
        /// of their Hand and returns its id. Throws on empty deck; callers
        /// that can tolerate an empty deck should use TryDrawCard.
        public LedgeCardId DrawCard(int playerIndex)
        {
            if (!TryDrawCard(playerIndex, out var id))
                throw new InvalidOperationException(
                    $"Player {playerIndex} cannot draw — deck is empty");
            return id;
        }

        /// Non-throwing draw. Returns false and leaves hand untouched when
        /// the deck is empty. Fatigue or deck-out loss is deferred until
        /// the design specifies a rule for it.
        public bool TryDrawCard(int playerIndex, out LedgeCardId id)
        {
            if (playerIndex < 0 || playerIndex >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            var player = players[playerIndex];
            if (player.Deck.Count == 0)
            {
                id = default;
                return false;
            }
            id = player.Deck[0];
            player.Deck.RemoveAt(0);
            player.Hand.Add(id);
            return true;
        }

        /// Moves a specific card from the player's Hand to their Discard.
        /// Throws if the card is not in that hand — on-grid and deck cards
        /// are routed through separate paths (RemoveCard, deck mutations).
        public void DiscardFromHand(int playerIndex, LedgeCardId cardId)
        {
            if (playerIndex < 0 || playerIndex >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            var player = players[playerIndex];
            if (!player.Hand.Remove(cardId))
                throw new InvalidOperationException(
                    $"{cardId} is not in player {playerIndex}'s hand");
            player.Discard.Add(cardId);
        }

        public void SetWinner(int playerIndex)
        {
            if (playerIndex < 0 || playerIndex >= players.Count)
                throw new ArgumentOutOfRangeException(nameof(playerIndex));
            WinnerIndex = playerIndex;
        }
    }
}
