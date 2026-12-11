using System;
using System.Collections.Generic;
using System.Text;

namespace Magi.LedgeTCG.Demo
{
    /// What kind of explanation a (selected card, pointed-at space) pair got.
    /// Stable codes so tests can pin the BRANCH, not just the wording.
    public enum LedgeReasonKind
    {
        /// Nothing worth saying (an empty space with nothing selected).
        None = 0,
        /// No card selected yet: the tip only names the card under the cursor.
        IdentifyOnly,
        /// The selected card's own space, with posture changes on offer.
        OwnSpaceActions,
        /// The selected card's own space, with nothing on offer.
        OwnSpaceNoActions,
        /// A legal Fight against an enemy.
        FightLegalEnemy,
        /// A legal Fight against a neutral card (legal, ranked after enemies).
        FightLegalNeutral,
        /// A legal Fight against the attacker's OWN card — only possible
        /// because the attacker is Confused.
        FightLegalConfusedAlly,
        /// The selected card belongs to someone other than the active player.
        NotYourCard,
        /// Fights and moves are Execution-step actions and this is another step.
        WrongStep,
        /// The attacker is Unconscious and cannot pay Fight's Down cost.
        CannotPayDown,
        /// The Fight reach (LedgeFightReach) does not get there.
        OutOfRange,
        /// The matcher's AlliedSpace: holds the attacker's own side.
        AlliedSpace,
        /// An empty space with nothing to Fight and no move question either
        /// (kept for completeness; since v9 empty hexes are explained as
        /// moves — see the Move kinds).
        EmptySpace,
        /// The match is over; nothing can act.
        GameOver,
        /// The engine lists no action and none of the known gates explains
        /// why. Reported honestly instead of guessed.
        Unexplained,
        /// v9: an empty touching hex the card can step into with its free move.
        MoveLegal,
        /// v9: an empty touching hex, but the card's free move is already spent.
        MoveAlreadyUsed,
        /// v9: an empty hex on the card's own board that is not touching it.
        MoveNotTouching,
        /// v9: an empty hex off the card's own board (moves never cross it).
        MoveOffBoard,
    }

    /// A short plain-language explanation for one (source, target) pair.
    public readonly struct LedgeTargetReason
    {
        public readonly LedgeReasonKind Kind;

        /// True when a right-click here would DO something (at least one
        /// legal action). Taken from the production option list, never
        /// re-derived.
        public readonly bool Legal;

        /// One or two short lines, real card names, no jargon.
        public readonly string Text;

        public LedgeTargetReason(LedgeReasonKind kind, bool legal, string text)
        {
            Kind = kind;
            Legal = legal;
            Text = text ?? string.Empty;
        }

        public static readonly LedgeTargetReason Nothing =
            new(LedgeReasonKind.None, false, string.Empty);

        public override string ToString() => $"{Kind}{(Legal ? "+" : "-")}: {Text}";
    }

    /// WHY a card can or cannot be attacked — or moved to — in words Lake can
    /// read before he clicks (v8 ask C; v9 adds moves and ties). PROVISIONAL
    /// prototype copy: Lake likes these tips and wants them kept, but they are
    /// not the final launch wording.
    ///
    /// ONE SOURCE OF TRUTH, by construction:
    ///
    ///   * The VERDICT (legal or not) is the caller's option list — the very
    ///     list a right-click executes, produced by LedgeRulesActionOptionSource
    ///     from LedgeFightMatcher candidate membership (what LedgeRules.ApplyFight
    ///     accepts) and LedgeMovement step membership (what ApplyMoveCard
    ///     accepts). This type never decides legality.
    ///   * The TARGET reason for an absence is the rules' own diagnostic:
    ///     LedgeFightMatcher.TryExplainRejection (+ LedgeFightReach.ExplainGap
    ///     for WHICH part of the reach) for a card, and
    ///     LedgeMovement.TryExplainStepRejection for an empty hex.
    ///   * The ATTACKER-side reasons are the engine's own preconditions, asked
    ///     in the engine's order: the match is not over (LedgeRules.Apply),
    ///     then the Execution step, card ownership, and the Down cost (Fight)
    ///     or the free move (a step) — and only then the target.
    ///   * Allegiance words come from LedgeAllegiance; colour and TIE words
    ///     come from the matcher (DescribeColorRank, PreferencePlaceOf, IsTie),
    ///     so a tie is never dressed up as a preference.
    ///
    /// And a guard: a "can Fight" / "Move here" sentence is only ever produced
    /// when the option list contains that action, and a refusal sentence only
    /// when it does not. If no known gate explains an absence the text says so
    /// (Unexplained) rather than inventing a rule.
    public static class LedgeTargetReasons
    {
        /// The words that separate "colour ranks" from "colour gates".
        public const string ColourIsRankingOnly = "Colour only sets the suggested order";

