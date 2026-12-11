using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Magi.LedgeBoardGame.Models;

namespace Magi.LedgeTCG.Editor.WikiImport
{
    /// Editor-time DOM pass over a wiki-rendered LG_Card HTML payload,
    /// producing a self-contained baked fragment ready for a minimal
    /// HTML/CSS renderer (litehtml in M2b.3+). Delegates all color, value,
    /// and CSS-string math to the runtime LedgeCardHtmlBaker primitives;
    /// this class only orchestrates the tree walk.
    ///
    /// Input: the content field returned by WikiApiClient.GetCardAsync
    /// with rendered=true — a fragment whose {{+field|content}} tokens
    /// have been resolved by the wiki into .card-slot wrappers with the
    /// concrete per-card values.
    ///
    /// Output: the same fragment with (a) inline styles applied to namebar,
    /// bottombar, textbg, overlay, credits, and the card border; (b) color
    /// info and rarity linkified; (c) rules-text variables substituted and
    /// paragraphs flattened on <strong> boundaries; (d) tags rewritten as
    /// pill links; (e) the warning banner appended when the combo is
    /// invalid; (f) all &lt;script&gt; elements removed.
    public static class WikiCardHtmlBaker
    {
        /// Parses printed Light/Dark thresholds out of the rendered card
        /// HTML (.lg-card-light / .lg-card-dark) using the shared
        /// K/M/B-suffix notation parser. Returns true only when both
        /// selectors are present and parse to a non-negative number; a
        /// missing or unparseable selector falls back to 0 ("no threshold
        /// set"). Stored as long because printed values reach ~9B.
        public static bool TryParsePrintedThresholds(
            string renderedHtml, out long light, out long dark)
        {
            return TryParsePrintedThresholds(renderedHtml, out light, out dark, out _);
        }

        /// State-reporting form. Distinguishes the source conditions the
        /// bool overload collapses into `false`:
        ///
        ///   SourceAbsent — every threshold child slot present under either
        ///       schema name is a Decko placeholder (`unknown-view`), because
        ///       the child cards were never authored. Verified against
        ///       captured cards 15575 / 15583 / 15592.
        ///   ParseFailed — a slot was found under either name but its text is
        ///       not a readable value (schema/template drift), OR no threshold
        ///       slot exists at all (unreadable document). Must surface,
        ///       never silently 0.
        ///   Parsed — both thresholds read; the value may legitimately be 0.
        ///
        /// Child slots are resolved by schema name, current (v4) name first
        /// and then the legacy alias — `light_value` then `light`,
        /// `dark_value` then `dark` — so a placeholder under one generation
        /// cannot hide an authored value under the other. A name with no
        /// slot element at all cannot contradict a placeholder, so the
        /// captured v4-only pages still resolve SourceAbsent.
        ///
        /// Returns true only for Parsed, so existing callers are unaffected.
        public static bool TryParsePrintedThresholds(
            string renderedHtml, out long light, out long dark,
            out WikiThresholdState state)
        {
            light = 0;
            dark = 0;
            state = WikiThresholdState.Unknown;
            // Nothing was read at all: no statement about the source.
            if (string.IsNullOrEmpty(renderedHtml)) return false;

            var parser = new HtmlParser();
            var doc = parser.ParseDocument(
                "<!DOCTYPE html><html><body>" + renderedHtml + "</body></html>");
            var card = doc.QuerySelector(".lg-card");

            var lightSide = ReadThresholdSide(card, ".lg-card-light", LightSlotNames, out var lv);
            var darkSide  = ReadThresholdSide(card, ".lg-card-dark",  DarkSlotNames,  out var dv);

            if (lightSide == ThresholdSide.Value && darkSide == ThresholdSide.Value)
            {
                light = lv;
                dark = dv;
                state = WikiThresholdState.Parsed;
                return true;
            }
            if (lightSide == ThresholdSide.Absent && darkSide == ThresholdSide.Absent)
            {
                // The source says "no threshold authored". That is a definite
                // answer: 0/0 is authoritative and must not be re-fetched.
                state = WikiThresholdState.SourceAbsent;
                return false;
            }

            // An unreadable value, only one side absent, or no slot at all —
            // a real extraction failure, reported as such.
            state = WikiThresholdState.ParseFailed;
            return false;
        }

