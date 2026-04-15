using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Base type for reusable condition data (energy thresholds,
    /// orientation match, adjacency predicates, etc.). Concrete subclasses
    /// land in M2/M3 as wiki cards require them.
    public abstract class LedgeCondition : ScriptableObject
    {
        [SerializeField] private string displayName;
        [SerializeField, TextArea] private string description;

        public string DisplayName => displayName;
        public string Description => description;
    }
}
