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
        public List<LedgeEffect> effects = new();
        public List<LedgeCondition> conditions = new();
        public List<LedgeKeyword> composedOf = new();
    }
}
