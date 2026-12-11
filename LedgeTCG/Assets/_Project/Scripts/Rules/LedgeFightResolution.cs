using System;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG
{
    /// Who strikes first in a Fight (v10, CP025).
    public enum LedgeStrikeOrder
    {
        AttackerFirst = 0,
        DefenderFirst = 1,
        /// Both blows land together, then destruction is checked.
        Simultaneous = 2,
    }

    /// Why that order — so every display can say it plainly.
    public enum LedgeStrikeOrderReason
    {
        /// Lake's rule: the card with the SMALLER printed energy cost strikes
        /// first, whoever started the Fight.
        SmallerCostFirst = 0,
        /// Equal printed costs. No tie rule exists in the card or rules data,
        /// so both strike together — a PROVISIONAL default awaiting Lake's
        /// confirmation, not an approved rule.
        EqualCostProvisional = 1,
        /// At least one printed cost is not known. An unknown cost never
        /// counts as smaller (that would be a free first strike), so neither
        /// card goes first: both strike together, like an equal-cost tie.
        UnknownCostProvisional = 2,
    }

    /// The complete, predicted-or-executed result of one Fight exchange.
    /// Produced by ONE function (LedgeFightResolution.Resolve): the preview
    /// the indicators show and the Fight LedgeRules executes are the same
    /// computation, so they cannot drift.
    public sealed class LedgeFightOutcome
    {
        public LedgeCardId AttackerId { get; internal set; }
        public LedgeCardId DefenderId { get; internal set; }
        public long? AttackerCost { get; internal set; }
        public long? DefenderCost { get; internal set; }
        public LedgeStrikeOrder Order { get; internal set; }
        public LedgeStrikeOrderReason OrderReason { get; internal set; }

        /// Counters each side WOULD deal (printed Dark / counter value).
        public int AttackerHit { get; internal set; }
        public int DefenderHit { get; internal set; }

        /// Whether each side actually struck. A fighter destroyed by a first
        /// strike never deals its pending hit.
        public bool AttackerStruck { get; internal set; }
        public bool DefenderStruck { get; internal set; }

        public bool AttackerDestroyed { get; internal set; }
        public bool DefenderDestroyed { get; internal set; }

        /// Each fighter's counters after the exchange (before a destroyed
        /// card leaves the board, which clears them).
        public TokenStack AttackerEnergyAfter { get; internal set; }
        public TokenStack DefenderEnergyAfter { get; internal set; }

        /// 10^EncounterScale — what one counter is worth here.
        public long CounterValue { get; internal set; }

        /// The printed Light each fighter had (kept so the result can still be
        /// described after a destroyed card has left the board).
        public long AttackerLight { get; internal set; }
        public long DefenderLight { get; internal set; }

        public bool AttackerSurvives => !AttackerDestroyed;
        /// The attacker is destroyed by the defender's first strike before it
        /// deals anything (Lake's "destroyed before it had a chance").
        public bool AttackerDestroyedBeforeStriking => AttackerDestroyed && !AttackerStruck;
        public bool DefenderDestroyedBeforeStriking => DefenderDestroyed && !DefenderStruck;
    }

    /// THE FIGHT EXCHANGE (v10, CP025 — Lake's rulings).
    ///
    ///   * A Fight is TWO-WAY: the defender always hits back. Retaliation is
    ///     free (no Down) and is not limited by the defender's own range.
    ///   * Each side hits with its printed DARK, converted to counters at the
    ///     encounter scale: Dark / 10^EncounterScale, rounded DOWN (a counter
    ///     is the unit; a card never deals more than it prints). At the demo's
    ///     Scale 3, Dark 2000 = 2 counters.
    ///   * Counters land on the struck CARD's own TokenStack with the
    ///     board-game entry rule (an incoming Dark first cancels Light).
    ///   * A card is destroyed when the Dark on it, as a magnitude
    ///     (count × 10^scale), reaches its printed Light (Light must be > 0),
    ///     counting counters it already carried.
    ///   * ORDER: the card with the SMALLER printed ENERGY COST strikes first,
    ///     whoever initiated. Lethality is checked after that first hit; a
    ///     card destroyed by it never deals its pending hit.
    ///   * EQUAL cost: no authoritative tie rule exists in the repo or the
    ///     card data, so both blows land together — PROVISIONAL, awaiting
    ///     Lake's confirmation (EqualCostProvisional).
    ///   * UNKNOWN cost (either side): never treated as smaller, so neither
    ///     strikes first — the same simultaneous handling, labelled
    ///     UnknownCostProvisional.
    ///
    /// Pure: Preview reads the state and mutates nothing. LedgeRules.ApplyFight
    /// calls the same Preview on the same state and then applies its result.
    public static class LedgeFightResolution
    {
        /// Strike order for two printed costs (null = unknown).
        public static LedgeStrikeOrder OrderOf(
            long? attackerCost, long? defenderCost, out LedgeStrikeOrderReason reason)
        {
            if (!attackerCost.HasValue || !defenderCost.HasValue)
            {
                reason = LedgeStrikeOrderReason.UnknownCostProvisional;
                return LedgeStrikeOrder.Simultaneous;
            }
            if (attackerCost.Value == defenderCost.Value)
            {
                reason = LedgeStrikeOrderReason.EqualCostProvisional;
                return LedgeStrikeOrder.Simultaneous;
            }
            reason = LedgeStrikeOrderReason.SmallerCostFirst;
            return attackerCost.Value < defenderCost.Value
                ? LedgeStrikeOrder.AttackerFirst
                : LedgeStrikeOrder.DefenderFirst;
        }

        /// Counters a card with printed `dark` deals at `encounterScale`.
        public static int CountersFor(long dark, int encounterScale)
        {
            if (dark <= 0) return 0;
            long perCounter = LedgeEncounterScale.CounterValue(encounterScale);
            long counters = dark / perCounter;
            return counters > int.MaxValue ? int.MaxValue : (int)counters;
        }

        /// True when `stack`'s Dark reaches `light` at `encounterScale`.
        public static bool IsLethal(TokenStack stack, long light, int encounterScale)
        {
            if (stack == null || light <= 0) return false;
            int dark = stack.DarkCount;
            if (dark <= 0) return false;
            return LedgeEncounterScale.Magnitude(dark, encounterScale) >= light;
        }

        /// The exchange `attackerId` would have with `defenderId` on the live
        /// board. Mutates nothing. Both cards must be on the grid.
        public static LedgeFightOutcome Preview(
            LedgeGameState state, LedgeCardId attackerId, LedgeCardId defenderId)
        {
            if (state == null) throw new ArgumentNullException(nameof(state));
            if (!state.TryGetCardState(attackerId, out var attacker))
                throw new InvalidOperationException($"Attacker {attackerId} is not on the grid");
            if (!state.TryGetCardState(defenderId, out var defender))
                throw new InvalidOperationException($"Defender {defenderId} is not on the grid");
            return Resolve(attacker, defender, state);
        }

        private static LedgeFightOutcome Resolve(
            LedgeCardState attacker, LedgeCardState defender, LedgeGameState state)
        {
            int scale = state.EncounterScale;
            var o = new LedgeFightOutcome
            {
                AttackerId = attacker.Id,
                DefenderId = defender.Id,
                AttackerCost = attacker.EnergyCost,
                DefenderCost = defender.EnergyCost,
                AttackerHit = CountersFor(attacker.Dark, scale),
                DefenderHit = CountersFor(defender.Dark, scale),
                CounterValue = LedgeEncounterScale.CounterValue(scale),
                AttackerLight = attacker.Light,
                DefenderLight = defender.Light,
                AttackerEnergyAfter = attacker.Energy.Clone(),
                DefenderEnergyAfter = defender.Energy.Clone(),
            };
            o.Order = OrderOf(attacker.EnergyCost, defender.EnergyCost, out var reason);
            o.OrderReason = reason;

            switch (o.Order)
            {
                case LedgeStrikeOrder.AttackerFirst:
                    o.AttackerStruck = true;
                    Hit(o.DefenderEnergyAfter, o.AttackerHit);
                    o.DefenderDestroyed = Breaks(o.DefenderEnergyAfter, defender, state);
                    if (!o.DefenderDestroyed)
                    {
                        o.DefenderStruck = true;
                        Hit(o.AttackerEnergyAfter, o.DefenderHit);
                        o.AttackerDestroyed = Breaks(o.AttackerEnergyAfter, attacker, state);
                    }
                    break;

                case LedgeStrikeOrder.DefenderFirst:
                    o.DefenderStruck = true;
                    Hit(o.AttackerEnergyAfter, o.DefenderHit);
                    o.AttackerDestroyed = Breaks(o.AttackerEnergyAfter, attacker, state);
                    if (!o.AttackerDestroyed)
                    {
                        o.AttackerStruck = true;
                        Hit(o.DefenderEnergyAfter, o.AttackerHit);
                        o.DefenderDestroyed = Breaks(o.DefenderEnergyAfter, defender, state);
                    }
                    break;

                default:
                    o.AttackerStruck = true;
                    o.DefenderStruck = true;
                    Hit(o.DefenderEnergyAfter, o.AttackerHit);
                    Hit(o.AttackerEnergyAfter, o.DefenderHit);
                    o.DefenderDestroyed = Breaks(o.DefenderEnergyAfter, defender, state);
                    o.AttackerDestroyed = Breaks(o.AttackerEnergyAfter, attacker, state);
                    break;
            }
            return o;
        }

        private static void Hit(TokenStack target, int counters)
        {
            if (counters > 0) target.ResolveEntry(Tone.Dark, counters);
        }

        private static bool Breaks(TokenStack stack, LedgeCardState card, LedgeGameState state) =>
            IsLethal(stack, card.Light, state.EncounterScale) && CanBeDestroyed(card, state);

        /// Destructibility hook. V1 is open — every card is destructible.
        /// Future keywords (Indestructible, Fortitude, …) plug in here
        /// without reshaping the exchange.
        private static bool CanBeDestroyed(LedgeCardState card, LedgeGameState state) => true;

        /// Plain words for an order, for tooltips and status lines.
        public static string DescribeOrder(LedgeFightOutcome o, Func<LedgeCardId, string> nameOf)
        {
            if (o == null) return string.Empty;
            nameOf ??= id => $"Card#{id.Value}";
            string a = nameOf(o.AttackerId), d = nameOf(o.DefenderId);
            string ac = CostWords(o.AttackerCost), dc = CostWords(o.DefenderCost);
            switch (o.OrderReason)
            {
                case LedgeStrikeOrderReason.SmallerCostFirst:
                    return o.Order == LedgeStrikeOrder.AttackerFirst
                        ? $"{a} is smaller (cost {ac} vs {dc}), so it strikes first."
                        : $"{d} is smaller (cost {dc} vs {ac}), so it strikes first — even though {a} attacks.";
                case LedgeStrikeOrderReason.EqualCostProvisional:
                    return $"Equal cost ({ac} = {dc}): both strike together "
                           + "(provisional tie rule, awaiting confirmation).";
                default:
                    return $"Cost unknown ({ac} vs {dc}): neither strikes first, both strike together "
                           + "(provisional).";
            }
        }

        public static string CostWords(long? cost) =>
            cost.HasValue ? LedgeCardHtmlBaker.RenderNotation(cost.Value) : "unknown";
    }
}