        /// v10 (CP025): the card's printed ENERGY COST — its SIZE — read out
        /// of the rendered card's `.lg-card-cost` slot (`+energy_cost`, legacy
        /// `+basecost`) with exactly the same slot rules as the thresholds:
        ///
        ///   Parsed       — the slot held a readable K/M/B value ("2K" -> 2000).
        ///   SourceAbsent — the slot is the wiki's "not authored" placeholder.
        ///   ParseFailed  — a slot exists but its text is not a value, or the
        ///                  card has no cost slot at all.
        ///   Unknown      — nothing was read (empty input).
        ///
        /// Returns true only for Parsed. A cost that is not Parsed is NEVER
        /// reported as 0: Lake's sequencing rule lets the smaller card strike
        /// first, so a silent 0 would hand a card with no readable cost a free
        /// first strike. Callers must treat anything but Parsed as "unknown".
        ///
        /// Works on a rendered wiki payload and equally on an already-imported
        /// card's `bakedHtml`, because the bake keeps the cost slot intact.
        public static bool TryParsePrintedEnergyCost(
            string renderedHtml, out long cost, out WikiThresholdState state)
        {
            cost = 0;
            state = WikiThresholdState.Unknown;
            if (string.IsNullOrEmpty(renderedHtml)) return false;

            var parser = new HtmlParser();
            var doc = parser.ParseDocument(
                "<!DOCTYPE html><html><body>" + renderedHtml + "</body></html>");
            var card = doc.QuerySelector(".lg-card");

            switch (ReadThresholdSide(card, ".lg-card-cost", CostSlotNames, out var value))
            {
                case ThresholdSide.Value:
                    cost = value;
                    state = WikiThresholdState.Parsed;
                    return true;
                case ThresholdSide.Absent:
                    state = WikiThresholdState.SourceAbsent;
                    return false;
                default:
                    state = WikiThresholdState.ParseFailed;
                    return false;
            }
        }

        /// Threshold child-card names in resolution order: current (v4)
        /// schema first, then the legacy alias. v10: the cost pair
        /// (`energy_cost` / `basecost`) now has its own list and parse state
        /// (TryParsePrintedEnergyCost); the rules-text bake still reads the
        /// cost text from `.lg-card-cost` as before.
        private static readonly string[] LightSlotNames = { "light_value", "light" };
        private static readonly string[] DarkSlotNames  = { "dark_value",  "dark"  };
        private static readonly string[] CostSlotNames  = { "energy_cost", "basecost" };

        private enum ThresholdSide { Value, Absent, Failed, Missing }

        private static ThresholdSide ReadThresholdSide(
            IElement card, string containerSelector, string[] slotNames, out long value)
        {
            value = 0;
            if (card == null) return ThresholdSide.Missing;
            var container = card.QuerySelector(containerSelector);

            // 1. Decko child slots by schema name. The first AUTHORED slot
            //    decides, and unreadable text there is a failure, never 0.
            bool sawPlaceholder = false;
            foreach (var name in slotNames)
            {
                var slot = FindNamedSlot(container ?? card, name);
                if (slot == null) continue;
                if (IsUnauthoredSlot(slot)) { sawPlaceholder = true; continue; }
                return TryReadThresholdText(slot, out value)
                    ? ThresholdSide.Value : ThresholdSide.Failed;
            }
            if (sawPlaceholder) return ThresholdSide.Absent;

            // 2. No named slot under either name: the value is inline in the
            //    container (unnamed .card-slot, or plain text).
            if (container == null) return ThresholdSide.Missing;
            if (IsUnauthoredSlot(container)) return ThresholdSide.Absent;
            return TryReadThresholdText(container, out value)
                ? ThresholdSide.Value : ThresholdSide.Failed;
        }

