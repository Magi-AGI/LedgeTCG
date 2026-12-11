namespace Magi.LedgeTCG
{
    /// Per-card stats sourced from the card design (LedgeCard SO) and
    /// registered against a runtime LedgeCardId in LedgeGameState. The
    /// rules engine reads these when a card enters play so LedgeCardState
    /// can carry its own numbers — shielding the engine from needing a
    /// LedgeCard lookup in the hot path.
    ///
    /// v10 (CP025) adds the two Fight inputs Lake ruled on:
    ///   EnergyCost — the printed energy cost, i.e. the card's SIZE; the
    ///                smaller card strikes first. Null = not known, which is
    ///                never treated as small.
    ///   Range      — Fight range in formation rows; 1 unless authored.
    public readonly struct LedgeCardStats
    {
        public long Light { get; }
        public long Dark { get; }
        public long? EnergyCost { get; }
        public int Range { get; }

        public LedgeCardStats(long light, long dark)
            : this(light, dark, null, LedgeCardState.DefaultRange)
        {
        }

        public LedgeCardStats(long light, long dark, long? energyCost, int range)
        {
            if (range < 1) throw new System.ArgumentOutOfRangeException(nameof(range), range, "Range is at least 1");
            if (energyCost.HasValue && energyCost.Value < 0)
                throw new System.ArgumentOutOfRangeException(nameof(energyCost));
            Light = light;
            Dark = dark;
            EnergyCost = energyCost;
            Range = range;
        }

        /// The stats an imported card asset carries.
        public static LedgeCardStats From(LedgeCard card) =>
            card == null
                ? new LedgeCardStats(0, 0)
                : new LedgeCardStats(card.light, card.dark, card.EnergyCostOrNull,
                    card.range < 1 ? LedgeCardState.DefaultRange : card.range);
    }
}
