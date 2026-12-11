using System.Collections.Generic;

namespace Magi.LedgeTCG.Demo
{
    /// The real action kinds a (source, target) pair can currently produce.
    ///
    /// Deliberately short. These are exactly the LedgeAction shapes
    /// LedgeRules.Apply actually handles for a card already on the grid
    /// during Execution:
    ///
    ///   Fight    -> LedgeFightAction      -> LedgeRules.ApplyFight
    ///   MoveUp   -> LedgeMoveCardAction(Up)   -> LedgeRules.ApplyMoveCard
    ///   MoveDown -> LedgeMoveCardAction(Down) -> LedgeRules.ApplyMoveCard
    ///   Step     -> LedgeMoveCardAction(In/Out/Left/Right, destination)
    ///                                         -> LedgeRules.ApplyMoveCard (v9)
    ///
    /// NOTHING ELSE IS LISTED ON PURPOSE. The stack directions (Over/Under)
    /// are named in LedgeMoveDirection but LedgeRules throws
    /// NotSupportedException for them, and offering them would be advertising
    /// a move the engine refuses. Since v9 the four PLANAR directions are real
    /// (a one-hex step to an empty touching hex on the card's own board,
    /// LedgeMovement), so Step targets that DESTINATION hex, while MoveUp /
    /// MoveDown still target the card's own space (posture, not position).
    public enum LedgeActionKind
    {
        Fight = 0,
        MoveUp = 1,
        MoveDown = 2,
        /// v9: a planar step to the target hex (LedgeMovement).
        Step = 3,
    }

    /// One legal action the player could pick for a (source card, target
    /// space) pair, with the words to show for it.
    ///
    /// Carries no legality of its own: it is produced only by an
    /// ILedgeActionOptionSource and is still submitted through
    /// LedgeMatchController, so LedgeRules remains the authority. If the two
    /// ever disagree the engine wins and the UI reports the refusal.
    public readonly struct LedgeActionOption
    {
        public readonly LedgeActionKind Kind;
        public readonly LedgeCardId SourceId;
        public readonly LedgePosition Target;

        /// Menu row text, e.g. "Fight — Ashward Sentinel (zone 0 space 6)".
        public readonly string Label;

        /// v9, Step only: the direction name of the step, as LedgeMovement
        /// classified it. Unused by the other kinds.
        public readonly LedgeMoveDirection StepDirection;

        public LedgeActionOption(
            LedgeActionKind kind, LedgeCardId sourceId, LedgePosition target, string label)
            : this(kind, sourceId, target, label, default)
        {
        }

        public LedgeActionOption(
            LedgeActionKind kind, LedgeCardId sourceId, LedgePosition target, string label,
            LedgeMoveDirection stepDirection)
        {
            Kind = kind;
            SourceId = sourceId;
            Target = target;
            Label = label ?? string.Empty;
            StepDirection = stepDirection;
        }

        /// The engine action this option submits. Only used for the movement
        /// kinds; Fight is submitted through LedgeMatchController.TryFight so
        /// it travels the controller's own Fight entry point.
        public LedgeAction BuildMoveAction(int playerIndex)
        {
            switch (Kind)
            {
                case LedgeActionKind.MoveUp:
                    return new LedgeMoveCardAction(playerIndex, SourceId, LedgeMoveDirection.Up);
                case LedgeActionKind.MoveDown:
                    return new LedgeMoveCardAction(playerIndex, SourceId, LedgeMoveDirection.Down);
                case LedgeActionKind.Step:
                    return new LedgeMoveCardAction(playerIndex, SourceId, StepDirection, Target);
                default:
                    return null;
            }
        }

        public override string ToString() => $"{Kind}@{Target}";
    }

    /// Where a (source, target) pair's legal actions come from.
    ///
    /// An interface for exactly one reason: so a test can substitute a
    /// controlled provider and drive the multi-option dispatch arm
    /// deterministically, without the production path ever inventing an
    /// action to make a menu appear. Production always uses
    /// LedgeRulesActionOptionSource.
    public interface ILedgeActionOptionSource
    {
        /// Appends every legal action for this pair to `into`, best-first.
        /// Must clear `into` first, and must never mutate the game state.
        void Collect(
            LedgeMatchController controller,
            LedgeCardId sourceId,
            LedgePosition target,
            List<LedgeActionOption> into);
    }

