namespace Magi.LedgeBoardGame.Models
{
    /// What the importer learned about a card's printed Light/Dark thresholds,
    /// recorded separately from the numeric values themselves.
    ///
    /// Why this exists: `light` and `dark` are `long`, so "no value" and
    /// "the printed value is zero" were the same bit pattern. The importer
    /// used `light == 0 && dark == 0` as a stand-in for "never imported",
    /// which meant every card whose source genuinely has no threshold
    /// re-fetched its rendered HTML on every import, forever. On the live
    /// roster that is 116 of 129 cards.
    ///
    /// Unknown is deliberately 0 so that assets serialized before this field
    /// existed deserialize as Unknown. The importer re-reads every card on
    /// every import (no provider dependency signal exists), so no state is
    /// terminal: each import records the current answer afresh.
    public enum WikiThresholdState
    {
        /// No import has recorded a threshold state yet (legacy asset, or
        /// never imported). The next import records one.
        Unknown = 0,

        /// The rendered payload was read and the source child cards
        /// (`+light_value` / `+dark_value`) do not exist — the wiki emits an
        /// `unknown-view` placeholder. `light`/`dark` stay 0 and that 0 is
        /// authoritative — never reported as a printed zero.
        SourceAbsent = 1,

        /// Both thresholds were read from the source. The values may
        /// legitimately be 0.
        Parsed = 2,

        /// The child cards exist but their values could not be read —
        /// schema or template drift. This is a failure to surface and count,
        /// never a silent 0. Not terminal: retried on the next import, and
        /// recovers as soon as the source or the parser is fixed.
        ParseFailed = 3,
    }
}
