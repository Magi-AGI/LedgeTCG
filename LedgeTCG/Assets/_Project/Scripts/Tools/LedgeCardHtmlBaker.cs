using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Magi.LedgeTCG
{
    /// Pure-logic port of the LG_Card template &lt;script&gt; block: K/M/B/T
    /// numeric notation, rules-text variable substitution (%ec%, %cn%, ...),
    /// the 14-color gradient/border/tint math, and the color-combo warnings.
    /// No Unity API, no I/O, no HTML parsing — callers compose these
    /// primitives with the DOM pass (deferred to a follow-up commit).
    public static class LedgeCardHtmlBaker
    {
        private static readonly Regex ValueSuffixRegex = new(
            @"^(\d+(?:\.\d+)?)\s*([KkMmBbTt]?)$", RegexOptions.Compiled);
        private static readonly Regex WhitespaceRegex = new(@"\s", RegexOptions.Compiled);

        public static readonly IReadOnlyDictionary<string, (int R, int G, int B)> ColorRgb =
            new Dictionary<string, (int R, int G, int B)>
            {
                { "rha",  (192,  64,  64) },
                { "dau",  (192,  64, 128) },
                { "wim",  (192,  64, 192) },
                { "pfi",  (128,  64, 192) },
                { "quae", ( 64,  64, 192) },
                { "vei",  ( 64, 128, 192) },
                { "ela",  ( 64, 192, 192) },
                { "biz",  ( 64, 192, 128) },
                { "yun",  ( 64, 192,  64) },
                { "jutu", (128, 192,  64) },
                { "glei", (192, 192,  64) },
                { "sace", (192, 128,  64) },
                { "ohm",  (128, 128, 128) },
                { "wry",  (180, 170, 140) },
            };

        public static readonly IReadOnlyList<string> ColorOrder = new[]
        {
            "rha", "dau", "wim", "pfi", "quae", "vei", "ela",
            "biz", "yun", "jutu", "glei", "sace", "ohm", "wry"
        };

        /// Parses a human-authored value with optional K/M/B/T suffix
        /// (case-insensitive, whitespace-tolerant). Returns null when the
        /// input is not a recognizable numeric token — matching the JS
        /// parseVal's NaN result.
        public static double? ParseValueSuffix(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return null;
            var s = WhitespaceRegex.Replace(raw, string.Empty);
            var m = ValueSuffixRegex.Match(s);
            if (!m.Success) return null;
            if (!double.TryParse(
                m.Groups[1].Value, NumberStyles.Float,
                CultureInfo.InvariantCulture, out var n)) return null;
            switch (m.Groups[2].Value.ToUpperInvariant())
            {
                case "K": n *= 1e3; break;
                case "M": n *= 1e6; break;
                case "B": n *= 1e9; break;
                case "T": n *= 1e12; break;
            }
            return n;
        }

        /// Reverses ParseValueSuffix for display: 1_500_000 → "1.5M",
        /// 1_000 → "1K", 42 → "42". Numbers below 1e3 are unsuffixed.
        public static string RenderNotation(double n)
        {
            var inv = CultureInfo.InvariantCulture;
            if (n >= 1e12) return (n / 1e12).ToString(inv) + "T";
            if (n >= 1e9)  return (n / 1e9).ToString(inv)  + "B";
            if (n >= 1e6)  return (n / 1e6).ToString(inv)  + "M";
            if (n >= 1e3)  return (n / 1e3).ToString(inv)  + "K";
            return n.ToString(inv);
        }

        /// Order of magnitude: round(log10(value)). Returns 0 for null,
        /// zero, or negative input (matches the JS short-circuit to '0').
        public static int ComputeScale(double? value)
        {
            if (!value.HasValue || value.Value <= 0) return 0;
            return (int)Math.Round(Math.Log10(value.Value));
        }

        public static string ComputeScaleValue(int scale) =>
            RenderNotation(Math.Pow(10, scale));

        /// Replaces every %key% occurrence in rulesHtml with the mapped
        /// value. Keys not found in the map are left intact. Matches the
        /// JS key-iteration order so a later key's value can substitute
        /// into an earlier key's output if the map is authored that way.
        public static string SubstituteRulesVariables(
            string rulesHtml, IReadOnlyDictionary<string, string> vars)
        {
            if (string.IsNullOrEmpty(rulesHtml) || vars == null) return rulesHtml;
            var s = rulesHtml;
            foreach (var kv in vars)
                s = s.Replace("%" + kv.Key + "%", kv.Value ?? string.Empty);
            return s;
        }

        /// Trims, lowercases, filters to known colors, and sorts by the
        /// canonical color wheel position. Does not deduplicate.
        public static IReadOnlyList<string> SortColorNames(IEnumerable<string> raw)
        {
            if (raw == null) return Array.Empty<string>();
            var list = raw
                .Where(n => !string.IsNullOrEmpty(n))
                .Select(n => n.Trim().ToLowerInvariant())
                .Where(n => ColorRgb.ContainsKey(n))
                .ToList();
            list.Sort((a, b) => IndexInOrder(a).CompareTo(IndexInOrder(b)));
            return list;
        }

        /// Picks the color list used for actual gradients. When 'wry' is
        /// present the gradient spans the 12 chromatic colors (wry acts
        /// as a rainbow marker); otherwise the declared names pass
        /// through unchanged.
        public static IReadOnlyList<string> SelectGradientColors(IReadOnlyList<string> names)
        {
            if (names == null || names.Count == 0) return Array.Empty<string>();
            if (names.Contains("wry"))
                return ColorOrder.Where(n => n != "ohm" && n != "wry").ToArray();
            return names;
        }

        public static string BuildMainGradientCss(IReadOnlyList<string> gradColors)
        {
            if (gradColors == null || gradColors.Count == 0) return string.Empty;
            if (gradColors.Count == 1)
            {
                var c = ColorRgb[gradColors[0]];
                int dr = Math.Max(0, c.R - 32);
                int dg = Math.Max(0, c.G - 32);
                int db = Math.Max(0, c.B - 32);
                return $"linear-gradient(135deg,rgb({c.R},{c.G},{c.B}),rgb({dr},{dg},{db}))";
            }
            var stops = new List<string>();
            for (int i = 0; i < gradColors.Count; i++)
            {
                var c = ColorRgb[gradColors[i]];
                int pct = (int)Math.Round(100.0 * i / (gradColors.Count - 1));
                stops.Add($"rgb({c.R},{c.G},{c.B}) {pct}%");
            }
            return $"linear-gradient(135deg,{string.Join(",", stops)})";
        }

        public static string BuildBorderColorCss(IReadOnlyList<string> gradColors)
        {
            if (gradColors == null || gradColors.Count == 0) return string.Empty;
            int r = 0, g = 0, b = 0;
            foreach (var name in gradColors)
            {
                var c = ColorRgb[name];
                r += c.R; g += c.G; b += c.B;
            }
            double n = gradColors.Count;
            int dr = (int)Math.Round(Math.Max(0, r / n * 0.7));
            int dg = (int)Math.Round(Math.Max(0, g / n * 0.7));
            int db = (int)Math.Round(Math.Max(0, b / n * 0.7));
            return $"rgb({dr},{dg},{db})";
        }

        public static string BuildTextBgCss(IReadOnlyList<string> gradColors)
        {
            if (gradColors == null || gradColors.Count == 0) return string.Empty;
            if (gradColors.Count == 1)
            {
                var c = ColorRgb[gradColors[0]];
                return $"rgba({c.R},{c.G},{c.B},0.24)";
            }
            var stops = new List<string>();
            for (int i = 0; i < gradColors.Count; i++)
            {
                var c = ColorRgb[gradColors[i]];
                int pct = (int)Math.Round(100.0 * i / (gradColors.Count - 1));
                stops.Add($"rgba({c.R},{c.G},{c.B},0.24) {pct}%");
            }
            return $"linear-gradient(135deg,{string.Join(",", stops)})";
        }

        /// Linear interpolation at t=0.5 across the color list: single
        /// color returns itself; even counts interpolate between the two
        /// middle colors; odd counts return the center color.
        public static (int R, int G, int B) ComputeMidpointRgb(IReadOnlyList<string> gradColors)
        {
            if (gradColors == null || gradColors.Count == 0) return (0, 0, 0);
            if (gradColors.Count == 1)
            {
                var c = ColorRgb[gradColors[0]];
                return (c.R, c.G, c.B);
            }
            double pos = 0.5 * (gradColors.Count - 1);
            int lo = (int)Math.Floor(pos);
            int hi = (int)Math.Ceiling(pos);
            if (lo == hi)
            {
                var c = ColorRgb[gradColors[lo]];
                return (c.R, c.G, c.B);
            }
            double f = pos - lo;
            var cL = ColorRgb[gradColors[lo]];
            var cH = ColorRgb[gradColors[hi]];
            int r = (int)Math.Round(cL.R + (cH.R - cL.R) * f);
            int g = (int)Math.Round(cL.G + (cH.G - cL.G) * f);
            int b = (int)Math.Round(cL.B + (cH.B - cL.B) * f);
            return (r, g, b);
        }

        public static string BuildFlavorOverlayCss(IReadOnlyList<string> gradColors)
        {
            var mid = ComputeMidpointRgb(gradColors);
            return "linear-gradient(to bottom, transparent 0%, " +
                   $"rgb({mid.R},{mid.G},{mid.B}) 25%, " +
                   $"rgb({mid.R},{mid.G},{mid.B}) 75%, transparent 100%)";
        }

        /// Returns the warning banner text for an invalid color combo,
        /// or an empty string when the combo is valid. Execution order
        /// matches the JS: chromatic-count rules only apply without wry,
        /// and ohm+wry overrides every other message.
        public static string ValidateColorCombo(IReadOnlyList<string> names)
        {
            if (names == null || names.Count == 0) return string.Empty;
            bool hasWry = names.Contains("wry");
            bool hasOhm = names.Contains("ohm");
            string warning = string.Empty;
            if (!hasWry)
            {
                int nonOhm = names.Count(n => n != "ohm");
                if (nonOhm > 4) warning = "More than 4 chromatic colors selected";
                if (hasOhm && nonOhm > 1) warning = "Ohm should only pair with a single color";
            }
            if (hasOhm && hasWry) warning = "Ohm and Wry should not be combined";
            return warning;
        }

        private static int IndexInOrder(string name)
        {
            for (int i = 0; i < ColorOrder.Count; i++)
                if (ColorOrder[i] == name) return i;
            return int.MaxValue;
        }
    }
}