        /// Explain one pair. `options` is the production option list for
        /// (sourceId, target) — pass an empty list when nothing is selected.
        public static LedgeTargetReason Explain(
            LedgeMatchController controller,
            bool hasSource,
            LedgeCardId sourceId,
            LedgePosition target,
            IReadOnlyList<LedgeActionOption> options,
            Func<LedgeCardId, string> nameOf)
        {
            var state = controller != null ? controller.State : null;
            if (state == null) return LedgeTargetReason.Nothing;
            nameOf ??= id => $"Card#{id.Value}";

            LedgeHexSpace space;
            try { space = state.GetSpaceAt(target); }
            catch (Exception) { return LedgeTargetReason.Nothing; }

            bool occupied = !space.Cards.IsEmpty;
            LedgeCardState top = default;
            bool topKnown = occupied && state.TryGetCardState(space.Cards.Top, out top);
            string topName = occupied ? nameOf(space.Cards.Top) : null;

            if (!hasSource || !state.TryGetCardState(sourceId, out var source))
            {
                if (!topKnown) return LedgeTargetReason.Nothing;
                return new LedgeTargetReason(LedgeReasonKind.IdentifyOnly, false,
                    $"{topName} — {OwnerPhrase(state, top)}. Select one of your cards, then "
                    + "point here to see if it can Fight this one.");
            }

            string src = nameOf(sourceId);
            int count = options != null ? options.Count : 0;

            // ---------- the selected card's own space ----------
            if (target == source.Position)
                return ExplainOwnSpace(state, source, src, options, count);

            if (Has(options, LedgeActionKind.Fight))
                return ExplainLegalFight(controller, state, source, sourceId, src, target, nameOf);
            if (Has(options, LedgeActionKind.Step))
                return ExplainLegalStep(source, src, options);

            // Not legal. The engine's actor-side preconditions first, in its
            // own order, then the rules' diagnostic for the target.
            if (state.IsGameOver)
                return Refused(LedgeReasonKind.GameOver, "The match is over — nothing can act.");

            if (state.TurnStep != LedgeTurnStep.Execution)
                return Refused(LedgeReasonKind.WrongStep,
                    $"Fights and moves only happen in the Execution step (now: the {StepWords(state.TurnStep)} step).");

            if (source.OwnerIndex != state.ActivePlayerIndex)
                return Refused(LedgeReasonKind.NotYourCard,
                    $"{src} is {state.Players[source.OwnerIndex].DisplayName}'s card — you can only "
                    + "act with your own cards.");

            return occupied
                ? ExplainRefusedFight(state, source, sourceId, src, target, topName, nameOf)
                : ExplainRefusedStep(state, source, sourceId, src, target);
        }

        // ---------------- cards: the Fight question ----------------

