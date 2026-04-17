using System;
using System.Collections.Generic;
using System.Text;

namespace Magi.LedgeTCG.UI
{
    public enum HtmlNodeKind { Element, Text }

    public sealed class HtmlNode
    {
        public HtmlNodeKind Kind;
        public string Tag;
        public string Text;
        public Dictionary<string, string> Attrs;
        public List<HtmlNode> Children;

        public string GetAttr(string name) =>
            Attrs != null && Attrs.TryGetValue(name, out var v) ? v : null;

        public bool HasClass(string cls)
        {
            var c = GetAttr("class");
            if (string.IsNullOrEmpty(c)) return false;
            int i = 0;
            while (i < c.Length)
            {
                while (i < c.Length && char.IsWhiteSpace(c[i])) i++;
                int start = i;
                while (i < c.Length && !char.IsWhiteSpace(c[i])) i++;
                if (i - start == cls.Length && string.CompareOrdinal(c, start, cls, 0, cls.Length) == 0)
                    return true;
            }
            return false;
        }
    }

    /// Hand-rolled parser for the narrow subset the WikiCardHtmlBaker emits:
    /// div, span, p, strong, em, a, img, plus the raw-content style and script
    /// blocks that the baker may leave at the top of the fragment. Tags outside
    /// that set throw — if the baker's output drifts, we want to notice loudly
    /// rather than silently paper over it in the renderer.
    public static class HtmlSubsetParser
    {
        private static readonly HashSet<string> AllowedTags = new()
        {
            "div", "span", "p", "strong", "em", "a", "img", "style", "script", "b", "i"
        };
        private static readonly HashSet<string> VoidTags = new()
        {
            "img", "br", "hr", "meta", "link", "input"
        };
        private static readonly HashSet<string> RawTextTags = new() { "style", "script" };

        public static IReadOnlyList<HtmlNode> Parse(string html)
        {
            if (html == null) throw new ArgumentNullException(nameof(html));
            int pos = 0;
            var roots = new List<HtmlNode>();
            while (pos < html.Length)
            {
                var node = ReadNode(html, ref pos, expectedClose: null);
                if (node == null) break;
                roots.Add(node);
            }
            return roots;
        }

        private static HtmlNode ReadNode(string s, ref int pos, string expectedClose)
        {
            SkipWhitespaceAndComments(s, ref pos);
            if (pos >= s.Length) return null;
            if (s[pos] != '<') return ReadText(s, ref pos);

            if (pos + 1 < s.Length && s[pos + 1] == '/')
            {
                int endPos = s.IndexOf('>', pos);
                if (endPos < 0) throw new InvalidOperationException(
                    "Unterminated closing tag at position " + pos);
                var closing = s.Substring(pos + 2, endPos - pos - 2).Trim().ToLowerInvariant();
                if (expectedClose == null || closing != expectedClose)
                    throw new InvalidOperationException(
                        $"Unexpected closing tag </{closing}> at position {pos} " +
                        $"(expected </{expectedClose ?? "(root)"}>)");
                pos = endPos + 1;
                return null;
            }

            if (s[pos + 1] == '!')
            {
                SkipDoctype(s, ref pos);
                return ReadNode(s, ref pos, expectedClose);
            }

            return ReadElement(s, ref pos);
        }

        private static HtmlNode ReadElement(string s, ref int pos)
        {
            pos++; // consume '<'
            int nameStart = pos;
            while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '>' && s[pos] != '/')
                pos++;
            var tag = s.Substring(nameStart, pos - nameStart).ToLowerInvariant();
            if (string.IsNullOrEmpty(tag))
                throw new InvalidOperationException("Empty tag at position " + nameStart);
            if (!AllowedTags.Contains(tag))
                throw new InvalidOperationException(
                    $"Unsupported tag <{tag}> at position {nameStart}");

            var attrs = ReadAttributes(s, ref pos, out bool selfClosed);
            var node = new HtmlNode
            {
                Kind = HtmlNodeKind.Element,
                Tag = tag,
                Attrs = attrs,
                Children = new List<HtmlNode>(),
            };

            if (selfClosed || VoidTags.Contains(tag)) return node;

            if (RawTextTags.Contains(tag))
            {
                var close = "</" + tag + ">";
                int closeIdx = s.IndexOf(close, pos, StringComparison.OrdinalIgnoreCase);
                if (closeIdx < 0) throw new InvalidOperationException(
                    "Unterminated raw-text <" + tag + "> block");
                node.Children.Add(new HtmlNode
                {
                    Kind = HtmlNodeKind.Text,
                    Text = s.Substring(pos, closeIdx - pos),
                });
                pos = closeIdx + close.Length;
                return node;
            }

            while (pos < s.Length)
            {
                var child = ReadNode(s, ref pos, expectedClose: tag);
                if (child == null) return node;
                node.Children.Add(child);
            }
            throw new InvalidOperationException(
                $"Unterminated element <{tag}> (EOF before </{tag}>)");
        }

