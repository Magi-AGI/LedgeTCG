using Magi.LedgeBoardGame.Board;
using Magi.LedgeBoardGame.Models;
using Magi.LedgeTCG.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Magi.LedgeTCG
{
    /// v10 (CP025) — a card's energy drawn as REAL Ledge board-game counters.
    ///
    /// Lake: "represent the energy that's being placed on the cards, not with
    /// text, but with energy counters that come from the underlying ledge
    /// board game ... as though our cards were spaces in the ledge board
    /// game". So the discs are the board game's own: LedgeSpriteFactory.Counter
    /// with a LedgeSpriteFactory.CounterRim behind it, coloured
    /// LedgePalette.CounterDark / CounterLight, the rim in the opposite tone —
    /// the exact recipe of the board game's SpaceView.UpdateTokenDisplay, and
    /// its stacking order too: Dark at the bottom of the pile, Light above.
    ///
    /// Drawn through a world-space UI canvas, the same way the board game
    /// draws them and the same way this project already draws card faces, so
    /// the procedural sprites keep their transparency in the URP player.
    ///
    /// WHERE: a column on the card's right-hand BARE STRIP — the margin the
    /// letterboxed Archive face leaves (LedgeCardFaceRenderer.FaceScale), so a
    /// disc never covers art, name, rules or stats. It is a child of the card
    /// view, so it moves (and kneels) with the card: the counters travel with
    /// the card because the energy does.
    ///
    /// No game knowledge: it draws whatever TokenStack it is handed.
    public sealed class LedgeCardCounterView : MonoBehaviour
    {
        /// Discs drawn before the pile switches to "this many, plus a count".
        public const int MaxDiscs = 8;

        /// World width of the letterboxed face, and of each bare strip beside it.
        public static readonly float FaceWorldWidth =
            LedgeCardFaceRenderer.LogicalWidth * LedgeCardFaceRenderer.FaceScale;
        public static readonly float StripWidth = (LedgeCardView.WidthUnits - FaceWorldWidth) * 0.5f;

        /// Card-local X of the right strip's centre.
        public static readonly float StripCenterX = (FaceWorldWidth + StripWidth) * 0.5f;

        public static readonly float DiscDiameter = StripWidth * 0.82f;
        private static readonly float Pitch = DiscDiameter * 0.80f;
        private const float CanvasUnit = 0.001f;   // world units per canvas unit
        private const float Height = 0.006f;       // above the face canvas (0.003)

        private Canvas canvas;
        private readonly System.Collections.Generic.List<Image> discs = new();
        private readonly System.Collections.Generic.List<Image> rims = new();
        private TextMeshProUGUI countBadge;

        public int DarkDiscs { get; private set; }
        public int LightDiscs { get; private set; }
        public int DarkCount { get; private set; }
        public int LightCount { get; private set; }
        public bool IsShowing => canvas != null && canvas.enabled;
        public bool Overflowing => DarkCount + LightCount > MaxDiscs;
        public string CountText => countBadge != null && countBadge.gameObject.activeSelf ? countBadge.text : string.Empty;

        /// The disc images currently drawn, bottom of the pile first — for
        /// tests and the smoke run to prove the real sprites are on screen.
        public System.Collections.Generic.IReadOnlyList<Image> ActiveDiscs
        {
            get
            {
                var list = new System.Collections.Generic.List<Image>();
                foreach (var d in discs)
                    if (d != null && d.gameObject.activeSelf) list.Add(d);
                return list;
            }
        }

        public void Build()
        {
            var go = new GameObject("CounterCanvas");
            go.transform.SetParent(transform, false);
            go.transform.localRotation = LedgeWorldTextOrientation.Flat;
            go.transform.localPosition = new Vector3(StripCenterX, Height, 0f);
            go.transform.localScale = new Vector3(CanvasUnit, CanvasUnit, 1f);
            canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            var rt = (RectTransform)canvas.transform;
            rt.sizeDelta = new Vector2(StripWidth / CanvasUnit, LedgeCardView.HeightUnits / CanvasUnit);
            rt.pivot = new Vector2(0.5f, 0.5f);
            canvas.enabled = false;
        }

        /// Draws `energy` as discs: Dark first (bottom), then Light. Hidden
        /// when the card carries nothing.
        public void Refresh(TokenStack energy)
        {
            if (canvas == null) Build();
            int dark = energy?.DarkCount ?? 0;
            int light = energy?.LightCount ?? 0;
            DarkCount = dark;
            LightCount = light;
            int total = dark + light;
            canvas.enabled = total > 0;

            int shown = Mathf.Min(total, MaxDiscs);
            // Keep the tone mix honest when the pile is capped: Dark discs
            // first, as many as there are, then Light.
            DarkDiscs = Mathf.Min(dark, shown);
            LightDiscs = shown - DarkDiscs;

            while (discs.Count < shown) AddDisc();
            float bottom = -LedgeCardView.HeightUnits * 0.5f / CanvasUnit;
            float d = DiscDiameter / CanvasUnit;
            float pitch = Pitch / CanvasUnit;
            for (int i = 0; i < discs.Count; i++)
            {
                bool on = i < shown;
                discs[i].gameObject.SetActive(on);
                rims[i].gameObject.SetActive(on);
                if (!on) continue;
                bool isDark = i < DarkDiscs;
                var y = bottom + d * 0.62f + i * pitch;
                Place(rims[i], y, d * 1.14f, isDark ? LedgePalette.CounterLight : LedgePalette.CounterDark);
                Place(discs[i], y, d, isDark ? LedgePalette.CounterDark : LedgePalette.CounterLight);
                // Later discs sit on top of earlier ones, like a real pile.
                rims[i].transform.SetAsLastSibling();
                discs[i].transform.SetAsLastSibling();
            }

            bool overflow = total > MaxDiscs;
            if (overflow && countBadge == null) BuildBadge();
            if (countBadge != null)
            {
                countBadge.gameObject.SetActive(overflow);
                if (overflow)
                {
                    countBadge.text = $"{dark}D {light}L";
                    var brt = countBadge.rectTransform;
                    brt.anchoredPosition = new Vector2(0f, bottom + d * 0.62f + shown * pitch + d * 0.4f);
                    countBadge.transform.SetAsLastSibling();
                }
            }
        }

        private static void Place(Image img, float y, float size, Color color)
        {
            var rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.sizeDelta = new Vector2(size, size);
            rt.anchoredPosition = new Vector2(0f, y);
            img.color = color;
        }

        private void AddDisc()
        {
            var rim = NewImage($"CounterRim_{rims.Count}", LedgeSpriteFactory.CounterRim);
            var disc = NewImage($"Counter_{discs.Count}", LedgeSpriteFactory.Counter);
            rims.Add(rim);
            discs.Add(disc);
        }

        private Image NewImage(string name, Sprite sprite)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
            go.transform.SetParent(canvas.transform, false);
            var img = go.GetComponent<Image>();
            img.sprite = sprite;
            img.raycastTarget = false;
            img.preserveAspect = true;
            return img;
        }

        private void BuildBadge()
        {
            var go = new GameObject("CounterCount", typeof(RectTransform));
            go.transform.SetParent(canvas.transform, false);
            countBadge = go.AddComponent<TextMeshProUGUI>();
            countBadge.alignment = TextAlignmentOptions.Center;
            countBadge.fontSize = 22f;
            countBadge.fontStyle = FontStyles.Bold;
            countBadge.color = Color.black;
            countBadge.raycastTarget = false;
            countBadge.textWrappingMode = TextWrappingModes.NoWrap;
            countBadge.rectTransform.sizeDelta = new Vector2(StripWidth / CanvasUnit * 1.6f, 30f);
        }
    }
}