        private static LedgeTargetReason ExplainRefusedFight(
            LedgeGameState state, LedgeCardState source, LedgeCardId sourceId, string src,
            LedgePosition target, string topName, Func<LedgeCardId, string> nameOf)
        {
            if (!source.Orientation.CanDown())
                return Refused(LedgeReasonKind.CannotPayDown,
                    $"{src} is {LedgeFightDemo.Word(source.Orientation)}: it can't pay Fight's cost "
                    + "of dropping a step, so it can't Fight.");

            if (!LedgeFightMatcher.TryExplainRejection(state, sourceId, target, out var rejection))
                return Refused(LedgeReasonKind.Unexplained,
                    $"The rules list {topName ?? "this space"} as a target, but no action is offered "
                    + "for it right now.");

            switch (rejection)
            {
                case LedgeFightRejection.OutOfRange:
                    return Refused(LedgeReasonKind.OutOfRange,
                        OutOfReachWords(state, source, src, target, topName, nameOf));
                case LedgeFightRejection.AlliedSpace:
                    return Refused(LedgeReasonKind.AlliedSpace,
                        $"{topName} is your own card — Fights never hit your own side "
                        + $"(unless {src} is Confused).");
                case LedgeFightRejection.EmptySpace:
                    return Refused(LedgeReasonKind.EmptySpace, "Empty space — nothing to Fight here.");
                default:
                    return Refused(LedgeReasonKind.Unexplained,
                        $"No action for {src} here, and none of the known rules explains why.");
            }
        }

        /// WHICH part of the reach misses (v10: rows from each side's
        /// relative front), with the row arithmetic from LedgeFightReach.
        private static string OutOfReachWords(
            LedgeGameState state, LedgeCardState source, string src, LedgePosition target, string topName,
            Func<LedgeCardId, string> nameOf)
        {
            string who = topName ?? "that space";
            switch (LedgeFightReach.ExplainGap(state, source.Position, target, source.Range))
            {
                case LedgeReachGap.AttackerBehindFront:
                {
                    int a = LedgeFightReach.DepthOf(state, source.Position);
                    return $"Out of reach: {src} stands {Rows(a)} behind your front line, so its "
                           + $"range {source.Range} is used up before it gets across — whatever the other "
                           + "side does. Range counts rows: 1 to cross from front line to front line, "
                           + "plus every row either card stands behind its own front.";
                }
                case LedgeReachGap.TargetBehindFront:
                {
                    int a = LedgeFightReach.DepthOf(state, source.Position);
                    int t = LedgeFightReach.DepthOf(state, target);
                    string owner = OwnerNameAt(state, target);
                    string screens = FrontLineNames(state, target.ZoneId, nameOf);
                    int reachBack = source.Range - 1 - a;
                    return $"Out of reach: {who} stands {Rows(t)} behind {owner}'s front line"
                           + (string.IsNullOrEmpty(screens) ? "" : $" ({screens} in front of it)")
                           + $". {src}'s range {source.Range} reaches "
                           + (reachBack <= 0 ? "only their front line" : $"{Rows(reachBack)} behind it")
                           + $" — this would need range {1 + a + t}.";
                }
                default:
                    return $"Out of reach: {who} isn't touching {src}. On your own board a Fight "
                           + "only reaches the touching hexes.";
            }
        }

