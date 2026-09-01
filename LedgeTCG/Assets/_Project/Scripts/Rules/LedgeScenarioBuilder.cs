using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// Applies a LedgeScenario to a fresh LedgeGameState. Bypasses the
    /// normal rules flow to forcibly seat cards in hand, deck, and on
    /// the grid. The result exposes a LedgeCardId → LedgeCard catalog
    /// so callers (the match controller, test asserts) can map runtime
    /// ids back to authored design data for view spawning.
    ///
    /// Id assignment is deterministic and sequential: 1 for the first
    /// card encountered, 2 for the next, and so on — stable within a
    /// given scenario application.
    public static class LedgeScenarioBuilder
    {
        public readonly struct Result
        {
            public readonly IReadOnlyDictionary<LedgeCardId, LedgeCard> Catalog;
            public readonly IReadOnlyList<LedgeCardId> Ids;
            public Result(Dictionary<LedgeCardId, LedgeCard> catalog, List<LedgeCardId> ids)
            {
                Catalog = catalog;
                Ids = ids;
            }
        }

        /// Populates `state` from `scenario`. The state must be fresh —
        /// zero players, zones, and card states. Throws otherwise.
        public static Result Apply(LedgeScenario scenario, LedgeGameState state)
        {
            if (scenario == null) throw new ArgumentNullException(nameof(scenario));
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (state.Players.Count != 0 || state.Zones.Count != 0 || state.CardStates.Count != 0)
                throw new InvalidOperationException("LedgeScenarioBuilder requires a fresh state");
            if (scenario.players.Count == 0)
                throw new InvalidOperationException("Scenario must define at least one player");

            state.SetRngSeed(scenario.initialRngSeed);
            // The encounter owns the scale (CP004 decision #5) — it comes
            // from the authored scenario, never from card data.
            state.SetEncounterScale(scenario.encounterScale);

            var catalog = new Dictionary<LedgeCardId, LedgeCard>();
            var allIds = new List<LedgeCardId>();
            int nextId = 1;

            for (int i = 0; i < scenario.players.Count; i++)
            {
                var pc = scenario.players[i];
                var name = string.IsNullOrWhiteSpace(pc.displayName) ? $"Player{i}" : pc.displayName;
                state.AddPlayer(new LedgePlayer(i, name));
                state.AddZone(new LedgeZone(i, i, scenario.zoneWidth, scenario.zoneHeight));
            }

            // Per-player lookup from LedgeCard → the first id assigned for that card
            // within that player's scope. Used to resolve core-card references that
            // share an SO with a startingHand / deck / prePlaced entry.
            var perPlayerFirstId = new Dictionary<int, Dictionary<LedgeCard, LedgeCardId>>();
            for (int i = 0; i < scenario.players.Count; i++)
                perPlayerFirstId[i] = new Dictionary<LedgeCard, LedgeCardId>();

            // Starting hands (order preserved).
            for (int i = 0; i < scenario.players.Count; i++)
            {
                var player = state.Players[i];
                foreach (var card in scenario.players[i].startingHand)
                {
                    var id = new LedgeCardId(nextId++);
                    player.Hand.Add(id);
                    allIds.Add(id);
                    if (card != null)
                    {
                        catalog[id] = card;
                        state.RegisterCardStats(id, card.light, card.dark);
                        state.RegisterCardColors(id, card.colors);
                        if (!perPlayerFirstId[i].ContainsKey(card))
                            perPlayerFirstId[i][card] = id;
                    }
                }
            }

            // Decks (order preserved; the bootstrapper does not shuffle).
            for (int i = 0; i < scenario.players.Count; i++)
            {
                var player = state.Players[i];
                foreach (var card in scenario.players[i].deckList)
                {
                    var id = new LedgeCardId(nextId++);
                    player.Deck.Add(id);
                    allIds.Add(id);
                    if (card != null)
                    {
                        catalog[id] = card;
                        state.RegisterCardStats(id, card.light, card.dark);
                        state.RegisterCardColors(id, card.colors);
                        if (!perPlayerFirstId[i].ContainsKey(card))
                            perPlayerFirstId[i][card] = id;
                    }
                }
            }

            // Pre-placed cards on the grid.
            foreach (var pp in scenario.prePlaced)
            {
                if (pp.ownerIndex < 0 || pp.ownerIndex >= scenario.players.Count)
                    throw new InvalidOperationException(
                        $"PrePlacedCard ownerIndex {pp.ownerIndex} is out of range");

                var id = new LedgeCardId(nextId++);
                long light = pp.card != null ? pp.card.light : 0;
                long dark = pp.card != null ? pp.card.dark : 0;
                var cs = new LedgeCardState(
                    id,
                    pp.ownerIndex,
                    pp.orientation,
                    new LedgePosition(pp.zoneId, pp.spaceId),
                    stackIndex: 0,
                    light,
                    dark);
                state.PlaceCard(cs);
                allIds.Add(id);
                if (pp.card != null)
                {
                    catalog[id] = pp.card;
                    state.RegisterCardStats(id, pp.card.light, pp.card.dark);
                    state.RegisterCardColors(id, pp.card.colors);
                    if (!perPlayerFirstId[pp.ownerIndex].ContainsKey(pp.card))
                        perPlayerFirstId[pp.ownerIndex][pp.card] = id;
                }
            }

            // Resolve each player's CoreCardId. If the core SO appears in
            // hand / deck / prePlaced for that player, the first such entry
            // becomes the core id. Otherwise the core is auto-seated on the
            // player's zone centre face-up-upright — matches the M3 default.
            for (int i = 0; i < scenario.players.Count; i++)
            {
                var pc = scenario.players[i];
                if (pc.coreCard == null) continue;

                if (perPlayerFirstId[i].TryGetValue(pc.coreCard, out var existingId))
                {
                    state.Players[i].CoreCardId = existingId;
                    continue;
                }

                var zone = state.Zones[i];
                int centreSpace = (zone.Grid.Height / 2) * zone.Grid.Width + (zone.Grid.Width / 2);
                var coreId = new LedgeCardId(nextId++);
                state.PlaceCard(new LedgeCardState(
                    coreId,
                    i,
                    LedgeOrientation.FaceUpUpright,
                    new LedgePosition(i, centreSpace),
                    stackIndex: 0,
                    pc.coreCard.light,
                    pc.coreCard.dark));
                state.Players[i].CoreCardId = coreId;
                catalog[coreId] = pc.coreCard;
                state.RegisterCardStats(coreId, pc.coreCard.light, pc.coreCard.dark);
                state.RegisterCardColors(coreId, pc.coreCard.colors);
                allIds.Add(coreId);
            }

            // Turn state is applied last so validation (via public setters
            // that range-check) sees the fully-populated player list.
            if (scenario.startingActivePlayer != 0)
                state.SetActivePlayer(scenario.startingActivePlayer);
            state.SetTurnStep(scenario.startingTurnStep);
            if (scenario.startingTurnNumber > 0)
                state.SetTurnNumber(scenario.startingTurnNumber);

            return new Result(catalog, allIds);
        }
    }
}