        /// A Decko .card-slot whose right-hand name is `name`, identified by
        /// Decko's structural `RIGHT-<name>` class or the leaf of its
        /// data-card-name. Searched inside the threshold container when it
        /// exists; otherwise card-wide, skipping rules text, where a nested
        /// reference to some other card could share the right-hand name.
        private static IElement FindNamedSlot(IElement scope, string name)
        {
            foreach (var el in scope.QuerySelectorAll(".card-slot"))
            {
                if (IsInsideRules(el)) continue;
                if (el.ClassList.Contains("RIGHT-" + name)) return el;
                var cardName = el.GetAttribute("data-card-name");
                if (string.IsNullOrEmpty(cardName)) continue;
                var leaf = cardName.Substring(cardName.LastIndexOf('+') + 1).Trim().Replace(' ', '_');
                if (string.Equals(leaf, name, StringComparison.OrdinalIgnoreCase)) return el;
            }
            return null;
        }

        private static bool IsInsideRules(IElement el)
        {
            for (var p = el.ParentElement; p != null; p = p.ParentElement)
                if (p.ClassList.Contains("lg-card-rules")) return true;
            return false;
        }

        /// True when the element is, or contains, the wiki's "this card does
        /// not exist yet" placeholder rather than a value. Detected
        /// structurally (the `unknown-view` / `unknown-link` classes and the
        /// `new_in_modal` create link Decko emits) rather than by matching the
        /// visible "add_box" glyph text, so a value that merely contains odd
        /// text is not mistaken for an absent child.
        private static bool IsUnauthoredSlot(IElement slot)
        {
            if (slot == null) return false;
            if (slot.ClassList.Contains("unknown-view")) return true;
            if (slot.ClassList.Contains("unknown-link")) return true;
            if (slot.QuerySelector(".unknown-view") != null) return true;
            if (slot.QuerySelector(".unknown-link") != null) return true;
            if (slot.QuerySelector("a[href*='/new_in_modal']") != null) return true;
            return false;
        }

        private static bool TryReadThresholdText(IElement el, out long value)
        {
            value = 0;
            var txt = el.TextContent.Trim();
            if (string.IsNullOrEmpty(txt)) return false;
            var parsed = LedgeCardHtmlBaker.ParseValueSuffix(txt);
            if (!parsed.HasValue || parsed.Value < 0) return false;
            value = (long)Math.Round(parsed.Value);
            return true;
        }

        /// The twelve shared wheel colours, by exact wiki name. An explicit
        /// map rather than Enum.TryParse: TryParse would happily turn the
        /// string "0" into Ela, and card text is arbitrary wiki input.
        ///
        /// Deliberately does NOT contain "ohm" or "wry". Those appear in the
        /// visual card template and in LedgeCardHtmlBaker's display ordering,
        /// but they are not members of the shared twelve-colour wheel, so they
        /// are dropped here rather than added to the shared model.
        private static readonly IReadOnlyDictionary<string, LedgeColor> WheelColorsByName =
            new Dictionary<string, LedgeColor>(StringComparer.OrdinalIgnoreCase)
            {
                { "Ela",  LedgeColor.Ela },
                { "Biz",  LedgeColor.Biz },
                { "Yun",  LedgeColor.Yun },
                { "Jutu", LedgeColor.Jutu },
                { "Glei", LedgeColor.Glei },
                { "Sace", LedgeColor.Sace },
                { "Rha",  LedgeColor.Rha },
                { "Dau",  LedgeColor.Dau },
                { "Wim",  LedgeColor.Wim },
                { "Pfi",  LedgeColor.Pfi },
                { "Quae", LedgeColor.Quae },
                { "Vei",  LedgeColor.Vei },
            };

