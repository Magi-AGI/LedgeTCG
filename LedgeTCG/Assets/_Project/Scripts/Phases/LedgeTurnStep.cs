namespace Magi.LedgeTCG
{
    /// Sub-phases within a single player's turn. A turn progresses
    /// CardPlacement → EnergyPlacement; after EnergyPlacement the active
    /// player rotates and the step resets to CardPlacement.
    public enum LedgeTurnStep
    {
        CardPlacement = 0,
        EnergyPlacement = 1,
    }
}
