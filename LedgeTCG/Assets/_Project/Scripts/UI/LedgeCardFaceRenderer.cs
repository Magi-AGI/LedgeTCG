using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.UI
{
    /// Consumes the bakedHtml produced by WikiCardHtmlBaker and materializes
    /// the card face as a world-space Canvas subtree mounted on the host
    /// transform. The renderer walks the baked DOM, dispatches known
    /// lg-card-* classes to fixed layout slots, and builds Image + TMP_Text
    /// children for each slot. Unknown classes, tags, or style properties
    /// throw so markup drift surfaces during development rather than
    /// silently producing degraded output.
    ///
    /// Layout positions are hardcoded from the baked CSS (350x490 logical
    /// pixels, namebar 0-36, art 36-296, overlay 285-321, textbox 315-448,
    /// bottombar bottom 14-42, credits bottom 0-14); the renderer does not
    /// interpret the &lt;style&gt; block — it assumes the baker's output
    /// adheres to that fixed layout.
    public sealed class LedgeCardFaceRenderer : MonoBehaviour
    {
        public const int LogicalWidth = 350;
        public const int LogicalHeight = 490;
        public const float CardWorldWidth = LedgeCardView.WidthUnits;
        public const float CardWorldHeight = LedgeCardView.HeightUnits;

        /// ONE scale for both axes: the largest factor that still fits a
        /// 350x490 face inside the board card's world footprint.
        ///
        /// This used to be two factors — CardWorldWidth/LogicalWidth on X and
        /// CardWorldHeight/LogicalHeight on Y. Those are 0.002229 and
        /// 0.001633, a 1.365x mismatch, so every glyph and every bar on the
        /// face came out stretched ~36% horizontally. A real printed card is
        /// 0.714 wide-to-tall; the board card is 0.975. Stretching the face to
        /// fill the card is what produced that, so the face is LETTERBOXED
        /// into the card instead: correct proportions, a margin of bare card
        /// either side. Legibility, not coverage, is the point.
        public static readonly float FaceScale = Mathf.Min(
            CardWorldWidth / LogicalWidth, CardWorldHeight / LogicalHeight);

        private Canvas canvas;
        private Sprite artSprite;
        private readonly List<Texture2D> ownedTextures = new();
        private readonly List<Sprite> ownedSprites = new();

        public RectTransform CardRoot { get; private set; }

        public void Render(string bakedHtml, Sprite art = null)
        {
            if (string.IsNullOrEmpty(bakedHtml))
                throw new ArgumentException("bakedHtml is empty", nameof(bakedHtml));

            var roots = HtmlSubsetParser.Parse(bakedHtml);
            var cardNode = FindByClass(roots, "lg-card")
                ?? throw new InvalidOperationException(
                    "Baked HTML does not contain a .lg-card root");

            artSprite = art;
            BuildCanvas();
            BuildCardRoot(cardNode);
        }

        private void BuildCanvas()
        {
            var canvasGo = new GameObject("FaceCanvas");
            canvasGo.transform.SetParent(transform, false);
            // Flat on the table and READABLE from above. Fixed alongside the
            // other three mirror sites. This path is LIVE as of v7:
            // LedgeFightDemo now narrows bakedHtml to the .lg-card fragment
            // (LedgeCardFaceHtml) instead of blanking it, so seated imported
            // cards render real faces. See LedgeWorldTextOrientation.
            canvasGo.transform.localRotation = LedgeWorldTextOrientation.Flat;
            canvasGo.transform.localPosition = new Vector3(0f, 0.003f, 0f);
            // Uniform on both axes — see FaceScale.
            canvasGo.transform.localScale = new Vector3(FaceScale, FaceScale, 1f);

            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)canvas.transform;
            rt.sizeDelta = new Vector2(LogicalWidth, LogicalHeight);
            rt.pivot = new Vector2(0.5f, 0.5f);
        }

        private void BuildCardRoot(HtmlNode cardNode)
        {
            CardRoot = CreateImage("LgCard", canvas.transform as RectTransform,
                new Rect(0, 0, LogicalWidth, LogicalHeight),
                color: new Color(0.941f, 0.929f, 0.910f, 1f));

            var borderColor = ParseBorderColor(cardNode.GetAttr("style"));
            var border = CreateImage("Border", CardRoot,
                new Rect(0, 0, LogicalWidth, LogicalHeight), borderColor);
            border.GetComponent<Image>().raycastTarget = false;
            SetAsBorderFrame(border);

            foreach (var child in cardNode.Children)
                DispatchCardChild(child);
        }

        private void DispatchCardChild(HtmlNode n)
        {
            if (n.Kind != HtmlNodeKind.Element) return;
            if (n.HasClass("lg-card-namebar"))   { BuildBar(n, yFromTop: 0, height: 36, "Namebar", nameClass: "lg-card-name", costClass: "lg-card-cost"); return; }
            if (n.HasClass("lg-card-artbox"))    { BuildArtbox(n); return; }
            if (n.HasClass("lg-card-textbg"))    { BuildTextbg(n); return; }
            if (n.HasClass("lg-card-overlay"))   { BuildOverlay(n); return; }
            if (n.HasClass("lg-card-textbox"))   { BuildTextbox(n); return; }
            if (n.HasClass("lg-card-bottombar")) { BuildBottombar(n); return; }
            if (n.HasClass("lg-card-credits"))   { BuildCredits(n); return; }
            if (n.HasClass("lg-card-data"))      return; // hidden metadata
            throw new InvalidOperationException(
                "Unknown .lg-card child class: " + (n.GetAttr("class") ?? "(none)"));
        }

        private void BuildBar(HtmlNode node, int yFromTop, int height,
            string name, string nameClass, string costClass)
        {
            var bar = CreateImage(name, CardRoot,
                RectFromTop(yFromTop, height), Color.white);
            ApplyBackgroundFromStyle(bar.GetComponent<Image>(), node.GetAttr("style"));

            var nameNode = FindByClass(new[] { node }, nameClass);
            var costNode = FindByClass(new[] { node }, costClass);
            if (nameNode != null)
                CreateText("Name", bar, new Rect(12, 0, LogicalWidth - 120, height),
                    InnerText(nameNode), 19, TextAlignmentOptions.Left, bold: true);
            if (costNode != null)
                CreateText("Cost", bar, new Rect(LogicalWidth - 60 - 12, 0, 60, height),
                    InnerText(costNode), 18, TextAlignmentOptions.Right, bold: true);
        }

        private void BuildArtbox(HtmlNode _)
        {
            var artbox = CreateImage("Artbox", CardRoot, RectFromTop(36, 260),
                color: new Color(0.88f, 0.88f, 0.88f, 1f));
            var image = artbox.GetComponent<Image>();
            image.raycastTarget = false;
            if (artSprite != null)
            {
                image.sprite = artSprite;
                image.color = Color.white;
                image.preserveAspect = true;
            }
        }

        private void BuildTextbg(HtmlNode node)
        {
            var go = CreateImage("TextBg", CardRoot,
                new Rect(0, 42, LogicalWidth, LogicalHeight - 42 - 315), Color.white);
            ApplyBackgroundFromStyle(go.GetComponent<Image>(), node.GetAttr("style"));
        }

        private void BuildOverlay(HtmlNode node)
        {
            var overlay = CreateImage("Overlay", CardRoot, RectFromTop(285, 36), Color.clear);
            ApplyBackgroundFromStyle(overlay.GetComponent<Image>(), node.GetAttr("style"));

            var flavor = FindByClass(new[] { node }, "lg-card-flavor");
            var rarity = FindByClass(new[] { node }, "lg-card-rarity");
            if (flavor != null)
                CreateText("Flavor", overlay, new Rect(12, 0, LogicalWidth - 90 - 12, 36),
                    InnerText(flavor), 11, TextAlignmentOptions.Left, italic: true,
                    color: Color.white);
            if (rarity != null)
                CreateText("Rarity", overlay, new Rect(LogicalWidth - 90, 0, 78, 36),
                    InnerText(rarity), 10, TextAlignmentOptions.Right, bold: true,
                    color: Color.white);
        }

        private void BuildTextbox(HtmlNode node)
        {
            var box = CreateRect("Textbox", CardRoot,
                new Rect(12, 42, LogicalWidth - 24, LogicalHeight - 42 - 315));
            var rules = FindByClass(new[] { node }, "lg-card-rules");
            if (rules == null) return;
            var body = BuildRulesRichText(rules);
            CreateText("Rules", box, new Rect(0, 0, LogicalWidth - 24, LogicalHeight - 42 - 315),
                body, 12, TextAlignmentOptions.BottomLeft,
                color: new Color(0.067f, 0.067f, 0.067f, 1f));
        }

        private void BuildBottombar(HtmlNode node)
        {
            var bar = CreateImage("Bottombar", CardRoot,
                new Rect(0, 14, LogicalWidth, 28), Color.white);
            ApplyBackgroundFromStyle(bar.GetComponent<Image>(), node.GetAttr("style"));

            var dark = FindByClass(new[] { node }, "lg-card-dark");
            var info = FindByClass(new[] { node }, "lg-card-colorinfo");
            var light = FindByClass(new[] { node }, "lg-card-light");
            // Light/Dark are the two values Lake reads at a glance, so they
            // get the biggest type on the face and the full height of the bar.
            if (dark != null)
                CreateBadge("Dark", bar, new Rect(8, 2, 52, 24),
                    InnerText(dark), new Color(0.133f, 0.133f, 0.133f, 1f), Color.white);
            if (light != null)
                CreateBadge("Light", bar, new Rect(LogicalWidth - 60, 2, 52, 24),
                    InnerText(light), Color.white, new Color(0.067f, 0.067f, 0.067f, 1f));
            if (info != null)
                CreateText("ColorInfo", bar, new Rect(66, 2, LogicalWidth - 132, 24),
                    InnerText(info), 14, TextAlignmentOptions.Center, bold: true,
                    color: new Color(1f, 1f, 1f, 0.9f));
        }

        private void BuildCredits(HtmlNode node)
        {
            var strip = CreateImage("Credits", CardRoot, new Rect(0, 0, LogicalWidth, 14), Color.gray);
            ApplyBackgroundFromStyle(strip.GetComponent<Image>(), node.GetAttr("style"));

            var spans = new List<string>();
            foreach (var c in node.Children)
            {
                if (c.Kind == HtmlNodeKind.Element && c.Tag == "span")
                {
                    var t = InnerText(c).Trim();
                    if (!string.IsNullOrEmpty(t)) spans.Add(t);
                }
            }
            if (spans.Count > 0)
                CreateText("CreditLeft", strip, new Rect(12, 0, LogicalWidth / 2 - 12, 14),
                    spans[0], 8, TextAlignmentOptions.Left, color: Color.white);
            if (spans.Count > 1)
                CreateText("CreditRight", strip,
                    new Rect(LogicalWidth / 2, 0, LogicalWidth / 2 - 12, 14),
                    spans[1], 8, TextAlignmentOptions.Right, color: Color.white);
        }

        private static Rect RectFromTop(int yFromTop, int height) =>
            new Rect(0, LogicalHeight - yFromTop - height, LogicalWidth, height);

        private static RectTransform CreateRect(string name, RectTransform parent, Rect r)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var rt = (RectTransform)go.transform;
            rt.anchorMin = rt.anchorMax = new Vector2(0, 0);
            rt.pivot = new Vector2(0, 0);
            rt.anchoredPosition = new Vector2(r.x, r.y);
            rt.sizeDelta = new Vector2(r.width, r.height);
            return rt;
        }

        private static RectTransform CreateImage(string name, RectTransform parent, Rect r, Color color)
        {
            var rt = CreateRect(name, parent, r);
            var img = rt.gameObject.AddComponent<Image>();
            img.color = color;
            img.raycastTarget = false;
            return rt;
        }

        private RectTransform CreateBadge(string name, RectTransform parent, Rect r,
            string text, Color bg, Color fg)
        {
            var rt = CreateImage(name, parent, r, bg);
            CreateText(name + "Text", rt, new Rect(0, 0, r.width, r.height),
                text, 17, TextAlignmentOptions.Center, bold: true, color: fg);
            return rt;
        }

        private static void CreateText(string name, RectTransform parent, Rect r,
            string text, float size, TextAlignmentOptions align,
            bool bold = false, bool italic = false, Color? color = null)
        {
            var rt = CreateRect(name, parent, r);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.text = text ?? string.Empty;
            tmp.fontSize = size;
            tmp.alignment = align;
            tmp.color = color ?? Color.black;
            tmp.richText = true;
            var style = FontStyles.Normal;
            if (bold) style |= FontStyles.Bold;
            if (italic) style |= FontStyles.Italic;
            tmp.fontStyle = style;
            tmp.enableWordWrapping = true;
            tmp.raycastTarget = false;
        }

        private void SetAsBorderFrame(RectTransform border)
        {
            // 3px border via a thin outline — simulate by creating an inner
            // white rect that covers everything except the edge.
            var inner = CreateImage("Inner", border,
                new Rect(3, 3, LogicalWidth - 6, LogicalHeight - 6),
                new Color(0.941f, 0.929f, 0.910f, 1f));
            inner.SetAsFirstSibling();
        }

        private static HtmlNode FindByClass(IEnumerable<HtmlNode> roots, string cls)
        {
            foreach (var r in roots)
            {
                var hit = FindByClassRecursive(r, cls);
                if (hit != null) return hit;
            }
            return null;
        }

        private static HtmlNode FindByClassRecursive(HtmlNode node, string cls)
        {
            if (node.Kind != HtmlNodeKind.Element) return null;
            if (node.HasClass(cls)) return node;
            if (node.Children == null) return null;
            foreach (var c in node.Children)
            {
                var hit = FindByClassRecursive(c, cls);
                if (hit != null) return hit;
            }
            return null;
        }

        private static string InnerText(HtmlNode node)
        {
            var sb = new StringBuilder();
            CollectText(node, sb);
            return sb.ToString().Trim();
        }

        private static void CollectText(HtmlNode node, StringBuilder sb)
        {
            if (node.Kind == HtmlNodeKind.Text) { sb.Append(node.Text); return; }
            if (node.Children == null) return;
            foreach (var c in node.Children) CollectText(c, sb);
        }

        private static string BuildRulesRichText(HtmlNode rules)
        {
            var sb = new StringBuilder();
            foreach (var c in rules.Children) WriteRulesNode(c, sb);
            return sb.ToString().Trim();
        }

        private static void WriteRulesNode(HtmlNode node, StringBuilder sb)
        {
            if (node.Kind == HtmlNodeKind.Text) { sb.Append(node.Text); return; }
            if (node.Children == null || node.Children.Count == 0) return;
            switch (node.Tag)
            {
                case "p":
                    if (sb.Length > 0) sb.Append('\n');
                    foreach (var c in node.Children) WriteRulesNode(c, sb);
                    break;
                case "strong":
                case "b":
                    sb.Append("<b>");
                    foreach (var c in node.Children) WriteRulesNode(c, sb);
                    sb.Append("</b>");
                    break;
                case "em":
                case "i":
                    sb.Append("<i>");
                    foreach (var c in node.Children) WriteRulesNode(c, sb);
                    sb.Append("</i>");
                    break;
                case "a":
                case "span":
                case "div":
                    foreach (var c in node.Children) WriteRulesNode(c, sb);
                    break;
                default:
                    throw new InvalidOperationException(
                        "Unsupported tag inside rules: " + node.Tag);
            }
        }

        private static Color ParseBorderColor(string inlineStyle)
        {
            var border = GetStyleProperty(inlineStyle, "border-color");
            if (string.IsNullOrEmpty(border)) return new Color(0.33f, 0.33f, 0.33f, 1f);
            return ParseRgbOrRgba(border);
        }

        private void ApplyBackgroundFromStyle(Image image, string inlineStyle)
        {
            var bg = GetStyleProperty(inlineStyle, "background");
            if (string.IsNullOrEmpty(bg)) return;
            if (bg.StartsWith("linear-gradient", StringComparison.OrdinalIgnoreCase))
            {
                var stops = ParseGradientStops(bg);
                image.sprite = BuildGradientSprite(stops);
                image.color = Color.white;
            }
            else
            {
                image.color = ParseRgbOrRgba(bg);
            }
        }

        private static string GetStyleProperty(string inlineStyle, string property)
        {
            if (string.IsNullOrEmpty(inlineStyle)) return null;
            foreach (var decl in inlineStyle.Split(';'))
            {
                var d = decl.Trim();
                if (d.Length == 0) continue;
                int colon = d.IndexOf(':');
                if (colon < 0) continue;
                var name = d.Substring(0, colon).Trim();
                if (string.Equals(name, property, StringComparison.OrdinalIgnoreCase))
                    return d.Substring(colon + 1).Trim();
            }
            return null;
        }

        private static Color ParseRgbOrRgba(string value)
        {
            int open = value.IndexOf('(');
            int close = value.LastIndexOf(')');
            if (open < 0 || close < 0 || close < open)
                throw new InvalidOperationException("Unsupported color value: " + value);
            var kind = value.Substring(0, open).Trim().ToLowerInvariant();
            var parts = value.Substring(open + 1, close - open - 1).Split(',');
            float Parse(int i) => float.Parse(parts[i].Trim(), CultureInfo.InvariantCulture);
            if (kind == "rgb" && parts.Length == 3)
                return new Color(Parse(0) / 255f, Parse(1) / 255f, Parse(2) / 255f, 1f);
            if (kind == "rgba" && parts.Length == 4)
                return new Color(Parse(0) / 255f, Parse(1) / 255f, Parse(2) / 255f, Parse(3));
            throw new InvalidOperationException("Unsupported color syntax: " + value);
        }

        private struct GradientStop { public Color Color; public float Position; }

        private static List<GradientStop> ParseGradientStops(string value)
        {
            int open = value.IndexOf('(');
            int close = value.LastIndexOf(')');
            if (open < 0 || close < 0)
                throw new InvalidOperationException("Malformed linear-gradient: " + value);
            var inner = value.Substring(open + 1, close - open - 1);
            var tokens = SplitTopLevel(inner, ',');
            if (tokens.Count < 2)
                throw new InvalidOperationException("linear-gradient needs direction and stops");
            var stops = new List<GradientStop>();
            for (int i = 1; i < tokens.Count; i++)
            {
                var t = tokens[i].Trim();
                float? pct = null;
                int sp = t.LastIndexOf(' ');
                if (sp > 0 && t.EndsWith("%", StringComparison.Ordinal))
                {
                    if (float.TryParse(t.Substring(sp + 1).TrimEnd('%'),
                            NumberStyles.Float, CultureInfo.InvariantCulture, out var p))
                    {
                        pct = p / 100f;
                        t = t.Substring(0, sp).Trim();
                    }
                }
                Color color;
                if (string.Equals(t, "transparent", StringComparison.OrdinalIgnoreCase))
                    color = new Color(0, 0, 0, 0);
                else color = ParseRgbOrRgba(t);
                stops.Add(new GradientStop
                {
                    Color = color,
                    Position = pct ?? -1f,
                });
            }
            FillImplicitPositions(stops);
            return stops;
        }

        private static void FillImplicitPositions(List<GradientStop> stops)
        {
            if (stops.Count == 0) return;
            if (stops[0].Position < 0f) { var s = stops[0]; s.Position = 0f; stops[0] = s; }
            if (stops[stops.Count - 1].Position < 0f)
            {
                var s = stops[stops.Count - 1]; s.Position = 1f; stops[stops.Count - 1] = s;
            }
            for (int i = 1; i < stops.Count - 1; i++)
            {
                if (stops[i].Position < 0f)
                {
                    var s = stops[i];
                    s.Position = (float)i / (stops.Count - 1);
                    stops[i] = s;
                }
            }
        }

        private static List<string> SplitTopLevel(string s, char sep)
        {
            var result = new List<string>();
            int depth = 0;
            int start = 0;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')') depth--;
                else if (s[i] == sep && depth == 0)
                {
                    result.Add(s.Substring(start, i - start));
                    start = i + 1;
                }
            }
            result.Add(s.Substring(start));
            return result;
        }

        private Sprite BuildGradientSprite(List<GradientStop> stops)
        {
            const int size = 64;
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, mipChain: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
            var pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float t = ((float)x / (size - 1) + (1f - (float)y / (size - 1))) * 0.5f;
                    pixels[y * size + x] = SampleGradient(stops, Mathf.Clamp01(t));
                }
            }
            tex.SetPixels(pixels);
            tex.Apply();
            ownedTextures.Add(tex);
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            ownedSprites.Add(sprite);
            return sprite;
        }

        private static Color SampleGradient(List<GradientStop> stops, float t)
        {
            if (stops.Count == 1) return stops[0].Color;
            if (t <= stops[0].Position) return stops[0].Color;
            if (t >= stops[stops.Count - 1].Position) return stops[stops.Count - 1].Color;
            for (int i = 1; i < stops.Count; i++)
            {
                if (t <= stops[i].Position)
                {
                    var a = stops[i - 1];
                    var b = stops[i];
                    float f = Mathf.InverseLerp(a.Position, b.Position, t);
                    return Color.Lerp(a.Color, b.Color, f);
                }
            }
            return stops[stops.Count - 1].Color;
        }

        private void OnDestroy()
        {
            foreach (var sprite in ownedSprites)
                if (sprite != null) Destroy(sprite);
            ownedSprites.Clear();
            foreach (var tex in ownedTextures)
                if (tex != null) Destroy(tex);
            ownedTextures.Clear();
        }
    }
}