        /// Parses the card's wheel colour identity out of rendered card HTML
        /// (.lg-card-colorinfo, sourced from the wiki's per-card +card_color).
        ///
        /// Handles both shapes the wiki emits: .pointer-item elements (each one
        /// candidate, possibly a full "Games+...+Color+Dau" path whose leaf is
        /// taken) and plain delimited text such as "Ela, Biz".
        ///
        /// Returns colours in shared-enum ring order, deduplicated.
        ///
        /// The true/false distinction carries meaning for the importer:
        ///   true  — .lg-card-colorinfo was present and was read. An empty list
        ///           means the card genuinely declares no wheel colour, so the
        ///           importer should CLEAR any stale value.
        ///   false — no .lg-card-colorinfo at all (or empty input). The
        ///           importer should leave existing colours untouched.
        public static bool TryParsePrintedColors(
            string renderedHtml, out IReadOnlyList<LedgeColor> colors)
        {
            colors = Array.Empty<LedgeColor>();
            if (string.IsNullOrEmpty(renderedHtml)) return false;

            var parser = new HtmlParser();
            var doc = parser.ParseDocument(
                "<!DOCTYPE html><html><body>" + renderedHtml + "</body></html>");

            // Queried document-wide rather than under .lg-card so a bare
            // colourinfo fragment still parses.
            var info = doc.QuerySelector(".lg-card-colorinfo");
            if (info == null) return false;

            var found = new SortedSet<LedgeColor>();
            foreach (var candidate in ExtractColorCandidates(info))
            {
                if (TryMapWheelColor(candidate, out var colour))
                    found.Add(colour);
            }

            // SortedSet over the enum sorts by underlying value, which IS the
            // ring index — so this is ring order, and dedup, in one step.
            colors = found.ToArray();
            return true;
        }

        private static IEnumerable<string> ExtractColorCandidates(IElement info)
        {
            var items = info.QuerySelectorAll(".pointer-item");
            if (items.Length > 0)
                return items.Select(i => i.TextContent);

            var txt = info.TextContent;
            if (string.IsNullOrWhiteSpace(txt)) return Array.Empty<string>();
            return txt.Split(
                new[] { ' ', ',', ';', '\n', '\t', '\r' },
                StringSplitOptions.RemoveEmptyEntries);
        }

        /// Maps one raw candidate to a wheel colour. Accepts either a bare name
        /// ("Dau") or a full wiki card path whose leaf is the name
        /// ("Games+The Ledge+Ledge Card Game+Color+Dau").
        private static bool TryMapWheelColor(string raw, out LedgeColor colour)
        {
            colour = default;
            if (string.IsNullOrWhiteSpace(raw)) return false;

            var token = raw.Trim();
            var plus = token.LastIndexOf('+');
            if (plus >= 0) token = token.Substring(plus + 1).Trim();
            if (token.Length == 0) return false;

            return WheelColorsByName.TryGetValue(token, out colour);
        }

        public static string BakeCardHtml(string renderedHtml)
        {
            if (string.IsNullOrEmpty(renderedHtml))
                throw new ArgumentException("Rendered card HTML is empty.", nameof(renderedHtml));

            var parser = new HtmlParser();
            var doc = parser.ParseDocument(
                "<!DOCTYPE html><html><body>" + renderedHtml + "</body></html>");
            var card = doc.QuerySelector(".lg-card") as IHtmlElement
                ?? throw new InvalidOperationException(
                    ".lg-card element missing from rendered HTML");

            var rawColors = ExtractDeclaredColors(card);
            var names = LedgeCardHtmlBaker.SortColorNames(rawColors);
            if (names.Count == 0) names = new[] { "ohm" };
            var gradColors = LedgeCardHtmlBaker.SelectGradientColors(names);

            var vars = ExtractCardVars(card, names);

            ApplyStyles(card, gradColors);
            RewriteColorInfo(doc, card.QuerySelector(".lg-card-colorinfo") as IHtmlElement, names);
            LinkifyRarity(doc, card.QuerySelector(".lg-card-rarity") as IHtmlElement);

            var warning = LedgeCardHtmlBaker.ValidateColorCombo(names);
            if (!string.IsNullOrEmpty(warning))
                AppendColorWarning(doc, warning);

            var rules = card.QuerySelector(".lg-card-rules") as IHtmlElement;
            if (rules != null)
            {
                rules.InnerHtml = LedgeCardHtmlBaker.SubstituteRulesVariables(rules.InnerHtml, vars);
                MergeRulesParagraphs(rules);
            }

            RewriteTags(doc, doc.QuerySelector(".lg-card-tags-container") as IHtmlElement);

            foreach (var s in doc.QuerySelectorAll("script").ToArray())
                s.Remove();
            // Per-render Decko noise (see CanonicalizeRenderedSemantic). Left in,
            // the persisted bakedHtml would differ on every request and dirty
            // every card on every import, defeating write suppression.
            RemoveSlotIds(doc);

            return doc.Body.InnerHtml;
        }

