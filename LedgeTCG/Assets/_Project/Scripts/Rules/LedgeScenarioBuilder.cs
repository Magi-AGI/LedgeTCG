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
                        state.RegisterCardStats(id, LedgeCardStats.From(card));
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
                        state.RegisterCardStats(id, LedgeCardStats.From(card));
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

                // OWNER / ZONE CONSISTENCY GUARD.
                //
                // An authored board must not say two different things about
                // whose card this is. v5's Fight demo seated a card owned by
                // player 1 inside player 0's zone, and the result was real
                // engine confusion, not a display bug: the card read as the
                // opponent's AND sat on our board AND was listed as a legal
                // enemy Fight target one column from our own attacker.
                //
                // THIS IS NOT A NEW RULE AND IT DOES NOT ENCODE ALLEGIANCE BY
                // ZONE. Allegiance is still decided solely by OwnerIndex in
                // LedgeAllegiance; the rules never consult the zone. This is
                // a SETUP-TIME assertion that authored data is internally
                // consistent, enforced once, here, where the board is built —
                // so a scenario cannot ship a self-contradicting seat again.
                //
                // Neutral controllers are EXEMPT, via the existing
                // LedgePlayer.IsNeutral semantics (CP004 decision #1): a
                // neutral player's cards are nobody's ally and nobody's
                // enemy, so a neutral card legitimately stands on anybody's
                // board. No new neutral rule is invented here — the exemption
                // just reads the flag the engine already has.
                //
                // Zone ids ARE owner-indexed by this builder's own loop above
                // (`new LedgeZone(i, i, ...)`), so for a non-neutral card the
                // check is exactly "is this card standing in its controller's
                // own zone".
                if (!state.Players[pp.ownerIndex].IsNeutral
                    && pp.zoneId >= 0 && pp.zoneId < state.Zones.Count
                    && state.Zones[pp.zoneId].OwnerIndex != pp.ownerIndex)
                    throw new InvalidOperationException(
                        $"PrePlacedCard '{(pp.card != null ? pp.card.displayName : "<null>")}' "
                        + $"is owned by player {pp.ownerIndex} but seated in zone {pp.zoneId}, "
                        + $"which belongs to player {state.Zones[pp.zoneId].OwnerIndex}. "
                        + "A non-neutral card must be seated in its own controller's zone — "
                        + "otherwise the board contradicts itself about whose card it is. "
                        + "Mark the controlling player neutral (LedgePlayer.IsNeutral) if a "
                        + "card is genuinely meant to stand on someone else's board.");

                var id = new LedgeCardId(nextId++);
                // v10: cost (card size) and range ride along with Light/Dark.
                var cs = new LedgeCardState(
                    id,
                    pp.ownerIndex,
                    pp.orientation,
                    new LedgePosition(pp.zoneId, pp.spaceId),
                    stackIndex: 0,
                    LedgeCardStats.From(pp.card));
                state.PlaceCard(cs);
                allIds.Add(id);
                if (pp.card != null)
                {
                    catalog[id] = pp.card;
                    state.RegisterCardStats(id, LedgeCardStats.From(pp.card));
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
                    LedgeCardStats.From(pc.coreCard)));
                state.Players[i].CoreCardId = coreId;
                catalog[coreId] = pc.coreCard;
                state.RegisterCardStats(coreId, LedgeCardStats.From(pc.coreCard));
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
