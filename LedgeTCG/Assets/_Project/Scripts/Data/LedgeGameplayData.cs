using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Global gameplay configuration. Scene-load code reads this SO to
    /// size each player's zone, set turn pacing, and decide opening
    /// hand size. Balance knobs live here rather than in code so
    /// designers can tune without recompiling.
    [CreateAssetMenu(fileName = "GameplayData", menuName = "LedgeTCG/Gameplay Data")]
    public sealed class LedgeGameplayData : ScriptableObject
    {
        [Min(1)] public int zoneWidth = 3;
        [Min(1)] public int zoneHeight = 3;
        [Min(0)] public int startingHandSize = 1;
    }
}