        /// The rendered payload reduced to the parts that carry card SEMANTICS, so a
        /// hash over it is a change signal and not a per-request noise detector.
        ///
        /// Removes EXACTLY these, each documented as provider-ephemeral:
        ///   - `data-slot-id` attributes: Decko emits a fresh random slot id per
        ///     RENDER, not per edit. Measured in captured pages (12 distinct values
        ///     per card). Nothing in this importer, the baker, or the runtime reads
        ///     the attribute (verified: zero references in *.cs / *.css), so it carries
        ///     no semantics and would otherwise make every hash differ every request.
        ///   - <script> elements: already stripped by BakeCardHtml, so they can never
        ///     reach a persisted field; stripping them here keeps the hash aligned with
        ///     what is actually persisted.
        /// NOTHING ELSE IS TOUCHED. No trimming, no attribute allow-listing, no
        /// class filtering — an unknown attribute may well be semantic, so it stays in
        /// the hash and a change to it is reported as a change.
        /// Throws on null/empty input, same as BakeCardHtml: an absent payload must be
        /// refused, never hashed as if it were a valid empty card.
        public static string CanonicalizeRenderedSemantic(string renderedHtml)
        {
            if (string.IsNullOrEmpty(renderedHtml))
                throw new ArgumentException("Rendered card HTML is empty.", nameof(renderedHtml));

            var parser = new HtmlParser();
            var doc = parser.ParseDocument(
                "<!DOCTYPE html><html><body>" + renderedHtml + "</body></html>");
            RemoveSlotIds(doc);
            foreach (var s in doc.QuerySelectorAll("script").ToArray())
                s.Remove();
            return doc.Body.InnerHtml;
        }

        private static void RemoveSlotIds(IDocument doc)
        {
            foreach (var el in doc.QuerySelectorAll("[data-slot-id]").ToArray())
                el.RemoveAttribute("data-slot-id");
        }

        private static IEnumerable<string> ExtractDeclaredColors(IElement card)
        {
            var info = card.QuerySelector(".lg-card-colorinfo");
            if (info == null) return Array.Empty<string>();
            var items = info.QuerySelectorAll(".pointer-item");
            if (items.Length > 0)
                return items.Select(i => i.TextContent);
            var txt = info.TextContent;
            if (string.IsNullOrWhiteSpace(txt)) return Array.Empty<string>();
            return txt.Split(new[] { ' ', ',', '\n', '\t', '\r' },
                StringSplitOptions.RemoveEmptyEntries);
        }

