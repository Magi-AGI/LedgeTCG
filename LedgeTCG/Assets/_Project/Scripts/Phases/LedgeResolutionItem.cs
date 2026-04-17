namespace Magi.LedgeTCG
{
    /// Base type for items enqueued onto LedgeResolutionQueue. Real
    /// events (destroy, draw, flip, summon) override Execute to commit
    /// their mutation against the passed state; Execute is virtual with
    /// a no-op default so marker-style stubs can still exercise pure
    /// queue mechanics without committing to any side effects. Events
    /// are expected to re-validate their target at execute time — an
    /// earlier event in the same drain may have invalidated a later
    /// one (e.g. two destroy events aimed at the same card).
    public abstract class LedgeResolutionItem
    {
        public virtual void Execute(LedgeGameState state) { }
    }
}
