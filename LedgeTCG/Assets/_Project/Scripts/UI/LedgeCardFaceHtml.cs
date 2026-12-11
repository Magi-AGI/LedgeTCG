using System;

namespace Magi.LedgeTCG.UI
{
    /// Narrows a WHOLE imported wiki page down to just the card face.
    ///
    /// WHY THIS EXISTS. The bakedHtml on an imported LedgeCard asset is not a
    /// card fragment — it is the card's entire rendered wiki page: the
    /// &lt;style&gt; block, the .lg-card face, and then the page's Bootstrap
    /// accordion chrome (notes, boards, stubs). That chrome contains
    /// &lt;h2&gt; and &lt;button&gt;, which HtmlSubsetParser deliberately
    /// rejects, so feeding the raw field to LedgeCardFaceRenderer throws and
    /// LedgeFightDemo had to blank the field to boot at all.
    ///
    /// The rejected tags are ALL outside the .lg-card subtree. Inside it the
    /// only tags present are a, div, i, p, span and strong — every one of
    /// which the parser already allows. So the fix is to hand the renderer
    /// only the subtree it was written for, and to leave HtmlSubsetParser's
    /// allow-list exactly as strict as it is: markup drift anywhere inside a
    /// card face still throws loudly.
    ///
    /// The extraction is a quote-aware balanced-&lt;div&gt; scan rather than a
    /// regex, because attribute values in this markup legitimately contain
    /// '&gt;' and '&lt;' (tooltip bodies, data-* payloads) and a regex ends
    /// the tag early on them.
    public static class LedgeCardFaceHtml
    {
        private const string CardClassMarker = "class=\"lg-card\"";

        /// Returns the &lt;style&gt; block (when present) followed by the
        /// balanced .lg-card element, or null when `html` is empty or has no
        /// .lg-card root. Never throws on malformed input — an unbalanced
        /// subtree returns null so callers can fall back.
        public static string ExtractCardFragment(string html)
        {
            if (string.IsNullOrEmpty(html)) return null;

            int cardStart = FindCardStart(html);
            if (cardStart < 0) return null;

            int cardEnd = FindBalancedDivEnd(html, cardStart);
            if (cardEnd < 0) return null;

            string style = ExtractStyleBlock(html, cardStart);
            string card = html.Substring(cardStart, cardEnd - cardStart);
            return style == null ? card : style + "\n" + card;
        }

        /// True when `html` contains an extractable .lg-card subtree.
        public static bool HasCardFragment(string html) =>
            ExtractCardFragment(html) != null;

        /// The index of the '&lt;' that opens the element carrying
        /// class="lg-card", or -1.
        private static int FindCardStart(string html)
        {
            int marker = html.IndexOf(CardClassMarker, StringComparison.Ordinal);
            if (marker < 0) return -1;
            int open = html.LastIndexOf('<', marker);
            return open;
        }

        /// A &lt;style&gt;...&lt;/style&gt; block occurring before `limit`, or
        /// null. The renderer does not interpret it, but HtmlSubsetParser
        /// accepts it as raw text and the renderer's own documentation assumes
        /// the baker's fixed layout, so keeping it preserves the fragment's
        /// shape as the baker emitted it.
        private static string ExtractStyleBlock(string html, int limit)
        {
            int open = html.IndexOf("<style", 0, Math.Min(limit, html.Length),
                StringComparison.OrdinalIgnoreCase);
            if (open < 0) return null;
            int close = html.IndexOf("</style>", open, StringComparison.OrdinalIgnoreCase);
            if (close < 0 || close > limit) return null;
            return html.Substring(open, close + "</style>".Length - open);
        }

        /// Scans forward from the opening tag at `start` and returns the index
        /// just past the matching &lt;/div&gt;, or -1 if the subtree never
        /// closes. Quote-aware: '&gt;' inside an attribute value does not end
        /// a tag. Self-closing divs do not open a level.
        private static int FindBalancedDivEnd(string html, int start)
        {
            int depth = 0;
            int i = start;
            int n = html.Length;

            while (i < n)
            {
                if (html[i] != '<') { i++; continue; }

                // Closing tag.
                if (i + 1 < n && html[i + 1] == '/')
                {
                    int gt = html.IndexOf('>', i);
                    if (gt < 0) return -1;
                    if (IsDivName(html, i + 2, gt))
                    {
                        depth--;
                        if (depth == 0) return gt + 1;
                        if (depth < 0) return -1;
                    }
                    i = gt + 1;
                    continue;
                }

                // Comment or declaration: skip wholesale, no quote rules apply.
                if (i + 1 < n && html[i + 1] == '!')
                {
                    if (string.CompareOrdinal(html, i, "<!--", 0, 4) == 0)
                    {
                        int end = html.IndexOf("-->", i + 4, StringComparison.Ordinal);
                        if (end < 0) return -1;
                        i = end + 3;
                    }
                    else
                    {
                        int gt = html.IndexOf('>', i);
                        if (gt < 0) return -1;
                        i = gt + 1;
                    }
                    continue;
                }

                // Opening tag: walk to its '>' honouring quoted attributes.
                int j = i + 1;
                char quote = '\0';
                bool selfClosing = false;
                while (j < n)
                {
                    char c = html[j];
                    if (quote != '\0')
                    {
                        if (c == quote) quote = '\0';
                    }
                    else if (c == '"' || c == '\'')
                    {
                        quote = c;
                    }
                    else if (c == '>')
                    {
                        selfClosing = j > i + 1 && html[j - 1] == '/';
                        break;
                    }
                    j++;
                }
                if (j >= n) return -1;

                int nameEnd = i + 1;
                while (nameEnd < j && !char.IsWhiteSpace(html[nameEnd])
                       && html[nameEnd] != '/' && html[nameEnd] != '>')
                    nameEnd++;
                if (IsDivName(html, i + 1, nameEnd) && !selfClosing) depth++;

                i = j + 1;
            }
            return -1;
        }

        /// Case-insensitive "is the trimmed span [from,to) exactly 'div'".
        private static bool IsDivName(string s, int from, int to)
        {
            while (from < to && char.IsWhiteSpace(s[from])) from++;
            while (to > from && char.IsWhiteSpace(s[to - 1])) to--;
            if (to - from != 3) return false;
            return (s[from] | 0x20) == 'd'
                && (s[from + 1] | 0x20) == 'i'
                && (s[from + 2] | 0x20) == 'v';
        }
    }
}
