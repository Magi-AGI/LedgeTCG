using System.Collections.Generic;
using Magi.LedgeBoardGame.Models;
using UnityEngine;

namespace Magi.LedgeTCG
{
    [CreateAssetMenu(fileName = "Card", menuName = "LedgeTCG/Card")]
    public sealed class LedgeCard : ScriptableObject
    {
        public string displayName;
        [TextArea] public string flavorText;
        public Tone primaryTone;
        public Tone secondaryTone;
        /// Wheel colour identity, from the shared twelve-colour definition in
        /// Magi.LedgeBoardGame.Models. Distinct from primaryTone/secondaryTone,
        /// which are Light/Dark valence, not colour — the engine had no colour
        /// model at all before this.
        ///
        /// A list rather than primary/secondary fields: most cards are mono- or
        /// dual-coloured, but the shape costs nothing and matches
        /// LedgeColorWheel.Strongest / HasRelationship, which take colour sets.
        ///
        /// Left EMPTY by this slice. Population from the wiki's per-card
        /// `card_color` subcards is a separate importer pass, as light/dark
        /// were before M4.4c.
        public List<LedgeColor> colors = new();
        public int scale;
        /// Destruction threshold: when the Dark counters ON THIS CARD (v10:
        /// energy belongs to the card) reach a magnitude >= light, this card
        /// is destroyed to its owner's discard. High light = tougher, NOT
        /// healthier — the wiki's inversion. 0 means "no threshold set"
        /// (treated as indestructible-by-threshold during V1 import gaps).
        /// Stored as long because printed values carry K/M/B suffixes
        /// up to ~9B, which overflows int.
        public long light;
        /// v10 (CP025): the card's printed Dark is what it HITS FOR in a
        /// Fight — and in the retaliation that answers one — converted to
        /// counters at the encounter scale (LedgeFightResolution).
        public long dark;
        public List<LedgeKeyword> keywords = new();
        public Sprite art;
        public string wikiHash;
        /// Versioned content hash of the card's raw (non-rendered) wiki payload,
        /// format "<alg-version>:<hex>" — see WikiContentHash. Empty on assets
        /// imported before this field existed; the importer keeps using the
        /// legacy `wikiHash` timestamp comparison for those until it is populated,
        /// so adding this field causes no mass re-import.
        public string contentHash;
        /// What the importer learned about `light`/`dark` last cycle, kept
        /// separate from the numbers so a printed 0 is distinguishable from
        /// "no value recorded". Unknown (0) on assets serialized before this
        /// field existed. Every card is re-read every import, so this is a
        /// record of the last answer, not a gate on whether to look again.
        public WikiThresholdState thresholdState;
        [TextArea(3, 20)] public string rawContent;
        [TextArea(5, 30)] public string bakedHtml;
        /// "rsem-sha256-v1:" hash (WikiContentHash.ComputeRenderedSemantic) of
        /// the canonical SEMANTIC rendered payload last imported — per-request
        /// Decko slot ids excluded. The raw parent payload is a shared template,
        /// so only the rendered payload reflects child-field edits. Empty, or a
        /// hash under the older "sha256-v1:" whole-payload contract, counts as
        /// changed exactly once.
        public string renderedHash;

        /// v10 (CP025): the card's printed ENERGY COST — the wiki's
        /// `+energy_cost`, imported from the rendered card's `.lg-card-cost`
        /// slot. Lake: "card size is determined by its energy cost field, not
        /// its light or dark values", and in a Fight the SMALLER card strikes
        /// first. Meaningful only when energyCostState is Parsed; read it
        /// through EnergyCostOrNull so an unread cost can never pass for 0.
        /// Fields appended last so existing assets only gain lines at the end.
        public long energyCost;

        /// What the importer learned about energyCost (same states as the
        /// thresholds). Unknown on assets serialized before v10.
        public WikiThresholdState energyCostState;

        /// v10 (CP025): Fight RANGE in formation rows. The wiki card template
        /// has no range field, so every card is range 1 unless a card asset
        /// says otherwise; the demo's dev control changes the RUNTIME range of
        /// one card, never this asset.
        [Min(1)] public int range = 1;

        /// The printed energy cost, or null when it was not read (absent,
        /// unparseable, or never imported). Null must never be treated as
        /// "small" — see LedgeFightResolution.
        public long? EnergyCostOrNull =>
            energyCostState == WikiThresholdState.Parsed ? energyCost : (long?)null;
    }
}
