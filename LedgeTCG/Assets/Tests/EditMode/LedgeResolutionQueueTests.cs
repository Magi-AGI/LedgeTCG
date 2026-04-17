using System;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    public class LedgeResolutionQueueTests
    {
        private sealed class StubItem : LedgeResolutionItem
        {
            public int Tag { get; }
            public StubItem(int tag) { Tag = tag; }
        }

        [Test]
        public void New_queue_is_empty()
        {
            var q = new LedgeResolutionQueue();
            Assert.AreEqual(0, q.Count);
            Assert.IsTrue(q.IsEmpty);
            Assert.IsFalse(q.TryPeek(out _));
        }

        [Test]
        public void Enqueue_then_Dequeue_preserves_FIFO_order()
        {
            var q = new LedgeResolutionQueue();
            q.Enqueue(new StubItem(1));
            q.Enqueue(new StubItem(2));
            q.Enqueue(new StubItem(3));

            Assert.AreEqual(3, q.Count);
            Assert.AreEqual(1, ((StubItem)q.Dequeue()).Tag);
            Assert.AreEqual(2, ((StubItem)q.Dequeue()).Tag);
            Assert.AreEqual(3, ((StubItem)q.Dequeue()).Tag);
            Assert.IsTrue(q.IsEmpty);
        }

        [Test]
        public void TryPeek_returns_head_without_consuming()
        {
            var q = new LedgeResolutionQueue();
            q.Enqueue(new StubItem(7));
            Assert.IsTrue(q.TryPeek(out var item));
            Assert.AreEqual(7, ((StubItem)item).Tag);
            Assert.AreEqual(1, q.Count);
        }

        [Test]
        public void Dequeue_on_empty_throws()
        {
            var q = new LedgeResolutionQueue();
            Assert.Throws<InvalidOperationException>(() => q.Dequeue());
        }

        [Test]
        public void Enqueue_null_throws()
        {
            var q = new LedgeResolutionQueue();
            Assert.Throws<ArgumentNullException>(() => q.Enqueue(null));
        }

        [Test]
        public void Clear_empties_the_queue()
        {
            var q = new LedgeResolutionQueue();
            q.Enqueue(new StubItem(1));
            q.Enqueue(new StubItem(2));
            q.Clear();
            Assert.IsTrue(q.IsEmpty);
        }
    }
}