    /// The production option source: asks the SAME predicates LedgeRules
    /// gates on, and asks LedgeFightMatcher (through the controller) the one
    /// question that decides Fight target legality.
    ///
    /// This is a QUERY of the rules, not a second copy of them:
    ///
    ///   Fight target legality  -> LedgeMatchController.GetFightTargets
    ///                             membership, which is literally what
    ///                             LedgeRules.ApplyFight accepts. Range,
    ///                             the ally rule, confusion, neutral
    ///                             eligibility and self-exclusion are
    ///                             therefore not restated here at all.
    ///   Down cost              -> LedgeOrientationExtensions.CanDown
    ///   Movement legality      -> LedgeOrientationExtensions.CanUp/CanDown
    ///                             plus LedgeCardState.HasUsedFreeMove,
    ///                             the same two things ApplyMoveCard checks.
    ///   Step destination (v9)  -> LedgeMovement.GetSteps membership (own
    ///                             board, touching hex, empty) plus the same
    ///                             HasUsedFreeMove allowance. A space holds a
    ///                             card or it does not, so a target space can
    ///                             offer a Fight or a Step, never both.
    ///   Step / ownership       -> state.TurnStep and card.OwnerIndex vs
    ///                             state.ActivePlayerIndex, the same fields
    ///                             LedgeRules.Apply and both handlers read.
    ///
    /// The step/ownership checks are the only genuinely restated conditions,
    /// and they are restated as a presentation filter — a menu that lists an
    /// action the engine will certainly refuse is worse than an empty menu.
    /// Execution still goes through LedgeRules, so a disagreement surfaces as
    /// a reported refusal rather than as an illegal mutation.
    public sealed class LedgeRulesActionOptionSource : ILedgeActionOptionSource
    {
        public void Collect(
            LedgeMatchController controller,
            LedgeCardId sourceId,
            LedgePosition target,
            List<LedgeActionOption> into)
        {
            if (into == null) return;
            into.Clear();
            if (controller == null) return;

            var state = controller.State;
            if (state == null || state.IsGameOver) return;
            if (!state.TryGetCardState(sourceId, out var source)) return;

            // LedgeRules.Apply rejects any action whose PlayerIndex is not the
            // active player, and both ApplyFight and ApplyMoveCard also
            // require the acting player to OWN the card.
            if (source.OwnerIndex != state.ActivePlayerIndex) return;

            // Fight and MoveCard are both Execution-step actions.
            if (state.TurnStep != LedgeTurnStep.Execution) return;

            if (target == source.Position)
            {
                CollectMoves(source, sourceId, target, into);
                return;
            }

            CollectFight(controller, state, source, sourceId, target, into);
            CollectStep(state, source, sourceId, target, into);
        }

        /// v9: a planar step onto `target`, if LedgeMovement lists it and the
        /// card still holds its single free move (the same allowance the
        /// posture ladder spends — CP007r).
        private static void CollectStep(
            LedgeGameState state, LedgeCardState source, LedgeCardId sourceId,
            LedgePosition target, List<LedgeActionOption> into)
        {
            if (source.HasUsedFreeMove) return;
            var steps = LedgeMovement.GetSteps(state, sourceId);
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i].Destination != target) continue;
                into.Add(new LedgeActionOption(
                    LedgeActionKind.Step, sourceId, target,
                    $"Move here — one hex {StepWords(steps[i].Direction)} "
                    + $"(zone {target.ZoneId} space {target.SpaceId}), uses the free move",
                    steps[i].Direction));
                return;
            }
        }

        /// Plain words for a step direction, in the board's own terms.
        public static string StepWords(LedgeMoveDirection direction)
        {
            switch (direction)
            {
                case LedgeMoveDirection.In: return "forward, toward the seam";
                case LedgeMoveDirection.Out: return "back, away from the seam";
                case LedgeMoveDirection.Left:
                case LedgeMoveDirection.Right: return "sideways along the row";
                default: return direction.ToString();
            }
        }

        /// The orientation ladder on the card's own space. One free movement
        /// per card per turn (CP007r), so a card that has spent it has no
        /// movement option at all until turns advance.
        private static void CollectMoves(
            LedgeCardState source, LedgeCardId sourceId, LedgePosition target,
            List<LedgeActionOption> into)
        {
            if (source.HasUsedFreeMove) return;

            if (source.Orientation.CanUp())
            {
                into.Add(new LedgeActionOption(
                    LedgeActionKind.MoveUp, sourceId, target,
                    $"Move Up — {LedgeFightDemo.Word(source.Orientation)}"
                    + $" -> {LedgeFightDemo.Word(source.Orientation.Up())}"));
            }

            if (source.Orientation.CanDown())
            {
                into.Add(new LedgeActionOption(
                    LedgeActionKind.MoveDown, sourceId, target,
                    $"Move Down — {LedgeFightDemo.Word(source.Orientation)}"
                    + $" -> {LedgeFightDemo.Word(source.Orientation.Down())}"));
            }
        }

        /// Fight on another space. Candidate membership is the whole target
        /// test; the Down cost is the attacker-side precondition ApplyFight
        /// checks before it touches anything.
        private static void CollectFight(
            LedgeMatchController controller, LedgeGameState state,
            LedgeCardState source, LedgeCardId sourceId, LedgePosition target,
            List<LedgeActionOption> into)
        {
            var candidates = controller.GetFightTargets(sourceId);
            bool listed = false;
            LedgeCardId best = default;
            for (int i = 0; i < candidates.Count; i++)
            {
                if (candidates[i].Position != target) continue;
                listed = true;
                best = candidates[i].BestOccupant;
                break;
            }
            if (!listed) return;

            // No Down left to pay means ApplyFight refuses regardless of
            // target, so the pair genuinely has no legal action.
            if (!source.Orientation.CanDown()) return;

            string name = state.TryGetCardState(best, out _)
                ? NameOf(controller, best)
                : "the space";

            into.Add(new LedgeActionOption(
                LedgeActionKind.Fight, sourceId, target,
                $"Fight — {name} (zone {target.ZoneId} space {target.SpaceId}),"
                + $" costs Down: {LedgeFightDemo.Word(source.Orientation)}"
                + $" -> {LedgeFightDemo.Word(source.Orientation.Down())}"));
        }

        private static string NameOf(LedgeMatchController controller, LedgeCardId id)
        {
            if (controller.TryGetCardData(id, out var data)
                && data != null
                && !string.IsNullOrEmpty(data.displayName))
                return data.displayName;
            return $"Card#{id.Value}";
        }
    }
}
