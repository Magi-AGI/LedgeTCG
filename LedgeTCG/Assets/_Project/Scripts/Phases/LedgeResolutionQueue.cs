using System;
using System.Collections.Generic;

namespace Magi.LedgeTCG
{
    /// FIFO queue of pending resolutions. Effects that don't resolve
    /// atomically at apply-time enqueue work here; the rules engine
    /// drains the queue between actions so effects resolve in the order
    /// they were triggered. M3.1 defines the contract; M3.2 fills it.
    public sealed class LedgeResolutionQueue
    {
        private readonly Queue<LedgeResolutionItem> items = new();

        public int Count => items.Count;
        public bool IsEmpty => items.Count == 0;

        public void Enqueue(LedgeResolutionItem item)
        {
            if (item == null) throw new ArgumentNullException(nameof(item));
            items.Enqueue(item);
        }

        public LedgeResolutionItem Dequeue()
        {
            if (items.Count == 0)
                throw new InvalidOperationException("Queue is empty");
            return items.Dequeue();
        }

        public bool TryPeek(out LedgeResolutionItem item)
        {
            if (items.Count == 0) { item = null; return false; }
            item = items.Peek();
            return true;
        }

        public void Clear() => items.Clear();
    }
}