        private static LedgeTargetReason ExplainLegalFight(
            LedgeMatchController controller, LedgeGameState state, LedgeCardState source,
            LedgeCardId sourceId, string src, LedgePosition target, Func<LedgeCardId, string> nameOf)
        {
            var candidates = controller.GetFightTargets(sourceId);
            int index = -1;
            for (int i = 0; i < candidates.Count; i++)
                if (candidates[i].Position == target) { index = i; break; }

            var candidate = index >= 0 ? candidates[index] : default;
            string targetName = index >= 0 && state.TryGetCardState(candidate.BestOccupant, out _)
                ? nameOf(candidate.BestOccupant)
                : "that space";

            // v10: this text is a hover tip, so it stays tip-sized (about the
            // v9 length): the row arithmetic in one bracket, each card's fate
            // in one line, the suggested place in one line. The full
            // blow-by-blow with the numbers is the post-Fight result
            // (DescribeExchange / DescribeExecutedFight).
            string where;
            if (target.ZoneId != source.Position.ZoneId)
            {
                // The row arithmetic, so "in range" is never a mystery.
                var reach = LedgeFightReach.CostOf(state, source.Position, target, source.Range);
                where = $"in range ({ReachSum(reach.AttackerDepth, reach.TargetDepth, reach.Cost)}, "
                        + $"range {reach.Range})";
            }
            else
            {
                where = "right next to it";
            }
            string cost = "Costs one step "
                          + $"({LedgeFightDemo.Word(source.Orientation)} -> "
                          + $"{LedgeFightDemo.Word(source.Orientation.Down())}).";

            var kind = LedgeReasonKind.FightLegalEnemy;
            string who = targetName;
            var space = state.GetSpaceAt(target);
            bool ownAlly = false, enemy = false;
            for (int i = 0; i < space.Cards.Count; i++)
            {
                if (!state.TryGetCardState(space.Cards[i], out var occ) || occ.Id == sourceId) continue;
                if (LedgeAllegiance.IsAllyOf(state, occ, source.OwnerIndex)) ownAlly = true;
                else if (LedgeAllegiance.IsEnemyOf(state, occ, source.OwnerIndex)) enemy = true;
            }
            if (ownAlly)
            {
                kind = LedgeReasonKind.FightLegalConfusedAlly;
                who = $"your own {targetName}";
            }
            else if (!enemy)
            {
                kind = LedgeReasonKind.FightLegalNeutral;
                who = $"{targetName} (neutral)";
            }

            var sb = new StringBuilder();
            sb.Append("Can Fight ").Append(who).Append(": ").Append(where).Append(". ");
            if (kind == LedgeReasonKind.FightLegalConfusedAlly)
                sb.Append("Allowed only because ").Append(src)
                  .Append(" is Confused — it can't tell friend from foe. ");
            else if (kind == LedgeReasonKind.FightLegalNeutral)
                sb.Append("Neutrals are legal; enemies are suggested first. ");
            sb.Append(cost);

            if (index >= 0 && candidate.Outcome != null)
                sb.Append('\n').Append("Predicted: ")
                  .Append(DescribeExchangeBrief(candidate.Outcome, nameOf));

            // The suggested place: only worth a line when there is a choice.
            if (index >= 0 && candidates.Count > 1)
            {
                sb.Append('\n');
                int place = LedgeFightMatcher.PreferencePlaceOf(candidates, index, out int sharedBy);
                if (sharedBy > 1)
                {
                    sb.Append("Tied with ");
                    int named = 0;
                    for (int i = 0; i < candidates.Count; i++)
                    {
                        if (i == index || !LedgeFightMatcher.IsTie(candidates[i], candidate)) continue;
                        if (named > 0) sb.Append(named == sharedBy - 2 ? " and " : ", ");
                        sb.Append(state.TryGetCardState(candidates[i].BestOccupant, out _)
                            ? nameOf(candidates[i].BestOccupant)
                            : "another space");
                        named++;
                    }
                    sb.Append(": an equal match (")
                      .Append(ColourWords(candidate.ColorRank)).Append(", ")
                      .Append(candidate.SurvivalRank == 0 ? "you survive both" : "you're destroyed in both")
                      .Append("). ").Append(ColourIsRankingOnly).Append(", never legality.");
                }
                else
                {
                    sb.Append("Suggested order: ").Append(OrdinalWord(place)).Append(" of ")
                      .Append(candidates.Count).Append(" (colour, then survival).");
                }
            }
            return new LedgeTargetReason(kind, true, sb.ToString());
        }

        /// "1 row across" / "1 across + 1 behind theirs = 2": the cost terms
        /// that are not zero, so the common front-to-front case stays short.
        private static string ReachSum(int attackerDepth, int targetDepth, int cost)
        {
            if (attackerDepth == 0 && targetDepth == 0) return "1 row across";
            var sb = new StringBuilder("1 across");
            if (attackerDepth > 0) sb.Append(" + ").Append(attackerDepth).Append(" behind your front");
            if (targetDepth > 0) sb.Append(" + ").Append(targetDepth).Append(" behind theirs");
            return sb.Append(" = ").Append(cost).ToString();
        }

        /// "neighbouring colours" — the colour pairing without its rank prose.
        private static string ColourWords(int colorRank)
        {
            string full = LedgeFightMatcher.DescribeColorRank(colorRank);
            int comma = full.IndexOf(',');
            return comma > 0 ? full.Substring(0, comma) : full;
        }

