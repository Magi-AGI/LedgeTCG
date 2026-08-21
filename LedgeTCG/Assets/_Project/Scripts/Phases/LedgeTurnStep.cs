namespace Magi.LedgeTCG
{
    /// Sub-phases within a single player's turn. A turn progresses
    /// CardPlacement → EnergyPlacement → Execution; after Execution the
    /// active player rotates and the step resets to CardPlacement.
    ///
    /// Execution (CP004 Lake decision #3) is where declared-intent
    /// actions such as Fight resolve, after energy has been placed. For
    /// now the player selects each action and target by hand; the intent
    /// is that this eventually follows a behaviour-tree-like traversal
    /// order, with the repetitive choices optionally automated and the
    /// meaningful ones left to the player. No automation exists yet.
    public enum LedgeTurnStep
    {
        CardPlacement = 0,
        EnergyPlacement = 1,
        Execution = 2,
    }
}
