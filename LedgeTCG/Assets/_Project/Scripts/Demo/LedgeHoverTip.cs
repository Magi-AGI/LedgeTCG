using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Demo
{
    /// The small pre-commit "why" panel that follows the cursor (v8, ask C).
    ///
    /// A presenter only, like LedgeMouseHud: LedgeMouseDemo works out the text
    /// (from LedgeTargetReasons, which reads the rules) and hands it over.
    ///
    /// It sits beside the cursor rather than under it and, given the on-screen
    /// footprints of the cards, picks the nearby spot that covers none of
    /// them (or the least of them) — so explaining one card never hides the
    /// card next to it. It is kept left of the HUD gutter so it can never
    /// cover the HUD either. Nothing on it is a raycast target and
    /// board picking is analytic (LedgeBoardPicker), so it can neither block
    /// nor pass through a click.
    public sealed class LedgeHoverTip : MonoBehaviour
    {
        public const string CanvasName = "LedgeHoverTipCanvas";

        /// Reference-pixel layout (CanvasScaler matches height at 1280x720,
        /// like the HUD panels).
        public const float MaxWidth = 420f;
        public const float Pad = 8f;
        public const float CursorOffset = 18f;
        public const float FontSize = 14f;

        private Canvas canvas;
        private RectTransform canvasRect;
        private RectTransform panel;
        private TextMeshProUGUI label;
        private bool visible;

        public bool IsVisible => visible && canvas != null && canvas.gameObject.activeSelf;
        public string Text => label != null ? label.text : string.Empty;
        public Canvas Canvas => canvas;

        /// The tip's on-screen rectangle (screen pixels) while visible.
        public Rect ScreenRect
        {
            get
            {
                if (panel == null || !IsVisible) return default;
                var corners = new Vector3[4];
                panel.GetWorldCorners(corners);
                return Rect.MinMaxRect(corners[0].x, corners[0].y, corners[2].x, corners[2].y);
            }
        }

        public void Build()
        {
            if (canvas != null) return;

            var canvasGo = new GameObject(CanvasName, typeof(RectTransform));
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above the HUD panels (1000/1500), below the context menu (2000).
            canvas.sortingOrder = 1800;
            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = LedgeFightDemoHud.ReferenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            canvasRect = (RectTransform)canvasGo.transform;

            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasGo.transform, false);
            panel = (RectTransform)panelGo.transform;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.zero;
            panel.pivot = new Vector2(0f, 1f);
            var backdrop = panelGo.AddComponent<Image>();
            backdrop.color = new Color(0.04f, 0.05f, 0.09f, 0.94f);
            backdrop.raycastTarget = false;

            var textGo = new GameObject("Text", typeof(RectTransform));
            textGo.transform.SetParent(panel, false);
            var textRt = (RectTransform)textGo.transform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(Pad, Pad);
            textRt.offsetMax = new Vector2(-Pad, -Pad);
            label = textGo.AddComponent<TextMeshProUGUI>();
            label.fontSize = FontSize;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.color = new Color(0.96f, 0.97f, 1f, 1f);
            // Plain text: card names are data, not markup.
            label.richText = false;
            label.textWrappingMode = TextWrappingModes.Normal;
            label.overflowMode = TextOverflowModes.Overflow;
            label.raycastTarget = false;

            canvasGo.SetActive(false);
        }

        /// Shows `text` beside `screenPoint`, avoiding the screen rects in
        /// `avoid` (card footprints) where it can. Re-lays out only when the
        /// text changed.
        public void Show(string text, Vector2 screenPoint) => Show(text, screenPoint, null);

        public void Show(string text, Vector2 screenPoint, IReadOnlyList<Rect> avoid)
        {
            Build();
            if (string.IsNullOrEmpty(text)) { Hide(); return; }
            if (label.text != text)
            {
                label.text = text;
                var size = label.GetPreferredValues(text, MaxWidth - 2f * Pad, 0f);
                panel.sizeDelta = new Vector2(
                    Mathf.Min(MaxWidth, size.x + 2f * Pad + 2f), size.y + 2f * Pad);
            }
            if (!canvas.gameObject.activeSelf) canvas.gameObject.SetActive(true);
            visible = true;
            Place(screenPoint, avoid);
        }

        public void Hide()
        {
            visible = false;
            if (canvas != null && canvas.gameObject.activeSelf) canvas.gameObject.SetActive(false);
        }

        /// Tries the four spots around the cursor (below-right first) and the
        /// spots just above and below the hovered card, each kept inside the
        /// board region; takes the first that overlaps no card, else the one
        /// overlapping the least card area.
        private void Place(Vector2 screenPoint, IReadOnlyList<Rect> avoid)
        {
            float scale = Mathf.Max(1e-4f, Screen.height / LedgeFightDemoHud.ReferenceResolution.y);
            float w = panel.sizeDelta.x * scale, h = panel.sizeDelta.y * scale;   // screen px
            float off = CursorOffset * scale;
            float right = LedgeHudGutter.LeftEdgePixels(Screen.width, Screen.height) - 4f * scale;
            float top = Screen.height - 4f * scale, bottom = 4f * scale, left = 4f * scale;

            Rect hovered = default;
            bool haveHovered = false;
            if (avoid != null)
                for (int i = 0; i < avoid.Count; i++)
                    if (avoid[i].Contains(screenPoint)) { hovered = avoid[i]; haveHovered = true; break; }

            // Candidate top-left corners, in screen pixels (y up).
            var candidates = new List<Vector2>(6)
            {
                new(screenPoint.x + off, screenPoint.y - off),          // below-right
                new(screenPoint.x + off, screenPoint.y + off + h),      // above-right
                new(screenPoint.x - off - w, screenPoint.y - off),      // below-left
                new(screenPoint.x - off - w, screenPoint.y + off + h),  // above-left
            };
            if (haveHovered)
            {
                candidates.Add(new Vector2(hovered.center.x - w * 0.5f, hovered.yMax + off + h));  // above the card
                candidates.Add(new Vector2(hovered.center.x - w * 0.5f, hovered.yMin - off));      // below the card
            }

            Rect best = default;
            float bestOverlap = float.MaxValue;
            foreach (var c in candidates)
            {
                float x = Mathf.Clamp(c.x, left, Mathf.Max(left, right - w));
                float yTop = Mathf.Clamp(c.y, bottom + h, top);
                var r = new Rect(x, yTop - h, w, h);
                float overlap = 0f;
                if (avoid != null)
                    for (int i = 0; i < avoid.Count; i++) overlap += OverlapArea(r, avoid[i]);
                if (r.Contains(screenPoint)) overlap += w * h;   // never sit under the cursor
                if (overlap < bestOverlap - 0.5f) { bestOverlap = overlap; best = r; }
                if (bestOverlap <= 0.5f) break;
            }

            // screen px -> reference px; the pivot is the panel's top-left.
            panel.anchoredPosition = new Vector2(best.xMin / scale, best.yMax / scale);
        }

        private static float OverlapArea(Rect a, Rect b)
        {
            float w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
            float h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
            return w > 0f && h > 0f ? w * h : 0f;
        }

        private void OnDestroy()
        {
            if (canvas != null) Destroy(canvas.gameObject);
            canvas = null;
            panel = null;
            label = null;
        }
    }
}
