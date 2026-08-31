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

            long light = 0, dark = 0;
            if (state.TryGetCardStats(action.CardId, out var stats))
            {
                light = stats.Light;
                dark = stats.Dark;
            }
            var cardState = new LedgeCardState(
                action.CardId,
                player.Index,
                LedgeOrientation.FaceDownUpright,
                action.TargetPosition,
                stackIndex: 0,
                light,
                dark);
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

            var space = state.GetSpaceAt(action.TargetPosition);
            if (!space.IsOccupied)
                throw new InvalidOperationException(
                    $"Energy can only be placed on an occupied hex; target ({action.TargetPosition.ZoneId},{action.TargetPosition.SpaceId}) is empty");

            state.ConsumeEnergyBudget(action.Tone);
            space.Energy.ResolveEntry(action.Tone, 1);

            // No threshold resolution here, deliberately. CP003 Lake
            // decision #1: energy accumulates passively, and a major
            // state change requires a declared action carrying intent.
            // Destruction now happens only under ApplyFight. The energy
            // stays on the space until some declared intent spends it.
        }

        /// Fight / Attack — the first declared-intent action (CP003
        /// decisions #1 and #3). The acting card pays one Down, applies a
        /// single dark counter to the target space, and only then may
        /// threshold destruction resolve.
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

            var space = state.GetSpaceAt(action.TargetPosition);
            if (!space.IsOccupied)
                throw new InvalidOperationException(
                    $"Fight requires an occupied target; ({action.TargetPosition.ZoneId},{action.TargetPosition.SpaceId}) is empty");

            // CP004 decision #1: you may fight enemies and neutrals, never
            // allies. Destruction resolves against the whole space, so a
            // space holding ANY ally is off limits — otherwise the Fight
            // would be friendly fire on everything stacked there.
            for (int i = 0; i < space.Cards.Count; i++)
            {
                if (!state.TryGetCardState(space.Cards[i], out var occupant)) continue;
                if (!IsAllyOf(state, occupant, action.PlayerIndex)) continue;
                throw new InvalidOperationException(
                    $"Fight cannot target allied card {occupant.Id} at "
                    + $"({action.TargetPosition.ZoneId},{action.TargetPosition.SpaceId})");
            }

            attacker.Down();
            space.Energy.ResolveEntry(Tone.Dark, 1);
            ResolveThresholdDestruction(state, space);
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
        /// Only the orientation directions (Up, Down) are implemented here.
        /// The planar and stack directions throw NotSupportedException so an
        /// unimplemented move cannot be mistaken for a legal one.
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

                default:
                    throw new NotSupportedException(
                        $"Movement direction {action.Direction} is not implemented yet");
            }
        }

        private static void RequireFreeMove(LedgeCardState card, LedgeCardId id)
        {
            if (card.HasUsedFreeMove)
                throw new InvalidOperationException(
                    $"Card {id} has already used its free movement this turn");
        }

        /// Alliance test (CP004 decision #1). Cards sharing a non-neutral
        /// controller are allies; a card is therefore its own ally, which
        /// is what makes self-targeting illegal. Cards controlled by a
        /// Neutral player are neither allies nor enemies — not even of
        /// each other — so they are always fair game.
        ///
        /// Control is read from OwnerIndex because the model has no
        /// separate controller field yet. Once social Convert lands and
        /// control can diverge from ownership, this is the single place
        /// that has to start asking "who controls it" instead.
        private static bool IsAllyOf(LedgeGameState state, LedgeCardState card, int playerIndex)
        {
            if (card.OwnerIndex != playerIndex) return false;
            return !state.Players[card.OwnerIndex].IsNeutral;
        }

        /// Physical-mode destruction. Called only from a declared-intent
        /// action (currently ApplyFight) — never from passive energy
        /// placement, per CP003 Lake decision #1.
        ///
        /// Every card whose Light threshold is at-or-below the space's
        /// current dark MAGNITUDE is enqueued for destruction to its
        /// owner's discard. Magnitude is the counter count scaled by
        /// 10^EncounterScale (CP003 decision #4), so at Scale 3 a single
        /// dark counter carries 1000 and satisfies a printed 1K
        /// threshold. At the default Scale 0 a counter is worth 1 and
        /// this reduces to the original raw-count comparison.
        ///
        /// Snapshot the space's card ids from the
        /// pre-destruction stack because drain-time removal rewrites it.
        /// When at least one card breaches, the space's energy clears
        /// in a single reset event (not gradual). Actual RemoveCard +
        /// Discard mutations run when LedgeRules.Apply drains the queue.
        private static void ResolveThresholdDestruction(LedgeGameState state, LedgeHexSpace space)
        {
            if (space.Cards.IsEmpty) return;
            int darkCount = space.Energy.DarkCount;
            if (darkCount <= 0) return;
            long darkMagnitude = LedgeEncounterScale.Magnitude(darkCount, state.EncounterScale);

            List<LedgeCardId> destroyed = null;
            for (int i = 0; i < space.Cards.Count; i++)
            {
                var id = space.Cards[i];
                if (!state.TryGetCardState(id, out var cs)) continue;
                if (cs.Light <= 0) continue;
                if (darkMagnitude < cs.Light) continue;
                if (!CanBeDestroyed(cs, state)) continue;
                (destroyed ??= new List<LedgeCardId>()).Add(id);
            }
            if (destroyed == null) return;

            foreach (var id in destroyed)
                state.ResolutionQueue.Enqueue(new LedgeDestroyCardEvent(id));
            space.Energy.SetCount(Tone.Light, 0);
            space.Energy.SetCount(Tone.Dark, 0);
            space.Energy.BottomTone = null;
        }

        /// Destructibility hook. V1 is open — every card is destructible.
        /// Future keywords (Indestructible, Fortitude, …) plug in here
        /// without reshaping the breach flow.
        private static bool CanBeDestroyed(LedgeCardState card, LedgeGameState state) => true;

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
