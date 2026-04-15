using UnityEngine;

namespace Magi.LedgeTCG
{
    /// Base type for reusable effect data (Damage, Draw, Destroy, Shift,
    /// Create, Reveal, etc.). Concrete subclasses land in M2/M3 as wiki
    /// cards require them.
    public abstract class LedgeEffect : ScriptableObject
    {
        [SerializeField] private string displayName;
        [SerializeField, TextArea] private string description;

        public string DisplayName => displayName;
        public string Description => description;
    }
}
