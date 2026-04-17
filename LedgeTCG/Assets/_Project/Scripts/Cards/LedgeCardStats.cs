namespace Magi.LedgeTCG
{
    /// Per-card threshold stats sourced from the card design (LedgeCard SO)
    /// and registered against a runtime LedgeCardId in LedgeGameState. The
    /// rules engine reads these when a card enters play so LedgeCardState
    /// can carry its own Light/Dark — shielding the engine from needing a
    /// LedgeCard lookup in the hot path.
    public readonly struct LedgeCardStats
    {
        public long Light { get; }
        public long Dark { get; }

        public LedgeCardStats(long light, long dark)
        {
            Light = light;
            Dark = dark;
        }
    }
}
