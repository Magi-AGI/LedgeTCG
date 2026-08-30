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
        /// Destruction threshold: when a card's hex-space accumulates
        /// DarkCount >= light, this card is destroyed to its owner's
        /// discard. High light = tougher, NOT healthier — the wiki's
        /// inversion. 0 means "no threshold set" (treated as
        /// indestructible-by-threshold during V1 import gaps).
        /// Stored as long because printed values carry K/M/B suffixes
        /// up to ~9B, which overflows int.
        public long light;
        /// Create/restore threshold (deferred past V1): LightCount >= dark
        /// on a space will summon/restore this card. Kept here so wiki
        /// import can already populate the value.
        public long dark;
        public List<LedgeKeyword> keywords = new();
        public Sprite art;
        public string wikiHash;
        [TextArea(3, 20)] public string rawContent;
        [TextArea(5, 30)] public string bakedHtml;
    }
}
