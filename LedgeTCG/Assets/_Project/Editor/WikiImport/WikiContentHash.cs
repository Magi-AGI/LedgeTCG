using System.Security.Cryptography;
using System.Text;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    /// Versioned content hash of a wiki card's raw (non-rendered) payload,
    /// used by the importer to decide whether a card actually changed. The
    /// provider's `updated_at` timestamp is not a reliable change signal: it
    /// can stay put across a real edit and drift across a no-op.
    ///
    /// Hash contract (sha256-v1):
    /// - null content hashes to null — an absent payload is not the same as
    ///   an empty one.
    /// - Canonicalisation is line endings only: "\r\n" and lone "\r" become
    ///   "\n". Nothing else is touched — no trimming, no case-folding, no
    ///   whitespace stripping.
    /// - The canonical string is UTF-8 encoded, SHA-256 hashed, and rendered
    ///   as "sha256-v1:" + lowercase hex.
    ///
    /// Changing any part of the canonicalisation or encoding requires a
    /// Version bump, so stored hashes from the old contract are recognised
    /// and migrated rather than silently mis-compared.
    internal static class WikiContentHash
    {
        internal const string Version = "sha256-v1";

        internal const string RenderedSemanticVersion = "rsem-sha256-v1";

        internal static string Compute(string content) => Digest(Version, content);

        /// Same SHA-256 / UTF-8 / line-ending canonicalisation as Compute — only the
        /// version sentinel differs, so a hash stored under the OLD whole-payload
        /// contract ("sha256-v1:") is recognised as a different contract and counts as
        /// changed exactly ONCE, then terminates. Do not reuse "sha256-v1:" here: that
        /// would silently mis-compare two different payload definitions.
        ///
        /// Input is the output of WikiCardHtmlBaker.CanonicalizeRenderedSemantic,
        /// not the raw rendered payload.
        internal static string ComputeRenderedSemantic(string canonicalSemanticPayload) =>
            Digest(RenderedSemanticVersion, canonicalSemanticPayload);

        /// The one hash implementation behind every sentinel.
        private static string Digest(string version, string content)
        {
            if (content == null) return null;
            var canonical = content.Replace("\r\n", "\n").Replace('\r', '\n');
            using var sha = SHA256.Create();
            var digest = sha.ComputeHash(Encoding.UTF8.GetBytes(canonical));
            var sb = new StringBuilder(version.Length + 1 + digest.Length * 2);
            sb.Append(version).Append(':');
            foreach (var b in digest) sb.Append(b.ToString("x2"));
            return sb.ToString();
        }
    }
}
