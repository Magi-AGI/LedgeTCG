using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Demo
{
    /// The contextual click menu, shown ONLY when a (source, target) pair has
    /// two or more genuinely legal actions.
    ///
    /// Strictly a presenter. It receives a finished option list, draws one row
    /// per option, and reports which row a screen point is over. It never
    /// builds, filters, reorders or executes anything — LedgeMouseDemo asks
    /// the rules for the options and performs the chosen one, so the menu
    /// cannot become a second place where "what can I do here" is decided.
    ///
    /// Opening is explicitly NON-MUTATING: a player may open the menu, read
    /// every option, and dismiss it without having spent a thing. That is the
    /// same selection-is-not-commitment rule the keyboard path holds to.
    ///
    /// Its canvas has NO CanvasScaler on purpose. Hit testing compares raw
    /// screen pixels against the rows' pixel rects, and a scaler would insert
    /// a second coordinate space between the click and the row — the classic
    /// way a menu ends up responding to a different row than the one under
    /// the cursor.
    public sealed class LedgeContextMenu : MonoBehaviour
    {
        public const string CanvasName = "LedgeContextMenuCanvas";

        public const float RowHeight = 30f;
        public const float HeaderHeight = 28f;
        public const float MenuWidth = 560f;
        public const float Pad = 6f;

        private Canvas canvas;
        private RectTransform panel;
        private TextMeshProUGUI headerLabel;
        private readonly List<RowVisual> rows = new();

        private readonly List<LedgeActionOption> options = new();
        private Vector2 anchorScreenPoint;

        public bool IsOpen { get; private set; }

        /// The options currently on screen. Same order as the rows.
        public IReadOnlyList<LedgeActionOption> Options => options;

        /// Row text, for tests that want to prove WHAT is offered without
        /// reaching into UI objects.
        public IReadOnlyList<string> OptionLabels
        {
            get
            {
                var list = new List<string>(options.Count);
                for (int i = 0; i < options.Count; i++) list.Add(options[i].Label);
                return list;
            }
        }

        public Canvas Canvas => canvas;

        public void Open(
            Vector2 screenPoint, IReadOnlyList<LedgeActionOption> newOptions, string header)
        {
            Build();
            options.Clear();
            if (newOptions != null)
                for (int i = 0; i < newOptions.Count; i++) options.Add(newOptions[i]);

            anchorScreenPoint = screenPoint;
            headerLabel.text = header ?? string.Empty;

            while (rows.Count < options.Count)
                rows.Add(RowVisual.Create(panel, rows.Count));

            for (int i = 0; i < rows.Count; i++)
            {
                bool used = i < options.Count;
                rows[i].SetActive(used);
                if (used) rows[i].SetText($"{i + 1}. {options[i].Label}");
            }

            Layout();
            canvas.gameObject.SetActive(true);
            IsOpen = true;
        }

        public void Close()
        {
            IsOpen = false;
            options.Clear();
            if (canvas != null) canvas.gameObject.SetActive(false);
        }

        /// Which row `screenPoint` is over, or false for anywhere else —
        /// which the caller treats as "clicked away", i.e. cancel.
        public bool TryHitTest(Vector2 screenPoint, out int index)
        {
            index = -1;
            if (!IsOpen) return false;
            for (int i = 0; i < options.Count && i < rows.Count; i++)
            {
                if (!rows[i].ScreenRect.Contains(screenPoint)) continue;
                index = i;
                return true;
            }
            return false;
        }

        /// The centre of a row in screen pixels, so a smoke run or a
        /// PlayMode test can click a real row rather than calling a method.
        public bool TryGetOptionScreenPoint(int index, out Vector2 screenPoint)
        {
            screenPoint = default;
            if (!IsOpen || index < 0 || index >= options.Count || index >= rows.Count) return false;
            screenPoint = rows[index].ScreenRect.center;
            return true;
        }

        private void Layout()
        {
            float height = HeaderHeight + options.Count * RowHeight + Pad * 2f;
            panel.sizeDelta = new Vector2(MenuWidth, height);

            // Keep the whole menu on screen: flip left/down near the edges
            // instead of letting rows fall off where they cannot be clicked.
            float x = anchorScreenPoint.x;
            float y = anchorScreenPoint.y;
            float screenW = Mathf.Max(1, Screen.width);
            float screenH = Mathf.Max(1, Screen.height);
            if (x + MenuWidth > screenW) x = Mathf.Max(0f, screenW - MenuWidth);
            if (y - height < 0f) y = Mathf.Min(screenH, height);

            panel.anchoredPosition = new Vector2(x, y);

            for (int i = 0; i < rows.Count; i++)
            {
                if (i >= options.Count) continue;
                float top = -(HeaderHeight + Pad) - i * RowHeight;
                rows[i].Place(Pad, top, MenuWidth - Pad * 2f, RowHeight);
                // Screen rect: the panel pivot is top-left and anchored to the
                // canvas's bottom-left, so a row's screen-space y runs
                // downward from the panel's y.
                float rowTopScreen = y + top;
                rows[i].ScreenRect = new Rect(
                    x + Pad, rowTopScreen - RowHeight, MenuWidth - Pad * 2f, RowHeight);
            }
        }

        private void Build()
        {
            if (canvas != null) return;

            var canvasGo = new GameObject(CanvasName, typeof(RectTransform));
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above the keyboard HUD (1000) so the menu is never buried.
            canvas.sortingOrder = 2000;
            // No CanvasScaler: see the type comment. 1 canvas unit = 1 pixel.
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasGo.transform, false);
            panel = (RectTransform)panelGo.transform;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = Vector2.zero;
            panel.pivot = new Vector2(0f, 1f);
            var backdrop = panelGo.AddComponent<Image>();
            backdrop.color = new Color(0.06f, 0.07f, 0.11f, 0.97f);
            backdrop.raycastTarget = false;

            var headerGo = new GameObject("Header", typeof(RectTransform));
            headerGo.transform.SetParent(panel, false);
            var headerRt = (RectTransform)headerGo.transform;
            headerRt.anchorMin = new Vector2(0f, 1f);
            headerRt.anchorMax = new Vector2(0f, 1f);
            headerRt.pivot = new Vector2(0f, 1f);
            headerRt.anchoredPosition = new Vector2(Pad, -Pad);
            headerRt.sizeDelta = new Vector2(MenuWidth - Pad * 2f, HeaderHeight);
            headerLabel = headerGo.AddComponent<TextMeshProUGUI>();
            headerLabel.fontSize = 15f;
            headerLabel.alignment = TextAlignmentOptions.Left;
            headerLabel.color = new Color(0.78f, 0.84f, 1f);
            headerLabel.richText = false;
            headerLabel.raycastTarget = false;

            canvasGo.SetActive(false);
        }

        private void OnDestroy()
        {
            if (canvas != null) Destroy(canvas.gameObject);
            canvas = null;
            panel = null;
            headerLabel = null;
            rows.Clear();
        }

        private sealed class RowVisual
        {
            private GameObject go;
            private RectTransform rt;
            private TextMeshProUGUI text;

            /// Screen-pixel rect used for hit testing. Recomputed on Layout.
            public Rect ScreenRect { get; set; }

            public static RowVisual Create(RectTransform parent, int index)
            {
                var row = new RowVisual();
                row.go = new GameObject($"Row_{index}", typeof(RectTransform));
                row.go.transform.SetParent(parent, false);
                row.rt = (RectTransform)row.go.transform;
                row.rt.anchorMin = new Vector2(0f, 1f);
                row.rt.anchorMax = new Vector2(0f, 1f);
                row.rt.pivot = new Vector2(0f, 1f);

                var bg = row.go.AddComponent<Image>();
                bg.color = new Color(0.14f, 0.17f, 0.24f, 1f);
                bg.raycastTarget = false;

                var textGo = new GameObject("Text", typeof(RectTransform));
                textGo.transform.SetParent(row.rt, false);
                var textRt = (RectTransform)textGo.transform;
                textRt.anchorMin = Vector2.zero;
                textRt.anchorMax = Vector2.one;
                textRt.offsetMin = new Vector2(8f, 2f);
                textRt.offsetMax = new Vector2(-8f, -2f);
                row.text = textGo.AddComponent<TextMeshProUGUI>();
                row.text.fontSize = 15f;
                row.text.alignment = TextAlignmentOptions.Left;
                row.text.color = new Color(0.95f, 0.97f, 1f);
                row.text.richText = false;
                row.text.enableWordWrapping = false;
                row.text.overflowMode = TextOverflowModes.Ellipsis;
                row.text.raycastTarget = false;
                return row;
            }

            public void SetActive(bool active) => go.SetActive(active);
            public void SetText(string value) => text.text = value ?? string.Empty;

            public void Place(float x, float y, float width, float height)
            {
                rt.anchoredPosition = new Vector2(x, y);
                rt.sizeDelta = new Vector2(width, height);
            }
        }
    }
}