        private static Dictionary<string, string> ReadAttributes(
            string s, ref int pos, out bool selfClosed)
        {
            var attrs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            selfClosed = false;
            while (pos < s.Length)
            {
                while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                if (pos >= s.Length)
                    throw new InvalidOperationException("Unterminated tag attribute list");
                if (s[pos] == '>') { pos++; return attrs; }
                if (s[pos] == '/')
                {
                    pos++;
                    while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                    if (pos < s.Length && s[pos] == '>') { pos++; selfClosed = true; return attrs; }
                    throw new InvalidOperationException("Malformed self-closing tag");
                }
                int nameStart = pos;
                while (pos < s.Length && !char.IsWhiteSpace(s[pos])
                       && s[pos] != '=' && s[pos] != '>' && s[pos] != '/')
                    pos++;
                var name = s.Substring(nameStart, pos - nameStart).ToLowerInvariant();
                string value = string.Empty;
                while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                if (pos < s.Length && s[pos] == '=')
                {
                    pos++;
                    while (pos < s.Length && char.IsWhiteSpace(s[pos])) pos++;
                    if (pos < s.Length && (s[pos] == '"' || s[pos] == '\''))
                    {
                        char quote = s[pos++];
                        int vStart = pos;
                        while (pos < s.Length && s[pos] != quote) pos++;
                        if (pos >= s.Length) throw new InvalidOperationException(
                            "Unterminated quoted attribute value");
                        value = DecodeEntities(s.Substring(vStart, pos - vStart));
                        pos++;
                    }
                    else
                    {
                        int vStart = pos;
                        while (pos < s.Length && !char.IsWhiteSpace(s[pos]) && s[pos] != '>')
                            pos++;
                        value = DecodeEntities(s.Substring(vStart, pos - vStart));
                    }
                }
                if (!string.IsNullOrEmpty(name)) attrs[name] = value;
            }
            throw new InvalidOperationException("Unterminated tag attribute list (EOF)");
        }

        private static HtmlNode ReadText(string s, ref int pos)
        {
            int start = pos;
            while (pos < s.Length && s[pos] != '<') pos++;
            var raw = s.Substring(start, pos - start);
            return new HtmlNode
            {
                Kind = HtmlNodeKind.Text,
                Text = DecodeEntities(raw),
            };
        }

        private static void SkipWhitespaceAndComments(string s, ref int pos)
        {
            while (pos < s.Length)
            {
                if (pos + 3 < s.Length && s[pos] == '<' && s[pos + 1] == '!'
                    && s[pos + 2] == '-' && s[pos + 3] == '-')
                {
                    int end = s.IndexOf("-->", pos + 4, StringComparison.Ordinal);
                    if (end < 0) throw new InvalidOperationException("Unterminated comment");
                    pos = end + 3;
                    continue;
                }
                break;
            }
        }

        private static void SkipDoctype(string s, ref int pos)
        {
            int end = s.IndexOf('>', pos);
            if (end < 0) throw new InvalidOperationException("Unterminated <! declaration");
            pos = end + 1;
        }

        private static string DecodeEntities(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.IndexOf('&') < 0) return raw;
            var sb = new StringBuilder(raw.Length);
            int i = 0;
            while (i < raw.Length)
            {
                if (raw[i] != '&') { sb.Append(raw[i++]); continue; }
                int semi = raw.IndexOf(';', i + 1);
                if (semi < 0 || semi - i > 10) { sb.Append(raw[i++]); continue; }
                var entity = raw.Substring(i + 1, semi - i - 1);
                if (entity.Length > 0 && entity[0] == '#')
                {
                    int code;
                    bool ok = entity.Length > 1 && (entity[1] == 'x' || entity[1] == 'X')
                        ? int.TryParse(entity.Substring(2),
                            System.Globalization.NumberStyles.HexNumber,
                            System.Globalization.CultureInfo.InvariantCulture, out code)
                        : int.TryParse(entity.Substring(1),
                            System.Globalization.NumberStyles.Integer,
                            System.Globalization.CultureInfo.InvariantCulture, out code);
                    if (ok) { sb.Append(char.ConvertFromUtf32(code)); i = semi + 1; continue; }
                    sb.Append(raw[i++]); continue;
                }
                switch (entity)
                {
                    case "amp":  sb.Append('&');  i = semi + 1; break;
                    case "lt":   sb.Append('<');  i = semi + 1; break;
                    case "gt":   sb.Append('>');  i = semi + 1; break;
                    case "quot": sb.Append('"');  i = semi + 1; break;
                    case "apos": sb.Append('\''); i = semi + 1; break;
                    case "nbsp": sb.Append(' ');  i = semi + 1; break;
                    default:     sb.Append(raw[i++]); break;
                }
            }
            return sb.ToString();
        }
    }
}
