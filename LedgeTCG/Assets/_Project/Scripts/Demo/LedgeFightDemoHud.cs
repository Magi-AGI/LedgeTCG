using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG.Demo
{
    /// Minimal runtime Game-view readout for the Fight demo: one screen-space
    /// Canvas with a single TextMeshProUGUI block, built in code the same way
    /// LedgeCardFaceRenderer builds a card face, so the demo needs no authored
    /// UI assets and no new packages.
    ///
    /// LIVES IN A RIGHT-HAND GUTTER, NOT OVER THE BOARD (v4).
    ///
    /// In v3 this panel was anchored top-LEFT at 720x470 with the mouse HUD
    /// below it at 760x220, which together covered the left ~59% of a 1280x720
    /// window across ~96% of its height — and the camera sat at x = 1.5, so
    /// the board rendered right under them. Lake's report ("the UI ... is
    /// blocking a lot of the view of the cards underneath") is exactly that
    /// measurement. Worse, `overflowMode = Overflow` let long text spill PAST
    /// the backdrop onto bare board, so the occlusion was not even bounded by
    /// the panel.
    ///
    /// The fix is structural rather than cosmetic: the HUD now occupies a
    /// reserved column on the RIGHT that the camera framing deliberately
    /// excludes from the board region (see LedgeFightDemoHarden), so HUD and
    /// board cannot overlap at the reference resolution regardless of how much
    /// text the demo produces. Text is CLIPPED to that column, never spilled.
    ///
    /// Deliberately dumb. It owns no game knowledge at all — LedgeFightDemo
    /// composes the whole string and assigns Text. That keeps every rule
    /// question (what is targetable, what the suggestion is, what a hit did)
    /// on the engine side of the boundary, where the one implementation lives.
    public sealed class LedgeFightDemoHud : MonoBehaviour
    {
        public const string CanvasName = "LedgeFightDemoHudCanvas";
        public const string LabelName = "LedgeFightDemoHudText";

        /// 1280x720 is the readability target; CanvasScaler keeps the same
        /// logical layout at other window sizes.
        public static readonly Vector2 ReferenceResolution = new(1280f, 720f);

        /// Width of the reserved right-hand gutter, in reference pixels.
        /// The board region is everything left of it.
        public const float GutterWidth = 412f;
        /// Gap between the gutter and the right screen edge.
        public const float GutterMargin = 12f;
        /// Height of the keyboard panel inside the gutter. The mouse HUD
        /// takes the band below it; see LedgeMouseHud.
        public const float PanelHeight = 404f;

        /// Left edge of the reserved gutter in reference pixels. Anything at
        /// a smaller x is board region. Exposed so a test can prove the
        /// no-overlap contract against the camera framing.
        public const float GutterLeftEdge =
            ReferenceWidth - GutterMargin - GutterWidth;

        private const float ReferenceWidth = 1280f;

        private Canvas canvas;
        private TextMeshProUGUI label;
        private Image backdrop;

        public Canvas Canvas => canvas;
        public TextMeshProUGUI Label => label;
        public Image Backdrop => backdrop;

        /// The text currently shown in the Game view. Reading this is how a
        /// PlayMode test proves the on-screen UI, not merely the state.
        public string Text
        {
            get => label != null ? label.text : string.Empty;
            set { if (label != null) label.text = value ?? string.Empty; }
        }

        /// Idempotent. The HUD canvas is created unparented (a root object) so
        /// a ScreenSpaceOverlay canvas is never nested under a world-space
        /// transform, which would otherwise scale it unpredictably.
        public void Build()
        {
            if (canvas != null) return;

            var canvasGo = new GameObject(CanvasName, typeof(RectTransform));
            canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // Above anything the board views might add later.
            canvas.sortingOrder = 1000;

            var scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ReferenceResolution;
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 1f;
            canvasGo.AddComponent<GraphicRaycaster>();

            var panelGo = new GameObject("Panel", typeof(RectTransform));
            panelGo.transform.SetParent(canvasGo.transform, false);
            var panelRt = (RectTransform)panelGo.transform;
            // Anchored top-RIGHT: the gutter, clear of the board.
            panelRt.anchorMin = new Vector2(1f, 1f);
            panelRt.anchorMax = new Vector2(1f, 1f);
            panelRt.pivot = new Vector2(1f, 1f);
            panelRt.anchoredPosition = new Vector2(-GutterMargin, -GutterMargin);
            panelRt.sizeDelta = new Vector2(GutterWidth, PanelHeight);
            backdrop = panelGo.AddComponent<Image>();
            backdrop.color = new Color(0.035f, 0.047f, 0.082f, 0.92f);
            backdrop.raycastTarget = false;

            var textGo = new GameObject(LabelName, typeof(RectTransform));
            textGo.transform.SetParent(panelRt, false);
            var textRt = (RectTransform)textGo.transform;
            textRt.anchorMin = Vector2.zero;
            textRt.anchorMax = Vector2.one;
            textRt.offsetMin = new Vector2(12f, 10f);
            textRt.offsetMax = new Vector2(-12f, -10f);

            label = textGo.AddComponent<TextMeshProUGUI>();
            label.fontSize = 15f;
            label.alignment = TextAlignmentOptions.TopLeft;
            label.color = new Color(0.937f, 0.957f, 1f, 1f);
            // Plain text only: the markers are "> " and "(suggested)", so rich
            // text would only risk card names containing angle brackets being
            // eaten as markup.
            label.richText = false;
            // Wrapping ON. With it off and Overflow set, the long refusal and
            // unavailable-reason lines ran straight off the backdrop and off a
            // 1280px screen, so the one thing the player most needed to read
            // was the one thing they could not.
            label.enableWordWrapping = true;
            // MASK, not Overflow. Overflow is what let HUD text escape the
            // backdrop and draw over the board; clipping keeps every pixel of
            // this HUD inside the reserved gutter, which is the whole premise
            // of the no-overlap guarantee. Content is kept short enough to fit
            // by LedgeFightDemo's collapsed-by-default composition rather than
            // by letting it spill.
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
