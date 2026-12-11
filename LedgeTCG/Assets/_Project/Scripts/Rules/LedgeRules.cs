using System;
using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG
{
    /// Pure-logic rules engine. All state transitions flow through
    /// Apply(state, action); the engine holds no state of its own,
    /// uses no RNG, and performs no IO, so given identical inputs it
    /// always produces identical outputs. Apply mutates the passed
    /// state in place (matching existing LedgeGameState style) rather
    /// than returning a new instance.
    public static class LedgeRules
    {
        /// Runs the once-per-match "turn begins" ritual for the active
        /// player. Draws one card if the current step is CardPlacement —
        /// scenarios that start mid-turn in EnergyPlacement skip the
        /// draw, matching the "draw happens before CP" model. Empty
        /// deck is a silent no-op (fatigue TODO).
        public static void StartMatch(LedgeGameState state)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (state.IsGameOver) return;
            if (state.TurnStep == LedgeTurnStep.CardPlacement)
                DrawForActivePlayer(state);
        }

        /// Validates the action against the current state and applies
        /// it. Throws InvalidOperationException on a wrong-player,
        /// wrong-step, or otherwise illegal action; throws
        /// NotSupportedException on an action kind the current
        /// milestone does not handle. After every successful action,
        /// re-checks the win condition and stamps WinnerIndex on the
        /// state if exactly one player is still standing.
        public static void Apply(LedgeGameState state, LedgeAction action)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (action == null) throw new ArgumentNullException(nameof(action));
            if (state.IsGameOver)
                throw new InvalidOperationException("Game is over; no further actions accepted");

            if (action.PlayerIndex != state.ActivePlayerIndex)
                throw new InvalidOperationException(
                    $"Action from player {action.PlayerIndex} but active player is {state.ActivePlayerIndex}");

            switch (action)
            {
                case LedgePassAction:
                    ApplyPass(state);
                    break;
                case LedgePlayCardAction play:
                    ApplyPlayCard(state, play);
                    break;
                case LedgeMoveEnergyAction move:
                    ApplyMoveEnergy(state, move);
                    break;
                case LedgeFightAction fight:
                    ApplyFight(state, fight);
                    break;
                case LedgeMoveCardAction move:
                    ApplyMoveCard(state, move);
                    break;
                default:
                    throw new NotSupportedException(
                        $"Action kind {action.GetType().Name} is not handled yet");
            }

            DrainResolutionQueue(state);
            CheckWinCondition(state);
        }

        /// Drains the state's ResolutionQueue in FIFO order, executing
        /// each queued item against the live state. Called once at the
        /// tail of Apply so each high-level action leaves the queue
        /// empty — the win check downstream always sees the post-
        /// resolution state.
        private static void DrainResolutionQueue(LedgeGameState state)
        {
            while (!state.ResolutionQueue.IsEmpty)
            {
                var item = state.ResolutionQueue.Dequeue();
                item.Execute(state);
            }
        }

        /// Walks the three-step turn: CardPlacement → EnergyPlacement →
        /// Execution → (rotate) CardPlacement. Execution was inserted by
        /// CP004 decision #3 as the phase where declared-intent actions
        /// resolve. The draw still fires only on the rotation back into
        /// CardPlacement, so the extra step does not hand out an extra card.
        private static void ApplyPass(LedgeGameState state)
        {
            switch (state.TurnStep)
            {
                case LedgeTurnStep.CardPlacement:
                    state.SetTurnStep(LedgeTurnStep.EnergyPlacement);
                    state.GrantEnergyBudget(1, 1);
                    return;

                case LedgeTurnStep.EnergyPlacement:
                    // Unspent energy does not carry into Execution — the
                    // budget belongs to the placement step that granted it.
                    state.SetTurnStep(LedgeTurnStep.Execution);
                    state.GrantEnergyBudget(0, 0);
                    return;

                case LedgeTurnStep.Execution:
                    state.SetTurnStep(LedgeTurnStep.CardPlacement);
                    state.GrantEnergyBudget(0, 0);
                    state.AdvanceTurn();
                    DrawForActivePlayer(state);
                    return;

                default:
                    // Fail loudly rather than rotating. A future turn step
                    // that nobody wired up here would otherwise silently end
                    // the turn and deal a card, which surfaces later as a
                    // mysterious extra draw rather than as this throw.
                    throw new InvalidOperationException(
                        $"Pass has no handling for turn step {state.TurnStep}");
            }
        }

        private static void DrawForActivePlayer(LedgeGameState state)
        {
            // Empty deck is a graceful no-op for now; fatigue /
            // deck-out-loss is deferred until the design spells it out.
            state.TryDrawCard(state.ActivePlayerIndex, out _);
        }

        private static void ApplyPlayCard(LedgeGameState state, LedgePlayCardAction action)
        {
            if (state.TurnStep != LedgeTurnStep.CardPlacement)
                throw new InvalidOperationException(
                    $"PlayCard is only legal during CardPlacement (current step: {state.TurnStep})");

            var player = state.ActivePlayer;
            if (!player.Hand.Contains(action.CardId))
                throw new InvalidOperationException(
                    $"Card {action.CardId} is not in player {player.Index}'s hand");

            var zone = state.ZoneOf(player.Index);
            if (action.TargetPosition.ZoneId != zone.Index)
                throw new InvalidOperationException(
                    $"Card must be played into the active player's zone {zone.Index}; target was zone {action.TargetPosition.ZoneId}");

            var space = state.GetSpaceAt(action.TargetPosition);
            if (!space.Cards.IsEmpty)
                throw new InvalidOperationException(
                    $"Target space ({action.TargetPosition.ZoneId},{action.TargetPosition.SpaceId}) is already occupied");

            // v10: the registered stats carry the printed energy cost (card
            // size, null when unknown) and range as well as Light/Dark.
            var stats = state.TryGetCardStats(action.CardId, out var registered)
                ? registered
                : new LedgeCardStats(0, 0);
            var cardState = new LedgeCardState(
                action.CardId,
                player.Index,
                LedgeOrientation.FaceDownUpright,
                action.TargetPosition,
                stackIndex: 0,
                stats);
            state.PlaceCard(cardState);
            player.Hand.Remove(action.CardId);
        }

        private static void ApplyMoveEnergy(LedgeGameState state, LedgeMoveEnergyAction action)
        {
            if (state.TurnStep != LedgeTurnStep.EnergyPlacement)
                throw new InvalidOperationException(
                    $"MoveEnergy is only legal during EnergyPlacement (current step: {state.TurnStep})");

            var zone = state.ZoneOf(action.PlayerIndex);
            if (action.TargetPosition.ZoneId != zone.Index)
                throw new InvalidOperationException(
                    $"Energy must be placed in the active player's zone {zone.Index}; target was zone {action.TargetPosition.ZoneId}");

            // v10 (CP025): energy goes ON THE CARD — the top card of the hex —
            // because the card is the board-game space and carries its energy
            // when it moves. An empty hex has no card to hold it.
            if (!state.TryGetTopCard(action.TargetPosition, out var holder))
                throw new InvalidOperationException(
                    $"Energy can only be placed on an occupied hex; target ({action.TargetPosition.ZoneId},{action.TargetPosition.SpaceId}) is empty");

            state.ConsumeEnergyBudget(action.Tone);
            holder.Energy.ResolveEntry(action.Tone, 1);

            // No threshold resolution here, deliberately. CP003 Lake
            // decision #1: energy accumulates passively, and a major
            // state change requires a declared action carrying intent.
            // Destruction happens only under ApplyFight.
        }

        /// Fight / Attack — the first declared-intent action (CP003
        /// decisions #1 and #3). The acting card pays one Down, then the two
        /// cards EXCHANGE blows (v10, CP025 — Lake's rulings):
        ///
        ///   * the defender always hits back, free (no Down), whatever its
        ///     own range;
        ///   * each hits with its printed Dark, in counters at the encounter
        ///     scale, landing on the struck card's own energy;
        ///   * the smaller printed ENERGY COST strikes first whoever
        ///     initiated; a card destroyed by that first hit deals nothing;
        ///   * equal or unknown cost: both strike together (PROVISIONAL);
        ///   * a card whose Dark reaches its printed Light is destroyed.
        ///
        /// The exchange is LedgeFightResolution.Preview — the very function
        /// the target indicators show — computed on this state and applied
        /// here, so a preview and the Fight it predicts cannot disagree.
        ///
        /// Unlike MoveEnergy this crosses zones: the target may sit in
        /// any player's zone. That is the whole point — it is the only
        /// route to an opponent's card.
        ///
        /// Every check runs before any mutation, so a rejected Fight
        /// leaves both the attacker and the target untouched.
        private static void ApplyFight(LedgeGameState state, LedgeFightAction action)
        {
            if (state.TurnStep != LedgeTurnStep.Execution)
                throw new InvalidOperationException(
                    $"Fight is only legal during Execution (current step: {state.TurnStep})");

            if (!state.TryGetCardState(action.AttackerCardId, out var attacker))
                throw new InvalidOperationException(
                    $"Attacker {action.AttackerCardId} is not on the grid");

            if (attacker.OwnerIndex != action.PlayerIndex)
                throw new InvalidOperationException(
                    $"Card {action.AttackerCardId} is owned by player {attacker.OwnerIndex}, "
                    + $"not the acting player {action.PlayerIndex}");

            // The Down cost must be payable up front. An unconscious card
            // is at the bottom of the ladder and has nothing left to spend.
            if (!attacker.Orientation.CanDown())
                throw new InvalidOperationException(
                    $"Attacker {action.AttackerCardId} is {attacker.Orientation} and cannot pay the Down cost to Fight");

            // Validates the position itself (unknown zone / out-of-range
            // space) before anything else looks at it.
            state.GetSpaceAt(action.TargetPosition);

            // CP023: target legality is decided SOLELY by matcher candidate
            // membership. That single question carries range (LedgeFightReach
            // — v10: the attacker's range in formation rows from both
            // relative fronts), the CP004 ally rule including mixed stacks,
            // confused allegiance-blindness, neutral eligibility,
            // self-exclusion and the occupied-space requirement — so those
            // rules have exactly one definition instead of two that can drift
            // apart.
            //
            // Ranking still orders candidates but never gates them: a
            // Same-coloured enemy in range — or one the attacker would not
            // survive — is a perfectly legal target.
            //
            // This runs BEFORE any mutation, so a rejected Fight leaves the
            // attacker's orientation, every card's energy and every card
            // untouched.
            var candidates = LedgeFightMatcher.GetCandidates(state, action.AttackerCardId);
            LedgeFightCandidate? chosen = null;
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i].Position == action.TargetPosition) { chosen = candidates[i]; break; }
            if (chosen == null)
            {
                LedgeFightMatcher.TryExplainRejection(
                    state, action.AttackerCardId, action.TargetPosition, out var rejection);
                throw new InvalidOperationException(
                    $"Fight cannot target ({action.TargetPosition.ZoneId},"
                    + $"{action.TargetPosition.SpaceId}) from "
                    + $"({attacker.Position.ZoneId},{attacker.Position.SpaceId}): {rejection}");
            }

            // The card this Fight hits is the one the matcher ranked for that
            // space (v10: damage lands on a CARD, which owns its energy).
            // Same function, same state as every preview the player saw.
            var outcome = LedgeFightResolution.Preview(
                state, action.AttackerCardId, chosen.Value.BestOccupant);

            attacker.Down();
            ApplyOutcome(state, attacker, outcome.AttackerEnergyAfter, outcome.AttackerDestroyed);
            ApplyOutcome(state, state.GetCardState(outcome.DefenderId),
                outcome.DefenderEnergyAfter, outcome.DefenderDestroyed);
            state.RecordLastFight(outcome);
        }

        /// Writes one fighter's post-exchange counters and, when the exchange
        /// destroyed it, queues it to its owner's discard (the queue drains at
        /// the end of Apply). A destroyed card's counters go with it.
        private static void ApplyOutcome(
            LedgeGameState state, LedgeCardState card, TokenStack after, bool destroyed)
        {
            if (destroyed)
            {
                card.Energy.SetCount(Tone.Light, 0);
                card.Energy.SetCount(Tone.Dark, 0);
                card.Energy.BottomTone = null;
                state.ResolutionQueue.Enqueue(new LedgeDestroyCardEvent(card.Id));
                return;
            }
            card.Energy.SetCount(Tone.Light, after.LightCount);
            card.Energy.SetCount(Tone.Dark, after.DarkCount);
            card.Energy.BottomTone = after.BottomTone;
        }

        /// Free movement during Execution (CP007 Lake decision, bounded by
        /// CP007r). Movement costs no energy and no Down, but each card gets
        /// exactly ONE free movement per turn.
        ///
        /// That single allowance is what makes Fight's Down price renewable
        /// without making it unlimited: a card that knelt to Fight can spend
        /// its move to stand back up and Fight again, but cannot stand up a
        /// second time in the same turn — so Fight → Up → Fight → Up
        /// terminates rather than looping. Across turns the allowance
        /// refreshes (LedgeGameState.AdvanceTurn), giving the oscillation
        /// between standing and kneeling that was the original intent.
        ///
        /// Fight does NOT consume this allowance; its Down is a Fight cost.
        /// A voluntary MoveCard(Down) does consume it, so choosing to kneel
        /// forfeits the recovery for that turn.
        ///
        /// v9 (CP024): the PLANAR directions (In/Out/Left/Right) are a one-hex
        /// step to an empty touching hex on the card's own board — legality is
        /// LedgeMovement's, the allowance is this same single free move, so a
        /// card that stepped cannot also stand up this turn and vice versa.
        /// A step never changes orientation, so it neither pays nor needs
        /// Fight's Down. The stack directions (Over/Under) still throw
        /// NotSupportedException so an unimplemented move cannot be mistaken
        /// for a legal one.
        ///
        /// Every check runs before any mutation, and the allowance is spent
        /// only after the move actually applies — so a rejected move leaves
        /// the card exactly as it was and still holding its movement.
        private static void ApplyMoveCard(LedgeGameState state, LedgeMoveCardAction action)
        {
            if (state.TurnStep != LedgeTurnStep.Execution)
                throw new InvalidOperationException(
                    $"Movement is only legal during Execution (current step: {state.TurnStep})");

            if (!state.TryGetCardState(action.CardId, out var card))
                throw new InvalidOperationException(
                    $"Card {action.CardId} is not on the grid");

            if (card.OwnerIndex != action.PlayerIndex)
                throw new InvalidOperationException(
                    $"Card {action.CardId} is owned by player {card.OwnerIndex}, "
                    + $"not the acting player {action.PlayerIndex}");

            // The allowance is checked per-direction rather than up front, so
            // an unimplemented direction still reports NotSupportedException
            // even for a card that has already moved. Otherwise "Left is not
            // built yet" would masquerade as "you already moved", which is a
            // misleading error and would hide the missing feature.
            switch (action.Direction)
            {
                case LedgeMoveDirection.Up:
                    if (!card.Orientation.CanUp())
                        throw new InvalidOperationException(
                            $"Card {action.CardId} is {card.Orientation} and cannot move Up");
                    RequireFreeMove(card, action.CardId);
                    card.Up();
                    card.SpendFreeMove();
                    return;

                case LedgeMoveDirection.Down:
                    if (!card.Orientation.CanDown())
                        throw new InvalidOperationException(
                            $"Card {action.CardId} is {card.Orientation} and cannot move Down");
                    RequireFreeMove(card, action.CardId);
                    card.Down();
                    card.SpendFreeMove();
                    return;

                case LedgeMoveDirection.In:
                case LedgeMoveDirection.Out:
                case LedgeMoveDirection.Left:
                case LedgeMoveDirection.Right:
                    ApplyStep(state, card, action);
                    return;

                default:
                    throw new NotSupportedException(
                        $"Movement direction {action.Direction} is not implemented yet");
            }
        }

        /// One planar step (v9). Every check runs before the single mutation,
        /// in this order: the action names a hex, the hex exists, it is a legal
        /// step for this card (LedgeMovement — own board, touching, empty),
        /// the named direction matches where the hex really is, and the card
        /// still holds its free move. Only then does the card move and the
        /// allowance get spent, so a refused step changes nothing at all.
        private static void ApplyStep(LedgeGameState state, LedgeCardState card, LedgeMoveCardAction action)
        {
            if (!action.Destination.HasValue)
                throw new InvalidOperationException(
                    $"Planar movement {action.Direction} needs a destination hex: a hex has six "
                    + "neighbours and the four planar direction names cannot pick one on their own");

            var destination = action.Destination.Value;
            // Validates the position itself (unknown zone / out-of-range
            // space) before anything else looks at it, as ApplyFight does.
            state.GetSpaceAt(destination);

            if (LedgeMovement.TryExplainStepRejection(state, action.CardId, destination, out var rejection))
                throw new InvalidOperationException(
                    $"Card {action.CardId} cannot step from ({card.Position.ZoneId},{card.Position.SpaceId}) "
                    + $"to ({destination.ZoneId},{destination.SpaceId}): {rejection}");

            if (!LedgeMovement.TryClassify(state, card.Position, destination, out var actual)
                || actual != action.Direction)
                throw new InvalidOperationException(
                    $"The step to ({destination.ZoneId},{destination.SpaceId}) is {actual}, "
                    + $"not {action.Direction}");

            RequireFreeMove(card, action.CardId);
            state.MoveCard(action.CardId, destination);
            card.SpendFreeMove();
        }

        private static void RequireFreeMove(LedgeCardState card, LedgeCardId id)
        {
            if (card.HasUsedFreeMove)
                throw new InvalidOperationException(
                    $"Card {id} has already used its free movement this turn");
        }

        // CP023: the alliance test that used to live here moved to
        // LedgeAllegiance, shared with LedgeFightMatcher so the rules layer
        // and the target matcher cannot drift on who counts as a friend.
        // Fight now reaches it through matcher candidate membership rather
        // than asking directly.

        // v10: the old space-wide ResolveThresholdDestruction is gone. Energy
        // belongs to cards, and destruction is decided per card inside the
        // exchange (LedgeFightResolution, which also owns the
        // CanBeDestroyed hook), then applied by ApplyOutcome above.

        /// Last-player-standing win check. A player is alive while
        /// their core card is reachable — on the grid, in hand, or in
        /// deck. Only discard (or removed-from-game) counts as lost,
        /// since scenarios may legitimately seed the core in hand or
        /// a mid-deck slot. Players without a CoreCardId opt out; if
        /// no player has one, no winner is ever stamped.
        private static void CheckWinCondition(LedgeGameState state)
        {
            var alive = new List<int>(state.Players.Count);
            bool anyConfigured = false;
            for (int i = 0; i < state.Players.Count; i++)
            {
                var p = state.Players[i];
                if (!p.CoreCardId.HasValue) { alive.Add(i); continue; }
                anyConfigured = true;
                var coreId = p.CoreCardId.Value;
                if (state.CardStates.ContainsKey(coreId)
                    || p.Hand.Contains(coreId)
                    || p.Deck.Contains(coreId))
                    alive.Add(i);
            }
            if (!anyConfigured) return;
            if (alive.Count == 1) state.SetWinner(alive[0]);
        }
    }
}
