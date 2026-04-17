namespace Magi.LedgeTCG
{
    /// Queued destroy event — moves a card from the grid to its owner's
    /// discard at drain time. The rules engine enqueues one of these
    /// per breached card during threshold resolution (M4.4) and drains
    /// the queue before returning from LedgeRules.Apply. Re-validates
    /// the target at execute because an earlier event in the same drain
    /// may already have removed it; a stale target silently no-ops.
    public sealed class LedgeDestroyCardEvent : LedgeResolutionItem
    {
        public LedgeCardId CardId { get; }

        public LedgeDestroyCardEvent(LedgeCardId cardId)
        {
            CardId = cardId;
        }

        public override void Execute(LedgeGameState state)
        {
            if (!state.TryGetCardState(CardId, out var cs)) return;
            var owner = state.Players[cs.OwnerIndex];
            state.RemoveCard(CardId);
            owner.Discard.Add(CardId);
        }
    }
}