        private static IReadOnlyDictionary<string, string> ExtractCardVars(
            IElement card, IReadOnlyList<string> names)
        {
            string TextOf(string selector, string fallback = "???")
            {
                var el = card.QuerySelector(selector);
                var t = el?.TextContent.Trim();
                return string.IsNullOrEmpty(t) ? fallback : t;
            }

            var ec = TextOf(".lg-card-cost");
            var dv = TextOf(".lg-card-dark");
            var lv = TextOf(".lg-card-light");
            var cn = TextOf(".lg-card-name");
            var cc = string.Join(", ", names);
            var r  = TextOf(".lg-card-rarity");
            var et = TextOf(".lg-card-energy-tone", "any");
            var ecNum = LedgeCardHtmlBaker.ParseValueSuffix(ec);
            var scale = LedgeCardHtmlBaker.ComputeScale(ecNum);
            var s = scale.ToString(CultureInfo.InvariantCulture);
            var sv = LedgeCardHtmlBaker.ComputeScaleValue(scale);

            // Ordered so long names substitute before their short aliases
            // would match inside the long form — matches the JS varMap order.
            return new Dictionary<string, string>
            {
                { "energy_cost", ec }, { "ec", ec },
                { "dark_value", dv },  { "dv", dv },
                { "light_value", lv }, { "lv", lv },
                { "scale", s },        { "s", s },
                { "scale_value", sv }, { "sv", sv },
                { "card_name", cn },   { "cn", cn },
                { "card_color", cc },  { "cc", cc },
                { "rarity", r },       { "r", r },
                { "energy_tone", et }, { "et", et },
            };
        }

        private static void ApplyStyles(IHtmlElement card, IReadOnlyList<string> gradColors)
        {
            var mainGrad = LedgeCardHtmlBaker.BuildMainGradientCss(gradColors);
            var border   = LedgeCardHtmlBaker.BuildBorderColorCss(gradColors);
            var textBg   = LedgeCardHtmlBaker.BuildTextBgCss(gradColors);
            var flavor   = LedgeCardHtmlBaker.BuildFlavorOverlayCss(gradColors);

            AppendStyle(card.QuerySelector(".lg-card-namebar"),   "background",   mainGrad);
            AppendStyle(card.QuerySelector(".lg-card-bottombar"), "background",   mainGrad);
            AppendStyle(card.QuerySelector(".lg-card-textbg"),    "background",   textBg);
            AppendStyle(card.QuerySelector(".lg-card-overlay"),   "background",   flavor);
            AppendStyle(card.QuerySelector(".lg-card-credits"),   "background",   border);
            AppendStyle(card,                                      "border-color", border);
        }

        private static void AppendStyle(IElement el, string property, string value)
        {
            if (el == null || string.IsNullOrEmpty(value)) return;
            var cur = (el.GetAttribute("style") ?? string.Empty).TrimEnd(';').Trim();
            var prefix = cur.Length == 0 ? string.Empty : cur + "; ";
            el.SetAttribute("style", prefix + property + ": " + value);
        }

        private static void RewriteColorInfo(
            IDocument doc, IHtmlElement info, IReadOnlyList<string> names)
        {
            if (info == null || names == null || names.Count == 0) return;
            info.InnerHtml = string.Empty;
            for (int i = 0; i < names.Count; i++)
            {
                if (i > 0) info.AppendChild(doc.CreateTextNode(", "));
                var n = names[i];
                var a = doc.CreateElement("a");
                a.SetAttribute("href",
                    "/Games+The_Ledge+Ledge_Card_Game+Color+" + Capitalize(n));
                a.TextContent = n.ToUpperInvariant();
                a.SetAttribute("style",
                    "color: rgba(255,255,255,0.9); text-decoration: none");
                info.AppendChild(a);
            }
        }

        private static void LinkifyRarity(IDocument doc, IHtmlElement rarity)
        {
            if (rarity == null) return;
            AppendStyle(rarity, "color", "#fff");
            var text = rarity.TextContent.Trim();
            if (string.IsNullOrEmpty(text)) return;
            var a = doc.CreateElement("a");
            a.SetAttribute("href",
                "/Games+The_Ledge+Ledge_Card_Game+Rarity+" + text);
            a.TextContent = text;
            a.SetAttribute("style", "color: #fff; text-decoration: none");
            rarity.InnerHtml = string.Empty;
            rarity.AppendChild(a);
        }

