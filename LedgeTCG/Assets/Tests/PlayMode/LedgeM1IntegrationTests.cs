using NUnit.Framework;
using UnityEngine;

namespace Magi.LedgeTCG.Tests.PlayMode
{
    /// M1 smoke tests: confirm wiki-imported Resources are reachable at runtime.
    /// Requires 'Ledge/Wiki/Import LG_Card + LG_Keyword' to have run at least once;
    /// the imported Resources/Ledge/* tree is the local cache, not checked in.
    public class LedgeM1IntegrationTests
    {
        private const string ImportHint =
            "Run 'Ledge/Wiki/Import LG_Card + LG_Keyword' once before this test.";

        [Test]
        public void Resources_Ledge_Cards_Load()
        {
            var cards = Resources.LoadAll<LedgeCard>("Ledge/Cards");
            Assert.IsNotNull(cards);
            Assert.Greater(
                cards.Length, 0,
                $"Expected at least one LedgeCard under Resources/Ledge/Cards. {ImportHint}");
        }

        [Test]
        public void Resources_Ledge_Keywords_Load()
        {
            var keywords = Resources.LoadAll<LedgeKeyword>("Ledge/Keywords");
            Assert.IsNotNull(keywords);
            Assert.Greater(
                keywords.Length, 0,
                $"Expected at least one LedgeKeyword under Resources/Ledge/Keywords. {ImportHint}");
        }
    }
}
