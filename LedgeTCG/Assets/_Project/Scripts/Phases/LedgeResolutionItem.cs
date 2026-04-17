namespace Magi.LedgeTCG
{
    /// Base type for items enqueued onto LedgeResolutionQueue. Concrete
    /// resolution items (triggered effects, pending damage, delayed
    /// abilities) arrive in M3.2+. Kept as an empty marker in M3.1 so
    /// the queue has a stable element type to serialize and assert
    /// against before any effects exist.
    public abstract class LedgeResolutionItem
    {
    }
}
