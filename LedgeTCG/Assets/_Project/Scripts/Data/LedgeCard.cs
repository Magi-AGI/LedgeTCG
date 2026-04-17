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
        public int scale;
        public List<LedgeKeyword> keywords = new();
        public Sprite art;
        public string wikiHash;
        [TextArea(3, 20)] public string rawContent;
        [TextArea(5, 30)] public string bakedHtml;
    }
}