        // ---------------- v10: the exchange, in words ----------------

        /// One Fight exchange in plain words: who strikes first and why, what
        /// each blow does, who is destroyed. The same text serves a preview
        /// ("Predicted:") and an executed Fight, because both are the same
        /// LedgeFightOutcome.
        public static string DescribeExchange(LedgeFightOutcome o, Func<LedgeCardId, string> nameOf)
        {
            if (o == null) return string.Empty;
            nameOf ??= id => $"Card#{id.Value}";
            string a = nameOf(o.AttackerId), d = nameOf(o.DefenderId);
            var sb = new StringBuilder();
            sb.Append(LedgeFightResolution.DescribeOrder(o, nameOf));
            bool defenderFirst = o.Order == LedgeStrikeOrder.DefenderFirst;
            if (defenderFirst)
            {
                AppendBlow(sb, d, o.DefenderStruck, o.DefenderHit, a, o.AttackerEnergyAfter, o.AttackerLight,
                    o.AttackerDestroyed, o.CounterValue);
                AppendBlow(sb, a, o.AttackerStruck, o.AttackerHit, d, o.DefenderEnergyAfter, o.DefenderLight,
                    o.DefenderDestroyed, o.CounterValue);
            }
            else
            {
                AppendBlow(sb, a, o.AttackerStruck, o.AttackerHit, d, o.DefenderEnergyAfter, o.DefenderLight,
                    o.DefenderDestroyed, o.CounterValue);
                AppendBlow(sb, d, o.DefenderStruck, o.DefenderHit, a, o.AttackerEnergyAfter, o.AttackerLight,
                    o.AttackerDestroyed, o.CounterValue);
            }
            return sb.ToString();
        }

        /// The same exchange, tip-sized: who strikes first (and the
        /// PROVISIONAL label when nobody does), then each card's fate —
        /// the target's first. Same LedgeFightOutcome as the execution, so
        /// the tip can never predict something the Fight does not do.
        public static string DescribeExchangeBrief(LedgeFightOutcome o, Func<LedgeCardId, string> nameOf)
        {
            if (o == null) return string.Empty;
            nameOf ??= id => $"Card#{id.Value}";
            string a = nameOf(o.AttackerId), d = nameOf(o.DefenderId);
            var sb = new StringBuilder();
            switch (o.Order)
            {
                case LedgeStrikeOrder.AttackerFirst:
                    sb.Append(a).Append(" strikes first (smaller cost: ")
                      .Append(LedgeFightResolution.CostWords(o.AttackerCost)).Append(" vs ")
                      .Append(LedgeFightResolution.CostWords(o.DefenderCost)).Append(')');
                    break;
                case LedgeStrikeOrder.DefenderFirst:
                    sb.Append(d).Append(" strikes first (smaller cost: ")
                      .Append(LedgeFightResolution.CostWords(o.DefenderCost)).Append(" vs ")
                      .Append(LedgeFightResolution.CostWords(o.AttackerCost)).Append(')');
                    break;
                default:
                    sb.Append(o.OrderReason == LedgeStrikeOrderReason.UnknownCostProvisional
                        ? "both strike together (cost unknown, provisional)"
                        : "both strike together (equal cost, provisional)");
                    break;
            }
            sb.Append(" — ");
            AppendFate(sb, d, o.DefenderDestroyed, o.DefenderStruck);
            sb.Append(", ");
            AppendFate(sb, a, o.AttackerDestroyed, o.AttackerStruck);
            return sb.Append('.').ToString();
        }

        private static void AppendFate(StringBuilder sb, string name, bool destroyed, bool struck)
        {
            sb.Append(name).Append(!destroyed ? " survives"
                : struck ? " is DESTROYED" : " is DESTROYED before it strikes");
        }

        /// The status line after an accepted Fight (state.LastFight).
        public static string DescribeExecutedFight(
            LedgeGameState state, LedgeFightOutcome o, Func<LedgeCardId, string> nameOf)
        {
            if (o == null) return string.Empty;
            return "Result: " + DescribeExchange(o, nameOf);
        }

