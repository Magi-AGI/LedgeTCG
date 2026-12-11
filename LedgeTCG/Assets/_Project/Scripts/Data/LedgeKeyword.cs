using System.Collections.Generic;
using UnityEngine;

namespace Magi.LedgeTCG
{
    [CreateAssetMenu(fileName = "Keyword", menuName = "LedgeTCG/Keyword")]
    public sealed class LedgeKeyword : ScriptableObject
    {
        public string displayName;
        [TextArea] public string ruleText;
        public string wikiHash;
        /// Versioned content hash of the card's raw (non-rendered) wiki payload,
        /// format "<alg-version>:<hex>" — see WikiContentHash. Empty on assets
        /// imported before this field existed; the importer keeps using the
        /// legacy `wikiHash` timestamp comparison for those until it is populated,
        /// so adding this field causes no mass re-import.
        public string contentHash;
        [TextArea(3, 20)] public string rawContent;
        public List<LedgeEffect> effects = new();
        public List<LedgeCondition> conditions = new();
        public List<LedgeKeyword> composedOf = new();
    }
}
