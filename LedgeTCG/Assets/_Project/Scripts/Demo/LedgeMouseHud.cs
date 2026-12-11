using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Demo
{
    /// Bottom-left Game-view readout for the MOUSE path.
    ///
    /// A separate canvas from LedgeFightDemoHud on purpose. The keyboard HUD's
    /// exact text is asserted line-by-line by the existing PlayMode suite, so
    /// appending mouse status into it would couple an unrelated UI addition to
    /// those assertions. Two small panels is the cheaper, safer shape.
    ///
    /// As dumb as its sibling: LedgeMouseDemo composes the whole string and
    /// assigns Text, so no game knowledge lives here.
    public sealed class LedgeMouseHud : MonoBehaviour
    {
        public const string CanvasName = "LedgeMouseHudCanvas";
        public const string LabelName = "LedgeMouseHudText";

        public static readonly Vector2 ReferenceResolution = new(1280f, 720f);

        /// Shares the keyboard HUD's reserved right-hand gutter, in the band
        /// BELOW it, so neither panel is ever over the board. v3 had this
        /// anchored bottom-LEFT at 760x220, which with the keyboard panel
        /// covered the whole left side of the window — the occlusion Lake
        /// reported. See LedgeFightDemoHud for the full rationale.
        public const float PanelHeight = 276f;

        private Canvas canvas;
        private TextMeshProUGUI label;
        private Image backdrop;

        public Canvas Canvas => canvas;
        public TextMeshProUGUI Label => label;

        /// The text currently shown. Reading this is how a PlayMode test
        /// proves the Game view, not merely the state.
        public string Text
        {
            get => label != null ? label.text : string.Empty;
            set { if (label != null) label.text = value ?? string.Empty; }
        }

        public void Build()
        {
            if (canvas != null) return;

            var canvasGo = new GameObject(CanvasName, typeof(RectTransform));
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Between the keyboard HUD (1000) and the context menu (2000).
            canvas.sortingOrder = 1500;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panelRt = (RectTransform)panelGo.transform;
            // Bottom-RIGHT: the lower band of the reserved gutter.
            panelRt.anchorMin = new Vector2(1f, 0f);
            panelRt.anchorMax = new Vector2(1f, 0f);
            panelRt.pivot = new Vector2(1f, 0f);
            panelRt.anchoredPosition = new Vector2(
                -LedgeFightDemoHud.GutterMargin, LedgeFightDemoHud.GutterMargin);
            panelRt.sizeDelta = new Vector2(LedgeFightDemoHud.GutterWidth, PanelHeight);
            backdrop = panelGo.AddComponent<Image>();
            backdrop.color = new Color(0.03f, 0.06f, 0.05f, 0.92f);
            backdrop.raycastTarget = false;

            var textGo = new GameObject(LabelName, typeof(RectTransform));
            textGo.transform.SetParent(panelRt, false);
            var textRt = (RectTransform)textGo.transform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(14f, 12f);
            textRt.offsetMax = new Vector2(-14f, -12f);

            label = textGo.AddComponent<TextMeshProUGUI>();
            label.fontSize = 14f;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.color = new Color(0.90f, 1f, 0.94f, 1f);
            // Plain text: card names could contain angle brackets, and the
            // markers here are literally "<<" and "[[".
            label.richText = false;
            label.enableWordWrapping = true;
            // Masking, not Overflow — see LedgeFightDemoHud: Overflow is what
            // let this panel's text spill onto the board.
            label.overflowMode = TextOverflowModes.Masking;
            label.raycastTarget = false;
            label.text = string.Empty;
        }

        private void OnDestroy()
        {
            if (canvas != null) Destroy(canvas.gameObject);
            canvas = null;
            label = null;
            backdrop = null;
        }
    }
}
