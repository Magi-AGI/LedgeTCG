using Magi.LedgeTCG.Editor.WikiImport;
using NUnit.Framework;

namespace Magi.LedgeTCG.Tests.EditMode
{
    /// Pins the sha256-v1 hash contract: line-ending canonicalisation only,
    /// versioned prefix, null distinct from empty. A failure here means the
    /// contract changed and WikiContentHash.Version must be bumped.
    public class WikiContentHashTests
    {
        [Test]
        public void Same_input_is_deterministic()
        {
            Assert.AreEqual(WikiContentHash.Compute("body"), WikiContentHash.Compute("body"));
        }

        [Test]
        public void Crlf_and_lf_canonicalise_equal()
        {
            Assert.AreEqual(
                WikiContentHash.Compute("a\nb\n"),
                WikiContentHash.Compute("a\r\nb\r\n"));
        }

        [Test]
        public void Lone_cr_and_lf_canonicalise_equal()
        {
            Assert.AreEqual(
                WikiContentHash.Compute("a\nb\n"),
                WikiContentHash.Compute("a\rb\r"));
        }

        [Test]
        public void Different_content_hashes_differ()
        {
            Assert.AreNotEqual(
                WikiContentHash.Compute("old body"),
                WikiContentHash.Compute("new body"));
        }

        [Test]
        public void Result_is_version_prefixed()
        {
            StringAssert.StartsWith("sha256-v1:", WikiContentHash.Compute("body"));
        }

        [Test]
        public void Null_content_hashes_to_null()
        {
            Assert.IsNull(WikiContentHash.Compute(null));
        }

        [Test]
        public void Empty_content_hash_is_non_null_and_distinct_from_null()
        {
            var empty = WikiContentHash.Compute("");
            Assert.IsNotNull(empty);
            Assert.AreNotEqual(WikiContentHash.Compute(null), empty);
        }

        [Test]
        public void Empty_content_matches_known_sha256_vector()
        {
            Assert.AreEqual(
                "sha256-v1:e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
                WikiContentHash.Compute(""));
        }

        [Test]
        public void Leading_and_trailing_whitespace_is_significant()
        {
            var plain = WikiContentHash.Compute("body");
            Assert.AreNotEqual(plain, WikiContentHash.Compute(" body"));
            Assert.AreNotEqual(plain, WikiContentHash.Compute("body "));
            Assert.AreNotEqual(plain, WikiContentHash.Compute("body\n"));
        }
    }
}