        private static void AppendBlow(
            StringBuilder sb, string striker, bool struck, int hit, string victim,
            Magi.LedgeBoardGame.Models.TokenStack victimAfter, long victimLight, bool victimDestroyed,
            long counterValue)
        {
            sb.Append(' ');
            if (!struck)
            {
                sb.Append(striker).Append(" is destroyed before it strikes.");
                return;
            }
            long mag = (long)victimAfter.DarkCount * counterValue;
            sb.Append(striker).Append(" hits ").Append(victim).Append(" for ").Append(hit)
              .Append(hit == 1 ? " counter" : " counters").Append(" -> ").Append(victim)
              .Append(victimDestroyed ? " is DESTROYED (" : " survives (")
              .Append(LedgeCardHtmlBaker.RenderNotation(mag)).Append(" Dark vs Light ")
              .Append(LedgeCardHtmlBaker.RenderNotation(victimLight)).Append(").");
        }

        private static string Rows(int n) => n == 1 ? "1 row" : $"{n} rows";

        private static string OwnerNameAt(LedgeGameState state, LedgePosition pos)
        {
            if (state.TryGetTopCard(pos, out var card))
                return state.Players[card.OwnerIndex].DisplayName;
            foreach (var z in state.Zones)
                if (z.Index == pos.ZoneId) return state.Players[z.OwnerIndex].DisplayName;
            return "their";
        }

        /// The names of the cards standing on a board's relative front — what
        /// screens a card behind them. Empty when that cannot be named.
        private static string FrontLineNames(
            LedgeGameState state, int zoneId, Func<LedgeCardId, string> nameOf)
        {
            int front = LedgeFightReach.FrontRowOf(state, zoneId);
            var names = new List<string>();
            foreach (var z in state.Zones)
            {
                if (z.Index != zoneId) continue;
                foreach (var space in z.Grid.Spaces)
                    if (space.Row == front && space.IsOccupied
                        && state.TryGetCardState(space.Cards.Top, out var c))
                        names.Add(nameOf(c.Id));
            }
            return string.Join(" and ", names);
        }

        // ---------------- empty hexes: the move question ----------------

        private static LedgeTargetReason ExplainLegalStep(
            LedgeCardState source, string src, IReadOnlyList<LedgeActionOption> options)
        {
            var step = default(LedgeActionOption);
            for (int i = 0; i < options.Count; i++)
                if (options[i].Kind == LedgeActionKind.Step) { step = options[i]; break; }
            return new LedgeTargetReason(LedgeReasonKind.MoveLegal, true,
                $"Move here: {src} steps one hex {LedgeRulesActionOptionSource.StepWords(step.StepDirection)}. "
                + $"Uses its 1 free move this turn (so no posture change after); it stays "
                + $"{LedgeFightDemo.Word(source.Orientation)}.");
        }

        private static LedgeTargetReason ExplainRefusedStep(
            LedgeGameState state, LedgeCardState source, LedgeCardId sourceId, string src, LedgePosition target)
        {
            if (!LedgeMovement.TryExplainStepRejection(state, sourceId, target, out var rejection))
            {
                // A legal step hex that offers nothing: the card-side gate.
                if (source.HasUsedFreeMove)
                    return Refused(LedgeReasonKind.MoveAlreadyUsed,
                        $"{src} already used its 1 free move this turn, so it can't move again "
                        + "until next turn.");
                return Refused(LedgeReasonKind.Unexplained,
                    $"The rules list this hex as a move for {src}, but no action is offered right now.");
            }

            switch (rejection)
            {
                case LedgeStepRejection.OtherZone:
                    return Refused(LedgeReasonKind.MoveOffBoard,
                        $"Can't move there: a free move stays on {src}'s own board. "
                        + "Empty, so there is nothing to Fight either.");
                case LedgeStepRejection.NotOwnBoard:
                    return Refused(LedgeReasonKind.MoveOffBoard,
                        $"{src} isn't standing on its own board, so it has nowhere to move.");
                case LedgeStepRejection.NotAdjacent:
                    return Refused(LedgeReasonKind.MoveNotTouching,
                        $"Can't move there: a move is one step, to an empty hex touching {src}.");
                default:
                    return Refused(LedgeReasonKind.Unexplained,
                        $"No action for {src} here, and none of the known rules explains why.");
            }
        }