        private static void AppendColorWarning(IDocument doc, string warning)
        {
            var container = doc.QuerySelector(".lg-card-warn-container");
            if (container == null) return;
            var warn = doc.CreateElement("div");
            warn.SetAttribute("class", "lg-card-color-warn");
            warn.TextContent = "\u26a0 " + warning;
            container.AppendChild(warn);
        }

        /// Flattens the nested Decko <div><p> wrappers inside .lg-card-rules
        /// into flowing <p> blocks, breaking only before <strong> keyword
        /// headers. Port of the JS paragraph-merger walk.
        private static void MergeRulesParagraphs(IHtmlElement rules)
        {
            var fragments = new List<(string type, string html)>();
            void Walk(INode node)
            {
                if (node.NodeType == NodeType.Text)
                {
                    var t = node.TextContent;
                    if (!string.IsNullOrWhiteSpace(t))
                        fragments.Add(("text", t));
                    return;
                }
                if (!(node is IElement el)) return;
                var tag = el.TagName;
                if (tag == "STRONG") { fragments.Add(("keyword", el.OuterHtml)); return; }
                if (tag == "A" || tag == "EM" || tag == "SPAN" || tag == "B" || tag == "I")
                { fragments.Add(("inline", el.OuterHtml)); return; }
                foreach (var ch in el.ChildNodes) Walk(ch);
            }
            Walk(rules);
            if (fragments.Count == 0) return;

            var paragraphs = new List<string>();
            var current = new StringBuilder();
            foreach (var (type, html) in fragments)
            {
                if (type == "keyword" && current.Length > 0
                    && !string.IsNullOrWhiteSpace(current.ToString()))
                {
                    paragraphs.Add(current.ToString());
                    current.Clear();
                }
                if (current.Length > 0 && type == "text")
                {
                    char last = current[current.Length - 1];
                    char first = html.Length > 0 ? html[0] : '\0';
                    if (last != ' ' && last != '\n' && first != ' ')
                        current.Append(' ');
                }
                current.Append(html);
            }
            if (current.Length > 0 && !string.IsNullOrWhiteSpace(current.ToString()))
                paragraphs.Add(current.ToString());

            var sb = new StringBuilder();
            foreach (var p in paragraphs)
                sb.Append("<p>").Append(p.Trim()).Append("</p>");
            rules.InnerHtml = sb.ToString();
        }

        private static void RewriteTags(IDocument doc, IHtmlElement tagsContainer)
        {
            if (tagsContainer == null) return;
            var items = tagsContainer.QuerySelectorAll(".pointer-item");
            var wrapper = doc.CreateElement("div");
            wrapper.SetAttribute("class", "lg-card-tags");

            if (items.Length > 0)
            {
                foreach (var item in items)
                    AppendTagLink(doc, wrapper, item.TextContent.Trim());
            }
            else
            {
                var raw = tagsContainer.TextContent.Trim();
                if (!string.IsNullOrEmpty(raw))
                {
                    foreach (var line in raw.Split('\n'))
                    {
                        var trimmed = line.Trim();
                        if (trimmed.Length > 0)
                            AppendTagLink(doc, wrapper, trimmed);
                    }
                }
            }
            if (wrapper.ChildElementCount > 0)
            {
                tagsContainer.InnerHtml = string.Empty;
                tagsContainer.AppendChild(wrapper);
            }
        }

        private static void AppendTagLink(IDocument doc, IElement wrapper, string fullName)
        {
            if (string.IsNullOrEmpty(fullName)) return;
            var parts = fullName.Split('+');
            var shortName = parts[parts.Length - 1].Trim();
            if (string.IsNullOrEmpty(shortName)) return;
            var a = doc.CreateElement("a");
            a.SetAttribute("class", "lg-card-tag");
            a.TextContent = Capitalize(shortName);
            a.SetAttribute("href", "/" + string.Join("+",
                parts.Select(p => Capitalize(p.Trim()))).Replace(" ", "_"));
            wrapper.AppendChild(a);
        }

        private static string Capitalize(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
    }
}