        // ---------------- the card's own space ----------------

        private static LedgeTargetReason ExplainOwnSpace(
            LedgeGameState state, LedgeCardState source, string src,
            IReadOnlyList<LedgeActionOption> options, int count)
        {
            if (count > 0)
            {
                var sb = new StringBuilder();
                sb.Append("Right-click ").Append(src).Append(" itself to ");
                for (int i = 0; i < options.Count; i++)
                {
                    if (i > 0) sb.Append(" or ");
                    sb.Append(PostureWords(options[i].Kind, source.Orientation));
                }
                sb.Append(". Uses its 1 free move this turn; it stays on this space. ")
                  .Append("A card can't Fight itself.");
                if (count > 1) sb.Append(" Two choices, so a menu asks which.");
                return new LedgeTargetReason(LedgeReasonKind.OwnSpaceActions, true, sb.ToString());
            }

            if (state.IsGameOver)
                return Refused(LedgeReasonKind.GameOver, "The match is over — nothing can act.");
            if (state.TurnStep != LedgeTurnStep.Execution)
                return Refused(LedgeReasonKind.WrongStep,
                    $"Posture changes only happen in the Execution step (now: the {StepWords(state.TurnStep)} step).");
            if (source.OwnerIndex != state.ActivePlayerIndex)
                return Refused(LedgeReasonKind.NotYourCard,
                    $"{src} is {state.Players[source.OwnerIndex].DisplayName}'s card — you can only "
                    + "act with your own cards.");
            if (source.HasUsedFreeMove)
                return Refused(LedgeReasonKind.OwnSpaceNoActions,
                    $"{src} already used its 1 free move this turn, so it can't change posture "
                    + "or move until next turn. A card can't Fight itself.");
            return Refused(LedgeReasonKind.OwnSpaceNoActions,
                $"{src} is {LedgeFightDemo.Word(source.Orientation)} — no posture change is "
                + "available. A card can't Fight itself.");
        }

        // ---------------- helpers ----------------

        private static bool Has(IReadOnlyList<LedgeActionOption> options, LedgeActionKind kind)
        {
            if (options == null) return false;
            for (int i = 0; i < options.Count; i++)
                if (options[i].Kind == kind) return true;
            return false;
        }

        private static LedgeTargetReason Refused(LedgeReasonKind kind, string text) =>
            new(kind, false, text);

        private static string PostureWords(LedgeActionKind kind, LedgeOrientation from)
        {
            switch (kind)
            {
                case LedgeActionKind.MoveUp:
                    return $"stand up ({LedgeFightDemo.Word(from)} -> {LedgeFightDemo.Word(from.Up())})";
                case LedgeActionKind.MoveDown:
                    return $"drop a step ({LedgeFightDemo.Word(from)} -> {LedgeFightDemo.Word(from.Down())})";
                default:
                    return kind.ToString();
            }
        }

        private static string OrdinalWord(int n)
        {
            switch (n)
            {
                case 1: return "1st";
                case 2: return "2nd";
                case 3: return "3rd";
                default: return $"{n}th";
            }
        }

        /// Turn steps in words, not enum names.
        private static string StepWords(LedgeTurnStep step)
        {
            switch (step)
            {
                case LedgeTurnStep.CardPlacement: return "card placement";
                case LedgeTurnStep.EnergyPlacement: return "energy placement";
                case LedgeTurnStep.Execution: return "Execution";
                default: return step.ToString().ToLowerInvariant();
            }
        }

        private static string OwnerPhrase(LedgeGameState state, LedgeCardState card)
        {
            var owner = state.Players[card.OwnerIndex];
            if (owner.IsNeutral) return $"{owner.DisplayName}'s card (neutral)";
            return card.OwnerIndex == state.ActivePlayerIndex
                ? $"your card ({owner.DisplayName})"
                : $"{owner.DisplayName}'s card";
        }
    }
}
